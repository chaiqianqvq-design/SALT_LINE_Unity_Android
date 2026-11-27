#!/usr/bin/env python3
"""Offline QA: compares v0.2 art against shipped original WebP and embedded v0.1 SHA/resolution baseline.
Does NOT claim Unity compilation, frame quality, memory use or mobile hardware performance.
"""
from pathlib import Path
from PIL import Image, ImageChops
import hashlib,json,re,sys
ROOT=Path(__file__).resolve().parents[1]
BASELINE=json.loads((ROOT/'Docs/Quality/V01_BASELINE.json').read_text())
AS=ROOT/'Assets'
failures=[]
report={'sourcePixelValidation':{},'unchangedGameplayFiles':{},'renderSettings':{},'preservedModels':{},'status':'FAIL'}
def assert_check(condition,msg):
    if not condition: failures.append(msg)

for f in sorted((AS/'Art/UltraSourceWebP').glob('*-base.webp')):
    style=f.stem[:-5]
    img=Image.open(f).convert('RGB')
    new=Image.open(AS/'Resources/Textures'/f'{style}-base.png').convert('RGB')
    oldsize=BASELINE['baseTextureResolutionV01'][style]
    exact=img.size==new.size and ImageChops.difference(img,new).getbbox() is None
    report['sourcePixelValidation'][style]={'old':oldsize,'new':list(new.size),
                                            'authoredSource':list(img.size),'losslessPixelMatch':exact,
                                            'totalPixelsRatio':round(new.width*new.height/(oldsize[0]*oldsize[1]),3)}
    assert_check(exact,f'{style} must be lossless and exactly the source ultra texture')
    assert_check(new.width>=oldsize[0] and new.height>=oldsize[1], f'{style} may not downscale')
for f in sorted((AS/'Art/UltraSourceWebP').glob('*-relief.webp')):
    style=f.stem[:-7]
    src=Image.open(f).convert('RGBA')
    color=Image.open(AS/'Resources/Textures'/f'{style}-normal.png').convert('RGB')
    height=Image.open(AS/'Resources/Textures'/f'{style}-height.png').convert('L')
    assert_check(ImageChops.difference(src.convert('RGB'),color).getbbox() is None,
                 f'{style} normal must use ultra relief RGB')
    assert_check(ImageChops.difference(src.getchannel('A'),height).getbbox() is None,
                 f'{style} height must use source alpha')
report['heightMapsWithOriginalSource']=len(list((AS/'Resources/Textures').glob('*-height.png')))
# Gameplay/source models unchanged against SHA-256 baseline shipped with the upgrade ZIP.
for part,expected in BASELINE['gameplayAndModelsSha256'].items():
    got=hashlib.sha256((ROOT/part).read_bytes()).hexdigest()
    equal=got==expected
    if part.startswith('Assets/Resources/Models/'):
        report['preservedModels'][Path(part).name]=equal
    else:
        report['unchangedGameplayFiles'][part]=equal
    assert_check(equal,part+' changed versus v0.1')
editor=(AS/'Editor/SaltLineSetup.cs').read_text()
importer=(AS/'Editor/SaltLineTextureImporter.cs').read_text()
world=(AS/'Scripts/Core/WorldFactory.cs').read_text()
weapon=(AS/'Scripts/Network/NetworkFpsActor.cs').read_text()
expected={'renderScale1':'urp.renderScale=1.0f','msaa4':'urp.msaaSampleCount=4',
          'shadow4096':'urp.mainLightShadowmapResolution=4096',
          'cascades4':'urp.shadowCascadeCount=4',
          'aces':'TonemappingMode.ACES',
          'ssao':'SetupSsaoFeature(renderer)',
          'hdr':'urp.supportsHDR=true',
          'bloom':'profile.Add<Bloom>(true)',
          'fullMip':'QualitySettings.globalTextureMipmapLimit=0'}
report['renderSettings']={k:(v in editor) for k,v in expected.items()}
assert_check(all(report['renderSettings'].values()), 'missing requested render settings')
assert_check('ASTC_4x4' in importer and 'maxTextureSize=4096' in importer,
             'importer must retain texture fidelity')
assert_check('QualityBlockMesh.Build(' in world and 'Resources.Load<Material>("RuntimeMaterials/"+style)' in world and '_PARALLAXMAP' in editor and 'AddArchitecturalDetails' in world,
             'visual geometry/material changes missing')
assert_check('ShotVfx.Spawn(from,to)' in weapon,'visible ballistic VFX not connected')
assert_check('QualitySettings.globalTextureMipmapLimit=0' in (AS/'Scripts/Rendering/HighFidelityDeviceGuard.cs').read_text(),
             'runtime guard must not lower quality')
report['status']='PASS' if not failures else 'FAIL'
report['issues']=failures
(ROOT/'Docs/Quality/QA_VISUAL_UPGRADE.json').write_text(json.dumps(report,ensure_ascii=False,indent=2))
print(report['status'],':',len(report['sourcePixelValidation']),'authored ultra base maps,',
      report['heightMapsWithOriginalSource'],'original height maps,',len(report['preservedModels']),
      'unchanged GLBs,',len(report['renderSettings']),'render assertions')
if failures:print('Issues:',failures)
sys.exit(bool(failures))
