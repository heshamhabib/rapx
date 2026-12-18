from PIL import Image, ImageChops, ImageFilter
import numpy as np
import os
U=os.path.dirname(os.path.abspath(__file__))+'/'
# Plate shape comes from the atlas emblems' alpha (same shape for old and new art)
ATLAS=os.path.join(U,'../../mods/rapx/uibits/px-sidebar-2x.png')
S=4; N=88*S

# Plate shape from the current emblems' alpha (union of both), upscaled
at=Image.open(ATLAS).convert('RGBA')
a=np.maximum(np.array(at.crop((0,416,88,504)))[:,:,3], np.array(at.crop((96,416,184,504)))[:,:,3])
shape=Image.fromarray(a).resize((N,N),Image.LANCZOS)

def mask(path, box):
    g=Image.open(path).convert('L')
    m=g.point(lambda v: 0 if v<60 else (255 if v>190 else int((v-60)*255/130)))
    m=m.crop(m.getbbox())
    k=min(box/m.width, box/m.height)
    m=m.resize((round(m.width*k), round(m.height*k)), Image.LANCZOS)
    out=Image.new('L',(N,N),0); out.paste(m,((N-m.width)//2,(N-m.height)//2+S)); return out

def grad(top,bottom):
    t=np.linspace(0,1,N)[:,None,None]; arr=(np.array(top)*(1-t)+np.array(bottom)*t)*np.ones((1,N,1))
    return Image.fromarray(arr.astype(np.uint8),'RGB')

def emblem(sym, light, dark):
    plate=grad((96,102,92),(30,33,30)).convert('RGBA'); plate.putalpha(shape)
    # top highlight and inner rim
    hl=Image.new('RGBA',(N,N),(255,255,255,0)); hl.putalpha(Image.fromarray((np.array(shape)>200).astype(np.uint8)*255))
    inner=shape.filter(ImageFilter.MinFilter(2*S+1))
    rim=ImageChops.subtract(shape.filter(ImageFilter.MinFilter(S+1)), inner)
    out=plate.copy()
    out.alpha_composite(Image.merge('RGBA',[*Image.new('RGB',(N,N),(200,206,190)).split(), rim.point(lambda v:v*60//255)]))
    top=Image.new('L',(N,N),0); top.paste(255,(0,0,N,2*S)); top=ImageChops.multiply(top,shape)
    out.alpha_composite(Image.merge('RGBA',[*Image.new('RGB',(N,N),(255,255,255)).split(), top.point(lambda v:v*90//255)]))
    # symbol: shadow, glow, gradient fill, top-edge light
    sh=sym.filter(ImageFilter.GaussianBlur(S*1.2)); sh=ImageChops.offset(sh,S,S+S//2)
    out.alpha_composite(Image.merge('RGBA',[*Image.new('RGB',(N,N),(0,0,0)).split(), sh.point(lambda v:v*200//255)]))
    glow=sym.filter(ImageFilter.GaussianBlur(S*3))
    out.alpha_composite(Image.merge('RGBA',[*Image.new('RGB',(N,N),light).split(), glow.point(lambda v:v*70//255)]))
    fill=grad(light,dark).convert('RGBA'); fill.putalpha(sym); out.alpha_composite(fill)
    edge=ImageChops.subtract(sym, ImageChops.offset(sym,0,S))
    out.alpha_composite(Image.merge('RGBA',[*Image.new('RGB',(N,N),(255,250,230)).split(), edge.point(lambda v:v*150//255)]))
    out.putalpha(ImageChops.multiply(out.getchannel('A'), shape))
    return out

union=emblem(mask(U+'union-source.jpg',64*S),(255,222,130),(196,140,40))
vang=emblem(mask(U+'vanguard-source.jpg',68*S),(255,150,90),(205,54,34))
for n,e in [('allies',union),('soviet',vang)]:
    e.resize((88,88),Image.LANCZOS).save(U+f'emblem-{n}-2x.png'); e.resize((44,44),Image.LANCZOS).save(U+f'emblem-{n}-1x.png')
# Writes emblem-*-1x/2x.png next to this script; paste into uibits/px-sidebar(.png|-2x.png) at the px-emblems regions
# preview: old vs new at 2x and 1x, on panel dark
pv=Image.new('RGBA',(420,220),(14,15,18,255))
pv.alpha_composite(at.crop((96,416,184,504)),(10,10)); pv.alpha_composite(at.crop((0,416,88,504)),(108,10))
pv.alpha_composite(Image.open(U+'emblem-allies-2x.png'),(220,10)); pv.alpha_composite(Image.open(U+'emblem-soviet-2x.png'),(318,10))
for i,n in enumerate(['allies','soviet']):
    pv.alpha_composite(Image.open(U+f'emblem-{n}-1x.png'),(242+98*i,130))
    pv.alpha_composite(Image.open(U+f'emblem-{n}-1x.png').resize((36,36),Image.LANCZOS),(242+98*i,180))
pv.resize((840,440),Image.NEAREST).save(U+'emblem-preview.png')
