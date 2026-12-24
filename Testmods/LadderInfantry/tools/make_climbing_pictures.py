"""Draws the climbing pictures of LadderInfantry from the player's own copy of the game.

The arms, legs and posture come from the game's four native climbers, which share one skeleton. The head, trunk and
colours come from the walking pictures of the unit itself. Output: one atlas, team-colour mask and JSON per unit type,
numbered as LadderClimbers.GetClimbPicture expects.

Needs numpy, scipy, Pillow and UnityPy. Usage: python make_climbing_pictures.py [--game DIR] [--out DIR] [type ...]
"""
import argparse, json, math, os
import numpy as np
import UnityPy
from PIL import Image
from scipy import ndimage as N

arguments = argparse.ArgumentParser()
arguments.add_argument('--game', default='E:/ProgrammeE/Steam/steamapps/common/Stronghold Crusader Definitive Edition')
arguments.add_argument('--out', default=os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'BepInEx', 'plugins', 'LadderInfantry_Serp', 'Climbing'))
arguments.add_argument('types', nargs='*')
arguments = arguments.parse_args()
OUT = arguments.out
G=dict(archer='body_archer',xbow='body_crossbowman',pike='body_pikeman',sword='body_swordsman',engineer='body_siege_engineer',monk='body_fighting_monk',arabbow='body_arab_shortbow',slave='body_arab_slave',slinger='body_arab_slinger',arabsword='body_arab_swordsman',grenadier='body_arab_grenadier',healer='body_bedouin_healer',eunuch='body_eunuch',ambusher='body_ambusher',sapper='body_sapper',demolisher='body_demolisher',ladder='body_ladder_bearer')

class C:
    """The game's unit sprites on a common canvas whose point PX, PY is the sprite pivot."""
    W, H, PX, PY = 200, 260, 100, 200
    objects = UnityPy.load(arguments.game + '/Stronghold Crusader Definitive Edition_Data/resources.assets').objects
    sprites = {o.peek_name(): o for o in objects if o.type.name == 'Sprite'}
    textures = {o.peek_name(): o for o in objects if o.type.name == 'Texture2D'}
    names = {o.path_id: n for n, o in textures.items()}
    images = {}

    @classmethod
    def texture(cls, name):
        if name not in cls.images: cls.images[name] = cls.textures[name].read().image.convert('RGBA')
        return cls.images[name]

    @classmethod
    def load(cls, group, index):
        """Colour and mask as RGBA arrays."""
        s = (cls.sprites.get(f'{group}-{index}') or cls.sprites[f'{group}-{index:03d}']).read()
        r, p, tr, off = s.m_Rect, s.m_Pivot, s.m_RD.textureRect, s.m_RD.textureRectOffset
        x, y = cls.PX - p.x * r.width, cls.PY - (1 - p.y) * r.height
        colour = Image.new('RGBA', (cls.W, cls.H)); colour.paste(s.image.convert('RGBA'), (int(round(x)), int(round(y))))
        name = cls.names[s.m_RD.texture.path_id]; mask = cls.texture(name + '_m'); top = mask.height - tr.y - tr.height
        cut = mask.crop(tuple(int(round(v)) for v in (tr.x, top, tr.x + tr.width, top + tr.height)))
        canvas = Image.new('RGBA', (cls.W, cls.H)); canvas.paste(cut, (int(round(x + off.x)), int(round(y + r.height - off.y - tr.height))))
        return np.array(colour), np.array(canvas)

DON=dict(arc=('body_archer',0x378),spe=('body_spearman',0x180),mac=('body_maceman',0x100),ski=('body_skirmisher',0x378))
YY,XX=np.mgrid[0:C.H,0:C.W]
def lum(a): return a[...,0]*.3+a[...,1]*.59+a[...,2]*.11
def biggest(m):
    l,n=N.label(m)
    if n<2: return m
    s=N.sum(m,l,range(1,n+1)); return l==1+int(np.argmax(s))
def cen(m): y,x=np.nonzero(m); return np.array([x.mean(),y.mean()])
_don={}
def align(F):
    # the four climbers share one skeleton, only their picture origins differ
    ref=F['mac'][0][...,3]>128; f=np.fft.rfft2(ref.astype(float)); out={'mac':F['mac']}
    for n in F:
        if n=='mac': continue
        m=F[n][0][...,3]>128
        cc=np.fft.irfft2(f*np.conj(np.fft.rfft2(m.astype(float))),s=ref.shape)
        cc=np.fft.fftshift(cc); cy,cx=ref.shape[0]//2,ref.shape[1]//2; w=cc[cy-25:cy+26,cx-25:cx+26]
        y,x=np.unravel_index(np.argmax(w),w.shape); dy,dx=y-25,x-25
        out[n]=tuple(np.roll(np.roll(v,dy,0),dx,1) for v in F[n])
    return out
def donor(d,k):
    if (d,k) in _don: return _don[d,k]
    F={n:C.load(f,b+k*8+d) for n,(f,b) in DON.items()}
    F=align(F)
    A={n:v[0].astype(float) for n,v in F.items()}; op={n:A[n][...,3]>128 for n in A}
    core=op['arc']&op['spe']&op['mac']&op['ski']; core=biggest(N.binary_closing(core,iterations=1))
    R={n:F[n][1][...,0]>120 for n in F}
    m=A['mac']; sat=m[...,0]-m[...,2]
    skin=op['mac']&(m[...,0]>110)&(sat>45)&~R['mac']
    archood=op['arc']&~R['arc']&(A['arc'][...,0]>A['arc'][...,2]+8)&(lum(A['arc'])<150)
    ys=np.nonzero(core.any(1))[0]; top=ys[0]
    vest=biggest(N.binary_opening(R['mac']&op['mac'],iterations=1)); T=cen(vest)
    # head: bald skin of the maceman near the archer's hood, above the vest
    hd=skin&core&archood
    hd=biggest(N.binary_opening(hd,iterations=1)) if hd.sum()>25 else biggest(skin&core&(YY<T[1]-6))
    Hc=cen(hd) if hd.any() else np.array([T[0],T[1]-24.])
    _don[d,k]=dict(A=A,op=op,R=R,core=core,skin=skin,vest=vest,H=Hc,T=T,hd=hd); return _don[d,k]
def disc(r): y,x=np.mgrid[-r-3:r+4,-r-3:r+4]; q=np.hypot(x,y); return np.where(q<=r,1.,np.where(q<=r+2.5,-.35,0))
HEADS=[[(50,63),(157,47),(267,49),(377,48),(487,50),(598,51),(709,50),(820,46),(933,41),(1042,36),(1151,31),(1260,34)],
[(48,174),(154,157),(266,155),(377,155),(487,158),(599,160),(710,158),(821,151),(931,147),(1040,143),(1150,141),(1261,144)],
[(49,282),(153,256),(264,264),(375,265),(486,267),(597,269),(712,267),(820,262),(928,256),(1037,251),(1147,247),(1260,253)],
[(50,392),(159,373),(269,373),(379,373),(489,376),(600,379),(709,379),(819,373),(929,366),(1040,361),(1149,360),(1257,364)],
[(53,502),(165,484),(275,483),(385,485),(494,489),(602,491),(711,489),(821,483),(931,476),(1042,471),(1152,469),(1259,473)],
[(54,612),(168,596),(277,596),(386,597),(495,597),(603,599),(712,597),(822,592),(933,586),(1044,581),(1153,581),(1261,583)],
[(55,724),(168,707),(276,705),(387,705),(495,705),(604,707),(710,705),(822,700),(934,694),(1045,690),(1154,690),(1262,690)],
[(49,833),(163,818),(273,817),(382,817),(494,818),(602,820),(712,817),(820,809),(932,803),(1041,801),(1154,801),(1261,800)]]
_anc=None
def anchors():
    global _anc
    if _anc: return _anc
    HH=np.zeros((8,12,2)); off=np.zeros((8,12,2))
    for d in range(8):
        for k in range(12):
            gx,gy=HEADS[d][k]; g=(gx-k*110+50,gy-d*110+85)
            o=donor(d,k); m=o['A']['mac']
            sk=(o['op']['mac']&(m[...,0]>70)&(m[...,0]>m[...,2]*1.35)&~o['R']['mac']).astype(float)
            s=N.correlate(sk,disc(6),mode='constant')-3*np.hypot(XX-g[0],YY-g[1]); s[np.hypot(XX-g[0],YY-g[1])>4]=-999
            y,x=np.unravel_index(np.argmax(s),s.shape); HH[d,k]=(x+g[0])/2,(y+g[1])/2
            off[d,k]=o['T']-HH[d,k]
        med=np.median(off[d],0)
        if d in (2,3,4): med=np.array([(-5,25),(0,26),(5,25)][d-2],float); off[d]=med
        else:
            for k in range(12):
                if np.hypot(*(off[d,k]-med))>5: off[d,k]=med
            off[d]=.5*off[d]+.5*med
    _anc=(HH,off); return _anc

TV=np.array([(-3,17),(-5,17),(-4,17),(0,17),(5,18),(7,18),(6,17),(0,17)],float)  # head centre -> mid torso
_tar={}
def target(n,d,frame=0):
    if (n,d) in _tar: return _tar[n,d]
    a,m=C.load(G[n],frame*8+d); a=a.astype(float); solid=a[...,3]>200
    body=biggest(N.binary_opening(solid,structure=np.ones((3,3)),iterations=2))
    ys=np.nonzero(body.any(1))[0]; top=ys[0]; bot=ys[-1]
    # column of the trunk: median x of the middle of the body
    band=body&(YY>top+18)&(YY<top+40); cx=np.median(XX[band])
    hb=body&(YY>=top)&(YY<top+11)&(np.abs(XX-cx)<14); hx=np.median(XX[hb]) if hb.any() else cx
    _tar[n,d]=dict(a=a,m=m,solid=solid,body=body,top=top,bot=bot,cx=cx,hx=hx); return _tar[n,d]

SK=(214,150,108); DK=(140,88,58); WH=(205,203,198); TW=(215,215,215)
# tw/twS trunk half width front/side, hip length, skirt (length, colour, team); sleeve, fore, thigh, shin, boot: (colour, team)
P=dict(
 xbow=dict(tw=15,ts=13,hw=14,hh=13,hip=47,sleeve=((150,150,155),0),fore=(SK,0),thigh=((178,150,118),0),shin=((130,66,40),0),boot=((110,58,36),0),skirt=(4,(150,62,30),0)),
 pike=dict(tw=15,ts=13,hw=13,hh=13,hip=46,sleeve=((190,180,172),1),fore=(SK,0),thigh=(TW,1),shin=((150,140,132),0),boot=((92,54,38),0),skirt=(0,0,0)),
 sword=dict(tw=13,ts=12,hw=9,hh=17,hip=48,sleeve=((150,150,160),0),fore=((150,150,160),0),thigh=((222,220,228),0),shin=((150,148,152),0),boot=((112,94,58),0),skirt=(13,(225,223,232),0)),
 engineer=dict(tw=14,ts=12,hw=9,hh=12,hip=44,sleeve=((205,195,180),1),fore=(SK,0),thigh=((150,118,88),0),shin=((126,62,38),0),boot=((110,56,36),0),skirt=(3,(120,62,40),0)),
 monk=dict(tw=18,ts=17,hw=10,hh=12,hip=43,sleeve=((165,100,55),0),fore=(SK,0),thigh=((190,125,55),0),shin=((160,95,62),0),boot=((60,50,48),0),skirt=(14,(196,130,58),0)),
 arabbow=dict(tw=13,ts=12,hw=9,hh=15,hip=48,sleeve=((222,220,212),1),fore=(SK,0),thigh=((205,203,196),0),shin=((195,193,186),0),boot=((78,52,34),0),skirt=(4,(150,146,132),1)),
 slave=dict(tw=12,ts=11,hw=9,hh=12,hip=34,sleeve=(SK,0),fore=(SK,0),thigh=(TW,1),shin=(TW,1),boot=((190,92,44),0),skirt=(0,0,0)),
 slinger=dict(tw=12,ts=11,hw=9,hh=12,hip=40,sleeve=(DK,0),fore=(DK,0),thigh=(TW,1),shin=(TW,1),boot=((52,52,52),0),skirt=(0,0,0)),
 arabsword=dict(tw=14,ts=12,hw=11,hh=14,hip=48,sleeve=((210,200,190),1),fore=((160,150,145),0),thigh=((210,200,190),0),shin=((150,76,38),0),boot=((110,84,50),0),skirt=(5,(215,205,192),0)),
 grenadier=dict(tw=12,ts=11,hw=8,hh=15,hip=43,sleeve=(SK,0),fore=((84,72,56),0),thigh=(TW,1),shin=(TW,1),boot=((80,66,44),0),skirt=(0,0,0)),
 healer=dict(tw=13,ts=12,hw=10,hh=12,hip=46,sleeve=((222,216,204),0),fore=(SK,0),thigh=((205,202,190),0),shin=((200,197,185),0),boot=((150,96,70),0),skirt=(20,(210,207,196),0)),
 eunuch=dict(tw=19,ts=17,hw=10,hh=13,hip=50,sleeve=((206,140,112),0),fore=((165,165,170),0),thigh=((160,84,66),0),shin=((160,84,66),0),boot=((112,82,50),0),skirt=(6,TW,1),bulk=2),
 ambusher=dict(tw=12,ts=12,hw=9,hh=13,hip=46,sleeve=((190,182,160),0),fore=(DK,0),thigh=((176,168,146),0),shin=((160,150,128),0),boot=((92,70,44),0),skirt=(18,(182,174,152),0)),
 sapper=dict(tw=12,ts=11,hw=9,hh=14,hip=46,sleeve=((190,118,80),0),fore=(DK,0),thigh=((205,200,180),0),shin=((168,140,112),0),boot=((104,80,50),0),skirt=(9,(212,206,188),0)),
 demolisher=dict(tw=15,ts=13,hw=11,hh=14,hip=48,sleeve=((205,200,190),1),fore=((150,140,125),0),thigh=((190,185,178),1),shin=((150,76,38),0),boot=((112,86,50),0),skirt=(5,TW,1)),
)
# picture sources per direction where a weapon hides the type: (direction, mirrored)
HSRC={'xbow':{0:(7,0),6:(7,0)},'slave':{1:(5,1),2:(4,1),3:(4,0)},'demolisher':{0:(7,0),6:(7,0),1:(4,1),2:(4,1),5:(4,0)}}
TSRC={'slave':{1:(5,1),2:(4,1)},'demolisher':{0:(6,1),1:(5,1),2:(4,1)}}
_mt={}
def tsrc(n,d,tab):
    e,mi=tab.get(n,{}).get(d,(d,0)); t=target(n,e)
    if not mi: return t
    if (n,e) not in _mt:
        q=dict(t)
        for key in('a','m','solid','body'): q[key]=t[key][:,::-1]
        q['cx']=C.W-1-t['cx']; q['hx']=C.W-1-t['hx']; _mt[n,e]=q
    return _mt[n,e]
def paste(dst,dm,src,sm,smask,c_src,c_dst,ang,clip=None):
    """rotates src about c_src by ang and lays it with c_src on c_dst (bilinear colour, alpha blended)"""
    cs,s=math.cos(ang),math.sin(ang); dx,dy=XX-c_dst[0],YY-c_dst[1]
    sx=cs*dx+s*dy+c_src[0]; sy=-s*dx+cs*dy+c_src[1]
    al=N.map_coordinates(smask.astype(float),[sy,sx],order=1)
    if clip is not None: al=al*clip
    al=np.where(al>.5,1.,np.where(al>.25,al,0))
    if abs(ang)<.02: sx,sy=np.round(sx),np.round(sy)
    w=N.map_coordinates(smask.astype(float),[sy,sx],order=1)+1e-6
    for ch in range(3):
        v=N.map_coordinates(src[...,ch]*smask,[sy,sx],order=1)/w; dst[...,ch]=dst[...,ch]*(1-al)+np.clip(v,0,255)*al
    r=N.map_coordinates(sm[...,0].astype(float)*smask,[sy,sx],order=1)/w; dm[:]=np.where(al>.4,np.clip(r,0,255),dm)
    dst[...,3]=np.maximum(dst[...,3],al*255); return al
def paint(dst,dm,reg,l,part,ref=None):
    if not reg.any(): return
    col,team=part; ref=np.percentile(l[reg],80) if ref is None else ref
    s=np.clip(l/max(ref,1),.22,1.3)
    for ch in range(3): dst[...,ch][reg]=np.clip(col[ch]*s[reg],0,255)
    dst[...,3][reg]=255; dm[reg]=255 if team else 0
HV=2*TV
def compose(n,d,k):
    p=P[n]; o=donor(d,k); HH,_=anchors(); h=HH[d,k]; A=o['A']; op=o['op']
    hv=HV[d]; L=np.hypot(*hv); u=hv/L; v=np.array([-u[1],u[0]])
    q=(XX-h[0])*u[0]+(YY-h[1])*u[1]; side=(XX-h[0])*v[0]+(YY-h[1])*v[1]
    core=o['core']; near=N.binary_dilation(core,iterations=1)
    dst=np.zeros((C.H,C.W,4)); dm=np.zeros((C.H,C.W))
    # legs: archer (blue cloth, brown boots) without the bow
    arc=A['arc']
    # the archer's blue trousers mark the thigh even when it is raised beside the trunk
    blue=op['arc']&(arc[...,2]>arc[...,0]+4)&(q>L*.3); blue=N.binary_opening(blue)
    blue=N.binary_closing(blue,iterations=2)&core
    shoe=op['arc']&(arc[...,0]>arc[...,2]+6)&(lum(arc)<120)&(q>L*.55)&core
    lab,num=N.label(shoe|blue); keep=np.unique(lab[blue]); shoe&=np.isin(lab,keep[keep>0])
    blue|=shoe; legs=core&((q>L*.8)|blue)
    bow=(arc[...,0]>arc[...,2]*1.7)&(arc[...,0]>120)
    ll=np.where(bow|~op['arc'],lum(A['mac'])*1.3,lum(arc))
    boot=legs&op['arc']&(arc[...,0]>arc[...,2]+6)&~bow&~o['R']['arc']&(q>L*.95)&(q+0*q>0); boot=N.binary_opening(boot)|(boot&N.binary_dilation(N.binary_opening(boot)))
    fine=lum(A['mac'])
    cloth=legs&~boot; paint(dst,dm,cloth,ll,p['thigh'])
    if boot.any():
        lowest=np.percentile(q[boot],50)
        shin=cloth&N.binary_dilation(boot,iterations=7)&(q>L*1.25); paint(dst,dm,shin,ll,p['shin'])
        paint(dst,dm,boot,ll,p['boot'])
    slen,scol,steam=p['skirt']
    if slen:
        sk=(op['ski'] if slen>10 else core)&N.binary_dilation(core,iterations=2)&(q>L*.8)&(q<L*1.0+slen*(1.0))
        sk&=~boot; paint(dst,dm,sk,lum(A['ski']),(scol,steam))
    # arms: weapon-free hands of the skirmisher
    ski=A['ski']; arm=op['ski']&near&(q<L*.95)&~legs; hand=arm&(ski[...,0]>ski[...,2]*1.45)&(np.hypot(XX-h[0],YY-h[1])>10)
    armall=op['ski']&~N.binary_dilation(blue)&(np.hypot(XX-h[0],YY-h[1])>10.5)&(q<L*.95)&(N.binary_dilation(o['skin'],iterations=3)|near)
    ex=np.abs(side)>8
    paint(dst,dm,armall,lum(ski),p['sleeve'])
    dist=np.hypot(XX-h[0]-u[0]*9,YY-h[1]-u[1]*9)
    paint(dst,dm,armall&(dist>19)&~hand,lum(ski),p['fore'])
    paint(dst,dm,hand&armall,lum(ski),(SK if n not in('slinger','ambusher','sapper') else DK,0))
    # trunk and head from the type's own picture
    if n=='ladder': return laddertop(dst,dm,o,h,q,L,blue)
    t=tsrc(n,d,TSRC); a=t['a']; m=t['m']; y=YY-t['top']; tw=p['tw'] if d in(3,7) else p['ts'] if d in(1,5) else (p['tw']+p['ts'])/2
    trunk=t['body']&(y>=p['hh']-3)&(y<=p['hip'])&(np.abs(XX-t['cx'])<=tw)
    b=p.get('bulk',0); clip=N.binary_dilation(core&(q>1),iterations=3+b)&(q>2)
    ang=math.atan2(-u[0],u[1]); cs=np.array([t['cx'],t['top']+8.])
    paste(dst,dm,a,m,trunk,cs,h,ang,clip.astype(float))
    t=tsrc(n,d,HSRC); a=t['a']; m=t['m']; y=YY-t['top']
    head=t['solid']&N.binary_dilation(t['body'],iterations=3)&(y>=-6)&(y<=p['hh'])&(np.abs(XX-t['hx'])<=p['hw'])
    head=biggest(head); up=max(0,p['hh']-13)*.35
    paste(dst,dm,a,m,head,np.array([t['hx'],t['top']+7.+up]),h,ang*.5)
    dst[...,3]=np.where(dst[...,3]>0,dst[...,3],0); return dst,dm
P['ladder']=dict(tw=0,ts=0,hw=9,hh=12,hip=0,sleeve=((226,158,112),0),fore=((226,158,112),0),thigh=((118,92,98),0),shin=((112,88,94),0),boot=((62,56,58),0),skirt=(0,0,0))
def laddertop(dst,dm,o,h,q,L,legs):
    # the ladderman wears the striped vest of the maceman and has the spearman's hair
    A=o['A']; mac,spe=A['mac'],A['spe']; hull=N.binary_fill_holes(N.binary_closing(o['R']['mac'],iterations=5))&o['core']&(q>5)&(q<L*1.05)&~legs
    r=o['R']['mac']&o['op']['mac']&(q>4)&(q<L*1.1)&~legs; rest=hull&~r; paint(dst,dm,rest,lum(A['ski']),((150,150,150),1))
    dst[...,:3][r]=mac[...,:3][r]; dst[...,3][r]=255; dm[r]=255
    hd=o['op']['spe']&(np.hypot(XX-h[0],YY-h[1])<9.5)&~o['R']['spe']&(q<7)
    dst[...,:3][hd]=spe[...,:3][hd]; dst[...,3][hd]=255; dm[hd]=0
    return dst,dm

def make(n):
    g=G[n] if n in G else n; fr=[]
    for k in range(12):
        for d in range(8):
            dst,dm=compose(n,d,k); a=dst.clip(0,255).round().astype('uint8'); a[...,3]=np.where(a[...,3]>127,255,0)
            lab,num=N.label(a[...,3]>0,structure=np.ones((3,3)))
            if num>1:
                sz=N.sum(a[...,3]>0,lab,range(1,num+1)); a[...,3][np.isin(lab,[i+1 for i,v in enumerate(sz) if v<6])]=0
            ys,xs=np.nonzero(a[...,3]); x0,x1,y0,y1=xs.min()-1,xs.max()+2,ys.min()-1,ys.max()+2
            c=a[y0:y1,x0:x1].copy(); m=np.zeros(c.shape[:2]+(4,),'uint8'); h,w=c.shape[:2]
            vis=c[...,3]>0; m[...,0]=np.where(vis&(dm[y0:y1,x0:x1]>127),255,0); m[...,1]=np.round(255*np.arange(h)/(h-1))[:,None]; m[...,2]=128; m[...,3]=255
            c[~vis,:3]=0
            fr.append((k*8+d+1,c,m,(100-x0)/w,1-(200-y0)/h))
    W=1024; x=y=row=0; pos=[]
    for f in sorted(range(len(fr)),key=lambda i:-fr[i][1].shape[0]):
        h,w=fr[f][1].shape[:2]
        if x+w+2>W: x=0;y+=row+2;row=0
        pos.append((f,x,y)); x+=w+2; row=max(row,h)
    H=(y+row+3)//4*4; A=np.zeros((H,W,4),'uint8'); M=np.zeros((H,W,4),'uint8'); M[...,3]=255; fs={}
    for f,x,y in pos:
        i,c,m,px,py=fr[f]; h,w=c.shape[:2]; A[y:y+h,x:x+w]=c; M[y:y+h,x:x+w]=m
        fs[i]={"name":f"{g}-{i}","rect":{"x":int(x),"y":int(H-y-h),"w":int(w),"h":int(h)},"pivot":{"x":round(float(px),6),"y":round(float(py),6)}}
    p=os.path.join(OUT,g); os.makedirs(p,exist_ok=True)
    Image.fromarray(A).save(p+'/atlas.png',optimize=True); Image.fromarray(M).save(p+'/atlas_m.png',optimize=True)
    t='{\n  "pixelsPerUnit": 64,\n  "frames": [\n'+',\n'.join('    '+json.dumps(fs[i]) for i in sorted(fs))+'\n  ]\n}\n'
    open(p+'/atlas.json','wb').write(t.replace('\n','\r\n').encode()); print(g,W,H,len(fs),flush=True)

for n in arguments.types or [n for n in G if n != 'archer']: make(n)
