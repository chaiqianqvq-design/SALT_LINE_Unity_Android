using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    public sealed partial class WorldFactory
    {
        readonly GameObject[] qualityDetails=new GameObject[4];

        void AddQualityDetails()
        {
            for(int tier=3;tier<=6;tier++)
            {
                var group=new GameObject("Surface detail tier "+tier);
                group.transform.SetParent(world.transform,false);
                qualityDetails[tier-3]=group;
                var batches=new Dictionary<string,List<CombineInstance>>();
                var temporary=new List<Mesh>();
                void Detail(Vector3 center,Vector3 size,string style)
                {
                    var mesh=QualityBlockMesh.Build(size,Mathf.Min(size.x,Mathf.Min(size.y,size.z))*.18f,1f);
                    temporary.Add(mesh);
                    if(!batches.TryGetValue(style,out var batch))
                        batches.Add(style,batch=new List<CombineInstance>());
                    batch.Add(new CombineInstance {mesh=mesh,transform=Matrix4x4.Translate(center)});
                }
                foreach(var b in Arena.solids)
                {
                    if(b.h<1.5f || b.w<2f || b.w>Arena.width*.8f || b.d>Arena.depth*.8f)continue;
                    // Small flush details on the two long faces; no new cover or collision.
                    foreach(float face in new[]{-1f,1f})
                    {
                        float z=b.z+face*(b.d*.5f+.006f);
                        if(tier==3)
                        {
                            int count=Mathf.Clamp(Mathf.FloorToInt(b.w/2f),1,8);
                            for(int i=0;i<count;i++)
                            {
                                float x=b.x-b.w*.5f+(i+.5f)*b.w/count;
                                for(int slat=0;slat<4;slat++)
                                    Detail(new Vector3(x,Mathf.Min(b.h*.65f,2.6f)+slat*.055f,z),
                                        new Vector3(.46f,.018f,.016f),"steel");
                            }
                        }
                        else if(tier==4)
                        {
                            for(float x=b.x-b.w*.5f+.15f;x<b.x+b.w*.5f;x+=1.8f)
                                foreach(float y in new[]{.23f,Mathf.Min(b.h-.18f,3.6f)})
                                    Detail(new Vector3(x,y,z),new Vector3(.045f,.045f,.024f),"steel");
                        }
                        else if(tier==5)
                        {
                            // Narrow oxidised runoffs below fasteners, inset into the wall face.
                            int count=Mathf.Clamp(Mathf.FloorToInt(b.w/2.8f),1,5);
                            for(int i=0;i<count;i++)
                            {
                                float length=.15f+(i%3)*.085f;
                                Detail(new Vector3(b.x-b.w*.5f+.25f+i*b.w/count,
                                    Mathf.Min(b.h-.25f,3.5f)-length*.5f,z-face*.004f),
                                    new Vector3(.022f,length,.004f),"rust");
                            }
                        }
                        else
                        {
                            float y=Mathf.Min(b.h-.2f,3.8f);
                            Detail(new Vector3(b.x,y,z),new Vector3(b.w-.15f,.045f,.045f),"graphite"==b.style?"steel":"painted");
                            for(float x=b.x-b.w*.5f+.25f;x<b.x+b.w*.5f;x+=2.5f)
                                Detail(new Vector3(x,y,z+face*.02f),new Vector3(.08f,.10f,.025f),"steel");
                        }
                    }
                }
                foreach(var pair in batches)
                {
                    var mesh=new Mesh {name="Combined surface detail "+tier+" "+pair.Key,indexFormat=IndexFormat.UInt32};
                    mesh.CombineMeshes(pair.Value.ToArray(),true,true);
                    mapMeshes.Add(mesh);
                    var go=new GameObject(pair.Key,typeof(MeshFilter),typeof(MeshRenderer));
                    go.transform.SetParent(group.transform,false);
                    go.GetComponent<MeshFilter>().sharedMesh=mesh;
                    var renderer=go.GetComponent<MeshRenderer>();
                    renderer.sharedMaterial=GetMaterial(pair.Key);
                    renderer.shadowCastingMode=ShadowCastingMode.Off;
                    renderer.receiveShadows=true;
                }
                foreach(var mesh in temporary)Destroy(mesh);
            }
        }

        void ApplyQualityDetails(int tier)
        {
            for(int i=0;i<qualityDetails.Length;i++)
                if(qualityDetails[i]!=null)qualityDetails[i].SetActive(tier>=i+3);
        }
    }
}
