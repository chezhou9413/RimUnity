from pathlib import Path
from PIL import Image,ImageDraw
import sys
base=Path(__file__).resolve().parents[2]/'Artifacts/Verification-Full'
p=base/sys.argv[1]
pics=sorted((p/'shots').glob(sys.argv[2] if len(sys.argv)>2 else '*.png'))
n=3 if len(pics)>4 else 2
out=Image.new('RGB',(320*n,200*((len(pics)+n-1)//n)))
d=ImageDraw.Draw(out)
for i,f in enumerate(pics):
 x,y=i%n*320,i//n*200
 im=Image.open(f).convert('RGB');im.thumbnail((320,180));out.paste(im,(x,y));d.text((x+5,y+181),f.stem)
out.save(base/'sheet.png')
