// CTC beam search and scoring adapted from HeOCR's handwriting_reader.py,
// which derives from Mishkefet (Copyright (c) 2026 Itay Inbar, MIT).
// See models/LICENSE and notices in distribution.
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using System.IO.Compression;
using System.Text.Json;
using System.Security.Cryptography;
namespace Ktav.Core;

public sealed record Reading(string Text,double Confidence);
public interface ILineReader : IDisposable { Reading Read(GrayImage image,bool accurate=true,CancellationToken ct=default); }
public sealed class Reader : ILineReader {
    const string ModelFile="heocr-reader-handwriting-v1.4.onnx";
    const string ModelSha="8cc46e527735330b49ecd077235fa64080e9d6f4cd039c26c8a466969f3e9d9f";
    readonly InferenceSession session;
    readonly char[] chars;
    readonly Dictionary<string,long>[] counts;
    readonly Dictionary<string,long> words;
    readonly long total,wordTotal;
    readonly double logBackoff,oov,prefixDiscount;
    public Reader(string modelDir,bool modern=false){
        var model=Path.Combine(modelDir,modern?"heocr-reader-handwriting-experimental-v0.1.onnx":ModelFile);
        var sha=modern?"e4295bce05208708bb98279e9e77ca12dcc508d9e14b8505511e834b36d30c8a":ModelSha;
        if(!File.Exists(model))throw new FileNotFoundException("חסר קובץ מודל. יש לחלץ את כל קובצי התוכנה לתיקייה אחת.",model);
        using(var stream=File.OpenRead(model))if(!Convert.ToHexString(SHA256.HashData(stream)).Equals(sha,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("קובץ המודל פגום. יש לחלץ מחדש את התוכנה.");
        chars=new[]{'\0'}.Concat(JsonSerializer.Deserialize<string[]>(File.ReadAllText(Path.Combine(modelDir,"heocr_lines_handwriting.alphabet.json")))!.Select(x=>x[0])).ToArray();
        using(var fs=File.OpenRead(Path.Combine(modelDir,"heocr_lines_handwriting.priors.json.gz")))
        using(var gz=new GZipStream(fs,CompressionMode.Decompress))
        using(var doc=JsonDocument.Parse(gz)){
            var root=doc.RootElement;
            if(root.GetProperty("version").GetInt32()!=1)throw new InvalidDataException("Unknown priors format");
            var c=root.GetProperty("char_lm");var w=root.GetProperty("word_prior");
            counts=c.GetProperty("counts").Deserialize<Dictionary<string,long>[]>()!;
            total=c.GetProperty("total").GetInt64();logBackoff=Math.Log(c.GetProperty("backoff").GetDouble());
            words=w.GetProperty("counts").Deserialize<Dictionary<string,long>>()!;wordTotal=w.GetProperty("total").GetInt64();
            oov=w.GetProperty("oov_logprob").GetDouble();prefixDiscount=w.GetProperty("prefix_discount").GetDouble();
        }
        using var options=new SessionOptions { LogSeverityLevel=OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR, IntraOpNumThreads=1, InterOpNumThreads=1 };
        session=new InferenceSession(model,options);
        if(!session.InputMetadata.ContainsKey("pixels")||!session.OutputMetadata.ContainsKey("logprobs")||session.OutputMetadata["logprobs"].Dimensions[2]!=chars.Length)
            throw new InvalidDataException("Unexpected model or alphabet");
    }
    public Reading Read(GrayImage image,bool accurate=true,CancellationToken ct=default){
        double best=-1;string text="";
        foreach(double scale in accurate?new[]{1.0,.9,1.1}:new[]{1.0}){
            ct.ThrowIfCancellationRequested();
            int nominal=(int)Math.Min(100000,Math.Ceiling((double)image.Width*64/image.Height));
            int width=Math.Clamp(((int)Math.Round(nominal*scale)+3)/4*4,4,2048);
            var crop=image.Resize(width,64);var values=new float[width*64];
            for(int i=0;i<values.Length;i++) values[i]=1-crop.Pixels[i]/255f;
            var tensor=new DenseTensor<float>(values,new[]{1,1,64,width});
            using var output=session.Run(new[]{NamedOnnxValue.CreateFromTensor("pixels",tensor)});
            var probs=output.First(x=>x.Name=="logprobs").AsTensor<float>();
            int frames=probs.Dimensions[1], classes=probs.Dimensions[2];
            var logprobs=probs.ToArray();double conf=Confidence(logprobs,frames,classes);
            if(conf>best){best=conf;text=Decode(logprobs,frames,classes,ct);}
        }
        return new Reading(Bidi.Logical(text).Trim(),Math.Max(0,best));
    }
    static double Confidence(float[] p,int frames,int classes){
        double sum=0;int n=0,previous=-1;
        for(int t=0;t<frames;t++){int start=t*classes, best=0;
            for(int c=1;c<classes;c++)if(p[start+c]>p[start+best])best=c;
            if(best!=0 && best!=previous){sum+=Math.Exp(p[start+best]);n++;}previous=best;
        }return n==0?0:sum/n;
    }
    static double LogSum(double a,double b){
        if(double.IsNegativeInfinity(a))return b;if(double.IsNegativeInfinity(b))return a;
        double hi=Math.Max(a,b),lo=Math.Min(a,b);return hi+Math.Log(1+Math.Exp(lo-hi));
    }
    sealed class Beam {
        public double Blank=double.NegativeInfinity, Non=double.NegativeInfinity;
        public double Score=>LogSum(Blank,Non);
    }
    string Decode(float[] frames,int time,int classes,CancellationToken ct){
        var charCache=new Dictionary<(string,char),double>();var wordCache=new Dictionary<string,double>();
        double CharScore(string prefix,char ch){
            string context=prefix.Length>5?prefix[^5..]:prefix;
            if(charCache.TryGetValue((context,ch),out var cached))return cached;
            double penalty=0;
            for(int length=context.Length;length>=0;length--){
                string key=length==0?"":context[^length..];
                if(counts[length+1].TryGetValue(key+ch,out long num)){
                    long denom=length==0?total:counts[length].GetValueOrDefault(key);
                    if(denom>0)return charCache[(context,ch)]=penalty+Math.Log((double)num/denom);
                }
                penalty+=logBackoff;
            }return charCache[(context,ch)]=penalty+Math.Log(1.0/Math.Max(total,1));
        }
        double WordScore(string visual){
            if(visual.Length==0)return 0;
            if(wordCache.TryGetValue(visual,out var value))return value;
            string word=Bidi.WordLookup(visual);double score=oov;
            if(words.TryGetValue(word,out long count))score=Math.Log((double)count/wordTotal);
            else if(word.Length>2&&"בהוכלמש".Contains(word[0])&&words.TryGetValue(word[1..],out count))
                score=Math.Log((double)count/wordTotal)+prefixDiscount;
            return wordCache[visual]=Math.Max(0,score-oov);
        }
        static string Tail(string s)=>s[(s.LastIndexOf(' ')+1)..];
        var beams=new Dictionary<string,Beam>{{"",new Beam{Blank=0}}};
        for(int t=0;t<time;t++){
            if(t%32==0)ct.ThrowIfCancellationRequested();
            int start=t*classes;
            int[] candidates=Enumerable.Range(0,classes).OrderByDescending(c=>frames[start+c]).Take(8).ToArray();
            var next=new Dictionary<string,Beam>();
            Beam Get(string s){if(!next.TryGetValue(s,out var b))next[s]=b=new Beam();return b;}
            foreach(var (prefix,beam) in beams){
                double score=beam.Score;
                foreach(int index in candidates){
                    double p=frames[start+index];
                    if(index==0){var e=Get(prefix);e.Blank=LogSum(e.Blank,score+p);continue;}
                    char ch=chars[index];double from=score;
                    if(prefix.Length>0&&prefix[^1]==ch){
                        var e=Get(prefix);e.Non=LogSum(e.Non,beam.Non+p);from=beam.Blank;
                    }
                    if(double.IsNegativeInfinity(from))continue;
                    double bonus=.25*CharScore(prefix,ch)+.6;
                    if(ch==' ')bonus+=.1*WordScore(Tail(prefix));
                    var extended=Get(prefix+ch);extended.Non=LogSum(extended.Non,from+p+bonus);
                }
            }
            beams=next.OrderByDescending(kv=>kv.Value.Score).Take(12).ToDictionary(kv=>kv.Key,kv=>kv.Value);
            if(beams.Count==0)beams[""]=new Beam{Blank=0};
        }
        return beams.MaxBy(kv=>kv.Value.Score+.1*WordScore(Tail(kv.Key))).Key;
    }
    public void Dispose()=>session.Dispose();
}
