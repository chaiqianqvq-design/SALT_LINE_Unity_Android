using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    // All additions here are render-only; authoritative AABBs/spawns come only from the source map JSON.
    // v0.2 High Fidelity: real metre-scale PBR tiling, bevelled silhouettes, steel edge protection,
    // hazard paint, gantry/pipes, warm practicals and local reflection capture.
    public sealed partial class WorldFactory : MonoBehaviour
    {
        public static WorldFactory Instance { get; private set; }
        public ArenaSpec Arena { get; private set; }
        public int Index { get; private set; } = -1;
        GameObject world;
        Material arenaSky,originalSky;
        void UpdateSky(Light sun)
        {
            if(arenaSky==null)
            {
                var shader=Resources.Load<Shader>("Shaders/ArenaSky");
                if(shader==null)return;
                originalSky=RenderSettings.skybox;
                arenaSky=new Material(shader){name="Arena daylight"};
                arenaSky.SetTexture("_Clouds",Resources.Load<Texture2D>("Textures/arena-clouds"));
            }
            arenaSky.SetVector("_SolarDirection",-sun.transform.forward);
            arenaSky.SetFloat("_Cover",Index==2?.66f:Index==1?.43f:.53f);
            arenaSky.SetColor("_Horizon",Index==2?new Color(.85f,.76f,.62f):new Color(.69f,.76f,.82f));
            RenderSettings.skybox=arenaSky;
        }
        readonly Light[] practicals=new Light[8];
        readonly List<Mesh> mapMeshes=new List<Mesh>();
        ReflectionProbe localReflection;
        GameObject detailReflections;
        int reflectionTier=-1;
        readonly Dictionary<string,Material> materials=new Dictionary<string,Material>();
        void AddBombSiteMarkings()
        {
            if(Arena.bombSites==null)return;
            for(int i=0;i<Arena.bombSites.Length;i++)
            {
                var site=Arena.bombSites[i];
                for(int edge=0;edge<4;edge++)
                {
                    bool horizontal=edge<2;
                    var offset=horizontal?new Vector3(0,.015f,edge==0?-2.8f:2.8f):new Vector3(edge==2?-2.8f:2.8f,.015f,0);
                    Box("PlantZone_"+i,site+offset,horizontal?new Vector3(5.8f,.025f,.12f):new Vector3(.12f,.025f,5.8f),"painted",0f);
                }
                var sign=new GameObject(i==0?"Site A":"Site B");
                sign.transform.SetParent(world.transform,false);sign.transform.position=site+Vector3.up*.04f;
                sign.transform.rotation=Quaternion.Euler(90,0,0);
                var text=sign.AddComponent<TextMesh>();text.text=i==0?"A":"B";
                text.anchor=TextAnchor.MiddleCenter;text.alignment=TextAlignment.Center;
                text.fontSize=80;text.characterSize=.14f;text.color=new Color(1f,.65f,.2f);
            }
        }
        void Awake() { Instance=this; }
        public void Build(int index)
        {
            if(Index==index && world!=null)return;
            if(world!=null)
            {
                world.SetActive(false);
                Destroy(world);
                ReleaseMapMeshes();
            }
            Array.Clear(practicals,0,practicals.Length);
            localReflection=null;
            detailReflections=null;
            reflectionTier=-1;
            Arena=Arenas.Load(index);Index=index;
            world=new GameObject("World_"+Arena.id+"_HighFidelity");
            world.transform.SetParent(transform,false);
            InstallHighDetailMap(index);
            string ground=index==2?"sand":index==1?"concrete":"cobbles";
            float floorTiling=index==2?3.4f:2.25f;
            float groundY=index==2?-.32f:-.25f;
            Box("Ground",new Vector3(0,groundY,0),new Vector3(Arena.width,.5f,Arena.depth),ground,.01f,floorTiling);
            if(index==2)AddSandSurface(floorTiling);
            for(int i=0;i<Arena.solids.Length;i++)
            {
                ArenaBlock b=Arena.solids[i];
                string style=MaterialStyle(b.style);
                if(index==1 && IsTidalWindowWall(b))
                {
                    AddTidalWindowWall(b);
                    continue;
                }
                if(detailedSolidIndices.Contains(i))continue;
                if(index==1 && b.style=="turbine")
                {
                    AddTidalPumpAssembly(b);
                    continue;
                }
                Box("SourceSolid_"+i,new Vector3(b.x,b.h*.5f,b.z),new Vector3(b.w,b.h,b.d),style,.065f);
                AddArchitecturalDetails(i,b,style);
            }
            for(int i=0;i<Arena.overhead.Length;i++)
            {
                var b=Arena.overhead[i];
                Box("Overhead_"+i,new Vector3(b.x,(b.bottom+b.h)*.5f,b.z),
                    new Vector3(b.w,b.h-b.bottom,b.d),"steel",.045f);
                AddOverheadDetails(b);
                if(index==1)AddTidalCatwalkRails(b);
            }
            if(index==1)AddTidalInterior();
            if(index==2)AddDryChannelSurfaces();
            else
            {
                if(index!=3)DecorativeProps(index);
                AddDrainageAndRoadMarkings(index);
                AddPracticalLighting();
            }
            RenderSettings.ambientMode=AmbientMode.Trilight;
            RenderSettings.ambientSkyColor=new Color(.53f,.64f,.76f);
            RenderSettings.ambientEquatorColor=index==2?new Color(.44f,.43f,.39f):new Color(.37f,.41f,.47f);
            RenderSettings.ambientGroundColor=index==2?new Color(.32f,.25f,.17f):new Color(.22f,.25f,.31f);
            RenderSettings.fog=true;
            RenderSettings.fogMode=FogMode.ExponentialSquared;
            RenderSettings.fogColor=index==2?new Color(.54f,.48f,.40f):index==1
                ?new Color(.24f,.33f,.41f):new Color(.32f,.37f,.43f);
            RenderSettings.fogDensity=index==2?.0026f:index==1?.0035f:.0065f;
            AddBombSiteMarkings();
            if(detailedSolidIndices.Count==0)AddQualityDetails();
            AddAmbientReflection();
            ApplyLighting(GameSettings.HighQuality);
        }
        string MaterialStyle(string source)
        {
            switch(source)
            {
                case "marine": return "painted";
                case "rust": return "rust";
                case "graphite":case "barrier": return "concrete";
                case "turbine":case "drum": return "steel";
                case "utility":return "painted";
                default:return source;
            }
        }
        GameObject Box(string name,Vector3 position,Vector3 dimensions,string style,float bevel=.028f,float tile=2.25f)
        {
            var g=new GameObject(name);
            g.transform.SetParent(world.transform,false);
            g.transform.localPosition=position;
            var mf=g.AddComponent<MeshFilter>();
            mf.sharedMesh=QualityBlockMesh.Build(dimensions,bevel,tile);
            mapMeshes.Add(mf.sharedMesh);
            var renderer=g.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=GetMaterial(style);
            renderer.shadowCastingMode=ShadowCastingMode.On;
            renderer.receiveShadows=true;
            // Deliberately NO Collider: keep source AABB collision/LOS exactly as authored.
            return g;
        }
        void OnDestroy()
        {
            if(arenaSky!=null)
            {
                if(RenderSettings.skybox==arenaSky)RenderSettings.skybox=originalSky;
                Destroy(arenaSky);
            }
            if(Instance==this)Instance=null;
            ReleaseMapMeshes();
        }
        void ReleaseMapMeshes()
        {
            foreach(var mesh in mapMeshes)Destroy(mesh);
            mapMeshes.Clear();
        }
        Material GetMaterial(string style)
        {
            if(materials.TryGetValue(style,out var material))return material;
            // Use the generated asset with its authored PBR maps and build-time shader keywords.
            material=Resources.Load<Material>("RuntimeMaterials/"+style);
            if(material==null)
                throw new InvalidOperationException("Missing generated SaltLine map material: "+style);
            materials.Add(style,material);
            return material;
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
        void AddDryChannelSurfaces()
        {
            // The dry central bed is sand. Only the service margins have low stone curbs.
            for(int side=-1;side<=1;side+=2)
            {
                for(int section=-2;section<=2;section++)
                {
                    float x=side*(3.52f+.11f*(section&1));
                    float z=section*8.7f+side*.75f;
                    Box("DryDrainLimestoneEdge",new Vector3(x,.013f,z),
                        new Vector3(.16f,.025f,4.75f),"limestone",.003f);
                }
            }
            Box("WestServicePaving",new Vector3(-20.9f,.003f,-8.1f),
                new Vector3(7.2f,.005f,7.8f),"limestone",.001f);
            Box("EastServiceApron",new Vector3(18.2f,.003f,7.9f),
                new Vector3(6.1f,.005f,5.8f),"concrete",.001f);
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
            for(int i=0;i<practicals.Length;i++)
            {
                bool side=i<4;
                float t=((i%4)+.5f)/4f-.5f;
                float x=side?(i%2==0?-(Arena.width*.5f-.75f):(Arena.width*.5f-.75f)):t*Arena.width*1.55f;
                float z=side?t*Arena.depth*1.5f:(i%2==0?-(Arena.depth*.5f-.75f):(Arena.depth*.5f-.75f));
                x=Mathf.Clamp(x,-Arena.width*.5f+.55f,Arena.width*.5f-.55f);
                z=Mathf.Clamp(z,-Arena.depth*.5f+.55f,Arena.depth*.5f-.55f);
                float y=4.65f;
                Box("CagedLightHousing_"+i,new Vector3(x,y,z),new Vector3(.45f,.21f,.45f),"steel",.035f);
                var lens=Box("FixtureLens_"+i,new Vector3(x,y-.125f,z),new Vector3(.32f,.035f,.31f),"FixtureLens",.012f);
                lens.GetComponent<MeshRenderer>().shadowCastingMode=ShadowCastingMode.Off;
                var go=new GameObject("WarmIndustrialPractical_"+i);
                go.transform.SetParent(world.transform,false);
                go.transform.localPosition=new Vector3(x,y-.19f,z);
                Vector3 inward=new Vector3(-x,0,-z).normalized;
                go.transform.localRotation=Quaternion.LookRotation((Vector3.down+inward*.42f).normalized);
                practicals[i]=go.AddComponent<Light>();
            }
        }

        public void ApplyLighting(bool high)
        {
            int tier=GameSettings.Quality;
            ApplyQualityDetails(tier);
            var sun=RenderSettings.sun;
            if(sun!=null)
            {
                sun.transform.rotation=Index==2?Quaternion.Euler(39f,31f,0):Index==1
                    ?Quaternion.Euler(21f,-69f,0):Quaternion.Euler(52f,-34f,0);
                UpdateSky(sun);
                sun.intensity=high?2.65f:1.95f;
                sun.shadowStrength=high?.87f:.80f;
                sun.color=Index==2?new Color(1f,.87f,.70f):high
                    ?new Color(1f,.88f,.70f):new Color(1f,.91f,.78f);
            }
            for(int i=0;i<practicals.Length;i++)
            {
                var lamp=practicals[i];
                if(lamp==null)continue;
                lamp.type=high?LightType.Spot:LightType.Point;
                lamp.useColorTemperature=high;
                if(high)
                {
                    lamp.spotAngle=105f;
                    lamp.innerSpotAngle=70f;
                    lamp.colorTemperature=3050f;
                }
                lamp.color=high?Color.white:new Color(1f,.73f,.43f);
                lamp.range=high?15f:13f;
                lamp.intensity=high?4.2f:2.6f;
                bool castsShadow=(tier>=3 && i==0) || (tier>=4 && i==5) || (tier>=5 && i==2) || (tier==6 && i==7);
                lamp.shadows=castsShadow?LightShadows.Soft:LightShadows.None;
                lamp.shadowStrength=high?.78f:.52f;
            }
            if(localReflection==null)return;
            localReflection.boxProjection=high;
            if(tier==reflectionTier)return;
            int previousTier=reflectionTier;
            reflectionTier=tier;
            int resolution=tier==1?128:256;
            bool needsCapture=localReflection.resolution!=resolution;
            localReflection.resolution=resolution;
            if(previousTier>=0 && needsCapture)localReflection.RenderProbe();

            if(detailReflections!=null)
            {
                detailReflections.SetActive(false);
                Destroy(detailReflections);
                detailReflections=null;
            }
            if(tier<4)return;

            detailReflections=new GameObject("Local Detail Reflections");
            detailReflections.transform.SetParent(world.transform,false);
            var offset=Index==1?new Vector3(-5f,2.4f,3f):new Vector3(-6f,2.8f,7f);
            var bounds=new Vector3(Arena.width*.48f,9f,Arena.depth*.46f);
            CreateReflectionProbe(detailReflections.transform,"Primary Materials",offset,bounds,tier==6?512:256,1);
            if(tier>=5)
                CreateReflectionProbe(detailReflections.transform,"Secondary Materials",
                    new Vector3(-offset.x,offset.y,-offset.z),bounds,tier>=5?512:256,1);
            if(tier==6)
                CreateReflectionProbe(detailReflections.transform,"Entrance Materials",
                    new Vector3(0,2.6f,-Arena.depth*.27f),bounds*.7f,256,1);
        }

        void AddAmbientReflection()
        {
            localReflection=CreateReflectionProbe(world.transform,"LocalRealtimeReflection_OnceOnAwake",
                new Vector3(0,3f,0),new Vector3(Arena.width,13f,Arena.depth),256,0);
        }

        static ReflectionProbe CreateReflectionProbe(Transform parent,string label,Vector3 center,
            Vector3 size,int resolution,int importance)
        {
            var go=new GameObject(label);
            go.transform.SetParent(parent,false);
            go.transform.localPosition=center;
            var probe=go.AddComponent<ReflectionProbe>();
            probe.cullingMask&=~(1<<28);
            probe.mode=ReflectionProbeMode.Realtime;
            probe.refreshMode=ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode=ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution=resolution;
            probe.size=size;
            probe.intensity=.8f;
            probe.importance=importance;
            probe.boxProjection=importance>0;
            if(importance>0)
            {
                probe.blendDistance=3f;
                probe.cullingMask&=~((1<<29)|(1<<28));
            }
            return probe;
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
