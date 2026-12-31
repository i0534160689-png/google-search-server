"""Build a small rabbinic Hebrew character prior from four public-domain editions.
Build-time Python only; the Windows program reads a data file with no Python or networking.
"""
import collections, hashlib, html, json, re, struct, sys, urllib.request
from pathlib import Path

BASE = "https://raw.githubusercontent.com/Sivan22/Sefaria-Export-Hebrew-Texts/master/json/Talmud/Bavli/Rishonim%20on%20Talmud/"
SOURCES = [
 ("Ritva/Seder%20Moed/Ritva%20on%20Sukkah/Hebrew/Chiddushei%20HaRashba%2C%20Sheva%20Shitot%2C%20Warsaw%2C%201883..json","1a61f456e480add54221e9961c461ed842e750706f1f5d00887a695db42c05d5"),
 ("Ritva/Seder%20Moed/Ritva%20on%20Pesachim/Hebrew/Chiddushei%20haRitva%2C%20Warsaw%201864.json","05e58e606b9b1f94bcb063ae9e6db5ac3757fa561c83a45dc23d26f62c025e9b"),
 ("Tosafot/Seder%20Nezikin/Tosafot%20on%20Bava%20Batra/Hebrew/Vilna%20Edition.json","b5ba2f124f76bc39a473b28d1fb22c1ee812e1de6b80727830dd7f973053e58a"),
 ("Tosafot/Seder%20Nezikin/Tosafot%20on%20Bava%20Metzia/Hebrew/Vilna%20Edition.json","452097d7d32c085d2cf234e9d0f6d53f01ed50b16f84df6000e2702fc6e84e0f"),
]
def leaves(node):
    if isinstance(node,str): yield node
    elif isinstance(node,list):
        for n in node: yield from leaves(n)
def norm(s):
    s=html.unescape(re.sub(r"<[^>]*>"," ",s))
    s=re.sub(r"[\u0591-\u05bd\u05bf-\u05c7'\u05f3\u05f4\u2018\u2019\u201c\u201d\"]","",s)
    return re.sub(r"[^א-ת]+"," ",s).strip()
def code(c):return 1 if c==" " else ord(c)-ord("א")+2
counts=[collections.Counter() for _ in range(6)]
for i,(path,sha) in enumerate(SOURCES):
    if len(sys.argv)>2: data=(Path(sys.argv[2])/f"{i}.json").read_bytes()
    else:
        with urllib.request.urlopen(BASE+path,timeout=120) as res:data=res.read()
    if hashlib.sha256(data).hexdigest()!=sha:raise ValueError("Source checksum mismatch: "+path)
    doc=json.loads(data)
    if doc.get("license")!="Public Domain":raise ValueError("Not public domain")
    for s in leaves(doc["text"]):
        ids=[code(c) for c in norm(s)]
        for k in range(1,7):
            if len(ids)<k:continue
            base=32**(k-1);key=0
            for c in ids[:k-1]:key=key*32+c
            for c in ids[k-1:]:
                key=key*32+c;counts[k-1][key]+=1;key%=base
    print("Processed",doc["title"], flush=True)
out=Path(sys.argv[1]);out.parent.mkdir(parents=True,exist_ok=True)
with out.open("wb") as f:
    f.write(b"KTL1");f.write(struct.pack("<I",sum(counts[0].values())))
    for table in counts:
        f.write(struct.pack("<I",len(table)))
        for key,n in sorted(table.items()):f.write(struct.pack("<II",key,n))
print(out,hashlib.sha256(out.read_bytes()).hexdigest(),out.stat().st_size)
