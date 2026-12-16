#!/usr/bin/env python3
from pathlib import Path
import hashlib,re
root=Path('godot')
art=root/'assets/ruins-c01/imagegen'
def hexhash(p): return hashlib.sha256(p.read_bytes()).hexdigest()
p=root/'data/ruins-c01-actors.json'
s=p.read_text()
for image in sorted(art.glob('clean-*-sheet.png')):
    name=image.stem.removeprefix('clean-').removesuffix('-sheet')
    # Both existing knight IDs still share the same generated sheet.
    a=r'("resourcePath": "res://assets/ruins-c01/)(?:'+re.escape(name)+r'\.png|imagegen/'+re.escape(image.name)+r')("(?:(?!"resourcePath").)*?"sha256": ")[a-f0-9]{64}'
    s,n=re.subn(a,lambda m:m[1]+'imagegen/'+image.name+m[2]+hexhash(image),s,flags=re.S)
    if n!=(2 if name=='knight' else 1): raise ValueError((name,n))
p.write_text(s)
p=root/'data/environment-catalog.json'
if (art/'scenery-ruin-wall.png').exists():
    s=p.read_text()
    a='"resourcePath": "res://assets/ruins-c01/ruin-wall.png",\n      "png": "ruin-wall.png"'
    b='"resourcePath": "res://assets/ruins-c01/imagegen/scenery-ruin-wall.png",\n      "png": "scenery-ruin-wall.png"'
    if a in s:s=s.replace(a,b);p.write_text(s)
p=root/'data/scenes/c01-01.json';s=p.read_text()
for role,n in [('transport','casualty-screen'),('evidence','evidence-ledger')]:
    path='res://assets/ruins-c01/imagegen/marker-'+n+'.png'
    if (art/('marker-'+n+'.png')).exists():
        key=f'"{role}": "res://assets/ruins-c01/imagegen/marker-{role}.png"'
        s=s.replace(key,f'"{role}": "{path}"')
p.write_text(s)
