#!/usr/bin/env python3
"""Mechanical ImageMagick operations only, no drawn pixels or interpolated poses."""
from pathlib import Path
from subprocess import run, PIPE
import os,re,sys,tempfile
orig=Path(os.environ['EMPIRE_R14_ORIGINALS'])
env=Path('godot/assets/ruins-c01')
dst=env/'imagegen'
names='healer archer guard red-guard red-knight red-archer enemy-commander knight'.split()
settings=Path(os.environ.get('EMPIRE_R14_CROPS','../r14-crops.json'))
spec={} if not settings.exists() else __import__('json').loads(settings.read_text())
def im(*args):
    return run(['convert',*map(str,args)],check=True,stdout=PIPE,text=True).stdout.strip()
def dims(p):
    return tuple(map(int,im(p,'-format','%w %h','info:').split()))
def region(p,w,h,x,y):
    return f'{w}x{h}+{x}+{y}'
def bbox(p):
    s=im(p,'-format','%@','info:')
    g=re.fullmatch(r'(\d+)x(\d+)\+(-?\d+)\+(-?\d+)',s)
    if not g:raise ValueError((p,s))
    return tuple(map(int,g.groups()))
def keyed(source,rect,out):
    im(source,'-crop',rect,'+repage','-alpha','on','-fuzz','13%','-transparent','#ff00ff',
        '-channel','A','-fx','u.r>.20 && u.g<.34 && u.b>u.g+.10 && u.r>u.g+.12 && u.b>u.r*.55 ? 0 : u.a','+channel','-strip','PNG32:'+str(out))
def remove_islands(source, temp):
    # keep the largest foreground cluster; remove detached generated exclamation rays or bow streaks
    args=[source,'-alpha','extract','-threshold','50%']
    info=im(*args,'-define','connected-components:verbose=true','-connected-components','4','null:')
    candidates=[(int(area),i) for i,area,value in re.findall(r'^\s*(\d+):\s+\S+\s+\S+\s+(\d+)\s+(?:srgb|gray)\(([^,%)]+)',info,re.M)
        if float(value) >= 99]
    if not candidates:raise ValueError((source,info))
    ident=max(candidates)[1]
    mask=temp/'mask.png';clean=temp/'foreground.png'
    im(*args,'-define',f'connected-components:keep={ident}','-connected-components','4','-auto-level','-alpha','copy',mask)
    im(source,mask,'-compose','DstIn','-composite','PNG32:'+str(clean))
    clean.replace(source)

def scale_canvas(p,out,k,ox,oy):
    im(p,'-trim','+repage','-filter','point','-resize',f'{100*k:.6f}%',
        '-background','none','-gravity','NorthWest','-extent',f'128x112-{ox}-{oy}','-strip','PNG32:'+str(out))
with tempfile.TemporaryDirectory() as temp:
    t=Path(temp)
    for n in names:
        src=orig/('r14_'+n)/'source.png'
        if not src.is_file() or spec.get(n) is False:continue
        w,h=dims(src)
        options=spec.get(n,{})
        rects=options.get('atlas',[(c*w//4,r*h//3,(c+1)*w//4-c*w//4,(r+1)*h//3-r*h//3) for r in range(3) for c in range(4)])
        if len(rects)!=12:raise ValueError(n)
        frames=[]
        old=[]
        for i,(x,y,a,b) in enumerate(rects):
            q=t/f'{n}-{i}.png';keyed(src,region(src,a,b,x,y),q)
            if (n=='enemy-commander' and i in (1,8,11)) or (n=='red-archer' and i in (6,7)):
                remove_islands(q,t)
            d=bbox(q)
            if d[0]<30 or d[1]<25:raise ValueError((n,i,'missing pose',d))
            frames.append((q,d))
            im(env/(n+'.png'),'-crop',f'128x112+{128*i}+0','+repage',t/'old.png')
            old.append(bbox(t/'old.png'))
        scale=options.get('scale',old[0][1]/frames[0][1][1])
        registered=[]
        for i,(source,box) in enumerate(frames):
            oldw,oldh,oldx,oldy=old[i]
            fw,fh=round(box[0]*scale),round(box[1]*scale)
            anchor=options.get('x_centres',{}).get(str(i),oldx + oldw/2)
            ox=max(0,min(128-fw,round(anchor-fw/2)))
            oy=max(0,min(112-fh,oldy+oldh-fh))
            if fw>125 or fh>105:raise ValueError((n,i,'pose exceeds registered envelope',fw,fh))
            frame=t/f'final-{i}.png'
            scale_canvas(source,frame,scale,ox,oy)
            registered.append(frame)
        out=dst/f'clean-{n}-sheet.png'
        im(*registered,'+append','-strip','PNG32:'+str(out))
        print(n,dims(out),'sizes',[(round(r[1][0]*scale),round(r[1][1]*scale)) for r in frames])
    for pack,labels in [('r14_markers',['casualty-screen','evidence-ledger']),('r14_wall',['ruin-wall'])]:
        src=orig/pack/'source.png'
        if not src.is_file() or spec.get(pack) is False:continue
        w,h=dims(src)
        for i,label in enumerate(labels):
            l=i*w//len(labels); r=(i+1)*w//len(labels)
            q=t/f'{label}.png'
            opt=spec.get(pack,{})
            rect=opt.get('rect',{}).get(label,[l,0,r-l,h])
            x,y,a,b=rect
            keyed(src,region(src,a,b,x,y),q)
            out=dst/(('scenery-' if label=='ruin-wall' else 'marker-')+label+'.png')
            size='88x72!' if label=='ruin-wall' else '64x64'
            im(q,'-trim','+repage','-filter','point','-resize',size,'-gravity','Center','-background','none','-extent',size.removesuffix('!'),'-strip','PNG32:'+str(out))
