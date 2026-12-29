// Restricted bidirectional ordering for the model's Hebrew/Latin/digit alphabet.
// Based on HeOCR's Apache-2.0 bidi.py (see third-party notices).
using System.Globalization;
namespace Ktav.Core;
public static class Bidi {
    public static string Logical(string s)=>Reorder(s,true,false);
    public static string WordLookup(string s)=>Reorder(s,false,true);
    static string Reorder(string s,bool rtl,bool pairs){
        int n=s.Length;if(n==0)return s;
        char basis=rtl?'R':'L';var type=new char[n];
        for(int i=0;i<n;i++){
            char c=s[i]; var cat=char.GetUnicodeCategory(c);
            type[i]=cat==UnicodeCategory.NonSpacingMark?(i>0?type[i-1]:basis):
              c is >= 'א' and <= 'ת' or 'ײ'?'R':char.IsAsciiLetter(c)?'L':char.IsAsciiDigit(c)?'N':
              c is ',' or '.' or '-'?'S':'O';
        }
        for(int i=1;i<n-1;i++)if(type[i]=='S'&&type[i-1]=='N'&&type[i+1]=='N')type[i]='N';
        char strong=rtl?'\0':'L';
        for(int i=0;i<n;i++){if(type[i]=='L'||type[i]=='R')strong=type[i];else if(type[i]=='N'){if(strong=='L')type[i]='L';}else type[i]='O';}
        char Side(char c)=>c=='N'?'R':c;
        if(pairs){
            var stack=new Stack<int>();
            for(int j=0;j<n;j++){
              if(s[j]=='[')stack.Push(j);
              else if(s[j]==']'&&stack.Count>0){
                int i=stack.Pop();bool hasBase=false,hasOther=false;
                for(int k=i+1;k<j;k++){if(type[k]!='O'){if(Side(type[k])==basis)hasBase=true;else hasOther=true;}}
                if(hasBase)type[i]=type[j]=basis;
                else if(hasOther){char before=basis;for(int k=i-1;k>=0;k--)if(type[k]!='O'){before=Side(type[k]);break;}type[i]=type[j]=before;}
              }
            }
        }
        for(int i=0;i<n;){if(type[i]!='O'){i++;continue;}int j=i;while(j<n&&type[j]=='O')j++;
            char before=i>0?Side(type[i-1]):basis,after=j<n?Side(type[j]):basis;
            for(int k=i;k<j;k++)type[k]=before==after?before:basis;i=j;}
        var levels=type.Select(t=>rtl?(t=='R'?1:2):(t=='L'?0:t=='R'?1:2)).ToArray();
        for(int i=n-1;i>=0&&char.IsWhiteSpace(s[i]);i--)levels[i]=rtl?1:0;
        var chars=s.ToCharArray();for(int i=0;i<n;i++)if(levels[i]%2==1)chars[i]=chars[i]=='['?']':chars[i]==']'?'[':chars[i];
        var order=Enumerable.Range(0,n).ToArray();
        for(int level=levels.Max();level>0;level--)for(int i=0;i<n;){
            if(levels[order[i]]<level){i++;continue;}int j=i;while(j<n&&levels[order[j]]>=level)j++;Array.Reverse(order,i,j-i);i=j;}
        return new string(order.Select(i=>chars[i]).ToArray());
    }
}
