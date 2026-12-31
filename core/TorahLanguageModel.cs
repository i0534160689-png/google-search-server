using System.Security.Cryptography;
namespace Ktav.Core;
// A small additively-smoothed character prior, not a spelling corrector.
// The corpus consists only of four public-domain rabbinic editions (see license).
internal sealed class TorahLanguageModel {
    readonly uint[][] keys=new uint[6][],values=new uint[6][];
    readonly uint total;
    public TorahLanguageModel(string path){
        using var f=File.OpenRead(path);
        if(f.Length>80_000_000)throw new InvalidDataException("Torah model too large");
        const string sha="3a4dadb4698e10fa7d39e3026b8ab25557ec43b61ab18a011f3909985d4c3932";
        if(!Convert.ToHexString(SHA256.HashData(f)).Equals(sha,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Invalid Torah LM checksum");
        f.Position=0;using var r=new BinaryReader(f);
        if(System.Text.Encoding.ASCII.GetString(r.ReadBytes(4))!="KTL1")throw new InvalidDataException("Invalid Torah LM");
        total=r.ReadUInt32();
        for(int k=0;k<6;k++){
            int n=r.ReadInt32();if(n<1||n>2_000_000||n*8L>f.Length-f.Position)throw new InvalidDataException("Invalid Torah LM table");
            keys[k]=new uint[n];values[k]=new uint[n];
            for(int j=0;j<n;j++){keys[k][j]=r.ReadUInt32();values[k][j]=r.ReadUInt32();}
        }
        if(f.Position!=f.Length)throw new InvalidDataException("Invalid Torah LM length");
    }
    static uint Code(char c)=>c==' '?1u:(uint)(c-'א'+2);
    uint Count(int order,uint key){int i=Array.BinarySearch(keys[order-1],key);return i<0?0:values[order-1][i];}
    public double Probability(string context,char c){
        uint target=Code(c),key=0;
        double p=(Count(1,target)+.5)/(total+28*.5);
        int n=Math.Min(5,context.Length);
        for(int k=1;k<=n;k++){
            key|=Code(context[^k])<<(5*(k-1));
            uint count=Count(k,key);
            if(count>0)p=(Count(k+1,(key<<5)|target)+4*p)/(count+4);
        }
        return p;
    }
}
