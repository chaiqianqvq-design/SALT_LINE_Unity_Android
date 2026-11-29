#!/usr/bin/env python3
"""Asset-space regression check; does not replace a Unity/Android render test."""
import json,struct
from pathlib import Path
import numpy as np
ROOT=Path(__file__).resolve().parents[1]

def quat(q):
 x,y,z,w=np.asarray(q)/np.linalg.norm(q)
 return np.array([[1-2*(y*y+z*z),2*(x*y-z*w),2*(x*z+y*w)],
 [2*(x*y+z*w),1-2*(x*x+z*z),2*(y*z-x*w)],
 [2*(x*z-y*w),2*(y*z+x*w),1-2*(x*x+y*y)]])
def load(name):
 raw=(ROOT/'Assets/Resources/Models/Loadout'/f'{name}.glb').read_bytes()
 size=struct.unpack_from('<I',raw,12)[0];doc=json.loads(raw[20:20+size]);binary=raw[28+size:]
 def access(i):
  a=doc['accessors'][i];v=doc['bufferViews'][a['bufferView']];n={'VEC3':3,'VEC4':4,'MAT4':16,'SCALAR':1}[a['type']]
  dtype=np.dtype({5126:'<f4',5123:'<u2',5121:'u1',5125:'<u4'}[a['componentType']])
  return np.ndarray((a['count'],n),dtype=dtype,buffer=binary,offset=v.get('byteOffset',0)+a.get('byteOffset',0),strides=(v.get('byteStride',n*dtype.itemsize),dtype.itemsize)).copy()
 world={}
 def walk(i,parent):
  node=doc['nodes'][i];m=np.array(node['matrix']).reshape(4,4).T if 'matrix' in node else np.eye(4)
  if 'rotation'in node:m[:3,:3]=quat(node['rotation'])
  if 'scale'in node:m[:3,:3]=m[:3,:3]@np.diag(node['scale'])
  if 'translation'in node:m[:3,3]=node['translation']
  world[i]=parent@m
  for child in node.get('children',[]):walk(child,world[i])
 for node in doc['scenes'][doc.get('scene',0)]['nodes']:walk(node,np.eye(4))
 return doc,access,world

for name,rear,front,scale,relief in [
 ('ak47-vulcan',(0,.1125,.235),(0,.114,.620),.78,.14),
 ('m4a1-printstream',(0,.205,.029),(0,.197,.452),.78,.12),
 ('deagle-printstream',(.001,.115,-.020),(.001,.1145,.215),.82,.27),
 ('ak47-vulcan',(0,.1125,.235),(0,.114,.620),.78*.72,.14),
 ('m4a1-printstream',(0,.205,.029),(0,.197,.452),.78*.72,.12)]:
 d,a,w=load(name);skin=d['skins'][0]
 # Ray/triangle check across every material primitive: the aim line must clear actual receiver metal.
 r0,f0=np.array(rear),np.array(front);axis=f0-r0;distance=np.linalg.norm(axis);axis/=distance
 origin=r0-axis*.035/scale
 for primitive in d['meshes'][0]['primitives']:
  vertices=a(primitive['attributes']['POSITION'])
  tri=vertices[a(primitive['indices']).astype(int).ravel().reshape(-1,3)]
  e1,e2=tri[:,1]-tri[:,0],tri[:,2]-tri[:,0];h=np.cross(axis,e2)
  det=np.einsum('ij,ij->i',e1,h);valid=abs(det)>1e-9
  inv=np.zeros_like(det);inv[valid]=1/det[valid];delta=origin-tri[:,0]
  u=inv*np.einsum('ij,ij->i',delta,h);q=np.cross(delta,e1)
  v=inv*(q@axis);t=inv*np.einsum('ij,ij->i',e2,q)
  blocked=valid&(u>=0)&(v>=0)&(u+v<=1)&(t>0)&(t<distance+.035/scale)
  assert not blocked.any(),(name,'receiver blocks sight line',t[blocked].min())
 index=next(i for i,j in enumerate(skin['joints']) if d['nodes'][j]['name']=='weapon_offset')
 bind=a(skin['inverseBindMatrices'])[index].reshape(4,4).T
 # Runtime applies glTFast X reflection, model Y180, model scale, then holder ADS rotation.
 conversion=np.diag([-1.,1.,-1.,1.])@np.diag([-1.,1.,1.,1.])
 m=conversion@w[skin['joints'][index]]@bind;m[:3,:]*=scale
 def point(p):return (m@np.r_[p,1])[:3]
 r,f=point(rear),point(front);direction=(f-r)/np.linalg.norm(f-r)
 v=np.cross(direction,[0,0,1]);c=direction[2]
 skew=np.array([[0,-v[2],v[1]],[v[2],0,-v[0]],[-v[1],v[0],0]])
 rotation=np.eye(3)+skew+skew@skew/(1+c)
 shift=np.array([0,0,relief])-rotation@r
 rr,ff=rotation@r+shift,rotation@f+shift
 vertices=a(d['meshes'][0]['primitives'][0]['attributes']['POSITION'])
 stock=vertices[vertices[:,2]<vertices[:,2].min()+.025]
 stock_depth=max((rotation@point(p)+shift)[2] for p in stock)
 assert np.linalg.norm(rr[:2])<1e-7 and np.linalg.norm(ff[:2])<1e-7
 assert ff[2]>rr[2]>0 and (name=="deagle-printstream" or stock_depth<.04),(name,rr,ff,stock_depth)
 print(f'{name}: rear={rr[2]:.3f}m front={ff[2]:.3f}m stock max={stock_depth:.3f}m; sights face away from eye')

for actor in ['ct-sas','t-phoenix']:
 d,a,_=load(actor)
 for clip in d['animations']:
  if clip['name'] not in ['rifle_shoot','pistol_shoot']:continue
  pelvis=next(c for c in clip['channels'] if d['nodes'][c['target']['node']]['name']=='pelvis' and c['target']['path']=='translation')
  values=a(clip['samplers'][pelvis['sampler']]['output'])
  assert abs(values).max()<.001
 print(actor+': verified additive shoot data; pelvis must be excluded from firing overlay')
print('PASS: 5 sight/stock configurations across 3 weapons and 4 preserved character clips')
