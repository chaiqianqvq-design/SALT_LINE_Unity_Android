using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    public sealed partial class WorldFactory
    {
        readonly Dictionary<string,List<CombineInstance>> tidalParts=
            new Dictionary<string,List<CombineInstance>>();

        bool IsTidalWindowWall(ArenaBlock block) =>
            block.d>Arena.depth && block.w<1f && Mathf.Abs(block.x)>=Arena.width*.5f;

        void AddTidalWindowWall(ArenaBlock wall)
        {
            // Window openings sit above the playable height. The authored boundary is still
            // used for movement and network visibility on the playable floor.
            const float sill=7.05f, lintel=10.76f;
            float half=wall.d*.5f;
            float inward=wall.x-Mathf.Sign(wall.x)*(wall.w*.5f+.03f);
            AddHallPart("concrete",new Vector3(wall.x,sill*.5f,wall.z),
                new Vector3(wall.w,sill,wall.d),.04f);
            AddHallPart("concrete",new Vector3(wall.x,(lintel+wall.h)*.5f,wall.z),
                new Vector3(wall.w,wall.h-lintel,wall.d),.037f);
            AddHallPart("steel",new Vector3(inward,sill,wall.z),
                new Vector3(.25f,.16f,wall.d),.015f);
            AddHallPart("steel",new Vector3(inward,lintel,wall.z),
                new Vector3(.18f,.12f,wall.d),.012f);
            for(int i=-3;i<=3;i++)
            {
                float pier=wall.z+i*7.4f;
                AddHallPart("concrete",new Vector3(wall.x,(sill+lintel)*.5f,pier),
                    new Vector3(wall.w,lintel-sill,1.03f),.035f);
            }
            for(float z=-half+.45f;z<half;z+=1.47f)
                AddHallPart("steel",new Vector3(inward,(sill+lintel)*.5f,wall.z+z),
                    new Vector3(.10f,lintel-sill,.066f),.008f);
            AddHallPart("steel",new Vector3(inward,8.78f,wall.z),
                new Vector3(.11f,.075f,wall.d),.008f);
        }

        void AddTidalPumpAssembly(ArenaBlock footprint)
        {
            // Two copies of the authored pump fit within the original 8.5 x 6 m cover
            // footprint. A solid equipment housing fills the center between them.
            const float baseHeight=.72f;
            Vector3 center=new Vector3(footprint.x,0,footprint.z);
            AddHallPart("concrete",center+Vector3.up*(baseHeight*.5f),
                new Vector3(footprint.w,baseHeight,footprint.d),.055f);
            AddHallPart("painted",center+new Vector3(-2.72f,(baseHeight+footprint.h)*.5f,0),
                new Vector3(2.58f,footprint.h-baseHeight,footprint.d-.16f),.07f);
            foreach(float side in new[]{-1f,1f})
            {
                Place("pump-module",center+new Vector3(0,baseHeight,side*1.43f),
                    new Vector3(.56f,1.01f,.88f),90f);
                AddHallPart("hazard",center+new Vector3(.87f,.49f,side*(footprint.d*.5f+.008f)),
                    new Vector3(3.85f,.19f,.019f),.003f);
                AddHallPart("steel",center+new Vector3(3.7f,.75f,side*1.43f),
                    new Vector3(.18f,.08f,1.7f),.014f);
            }
        }

        void AddTidalCatwalkRails(ArenaBlock deck)
        {
            float railSpan=deck.w-.16f;
            for(int side=-1;side<=1;side+=2)
            {
                float z=deck.z+side*(deck.d*.5f-.06f);
                AddHallPart("steel",new Vector3(deck.x,deck.h+1.03f,z),
                    new Vector3(railSpan,.065f,.065f),.012f);
                AddHallPart("steel",new Vector3(deck.x,deck.h+.56f,z),
                    new Vector3(railSpan,.043f,.047f),.008f);
                int count=Mathf.CeilToInt(railSpan/2.55f);
                for(int i=0;i<=count;i++)
                {
                    float x=deck.x+railSpan*(i/(float)count-.5f);
                    AddHallPart("steel",new Vector3(x,deck.h+.52f,z),
                        new Vector3(.052f,1.04f,.052f),.008f);
                }
            }
        }

        void AddTidalInterior()
        {
            AddHallPart("concrete",new Vector3(0,11.78f,0),
                new Vector3(Arena.width+.8f,.36f,Arena.depth+.8f),.035f);
            for(int i=-3;i<=3;i++)
                AddHallPart("steel",new Vector3(0,11.17f,i*7.4f),
                    new Vector3(Arena.width,.64f,.44f),.036f);

            // Flush drain between the pump foundation and the eastern lane.
            const float channelX=6.12f, channelLength=22.4f;
            AddHallPart("steel",new Vector3(channelX,.005f,0),
                new Vector3(.24f,.010f,channelLength),.001f);
            foreach(float side in new[]{-1f,1f})
                AddHallPart("steel",new Vector3(channelX+side*.102f,.017f,0),
                    new Vector3(.032f,.012f,channelLength),.001f);
            for(int i=0;i<48;i++)
            {
                float z=(i/47f-.5f)*(channelLength-.13f);
                AddHallPart("steel",new Vector3(channelX,.021f,z),new Vector3(.21f,.012f,.075f),.001f);
            }
            Place("Tidal/tidal-works",Vector3.zero,Vector3.one,0f);
            FlushHallParts();
            AddTidalWetPatches();
        }

        void AddHallPart(string style,Vector3 center,Vector3 size,float bevel)
        {
            if(!tidalParts.TryGetValue(style,out var batch))
            {
                batch=new List<CombineInstance>();
                tidalParts.Add(style,batch);
            }
            batch.Add(new CombineInstance
            {
                mesh=QualityBlockMesh.Build(size,bevel),
                transform=Matrix4x4.Translate(center)
            });
        }

        void FlushHallParts()
        {
            // One renderer per material for the fixed hall details.
            foreach(var entry in tidalParts)
            {
                var mesh=new Mesh {name="TidalHall_"+entry.Key};
                mesh.CombineMeshes(entry.Value.ToArray(),true,true);
                AddHallRenderer(mesh,entry.Key,true);
                foreach(var piece in entry.Value)Destroy(piece.mesh);
            }
            tidalParts.Clear();
        }

        void AddTidalWetPatches()
        {
            var positions=new[]
            {
                new Vector2(-8.2f,-10.5f),new Vector2(5.4f,-8.2f),
                new Vector2(6.8f,-3.5f),new Vector2(6.8f,2.4f),
                new Vector2(5.6f,7.1f),new Vector2(12.6f,12.3f),
                new Vector2(25.7f,-6.2f),new Vector2(-25.8f,4.7f)
            };
            var vertices=new List<Vector3>(positions.Length*4);
            var normals=new List<Vector3>(positions.Length*4);
            var uv=new List<Vector2>(positions.Length*4);
            var indices=new List<int>(positions.Length*6);
            var corners=new[]{new Vector2(0,0),new Vector2(0,1),new Vector2(1,1),new Vector2(1,0)};
            for(int i=0;i<positions.Length;i++)
            {
                int first=vertices.Count;
                float width=i%3==0?1.68f:1.12f;
                float depth=i%2==0?2.61f:1.72f;
                foreach(var corner in corners)
                {
                    vertices.Add(new Vector3(positions[i].x+(corner.x-.5f)*width,.004f+i*.00014f,
                        positions[i].y+(corner.y-.5f)*depth));
                    normals.Add(Vector3.up);
                    uv.Add(corners[(uv.Count+i)%4]);
                }
                indices.Add(first);indices.Add(first+1);indices.Add(first+2);
                indices.Add(first);indices.Add(first+2);indices.Add(first+3);
            }
            var mesh=new Mesh {name="TidalWetPatches"};
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetTriangles(indices,0);
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            AddHallRenderer(mesh,"WetFloor",false);
        }

        void AddHallRenderer(Mesh mesh,string style,bool castsShadows)
        {
            mapMeshes.Add(mesh);
            var go=new GameObject(mesh.name);
            go.transform.SetParent(world.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=GetMaterial(style);
            renderer.shadowCastingMode=castsShadows?ShadowCastingMode.On:ShadowCastingMode.Off;
            renderer.receiveShadows=true;
        }
    }
}
