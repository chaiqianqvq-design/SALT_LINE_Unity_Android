#!/usr/bin/env python3
"""Check supplied grip markers and authored holding poses; does not execute Unity."""
from pathlib import Path
import runpy
import numpy as np

helpers=runpy.run_path(str(Path(__file__).with_name('verify_combat_geometry.py')))
load,quat=helpers['load'],helpers['quat']
for model in ('ct-sas','t-phoenix'):
    doc,read,_=load(model)
    for stance in ('rifle','pistol'):
        anim=next(a for a in doc['animations'] if a['name']==stance+'_idle')
        pose={}
        for channel in anim['channels']:
            target=channel['target']
            pose[target['node'],target['path']]=read(anim['samplers'][channel['sampler']]['output'])[0]
        hands={}
        def walk(index,parent):
            node=doc['nodes'][index]
            m=np.eye(4)
            m[:3,:3]=quat(pose.get((index,'rotation'),node.get('rotation',[0,0,0,1])))
            m[:3,3]=pose.get((index,'translation'),node.get('translation',[0,0,0]))
            world=parent@m
            if node.get('name') in ('hand_L','hand_R'):hands[node['name']]=world[:3,3]
            for child in node.get('children',[]):walk(child,world)
        for root in doc['scenes'][doc.get('scene',0)]['nodes']:walk(root,np.eye(4))
        assert set(hands)=={'hand_L','hand_R'}
        if stance=='rifle':
            support=hands['hand_L']-hands['hand_R']
            assert .15<np.linalg.norm(support)<.6,(model,support)
            assert support[2]>.1,(model,'support hand is behind trigger hand')
        print(model,stance,'holding anchors verified')
for model in ('ak47-vulcan','m4a1-printstream','awp-dragon-lore','deagle-printstream'):
    doc,_,_=load(model)
    assert sum(n.get('name')=='ag1_hand_r' for n in doc['nodes'])==1,model
print('PASS: 4 character holding poses and 4 unique firearm grip markers; Unity visual validation pending')
