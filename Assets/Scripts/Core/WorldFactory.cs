using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    // All additions here are render-only; authoritative AABBs/spawns come only from the source map JSON.
    // v0.2 High Fidelity: real metre-scale PBR tiling, bevelled silhouettes, steel edge protection,
    // hazard paint, gantry/pipes, warm practicals and local reflection capture.
    public sealed class WorldFactory : MonoBehaviour
    {
        public static WorldFactory Instance { get; private set; }
        public ArenaSpec Arena { get; private set; }
        public int Index { get; private set; } = -1;
        GameObject world;
        readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        void Awake() { Instance=this; }
        public void Build(int index)
        {
            if(Index==index && world!=null)return;
            if(world!=null)Destroy(world);
            Arena=Arenas.Load(index);Index=index;
            world=new GameObject("World_"+Arena.id+"_HighFidelity");
            world.transform.SetParent(transform,false);
            Box("Ground",new Vector3(0,-.25f,0),new Vector3(Arena.width,.5f,Arena.depth),"cobbles",.01f);
            for(int i=0;i<Arena.solids.Length;i++)
            {
                ArenaBlock b=Arena.solids[i];
                string style=MaterialStyle(b.style);
                Box("SourceSolid_"+i,new Vector3(b.x,b.h*.5f,b.z),new Vector3(b.w,b.h,b.d),style,.065f);
                AddArchitecturalDetails(i,b,style);
            }
            for(int i=0;i<Arena.overhead.Length;i++)
            {
                var b=Arena.overhead[i];
                Box("Overhead_"+i,new Vector3(b.x,(b.bottom+b.h)*.5f,b.z),
                    new Vector3(b.w,b.h-b.bottom,b.d),"steel",.045f);
                AddOverheadDetails(b);
            }
            DecorativeProps(index);
            AddDrainageAndRoadMarkings(index);
            AddPracticalLighting();
            AddAmbientReflection();
            RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(.41f,.50f,.60f);
            RenderSettings.ambientEquatorColor=new Color(.24f,.28f,.34f);
            RenderSettings.ambientGroundColor=new Color(.11f,.14f,.18f);
            RenderSettings.fog=true;
            RenderSettings.fogMode=FogMode.ExponentialSquared;
            RenderSettings.fogColor=index==1 ? new Color(.24f,.33f,.41f) : new Color(.32f,.37f,.43f);
            RenderSettings.fogDensity=.0065f;
        }
        string MaterialStyle(string source)
        {
            switch(source)
            {
                case "marine": return "painted";
                case "rust": return "steel";
                case "graphite":case "barrier": return "concrete";
                case "turbine":case "drum": return "steel";
                case "utility":return "painted";
                default:return source;
            }
        }
        GameObject Box(string name,Vector3 position,Vector3 dimensions,string style,float bevel=.028f)
        {
            var g=new GameObject(name);
            g.transform.SetParent(world.transform,false);
            g.transform.localPosition=position;
            var mf=g.AddComponent<MeshFilter>();
            mf.sharedMesh=QualityBlockMesh.Build(dimensions,bevel);
            var renderer=g.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=GetMaterial(style);
            renderer.shadowCastingMode=ShadowCastingMode.On;
            renderer.receiveShadows=true;
            // Deliberately NO Collider: keep source AABB collision/LOS exactly as authored.
            return g;
        }
        Material GetMaterial(string style)
        {
            if(materials.TryGetValue(style,out var m))return m;
            Shader shader=Shader.Find("Universal Render Pipeline/Lit");
            if(shader==null)shader=Shader.Find("Standard");
            Material mat=new Material(shader);mat.name="HiFi_"+style;
            Texture2D baseTex=Resources.Load<Texture2D>("Textures/"+style+"-base");
            Texture2D normal=Resources.Load<Texture2D>("Textures/"+style+"-normal");
            Texture2D metallic=Resources.Load<Texture2D>("Textures/"+style+"-metallic");
            Texture2D ao=Resources.Load<Texture2D>("Textures/"+style+"-ao");
            Texture2D height=Resources.Load<Texture2D>("Textures/"+style+"-height");
            if(baseTex!=null) {mat.SetTexture("_BaseMap",baseTex);mat.SetTexture("_MainTex",baseTex);}
            else mat.SetColor("_BaseColor",new Color(.48f,.51f,.53f));
            if(normal!=null){mat.EnableKeyword("_NORMALMAP");mat.SetTexture("_BumpMap",normal);mat.SetFloat("_BumpScale",1.05f);}
            if(metallic!=null){mat.EnableKeyword("_METALLICSPECGLOSSMAP");mat.SetTexture("_MetallicGlossMap",metallic);}
            if(ao!=null){mat.EnableKeyword("_OCCLUSIONMAP");mat.SetTexture("_OcclusionMap",ao);mat.SetFloat("_OcclusionStrength",1f);}
            if(height!=null){mat.EnableKeyword("_PARALLAXMAP");mat.SetTexture("_ParallaxMap",height);mat.SetFloat("_Parallax",style=="brick"?.014f:.009f);}
            mat.SetFloat("_Metallic",style=="steel"?.95f:style=="hazard"?.55f:.06f);
            mat.SetFloat("_Smoothness",1f); // Authored ORM smoothness is stored in MetallicSmoothness alpha.
            mat.enableInstancing=true;
            materials.Add(style,mat);return mat;
        }
        void AddArchitecturalDetails(int i,ArenaBlock b,string style)
        {
            // Keep all surface detail visually flush and noncollidable so game rules are unchanged.
            bool boundary=b.w>.8f*Arena.width || b.d>.8f*Arena.depth || (b.h>10f && b.w<2f);
            if(boundary)
            {
                // Wall joint channels, roof cap, painted hazard strips near the base.
                if(b.w>10f && b.d<2.4f)
                {
                    for(float x=-b.w*.5f+4f;x<b.w*.5f-1f;x+=5.5f)
                        Box("WallJointZ_"+i,new Vector3(b.x+x,b.h*.50f,b.z+Mathf.Sign(b.z)*b.d*.5f),
                            new Vector3(.045f,b.h-.3f,.05f),"steel",.01f);
                }
                else if(b.d>10f && b.w<2.4f)
                {
                    for(float z=-b.d*.5f+4f;z<b.d*.5f-1f;z+=5.5f)
                        Box("WallJointX_"+i,new Vector3(b.x+Mathf.Sign(b.x)*b.w*.5f,b.h*.5f,b.z+z),
                            new Vector3(.05f,b.h-.3f,.045f),"steel",.01f);
                }
                return;
            }
            if(b.h>=2.5f && b.w>=2f && b.d>=2f)
            {
                // Copper/steel flashing: bevel-edge catches sun and specular reflection.
                Box("RoofCap_"+i,new Vector3(b.x,b.h+.045f,b.z),new Vector3(b.w+.11f,.09f,b.d+.11f),"steel",.035f);
                float top=Mathf.Min(b.h*.62f,3.3f);
                Box("FrontSill_"+i,new Vector3(b.x,top,b.z+b.d*.5f+.025f),
                    new Vector3(Mathf.Min(b.w,8f),.09f,.07f),"steel",.018f);
                if(b.w>6f)
                {
                    int seams=Mathf.Clamp(Mathf.FloorToInt(b.w/3.4f),1,5);
                    for(int s=1;s<=seams;s++)
                    {
                        float x=b.x-b.w*.5f+s*b.w/(seams+1);
                        Box("WallRib_"+i+"_"+s,new Vector3(x,top*.56f,b.z+b.d*.5f+.023f),
                            new Vector3(.065f,top*.95f,.055f),"steel",.012f);
                    }
                }
            }
            else if(b.h>=.8f && b.h<2.5f && b.w<8f && b.d<10f)
            {
                // Reinforced cover silhouette; the underlying bullet collision still uses source AABB.
                Box("CoverEdge_"+i,new Vector3(b.x,b.h+.027f,b.z),
                    new Vector3(b.w+.06f,.055f,b.d+.06f),"steel",.015f);
                Box("WarningBand_"+i,new Vector3(b.x,Mathf.Min(.26f,b.h*.38f),b.z+b.d*.5f+.023f),
                    new Vector3(b.w*.83f,.17f,.046f),"hazard",.008f);
            }
        }
        void AddOverheadDetails(ArenaBlock b)
        {
            // Metal gantry has repeated load bearing-looking webs, visual only.
            bool alongX=b.w>b.d;
            float length=alongX?b.w:b.d;
            int count=Mathf.Clamp(Mathf.FloorToInt(length/2.8f),2,11);
            for(int i=0;i<=count;i++)
            {
                float offset=(i/(float)count-.5f)*length;
                var pos=new Vector3(b.x+(alongX?offset:0),b.bottom+.12f,b.z+(alongX?0:offset));
                Box("GantryBracket_"+i,pos,
                    alongX?new Vector3(.09f,.33f,b.d+.16f):new Vector3(b.w+.16f,.33f,.09f),
                    "painted",.025f);
            }
            Vector3 a= new Vector3(b.x-(alongX?length*.48f:0),b.h+.24f,b.z-(alongX?0:length*.48f));
            Vector3 c= new Vector3(b.x+(alongX?length*.48f:0),b.h+.24f,b.z+(alongX?0:length*.48f));
            Pipe("GantryConduit",a,c,.07f,"steel");
        }
        void Pipe(string name,Vector3 from,Vector3 to,float radius,string material)
        {
            GameObject go=GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name=name;go.transform.SetParent(world.transform,false);
            Vector3 delta=to-from;
            go.transform.localPosition=(from+to)*.5f;
            go.transform.localRotation=Quaternion.FromToRotation(Vector3.up,delta.normalized);
            go.transform.localScale=new Vector3(radius*2f,delta.magnitude*.5f,radius*2f);
            go.GetComponent<MeshRenderer>().sharedMaterial=GetMaterial(material);
            Destroy(go.GetComponent<Collider>());
        }
        void AddDrainageAndRoadMarkings(int index)
        {
            // Sunken-looking plated drain markers: 100% noncollidable decoration above existing ground.
            int count=index==1?10:8;
            for(int i=0;i<count;i++)
            {
                float z=-Arena.depth*.41f+i*Arena.depth*.82f/(count-1);
                float x=index==1?-Arena.width*.37f:Arena.width*.36f;
                Box("DrainPlate_"+i,new Vector3(x,.012f,z),new Vector3(.85f,.025f,.36f),"deck",.008f);
                if(i%2==0)Box("WarningStripe_"+i,new Vector3(x+1.1f,.012f,z),
                    new Vector3(.65f,.025f,.18f),"hazard",.008f);
            }
        }
        void AddPracticalLighting()
        {
            for(int i=0;i<8;i++)
            {
                bool side=i<4;
                float t=((i%4)+.5f)/4f-.5f;
                float x=side?(i%2==0?-(Arena.width*.5f-.75f):(Arena.width*.5f-.75f)):t*Arena.width*1.55f;
                float z=side?t*Arena.depth*1.5f:(i%2==0?-(Arena.depth*.5f-.75f):(Arena.depth*.5f-.75f));
                x=Mathf.Clamp(x,-Arena.width*.5f+.55f,Arena.width*.5f-.55f);
                z=Mathf.Clamp(z,-Arena.depth*.5f+.55f,Arena.depth*.5f-.55f);
                float y=4.65f;
                Box("CagedLightHousing_"+i,new Vector3(x,y,z),new Vector3(.45f,.21f,.45f),"steel",.035f);
                var go=new GameObject("WarmIndustrialPractical_"+i);
                go.transform.SetParent(world.transform,false);go.transform.localPosition=new Vector3(x,y-.2f,z);
                Light lamp=go.AddComponent<Light>();
                lamp.type=LightType.Point;lamp.color=new Color(1f,.73f,.43f);
                lamp.range=13f;lamp.intensity=2.2f;
                lamp.shadows=(i==0||i==5)?LightShadows.Soft:LightShadows.None;
                lamp.shadowStrength=.52f;
            }
        }
        void AddAmbientReflection()
        {
            var go=new GameObject("LocalRealtimeReflection_OnceOnAwake");
            go.transform.SetParent(world.transform,false);
            go.transform.localPosition=new Vector3(0,3.0f,0);
            ReflectionProbe p=go.AddComponent<ReflectionProbe>();
            p.mode=UnityEngine.Rendering.ReflectionProbeMode.Realtime;
            p.refreshMode=UnityEngine.Rendering.ReflectionProbeRefreshMode.OnAwake;
            p.timeSlicingMode=UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
            p.resolution=256;
            p.size=new Vector3(Arena.width,13f,Arena.depth);
            p.intensity=.8f;
        }
        void Place(string name,Vector3 pos,Vector3 scale,float yaw)
        {
            GameObject model=Resources.Load<GameObject>("Models/"+name);
            if(model==null){Debug.LogWarning("GLB prefab not yet imported: "+name);return;}
            var go=Instantiate(model,world.transform);go.name="SourceGLB_"+name;
            go.transform.localPosition=pos;
            go.transform.localRotation=Quaternion.Euler(0,yaw,0);
            go.transform.localScale=scale;
            foreach(Collider c in go.GetComponentsInChildren<Collider>())Destroy(c);
        }
        void DecorativeProps(int index)
        {
            if(index==1)
            {
                Place("pump-module",new Vector3(0,0,0),Vector3.one,0);
                Place("surge-gate",new Vector3(-16.15f,0,25.15f),Vector3.one,0);
                Place("surge-gate",new Vector3(10.35f,0,-25.15f),Vector3.one,180);
                Place("exchanger",new Vector3(11.5f,0,-7.8f),Vector3.one,90);
                Place("control-station",new Vector3(-11.5f,0,7.8f),Vector3.one,0);
            }
            else
            {
                Place("junction-wagon",new Vector3(16.2f,0,-4.25f),Vector3.one,90);
                Place("control-station",new Vector3(-.5f,0,-12.3f),Vector3.one,0);
            }
            Place("old_military_crate",new Vector3(5f,0,5f),Vector3.one,30);
            Place("barrel_03",new Vector3(-5f,0,-5f),Vector3.one,0);
            Place("portable_searchlight",new Vector3(Arena.width*.29f,0,Arena.depth*.28f),Vector3.one,45);
            Place("industrial_caged_sconce",new Vector3(-Arena.width*.42f,4.8f,0),Vector3.one,90);
        }
    }
}
