"""Draws the climbing pictures of LadderInfantry from the player's own copy of the game.

The arms, legs and posture come from the game's four native climbers, which share one skeleton. The head, trunk and
colours come from the walking pictures of the unit itself. What the unit carries goes into the hand in which the native
climbers hold their weapon (WEAPONS); shields and packs hang on the back, as for the native skirmisher. Output: one atlas, team-colour mask and JSON per unit type,
numbered as LadderClimbers.GetClimbPicture expects.

Needs numpy, scipy, Pillow and UnityPy. Usage: python make_climbing_pictures.py [--game DIR] [--out DIR] [type ...]
"""
import argparse, json, math, os
import numpy as np
import UnityPy
from PIL import Image, ImageDraw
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
    W, H, PX, PY = 240, 400, 120, 320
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
            gx,gy=HEADS[d][k]; g=(gx-k*110+C.PX-50,gy-d*110+C.PY-115)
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
TSRC={'sword':{1:(3,0),2:(3,0),5:(3,1)},'arabsword':{5:(3,1)},'slave':{1:(5,1),2:(4,1)},'demolisher':{0:(6,1),1:(5,1),2:(4,1)}}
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
def body(n,d,k):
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
    # the outline of the native head stays behind as thin lines around the new one
    r=np.hypot(XX-h[0],YY-h[1]); armall&=~((r<20)&~N.binary_dilation(N.binary_opening(armall,structure=np.ones((3,3)))))
    lab,num=N.label(armall,structure=np.ones((3,3))); armall&=~np.isin(lab,[i for i in range(1,num+1) if (lab==i).sum()<9])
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
    back=on_back(n,d,t,p)
    if back is not None: paste(dst,dm,a,m,back,cs,h,ang)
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

# --- what the units carry -------------------------------------------------------------------------------------------
# The spear of the native spearman per direction and picture, tip and butt relative to the pivot. The hand that does not
# climb holds it in the middle. All one-handed weapons point the same way, at the length of the unit's own weapon.
SPEAR=[((-10,-84),(44,-50)),((25,-81),(16,-39)),((48,-66),(-18,-39)),((42,-49),(-42,-53)),((14,-37),(-41,-70)),((-22,-40),(-14,-83)),((-44,-55),(22,-81)),((-39,-72),(45,-68))]
LATE={10:[(0,-12),(-8,17),(-9,-14),(-5,-14),(-3,-10),(3,-3),(7,-15),(5,-12)],11:[(5,-34),(8,-31),(12,-34),(2,-26),(-4,-26),(-8,-30),(-7,-33),(-1,-34)]}
SPEAR_TRUE=86.
def spear(d,k):
    tip,butt=(np.array(v,float) for v in SPEAR[d]); o=np.array([C.PX,C.PY],float)
    # the last two pictures of the cycle lift the whole body
    lift=np.array({10:(0,-13),11:(LATE[11][d][0]*.6,-31)}.get(k,(0,0)),float)
    return tip+o+lift,butt+o+lift
_hand=None
def hand(d,k):
    """The hand in which archer and maceman hold their weapon: the archer's pale glove."""
    global _hand
    if _hand is None:
        _hand=np.full((8,12,2),np.nan)
        for e in range(8):
            for i in range(12):
                q=donor(e,i); a=q['A']['arc']; w=a[...,0]-a[...,2]
                g=q['op']['arc']&(a[...,0]>195)&(a[...,1]>190)&(w>14)&(w<75)&~q['R']['arc']&~N.binary_erosion(q['core'],iterations=4)
                if g.any(): g&=biggest(N.binary_dilation(g))
                if g.sum()>4: _hand[e,i]=cen(g)
            known=[i for i in range(12) if not np.isnan(_hand[e,i,0])]
            for i in range(12):
                for c in range(2): _hand[e,i,c]=np.interp(i,known,_hand[e,known,c],period=12)
        # the glove is hidden in the first picture of these directions, which the neighbours do not predict
        _hand[1,0]=(C.PX+23,C.PY-56); _hand[3,0]=(C.PX+11,C.PY-46)
    return _hand[d,k]
WOOD=((190,146,98),(148,106,68),(92,64,40)); STEEL=((176,178,186),(126,129,138),(74,76,86)); IRON=((98,102,110),(66,70,77),(38,41,47))
BLADE=((240,240,244),(196,198,206),(110,112,122)); GREY=((160,157,168),(126,123,134),(74,72,82))
class Shape:
    """Polygons in weapon coordinates (along the shaft, across it), drawn four times finer than the picture."""
    Z=4
    def __init__(s,at,along,across): s.at,s.x,s.y=np.array(at,float),np.array(along,float),np.array(across,float); s.im=Image.new('RGBA',(C.W*s.Z,C.H*s.Z)); s.d=ImageDraw.Draw(s.im)
    def p(s,t,a): return tuple(((s.at+s.x*t+s.y*a)+.5)*s.Z)
    def poly(s,pts,c): s.d.polygon([s.p(*q) for q in pts],fill=tuple(int(q) for q in c)+(255,))
    def bar(s,a,b,w,tone):
        """a shaft with a lit and a shaded side; its width does not shorten"""
        A,B=np.array(s.p(*a)),np.array(s.p(*b)); v=B-A; l=max(np.hypot(*v),1e-3); n=np.array([-v[1],v[0]])/l
        if n[1]>0: n=-n
        for lo,hi,c in((-.5,-.12,tone[2]),(-.12,.2,tone[1]),(.2,.5,tone[0])):
            s.d.polygon([tuple(A+n*w*s.Z*lo),tuple(B+n*w*s.Z*lo),tuple(B+n*w*s.Z*hi),tuple(A+n*w*s.Z*hi)],fill=tuple(int(q) for q in c)+(255,))
    def curve(s,pts,w,tone):
        for a,b in zip(pts,pts[1:]): s.bar(a,b,w,tone)
    def ball(s,at,r,tone):
        x,y=s.p(*at); r*=s.Z
        for f,ox,c in((1,0,tone[2]),(.82,-.08,tone[1]),(.42,-.28,tone[0])):
            s.d.ellipse((x+ox*r-r*f,y+ox*r-r*f,x+ox*r+r*f,y+ox*r+r*f),fill=tuple(int(q) for q in c)+(255,))
    def done(s):
        a=np.asarray(s.im).astype(float); a=a.reshape(C.H,s.Z,C.W,s.Z,4); w=a[...,3:]/255; al=w.mean((1,3))
        rgb=(a[...,:3]*w).sum((1,3))/np.maximum(w.sum((1,3)),1e-6); grain=np.random.default_rng(7).normal(1,.06,(C.H,C.W,1))
        return np.dstack([np.clip(rgb*grain,0,255),np.where(al[...,0]>.42,255,0)])
def halberd(s):
    s.bar((-48,0),(32,0),2.6,WOOD); s.poly([(29,1),(27,11),(33,14),(43,12),(39,1)],GREY[1]); s.poly([(27,11),(33,14),(43,12),(35,11)],GREY[0])
    s.poly([(31,-1),(29,-9),(37,-1)],GREY[2]); s.poly([(30,-1.6),(54,0),(30,1.6)],GREY[0]); s.bar((28,0),(32,0),3.6,STEEL)
def poleaxe(s):
    s.bar((-36,0),(32,0),2.8,WOOD); s.poly([(25,1),(21,11),(37,10),(33,1)],STEEL[1]); s.poly([(21,11),(29,13),(37,10),(29,9)],STEEL[0])
    s.poly([(26,-1),(24,-7),(32,-7),(31,-1)],STEEL[2]); s.bar((24,0),(35,0),3.4,STEEL)
def sword(s):
    s.bar((4,0),(40,0),3.2,BLADE); s.poly([(39,-1.5),(46,0),(39,1.5)],BLADE[1]); s.bar((-7,0),(4,0),2.6,IRON); s.bar((3.5,-6),(3.5,6),2.4,((120,92,60),(84,62,40),(50,38,28)))
def scimitar(s):
    s.bar((-6,0),(4,0),2.8,((110,78,56),(78,54,40),(46,34,28))); s.curve([(t,-10*(t/38)**2) for t in(3,10,17,24,31,38)],4.4,GREY); s.poly([(37,-13),(43,-15),(39,-7)],GREY[1]); s.bar((3,-4),(3,4),2,IRON)
def torch(s):
    s.bar((-9,0),(18,0),3,((150,132,112),(116,98,82),(74,60,50))); s.poly([(17,-4.5),(24,-5.5),(31,0),(24,5.5),(17,4.5)],(250,150,10)); s.poly([(18,-3),(24,-3.5),(28,0),(24,3.5),(18,3)],(255,214,60))
def pickaxe(s):
    s.bar((-14,0),(18,0),2.8,((140,98,58),(104,70,42),(62,42,28))); s.curve([(17-7*(a/14)**2,a) for a in(-14,-10,-5,0,5,10,14)],3.2,IRON)
def hammer(s):
    s.bar((-24,0),(26,0),3.4,((150,118,68),(112,86,48),(68,52,32))); s.poly([(23,-9),(23,9),(33,9),(33,-9)],IRON[0]); s.poly([(23,-9),(23,9),(26,9),(26,-9)],IRON[1]); s.poly([(23,5),(23,9),(33,9),(33,5)],IRON[2])
def crossbow(s):
    s.bar((-17,0),(17,0),4,((214,170,104),(172,126,72),(96,66,40))); s.bar((-14,-1),(4,0),2,((120,78,46),(92,58,36),(60,40,28)))
    s.curve([(15-8*(a/17)**2,a) for a in(-17,-12,-6,0,6,12,17)],2.8,((204,140,80),(160,102,54),(94,60,36)))
    s.bar((7,-17),(-1,0),1,((205,200,188),)*3); s.bar((7,17),(-1,0),1,((205,200,188),)*3); s.bar((15,0),(20,0),4,((240,240,238),(200,200,200),(120,120,124)))
def sling(s):
    s.bar((0,-1),(13,-2),1.2,((196,190,172),(170,164,148),(110,104,92))); s.bar((0,1),(13,2),1.2,((170,164,148),)*3); s.ball((15,0),4,((92,84,80),(58,52,50),(30,27,27)))
def pot(tone): return lambda s: s.ball((1,3),4.8,tone)
# kind of grip: 'spear' in the middle of the native spear, 'hand' in the climbing hand; raise tilts the weapon upwards
WEAPONS=dict(pike=('spear',halberd,0),monk=('spear',poleaxe,0),sword=('hand',sword,.35),arabsword=('hand',scimitar,.4),slave=('hand',torch,.9),sapper=('hand',pickaxe,.3),
 demolisher=('hand',hammer,.25),xbow=('hand',crossbow,.2),slinger=('hang',sling,0),grenadier=('hang',pot(((225,226,232),(158,160,168),(82,84,92))),0),ambusher=('hang',pot(((226,160,136),(176,112,90),(98,62,52))),0))
FRONT=(2,3,4,5)   # directions that show the unit from the front: the weapon passes before the body
def weapon(n,d,k):
    kind,draw,rise=WEAPONS[n]; tip,butt=spear(d,k)
    if kind=='hang': at=hand(d,k); along,across=np.array([0,1.]),np.array([1.,0])
    else:
        along=(tip-butt)/SPEAR_TRUE; at=(tip+butt)/2 if kind=='spear' else hand(d,k);
        if d==4: along,rise=(along,0) if n!='slave' else (np.array([-.15,-.3]),rise)   # not across the face
        along=along*(1-.3*rise)+np.array([0,-.85])*rise
        l=np.hypot(*along); along*=max(l,.45)/l; across=np.array([-along[1],along[0]])/np.hypot(*along)
        if across[1]<0 or (abs(across[1])<.3 and across[0]*(1 if d in(0,1,2) else -1)<0): across=-across
    s=Shape(at,along,across); draw(s); return s.done(),at
def bow(d,k):
    """The native archer's bow."""
    q=donor(d,k); a=q['A']['arc']; g=hand(d,k); h=anchors()[0][d,k]
    b=q['op']['arc']&(a[...,0]>a[...,2]*1.75)&(a[...,0]>105)&(a[...,0]>a[...,1]*1.22)&(np.hypot(XX-h[0],YY-h[1])>8)
    l,c=N.label(N.binary_dilation(b,iterations=2)); keep=np.zeros_like(b)
    for i in range(1,c+1):
        r=b&(l==i); y,x=np.nonzero(r)
        if len(x)>12 and np.hypot(np.ptp(x),np.ptp(y))>13: keep|=r
    keep|=q['op']['arc']&(lum(a)<70)&N.binary_dilation(keep,iterations=2)&~N.binary_dilation(q['core'],iterations=2)
    return np.dstack([a[...,:3],np.where(keep,255,0)]),g
# offset from the head, half width and half height of a shield on the back
SHIELDS=[((-5,24),10,14),((-11,20),4,12),((-10,17),4,12),None,((10,17),6,12),((10,19),5,12),((8,23),9,14),((0,23),12,14)]
def shield(n,d,k):
    if SHIELDS[d] is None: return None
    (ox,oy),w,h=SHIELDS[d]; c=anchors()[0][d,k]+np.array([ox,oy]); u=HV[d]/np.hypot(*HV[d]); s=Shape(c,u*h,np.array([u[1],-u[0]])*w)
    if n=='sword':
        out=[(-1,-.92),(-1.06,0),(-1,.92),(.1,1),(.6,.62),(1.05,0),(.6,-.62),(.1,-1)]; s.poly(out,(70,66,60)); s.poly([(t*.9,a*.88) for t,a in out],(140,142,146))
        s.poly([(t*.9,a*.88) for t,a in((-1,0),(-1,.92),(.1,1),(.6,.62),(1.05,0))],(124,126,131)); s.poly([(-.62,-.1),(-.62,.1),(.6,.1),(.6,-.1)],(196,197,198)); s.poly([(-.28,-.6),(-.1,-.6),(-.1,.6),(-.28,.6)],(196,197,198))
    else:
        for f,c in((1,(58,54,54)),(.88,(150,146,146)),(.8,(196,196,194)),(.62,(112,108,106)),(.54,(178,176,172)),(.34,(84,78,76)),(.2,(150,140,138))):
            s.poly([(math.cos(i*math.pi/12)*f,math.sin(i*math.pi/12)*f) for i in range(24)],c)
    return s.done()
# the grenadier's sabre at the hip
SABRE=[(-.7,.75),(-1,.3),(-.8,.6),(.5,.75),(1,.45),(.75,.7),(.3,.95),(-.25,.95)]
def sabre(d,k):
    h=anchors()[0][d,k]; v=np.array(SABRE[d])/np.hypot(*SABRE[d]); s=Shape(h+HV[d]*.92,v,np.array([-v[1],v[0]])); s.bar((-3,0),(3,0),2.6,IRON)
    s.curve([(t,(-6 if d in(3,4,5,6) else 6)*(t/27)**2) for t in(2,8,14,20,27)],4.2,GREY); return s.done()
def on_back(n,d,t,p):
    """Swords, pack and tools that the walking picture shows behind the trunk."""
    a=t['a']; y=YY-t['top']; x=XX-t['cx']; r,g,b=a[...,0],a[...,1],a[...,2]; solid=t['solid']
    if n=='eunuch':
        beside=np.abs(XX-t['hx'])
        m=solid&(y>=8)&(y<p['hip']+12)&(g>r*.62)&(r>b*1.35)&(lum(a)<150)&(d!=3)&((x<4)|(d not in(1,2)))&((x>-4)|(d not in(4,5)))
        # blades are broad; seams and the edges of the bracers are not
        m&=N.binary_dilation(N.binary_opening(m,structure=np.ones((3,3))),iterations=2)
        l,c=N.label(m,structure=np.ones((3,3))); m=np.isin(l,[i for i in range(1,c+1) if (l==i).sum()>=30])
        # only the hilts reach as high as the head
        return m&(beside>(7 if d in(2,3,4) else 0))|solid&(y>-26)&(y<14)&(beside>8)&((x<0)|(d!=1))&((x>0)|(d!=4))
    if n=='ambusher':
        lo,hi,top=[(-24,6,2),(-24,-3,2),(-22,-5,0),(-15,15,0),(5,22,0),(3,24,2),(-6,24,2),(-16,16,2)][d]
        return solid&(x>=lo)&(x<=hi)&(y>=top)&(y<=(14 if d==3 else 33))&~((r>b*1.7)&(lum(a)<110))&((np.abs(XX-t['hx'])>8)|(y>13))
    if n=='sapper':
        m=solid&(y>-8)&(y<36)&(lum(a)<80)&(np.abs(r-b)<22); m=biggest(N.binary_closing(m,iterations=1)&solid)
        return m&((np.abs(XX-t['hx'])>8)|(y>13)) if d not in(2,3) else None
    return None
_ladder={}
def ladder_picture(d):
    """The ladder alone, from the walking picture: the part above the man, continued downwards by its own rung distance."""
    if d in _ladder: return _ladder[d]
    a,_=C.load(G['ladder'],32+d); a=a.astype(float); solid=a[...,3]>200; cut=C.PY-82; ys=np.nonzero(solid.any(1))[0]; top=ys[0]
    mid=np.array([(np.nonzero(solid[y])[0].min()+np.nonzero(solid[y])[0].max())/2 for y in range(top+14,cut)]); slope=np.polyfit(np.arange(top+14,cut),mid,1)
    lit=np.where(solid,lum(a),-60.); best=None
    for dy in range(9,24):
        for ex in(-1,0,1):
            dx=int(round(slope[0]*dy))+ex; A=lit[top+16:cut-dy]; B=np.roll(lit,-dx,1)[top+16+dy:cut]; e=np.abs(A-B).mean()
            if best is None or e<best[0]: best=(e,dx,dy)
    _,dx,dy=best; n=max(1,28//dy); dx*=n; dy*=n; out=a.copy(); out[cut:]=0; out[~solid]=0
    for y in range(cut,C.PY-2): out[y]=np.roll(out[y-dy],dx,0)
    grip=C.PY-44; _ladder[d]=(out,np.array([np.polyval(slope,grip),grip])); return _ladder[d]
def carried_ladder(d,k):
    pic,grip=ladder_picture(d); tip,butt=spear(d,k); at=(tip+butt)/2; o=np.round(at-grip).astype(int)
    return np.roll(np.roll(pic,o[1],0),o[0],1),at
def join(n,d,k,dst,dm):
    """Closes the gap to a raised forearm whose upper arm the native climbers hide behind the head."""
    solid=dst[...,3]>127; l,c=N.label(solid,structure=np.ones((3,3)))
    if c<2: return
    size=N.sum(solid,l,range(1,c+1)); main=1+int(np.argmax(size)); my,mx=np.nonzero(l==main)
    for i in range(1,c+1):
        if i==main or size[i-1]<12: continue
        y,x=np.nonzero(l==i)
        if size[i-1]<50 and np.hypot(x-hand(d,k)[0],y-hand(d,k)[1]).min()>7: continue
        q=(y[:,None]-my)**2+(x[:,None]-mx)**2; a,b=np.unravel_index(np.argmin(q),q.shape)
        if q[a,b]>22**2: continue
        A,B=np.array([x[a],y[a]],float),np.array([mx[b],my[b]],float); low=y>=y.max()-3; A[0]=x[low].mean() if A[1]<B[1] else A[0]
        s=Shape((0,0),(1,0),(0,1)); col,team=P[n]['sleeve']; s.bar(tuple(A-(B-A)*.25),tuple(B+(B-A)*.35),5.2,tuple(tuple(v*f for v in col) for f in(.95,.75,.45)))
        pic=np.dstack([np.asarray(s.done())]); new=(pic[...,3]>0)&~solid; dst[new]=pic[new]; dm[new]=255 if team else 0
def tidy(d,k,dst,dm):
    """Removes loose bits; only a raised hand may stand apart from the body."""
    l,c=N.label(dst[...,3]>127,structure=np.ones((3,3))); size=N.sum(l>0,l,range(1,c+1)); y,x=np.mgrid[:C.H,:C.W]; near=np.hypot(x-hand(d,k)[0],y-hand(d,k)[1])<=7
    for i in range(1,c+1):
        if size[i-1]<50 and (size[i-1]<9 or not near[l==i].any()): dst[l==i]=0; dm[l==i]=0
def compose(n,d,k):
    dst,dm=body(n,d,k); join(n,d,k,dst,dm); tidy(d,k,dst,dm); under=[]; over=[]; grips=[]; front=d in FRONT
    if n in('sword','arabsword'):
        s=shield(n,d,k)
        if s is not None: (over if d in(0,6,7) else under).append(s)
    if n=='grenadier': (over if d in(3,4,5,6) else under).append(sabre(d,k))
    if n in WEAPONS:
        w,at=weapon(n,d,k); (over if front or WEAPONS[n][0]!='spear' else under).append(w)
        if WEAPONS[n][0]!='spear' or d<6: grips.append(at)
    if n=='arabbow': w,at=bow(d,k); over.append(w); grips.append(at)
    if n=='ladder': w,at=carried_ladder(d,k); (over if front else under).append(w); grips+=[at] if d<6 else []
    out=np.zeros_like(dst); mask=np.zeros_like(dm)
    for layer in under+[None]+over:
        l,m=(dst,dm) if layer is None else (layer,0); v=l[...,3]>127; out[v]=l[v]; mask[v]=m[v] if layer is None else 0
    skin=np.array(DK if n in('slinger','ambusher','sapper') else P[n]['fore'][0] if n=='sword' else SK,float)
    for g in grips:
        q=np.hypot((XX-g[0])/1.15,YY-g[1]); f=q<2.9; out[f,:3]=skin*np.where((q+(YY-g[1])*.35)[f]<1.9,1.02,.62)[:,None]; out[f,3]=255; mask[f]=0
    return out,mask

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
            fr.append((k*8+d+1,c,m,(C.PX-x0)/w,1-(C.PY-y0)/h))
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
