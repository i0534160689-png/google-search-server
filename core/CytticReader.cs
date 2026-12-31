// TrOCR CTC model by cyttic (Hugging Face cyttic/hebrew-ocr-android and exp35-htr-large).
// The model and language model are separately licensed CC BY-NC-SA 4.0.
// Preprocessing and CTC/KN algorithms adapted from the author's published inference code.
// See models/CYTTIC-NOTICE.txt. No Python or network calls are used by this reader.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
namespace Ktav.Core;

public sealed class CytticReader : ILineReader {
    const int Side=384, Height=64;
    readonly InferenceSession session;
    readonly string[] chars;
    readonly KnLanguageModel lm;
    readonly TorahLanguageModel? torah;
    public CytticReader(string modelDir,bool rabbinic=false){
        string model=Path.Combine(modelDir,"cyttic-line-large-int8.onnx");
        string alphabet=Path.Combine(modelDir,"cyttic-charset.json"), prior=Path.Combine(modelDir,"cyttic-heb-char6-kn.npz");
        Verify(model,"998c679260f9f271a2f765eb5831111dc9d5450edb2d960423836a3a3360a7a7");
        Verify(alphabet,"24f940040060ad58bd4fa01222b13c7f4ada725566888dc03ed9ad82e02c7bf7");
        Verify(prior,"c08247a90a86b322861daca6b9f270b0f625a87e803d01e21536b95adcd2308a");
        using(var doc=JsonDocument.Parse(File.ReadAllBytes(alphabet))) chars=doc.RootElement.GetProperty("chars").Deserialize<string[]>()!;
        lm=new KnLanguageModel(prior);
        if(rabbinic)torah=new TorahLanguageModel(Path.Combine(modelDir,"torah-ngram.bin"));
        using var options=new SessionOptions{
            LogSeverityLevel=OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
            IntraOpNumThreads=Math.Clamp(Environment.ProcessorCount/2,1,4),InterOpNumThreads=1
        };
        session=new InferenceSession(model,options);
        if(chars.Length!=198||chars[0]!=""||!session.InputMetadata.ContainsKey("pixel_values")||!session.InputMetadata.ContainsKey("cols"))
            throw new InvalidDataException("Unexpected TrOCR model");
    }
    static void Verify(string file,string hash){
        if(!File.Exists(file))throw new FileNotFoundException("חסר קובץ מודל TrOCR. יש לחלץ את חבילת ההפצה המלאה.",file);
        using var f=File.OpenRead(file);
        if(!Convert.ToHexString(SHA256.HashData(f)).Equals(hash,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("קובץ המודל TrOCR פגום: "+Path.GetFileName(file));
    }
    public Reading Read(GrayImage image,bool accurate=true,CancellationToken ct=default){
        double confidence=-1;string best="";
        // Mirror before tiling as required by this RTL-trained model. The output is already logical RTL.
        foreach(double factor in accurate?new[]{1.0,.82,1.22}:new[]{1.0}){
            ct.ThrowIfCancellationRequested();
            int width=Math.Clamp((int)Math.Round(image.Width*64.0/image.Height*factor),1,2304);
            var resized=image.Resize(width,Height);
            var px=new float[3*Side*Side];Array.Fill(px,1f);
            int plane=Side*Side;
            for(int x=0;x<width;x++)for(int y=0;y<Height;y++){
                int index=(x/Side*Height+y)*Side+x%Side;
                float v=resized.Pixels[y*width+(width-1-x)]/127.5f-1f;
                px[index]=px[plane+index]=px[2*plane+index]=v;
            }
            long cols=(width+15)/16;
            var tensor=new DenseTensor<float>(px,new[]{1,3,Side,Side});
            var colTensor=new DenseTensor<long>(new[]{cols},new[]{1});
            using var output=session.Run(new[]{NamedOnnxValue.CreateFromTensor("pixel_values",tensor),NamedOnnxValue.CreateFromTensor("cols",colTensor)});
            var log=output.First(x=>x.Name=="log_probs").AsTensor<float>();
            int n=Math.Min((int)cols*2,log.Dimensions[1]),classes=log.Dimensions[2];
            if(classes!=chars.Length)throw new InvalidDataException("Unexpected TrOCR vocabulary");
            var vals=log.ToArray();
            double conf=Confidence(vals,n,classes);
            string text=Decode(vals,n,classes,ct).Trim();
            if(confidence<0||(!string.IsNullOrWhiteSpace(text)&&(string.IsNullOrWhiteSpace(best)||conf>confidence))){
                confidence=conf;best=text;
            }
        }
        return new Reading(best,Math.Max(0,confidence));
    }
    static double Confidence(float[] p,int frames,int classes){
        double sum=0;int n=0,prev=0;
        for(int t=0;t<frames;t++){int start=t*classes,best=0;
            for(int c=1;c<classes;c++)if(p[start+c]>p[start+best])best=c;
            if(best!=0&&best!=prev){sum+=Math.Exp(p[start+best]);n++;}prev=best;
        }
        return n==0?0:sum/n;
    }
    static double Sum(double a,double b){
        if(double.IsNegativeInfinity(a))return b;if(double.IsNegativeInfinity(b))return a;
        double hi=Math.Max(a,b),lo=Math.Min(a,b);return hi+Math.Log(1+Math.Exp(lo-hi));
    }
    sealed class Beam {
        public double Blank=double.NegativeInfinity,Non=double.NegativeInfinity;
        public double Score=>Sum(Blank,Non);
    }
    static bool HebrewOrSpace(string s)=>s.Length==1&&(s[0]==' '||s[0]>='א'&&s[0]<='ת');
    static string Context(string s){
        var sc=new StringBuilder(12);
        for(int i=Math.Max(0,s.Length-12);i<s.Length;i++){
            char c=s[i];if(c>='א'&&c<='ת'||c==' '&&(sc.Length==0||sc[^1]!=' '))sc.Append(c);
        }
        return sc.ToString();
    }
    string Decode(float[] p,int frames,int classes,CancellationToken ct){
        var beams=new Dictionary<string,Beam>{{"",new Beam{Blank=0}}};
        var cache=new Dictionary<(string,string),double>();
        for(int t=0;t<frames;t++){
            if(t%16==0)ct.ThrowIfCancellationRequested();
            int start=t*classes;
            var top=Enumerable.Range(0,classes).OrderByDescending(k=>p[start+k]).Take(8).Where(k=>p[start+k]>-12).ToArray();
            var next=new Dictionary<string,Beam>();
            Beam Get(string s){if(!next.TryGetValue(s,out var b))next[s]=b=new Beam();return b;}
            foreach(var (prefix,beam) in beams){
                double score=beam.Score;
                foreach(int k in top){
                    double v=p[start+k];
                    if(k==0){var e=Get(prefix);e.Blank=Sum(e.Blank,score+v);continue;}
                    string c=chars[k];double from=score;
                    if(prefix.Length>0&&prefix.EndsWith(c,StringComparison.Ordinal)){
                        var e=Get(prefix);e.Non=Sum(e.Non,beam.Non+v);from=beam.Blank;
                    }
                    if(double.IsNegativeInfinity(from))continue;
                    double bonus=.6;
                    if(HebrewOrSpace(c)){
                        string context=Context(prefix);
                        if(!cache.TryGetValue((context,c),out var cached)){
                            cached=lm.LogProb(context,c);
                            if(torah!=null)cached=Math.Log(Math.Max(1e-12,.1*Math.Exp(cached)+.9*torah.Probability(context,c[0])));
                            cache[(context,c)]=cached;
                        }
                        bonus+=(torah!=null?.7:.3)*cached;
                    }
                    var extended=Get(prefix+c);extended.Non=Sum(extended.Non,from+v+bonus);
                }
            }
            beams=next.OrderByDescending(kv=>kv.Value.Score).Take(torah!=null?24:12).ToDictionary(kv=>kv.Key,kv=>kv.Value);
            if(beams.Count==0)beams[""]=new Beam{Blank=0};
        }
        return beams.MaxBy(kv=>kv.Value.Score).Key;
    }
    public void Dispose()=>session.Dispose();

    // The author distributes a ZIP of ordinary NumPy arrays. Parse only the
    // known little-endian data types and check complete arrays; no pickle or code execution.
    sealed class KnLanguageModel {
        readonly Dictionary<string,int> code=new();
        readonly Table[] probabilities,backoff;
        readonly double unknown;
        readonly int order;
        sealed record Table(long[] Keys,float[] Values) {
            public double? Get(long key){int i=Array.BinarySearch(Keys,key);return i<0?null:Values[i];}
        }
        public KnLanguageModel(string path){
            using var zip=ZipFile.OpenRead(path);
            byte[] Read(string entry,string dtype){
                var e=zip.GetEntry(entry+".npy")??throw new InvalidDataException("Missing language-model array "+entry);
                if(e.Length>70_000_000)throw new InvalidDataException("Language-model array too large");
                using var st=e.Open();using var br=new BinaryReader(st);
                var magic=br.ReadBytes(6);if(magic.Length!=6||magic[0]!=0x93||Encoding.ASCII.GetString(magic,1,5)!="NUMPY")throw new InvalidDataException("Invalid NumPy file");
                int major=br.ReadByte();_=br.ReadByte();
                int hlen=major==1?br.ReadUInt16():br.ReadInt32();
                if(hlen<0||hlen>100_000)throw new InvalidDataException("Invalid NumPy header");
                string header=Encoding.ASCII.GetString(br.ReadBytes(hlen));
                if(!header.Contains("'"+dtype+"'",StringComparison.Ordinal))throw new InvalidDataException("Unexpected NumPy dtype: "+entry);
                using var ms=new MemoryStream();st.CopyTo(ms);return ms.ToArray();
            }
            byte[] a=Read("alphabet","<U197");
            if(a.Length%4!=0)throw new InvalidDataException("Invalid LM alphabet");
            int n=0;for(int i=0;i<a.Length;i+=4){int cp=BitConverter.ToInt32(a,i);if(cp==0)break;code[char.ConvertFromUtf32(cp)]=++n;}
            order=checked((int)BitConverter.ToInt64(Read("order","<i8")));
            if(order!=6)throw new InvalidDataException("Unexpected LM order");
            probabilities=new Table[order];backoff=new Table[order];
            Table Load(string prefix,int k){
                byte[] kb=Read($"{prefix}{k}_k","<i8"),vb=Read($"{prefix}{k}_v","<f4");
                if(kb.Length%8!=0||vb.Length%4!=0||kb.Length/8!=vb.Length/4)throw new InvalidDataException("Mismatched LM array");
                var keys=new long[kb.Length/8];var values=new float[vb.Length/4];
                Buffer.BlockCopy(kb,0,keys,0,kb.Length);Buffer.BlockCopy(vb,0,values,0,vb.Length);
                return new Table(keys,values);
            }
            for(int i=0;i<order;i++){probabilities[i]=Load("p",i+1);backoff[i]=Load("b",i+1);}
            unknown=(backoff[0].Values.Length>0?backoff[0].Values[0]:0)-Math.Log(Math.Max(1,code.Count));
        }
        public double LogProb(string context,string ch){
            if(!code.TryGetValue(ch,out int word))return unknown;
            var ids=new List<int>(5);
            foreach(char c in context.TakeLast(order-1)){
                if(code.TryGetValue(c.ToString(),out int v))ids.Add(v);else ids.Clear();
            }
            while(ids.Count<order-1)ids.Insert(0,255);
            double acc=0;
            for(int n=order;n>0;n--){
                long hist=0;for(int j=ids.Count-n+1;j<ids.Count;j++)hist=hist*256+ids[j];
                var value=probabilities[n-1].Get(hist*256+word);
                if(value.HasValue)return acc+value.Value;
                if(n>1)acc+=backoff[n-1].Get(hist)??0;
            }
            return acc+unknown;
        }
    }
}
