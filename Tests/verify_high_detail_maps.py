#!/usr/bin/env python3
"""Validate the shipped meshes, LOD hierarchy, normals, tangents and map coverage."""
import gzip
import hashlib
import json
import struct
from pathlib import Path
import numpy as np

ROOT=Path(__file__).resolve().parents[1]
manifest=json.loads((ROOT/'Assets/Art/HighDetailMaps/manifest.json').read_text())
assert manifest['version']==1
assert {m['map'] for m in manifest['maps']}=={'junction','tidal','dry-channel','relay-yard'}
for record in manifest['maps']:
    packed=(ROOT/record['source']).read_bytes()
    data=gzip.decompress(packed)
    assert len(packed)==record['compressedBytes']
    assert len(data)==record['bytes'] and hashlib.sha256(data).hexdigest()==record['sha256']
    magic,version,length=struct.unpack_from('<III',data)
    assert magic==0x46546c67 and version==2 and length==len(data)
    json_size,json_type=struct.unpack_from('<II',data,12)
    assert json_type==0x4e4f534a
    doc=json.loads(data[20:20+json_size])
    binary_offset=28+json_size
    binary=data[binary_offset:]
    def accessor(index):
        a=doc['accessors'][index];view=doc['bufferViews'][a['bufferView']]
        types={5126:'<f4',5125:'<u4',5123:'<u2',5121:'u1'}
        components={'SCALAR':1,'VEC2':2,'VEC3':3,'VEC4':4}[a['type']]
        dtype=np.dtype(types[a['componentType']]);start=view.get('byteOffset',0)+a.get('byteOffset',0)
        stride=view.get('byteStride',components*dtype.itemsize)
        return np.ndarray((a['count'],components),dtype=dtype,buffer=binary,offset=start,strides=(stride,dtype.itemsize))
    triangles=[]
    for mesh in doc['meshes']:
        count=0
        for primitive in mesh['primitives']:
            attributes=primitive['attributes']
            assert {'POSITION','NORMAL','TEXCOORD_0','TANGENT'}<=attributes.keys()
            position=accessor(attributes['POSITION']);normals=accessor(attributes['NORMAL'])
            tangent=accessor(attributes['TANGENT']);uv=accessor(attributes['TEXCOORD_0'])
            assert all(np.isfinite(values).all() for values in [position,normals,tangent,uv])
            assert np.max(np.abs(np.linalg.norm(normals,axis=1)-1))<.002
            assert np.max(np.abs(np.linalg.norm(tangent[:,:3],axis=1)-1))<.002
            assert np.max(np.abs(np.sum(normals*tangent[:,:3],axis=1)))<.005
            indices=accessor(primitive['indices']).reshape(-1,3)
            assert indices.max()<len(position)
            p=position[indices];cross=np.cross(p[:,1]-p[:,0],p[:,2]-p[:,0])
            areas=np.linalg.norm(cross,axis=1)
            assert np.min(areas)>1e-11,record['map']+' degenerate triangle'
            alignment=np.sum(cross*np.mean(normals[indices],axis=1),axis=1)
            assert np.min(alignment)>0,record['map']+' reversed surface'
            count+=len(indices)
        triangles.append(count)
    arena=json.loads((ROOT/'Assets/Resources/Maps'/(record['map']+'.json')).read_text())
    expected={block['block']:block for block in record['blocks']}
    totals=[0,0,0];found=set()
    for node in doc['nodes']:
        if not node.get('name','').startswith('Block_'):continue
        index=int(node['name'][6:]);assert index in expected and index not in found;found.add(index)
        source=arena['solids'][index]
        np.testing.assert_allclose(node.get('translation',[0,0,0]),[source['x'],source.get('bottom',0),source['z']],atol=1e-4)
        counts=[0,0,0]
        for child_id in node['children']:
            child=doc['nodes'][child_id];level=int(child['name'][3]);counts[level]+=triangles[child['mesh']]
        assert counts==expected[index]['lodTriangles']
        assert counts[0]>counts[1]>counts[2]>0
        for level in range(3):totals[level]+=counts[level]
    required=set(range(len(arena['solids'])))
    if record['map']=='tidal':
        required={i for i in required if not(arena['solids'][i]['d']>arena['depth'] and arena['solids'][i]['w']<1)}
    assert found==required and totals==record['totals']
    print(f"PASS {record['map']}: {len(found)} model units, LOD triangles {totals}, valid normals and tangents")
