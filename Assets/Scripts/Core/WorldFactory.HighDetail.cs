using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    public sealed partial class WorldFactory
    {
        readonly HashSet<int> detailedSolidIndices=new HashSet<int>();
        void InstallHighDetailMap(int index)
        {
            detailedSolidIndices.Clear();
            var prefab=Resources.Load<GameObject>("Models/Environment/"+Arenas.Id(index)+"-hd");
            if(prefab==null)
            {
                Debug.LogWarning("SALT LINE detailed map models require SALT LINE > Import high-detail map models");
                return;
            }
            var root=Instantiate(prefab,world.transform,false);root.name="Detailed map geometry";
            foreach(var block in root.GetComponentsInChildren<Transform>(true))
            {
                if(!block.name.StartsWith("Block_",StringComparison.Ordinal) ||
                    !int.TryParse(block.name.Substring(6),out int id) || id<0 || id>=Arena.solids.Length)continue;
                var renderers=block.GetComponentsInChildren<Renderer>(true);
                if(renderers.Length==0)continue;
                block.localPosition=Vector3.zero;block.localRotation=Quaternion.identity;block.localScale=Vector3.one;
                var bounds=new Bounds();bool hasBounds=false;
                var levels=new List<Renderer>[] {new List<Renderer>(),new List<Renderer>(),new List<Renderer>()};
                foreach(var renderer in renderers)
                {
                    var meshBounds=renderer.localBounds;
                    for(int corner=0;corner<8;corner++)
                    {
                        Vector3 point=new Vector3((corner&1)==0?meshBounds.min.x:meshBounds.max.x,
                            (corner&2)==0?meshBounds.min.y:meshBounds.max.y,(corner&4)==0?meshBounds.min.z:meshBounds.max.z);
                        point=block.InverseTransformPoint(renderer.transform.TransformPoint(point));
                        if(hasBounds)bounds.Encapsulate(point);else {bounds=new Bounds(point,Vector3.zero);hasBounds=true;}
                    }
                    var slots=renderer.sharedMaterials;
                    for(int slot=0;slot<slots.Length;slot++)
                    {
                        if(slots[slot]==null)throw new InvalidOperationException("Missing detailed map material");
                        string material=slots[slot].name;
                        int prefix=material.IndexOf("SL_",StringComparison.Ordinal);
                        if(prefix<0)throw new InvalidOperationException("Unexpected detailed material: "+material);
                        string style=material.Substring(prefix+3).Split(' ','.')[0];
                        slots[slot]=GetMaterial(style);
                    }
                    renderer.sharedMaterials=slots;
                    renderer.shadowCastingMode=ShadowCastingMode.On;renderer.receiveShadows=true;
                    Transform node=renderer.transform;
                    while(node!=null && node!=block)
                    {
                        if(node.name.StartsWith("LOD",StringComparison.Ordinal) && node.name.Length>3 && node.name[3]>='0'&&node.name[3]<='2')
                        {levels[node.name[3]-'0'].Add(renderer);break;}
                        node=node.parent;
                    }
                }
                if(levels[0].Count==0 || levels[1].Count==0 || levels[2].Count==0)
                    throw new InvalidOperationException("Detailed map requires three LOD levels: "+id);
                if(bounds.size.x<.001f || bounds.size.y<.001f || bounds.size.z<.001f)
                    throw new InvalidOperationException("Detailed map bounds are empty: "+id);
                var source=Arena.solids[id];
                Vector3 scale=new Vector3(source.w/bounds.size.x,source.h/bounds.size.y,source.d/bounds.size.z);
                block.localScale=scale;
                block.localPosition=new Vector3(source.x,source.bottom+source.h*.5f,source.z)-Vector3.Scale(bounds.center,scale);
                var group=block.gameObject.AddComponent<LODGroup>();
                group.SetLODs(new[]{new LOD(.12f,levels[0].ToArray()),new LOD(.045f,levels[1].ToArray()),new LOD(.008f,levels[2].ToArray())});
                group.RecalculateBounds();
                detailedSolidIndices.Add(id);
            }
        }
    }
}
