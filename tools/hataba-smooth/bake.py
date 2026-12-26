# Turns the renders into the app's pictures: a thin soft outline so he stands out on white. python bake.py <renders> <XRay/assets/hataba>
import sys,glob,os
from PIL import Image,ImageFilter
src,dst=sys.argv[1:3]; os.makedirs(dst,exist_ok=True)
for p in sorted(glob.glob(src+'/*.png')):
    a=Image.open(p).convert('RGBA'); m=a.getchannel('A').filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(3)).point(lambda v:int(v*.42))
    o=Image.new('RGBA',a.size,(70,54,40,0)); o.putalpha(m); o.alpha_composite(a); o.save(os.path.join(dst,os.path.basename(p)),optimize=True)
