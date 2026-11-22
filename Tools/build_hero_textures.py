#!/usr/bin/env python3
"""Rebuild physically based high-fidelity Unity textures from the *original* bundled WebP files.
No AI upsampling, no invented material content. The ultra-base resolution is kept as supplied.
Requires Pillow and numpy. Optional reproducible procedural hazard pattern for cosmetic only.
"""
from pathlib import Path
import json
import numpy as np
from PIL import Image
ROOT=Path(__file__).resolve().parents[1]
ULTRA=ROOT/'Assets/Art/UltraSourceWebP'
TEX=ROOT/'Assets/Resources/Textures'
TEX.mkdir(parents=True,exist_ok=True)
report={"heroBase":{},"reliefNormals":{},"heightMaps":{},"generatedDetail":{}}
for f in sorted(ULTRA.glob('*-base.webp')):
    target=TEX/f.name.replace('.webp','.png')
    im=Image.open(f).convert('RGB')
    im.save(target,optimize=False,compress_level=5)
    report['heroBase'][f.stem.split('-base')[0]]={"resolution":list(im.size),"path":str(target.relative_to(ROOT))}
for f in sorted(ULTRA.glob('*-relief.webp')):
    stem=f.stem.split('-relief')[0]
    im=Image.open(f).convert('RGBA')
    rgb=im.convert('RGB')
    rgb.save(TEX/f'{stem}-normal.png',compress_level=5)
    # Source alpha is the authored height data; take it unchanged (not artificially inferred from luminance).
    height=im.getchannel('A')
    height.save(TEX/f'{stem}-height.png',compress_level=5)
    report['reliefNormals'][stem]=list(rgb.size)
    report['heightMaps'][stem]=list(height.size)
# Non-collidable, purely decorative hazard marking texture (albedo and physically based maps).
S=1024
rng=np.random.default_rng(2184)
y,x=np.mgrid[0:S,0:S]
stripe=(((x+y)*0.70710678118)//170).astype('int')%2
noise=rng.normal(0,6,(S,S))
scratch=(np.sin(x*.88+y*.12)**38)*8
base=np.empty((S,S,3),dtype=np.uint8)
for j,(dark,bright) in enumerate([(29,218),(34,159),(34,37)]):
    base[:,:,j]=np.clip(np.where(stripe>0,bright,dark)+noise-scratch,0,255)
Image.fromarray(base,'RGB').save(TEX/'hazard-base.png',compress_level=5)
height=np.full((S,S),127,dtype=np.uint8)
Image.fromarray(np.dstack([np.full_like(height,128),np.full_like(height,128),np.full_like(height,255)]),'RGB').save(TEX/'hazard-normal.png')
metal=np.dstack([np.full_like(height,180),np.zeros_like(height),np.zeros_like(height),np.full_like(height,183)])
Image.fromarray(metal,'RGBA').save(TEX/'hazard-metallic.png')
Image.fromarray(np.full((S,S),246,dtype=np.uint8),'L').save(TEX/'hazard-ao.png')
report['generatedDetail']={'hazard':'procedural stripe for visuals only','resolution':[S,S]}
(ROOT/'Docs/Quality/TEXTURE_AUDIT.json').write_text(json.dumps(report,ensure_ascii=False,indent=2))
print('Rebuilt',len(report['heroBase']),'hero base textures,',len(report['heightMaps']),'authored height maps')
