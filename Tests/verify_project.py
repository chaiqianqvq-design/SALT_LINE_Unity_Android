#!/usr/bin/env python3
"""Offline migration audit: validates source-derived assets/config, NOT Unity compilation or gameplay."""
from pathlib import Path
import json,struct,hashlib,re,sys
root=Path(__file__).resolve().parents[1]
a=root/'Assets'
issues=[];results={}
def check(cond,msg):
    if not cond: issues.append(msg)
    return cond
maps={k:json.loads((a/'Resources'/'Maps'/f'{k}.json').read_text()) for k in ('junction','tidal','dry-channel','relay-yard')}
for key,expected,loc in [('junction',28,58),('tidal',41,64),('dry-channel',27,60),('relay-yard',24,64)]:
    m=maps[key]
    check(m['id']==key,f'{key} id')
    check(len(m['solids'])==expected,f'{key} solids')
    check(len(m['spawns'])==8,f'{key} spawns')
    check(m['width']==loc,f'{key} width')
    check(all('x' in c and 'z' in c and 'h' in c for c in m['solids']),f'{key} collision data')
results['maps']={k:{'solids':len(m['solids']),'spawns':len(m['spawns']),'width':m['width'],'depth':m['depth']} for k,m in maps.items()}
models=list((a/'Resources'/'Models').glob('*.glb'))
check(len(models)==13,'13 source GLB assets')
model_info={}
for p in models:
    b=p.read_bytes();check(b[:4]==b'glTF',f'{p.name} header')
    js_len,typ=struct.unpack_from('<II',b,12)
    gltf=json.loads(b[20:20+js_len]);anims=[v.get('name') for v in gltf.get('animations',[])]
    model_info[p.name]={'size':len(b),'animations':anims,'skins':len(gltf.get('skins',[]))}
for name in ('operative.glb','street-operative.glb'):
    check(set(model_info[name]['animations'])=={'Idle','Run','Fire','Crouch'},f'{name} four animations')
loadout=list((a/'Resources/Models/Loadout').glob('*.glb'))
check(len(loadout)==9,'nine supplied loadout models')
results['models']={'total':len(models)+len(loadout),'animated':[p for p,v in model_info.items() if v['animations']]}
weapon=json.loads((a/'Resources'/'Maps'/'weapons.json').read_text())
check(weapon['carbine']['magazine']==40 and weapon['carbine']['fireTicks']==4,'carbine config')
check(weapon['awm']['magazine']==5 and weapon['awm']['headDamage']==140,'AWM config')
results['weapons']=weapon
textures=list((a/'Resources'/'Textures').glob('*.png'))
check(len(textures)>=30,'PBR converted textures present')
results['textures']={'convertedPngCount':len(textures),'sourceWebPCount':len(list((a/'Art'/'SourceWebP').glob('*.webp'))),'ultraOriginalCount':len(list((a/'Art'/'UltraSourceWebP').glob('*.webp')))}
manifest=json.loads((root/'Packages'/'manifest.json').read_text())
check('com.unity.netcode.gameobjects' in manifest['dependencies'],'NGO package')
check('com.unity.render-pipelines.universal' in manifest['dependencies'],'URP package')
check('com.unity.cloud.gltfast' in manifest['dependencies'],'glTFast package')
check((root/'ProjectSettings'/'ProjectVersion.txt').exists(),'Unity LTS project marker')
# A conservative delimiter check, not a C# compiler.
for p in (a/'Scripts').rglob('*.cs'):
    s=p.read_text()
    count=0
    for c in re.sub(r'//[^\n]*','', re.sub(r'"(?:[^"\\]|\\.)*"', '""',s)):
        if c=='{':count+=1
        if c=='}':count-=1
    check(count==0,f'{p.name} brace balance')
results['cs_files']=len(list((a/'Scripts').rglob('*.cs')))
results['issueCount']=len(issues)
results['issues']=issues
status='PASS' if not issues else 'FAIL'
results['status']=status
(root/'Docs'/'STATIC_TEST_RESULTS.json').write_text(json.dumps(results,indent=2,ensure_ascii=False))
print(f'{status}: {results["cs_files"]} C# files, {len(models)} GLB, {len(textures)} PBR PNG, {sum(len(m["solids"]) for m in maps.values())} solids')
if issues:print('ISSUES',issues)
sys.exit(bool(issues))
