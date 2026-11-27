using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    public sealed partial class WorldFactory
    {
        // Render mesh only. Keep the original walkable height, collision and cover rules.
        void AddSandSurface(float metresPerTile)
        {
            const float targetSpacing=.31f;
            int columns=Mathf.CeilToInt(Arena.width/targetSpacing);
            int rows=Mathf.CeilToInt(Arena.depth/targetSpacing);
            int stride=columns+1;
            var vertices=new Vector3[stride*(rows+1)];
            var texCoords=new Vector2[vertices.Length];
            var triangles=new int[columns*rows*6];

            for(int row=0;row<=rows;row++)
            {
                float z=(row/(float)rows-.5f)*Arena.depth;
                for(int col=0;col<=columns;col++)
                {
                    float x=(col/(float)columns-.5f)*Arena.width;
                    float y=SandSurfaceHeight(x,z);
                    int i=row*stride+col;
                    vertices[i]=new Vector3(x,y,z);
                    float warp=Mathf.PerlinNoise(x*.19f+108f,z*.19f+53f)-.5f;
                    texCoords[i]=new Vector2(x+.34f*warp,z-.27f*warp)/metresPerTile;
                }
            }

            int next=0;
            for(int row=0;row<rows;row++)
                for(int col=0;col<columns;col++)
                {
                    int i=row*stride+col;
                    triangles[next++]=i;
                    triangles[next++]=i+stride;
                    triangles[next++]=i+1;
                    triangles[next++]=i+1;
                    triangles[next++]=i+stride;
                    triangles[next++]=i+stride+1;
                }

            var sand=new Mesh{name="DryChannel Wind-Worked Sand"};
            if(vertices.Length>65535)sand.indexFormat=IndexFormat.UInt32;
            sand.vertices=vertices;
            sand.uv=texCoords;
            sand.triangles=triangles;
            sand.RecalculateNormals();
            sand.RecalculateTangents();
            sand.RecalculateBounds();
            mapMeshes.Add(sand);

            var surface=new GameObject("Sand drifts and tracks");
            surface.transform.SetParent(world.transform,false);
            surface.AddComponent<MeshFilter>().sharedMesh=sand;
            var renderer=surface.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=GetMaterial("sand");
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=true;
        }

        float SandSurfaceHeight(float x,float z)
        {
            float broad=Mathf.PerlinNoise(x*.16f+41.2f,z*.14f+15f)-.5f;
            float broken=Mathf.PerlinNoise(x*.53f+17f,z*.47f+71.6f);
            float phase=(x*.58f+z*.81f)*9.3f+broad*3.4f;
            float ripples=Mathf.Sin(phase)*Mathf.Lerp(.002f,.0065f,broken);
            float drift=0;
            foreach(var block in Arena.solids)
            {
                float dx=Mathf.Max(0f,Mathf.Abs(x-block.x)-block.w*.5f);
                float dz=Mathf.Max(0f,Mathf.Abs(z-block.z)-block.d*.5f);
                if(dx>.85f || dz>.85f)continue;
                float distance=Mathf.Sqrt(dx*dx+dz*dz);
                drift=Mathf.Max(drift,1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,.85f,distance)));
            }

            float center=.9f*Mathf.Sin(z*.085f)-.46f;
            float wheel=Mathf.Abs(Mathf.Abs(x-center)-.66f);
            float track=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.10f,.32f,wheel));
            float trackLength=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(-25f,-17f,z))*
                (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(7f,17f,z)));
            float paving=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,.45f,
                Mathf.Max(Mathf.Abs(x+20.9f)-3.6f,Mathf.Abs(z+8.1f)-3.9f)));
            float apron=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,.45f,
                Mathf.Max(Mathf.Abs(x-18.2f)-3.05f,Mathf.Abs(z-7.9f)-2.9f)));
            float curbDistance=Mathf.Min(Mathf.Abs(Mathf.Abs(x)-3.52f),Mathf.Abs(Mathf.Abs(x)-3.63f));
            float curb=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.075f,.25f,curbDistance));
            float height=-.014f+.033f*broad+ripples+.042f*drift*(.55f+.45f*broken)
                         -.016f*track*trackLength;
            return Mathf.Lerp(height,-.017f,Mathf.Max(curb,Mathf.Max(paving,apron)));
        }
    }
}
