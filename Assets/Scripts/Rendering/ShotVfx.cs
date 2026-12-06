using UnityEngine;
using UnityEngine.Rendering;

namespace SaltLine
{
    public sealed class ShotVfx : MonoBehaviour
    {
        private const int PoolSize=24;
        private static ShotVfx pool;
        private readonly Burst[] bursts=new Burst[PoolSize];
        private Material tracerMaterial,impactMaterial;
        private int next;

        private sealed class Burst
        {
            public LineRenderer streak;
            public ParticleSystem particles;
            public Light flash;
            public Vector3 start,end;
            public float until,shotAt,lightUntil,segment;
        }

        private ParticleSystem stepDust;

        ParticleSystem CreateStepDust()
        {
            var emitter=new GameObject("Sand Footstep Dust");
            emitter.transform.SetParent(transform,false);
            var particles=emitter.AddComponent<ParticleSystem>();
            particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=particles.main;
            main.loop=true;
            main.playOnAwake=false;
            main.maxParticles=72;
            main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.gravityModifier=.04f;
            var emission=particles.emission;
            emission.enabled=false;
            var shape=particles.shape;
            shape.enabled=false;
            if(impactMaterial==null)impactMaterial=MaterialInstance("ImpactSparks",Color.white);
            particles.GetComponent<ParticleSystemRenderer>().sharedMaterial=impactMaterial;
            particles.Play();
            return particles;
        }

        public static void SandStep(Vector3 feet,Vector3 travel,bool crouched)
        {
            if(!Application.isPlaying)return;
            if(pool==null)pool=new GameObject("Shot Presentation").AddComponent<ShotVfx>();
            if(pool.stepDust==null)pool.stepDust=pool.CreateStepDust();
            int count=crouched?1:3;
            for(int i=0;i<count;i++)
            {
                Vector3 scatter=Random.insideUnitSphere*.1f;
                scatter.y=.045f;
                pool.stepDust.Emit(new ParticleSystem.EmitParams{
                    position=feet+scatter-travel*.12f,
                    velocity=-travel*Random.Range(.12f,.4f)+Vector3.up*Random.Range(.08f,.24f),
                    startSize=Random.Range(.06f,.13f),startLifetime=Random.Range(.28f,.55f),
                    startColor=new Color(.71f,.59f,.43f,crouched?.2f:.4f),
                    rotation=Random.Range(0,360),applyShapeToPosition=false
                },1);
            }
        }

        public static void Spawn(Vector3 muzzle,Vector3 impact,bool hitSurface,WeaponClass kind,int shot)
        {
            if(!Application.isPlaying)return;
            if(pool==null)pool=new GameObject("Shot Presentation").AddComponent<ShotVfx>();
            pool.Play(muzzle,impact,hitSurface,kind,shot);
        }

        void Play(Vector3 muzzle,Vector3 impact,bool hitSurface,WeaponClass kind,int shot)
        {
            int budget=GameSettings.Quality<=1?12:PoolSize;
            int index=next++%budget;
            Burst burst=bursts[index]??(bursts[index]=CreateBurst());
            float now=Time.time;
            float length=Vector3.Distance(muzzle,impact);
            burst.start=muzzle;
            burst.end=impact;
            burst.shotAt=now;
            burst.until=now+Mathf.Clamp(length/320f,.024f,.085f);
            burst.segment=Mathf.Min(kind==WeaponClass.Sniper?1.6f:.78f,length*.31f);
            int period=kind==WeaponClass.Sniper?1:kind==WeaponClass.Pistol?4:3;
            burst.streak.enabled=length>2f && shot%period==0;
            if(burst.streak.enabled)
            {
                burst.streak.startWidth=kind==WeaponClass.Sniper?.012f:.008f;
                burst.streak.endWidth=.002f;
                UpdateStreak(burst,now);
            }

            burst.flash.transform.position=muzzle;
            burst.flash.intensity=kind==WeaponClass.Pistol?.85f:1.25f;
            burst.flash.enabled=GameSettings.Quality>=2 && length>.12f;
            burst.lightUntil=now+.026f;

            if(!hitSurface)return;
            bool dust=impact.y<.035f || WorldFactory.Instance.Index==2;
            var emit=new ParticleSystem.EmitParams
            {
                position=impact+(muzzle-impact).normalized*.012f,
                startColor=dust?new Color(.66f,.58f,.46f,.9f):new Color(1f,.70f,.35f,1f),
                startSize=dust?.061f:.019f,
                applyShapeToPosition=false,
            };
            Vector3 rebound=(muzzle-impact).normalized;
            for(int n=0;n<(GameSettings.Quality<=1?3:7);n++)
            {
                emit.velocity=(rebound*.48f+Vector3.up*.3f+Random.insideUnitSphere*.55f)*Random.Range(1.4f,3.2f);
                emit.startLifetime=Random.Range(.11f,.24f);
                burst.particles.Emit(emit,1);
            }
        }

        Burst CreateBurst()
        {
            if(tracerMaterial==null)
            {
                tracerMaterial=MaterialInstance("Tracer",new Color(.9f,.66f,.39f,1f));
                if(impactMaterial==null)impactMaterial=MaterialInstance("ImpactSparks",Color.white);
            }
            var item=new GameObject("Shot Effect");
            item.transform.SetParent(transform,false);
            var line=item.AddComponent<LineRenderer>();
            line.enabled=false;
            line.useWorldSpace=true;
            line.positionCount=2;
            line.sharedMaterial=tracerMaterial;
            line.startColor=new Color(1,.88f,.66f,1);
            line.endColor=new Color(.66f,.39f,.22f,.45f);
            line.shadowCastingMode=ShadowCastingMode.Off;
            line.receiveShadows=false;

            var emitter=new GameObject("Impact");
            emitter.transform.SetParent(item.transform,false);
            var particles=emitter.AddComponent<ParticleSystem>();
            particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=particles.main;
            main.loop=true;
            main.playOnAwake=false;
            main.maxParticles=24;
            main.simulationSpace=ParticleSystemSimulationSpace.World;
            main.gravityModifier=.7f;
            var emission=particles.emission;
            emission.enabled=false;
            var shape=particles.shape;
            shape.enabled=false;
            emitter.GetComponent<ParticleSystemRenderer>().sharedMaterial=impactMaterial;
            particles.Play();

            var light=item.AddComponent<Light>();
            light.enabled=false;
            light.type=LightType.Point;
            light.color=new Color(1f,.72f,.43f);
            light.range=1.6f;
            light.shadows=LightShadows.None;
            return new Burst {streak=line,particles=particles,flash=light};
        }

        static Material MaterialInstance(string name,Color color)
        {
            var material=new Material(Resources.Load<Material>("RuntimeMaterials/"+name));
            if(material.HasProperty("_BaseColor"))material.SetColor("_BaseColor",color);
            return material;
        }

        static void UpdateStreak(Burst burst,float now)
        {
            float length=Vector3.Distance(burst.start,burst.end);
            float t=Mathf.InverseLerp(burst.shotAt,burst.until,now);
            Vector3 direction=(burst.end-burst.start)/length;
            float front=Mathf.Min(length,Mathf.Lerp(burst.segment,length,t));
            burst.streak.SetPosition(0,burst.start+direction*Mathf.Max(0,front-burst.segment));
            burst.streak.SetPosition(1,burst.start+direction*front);
        }

        void Update()
        {
            foreach(var burst in bursts)
            {
                if(burst==null)continue;
                if(burst.streak.enabled)
                {
                    if(Time.time>=burst.until)burst.streak.enabled=false;
                    else UpdateStreak(burst,Time.time);
                }
                if(burst.flash.enabled && Time.time>=burst.lightUntil)burst.flash.enabled=false;
            }
        }

        void OnDestroy()
        {
            if(pool==this)pool=null;
            if(tracerMaterial!=null)Destroy(tracerMaterial);
            if(impactMaterial!=null)Destroy(impactMaterial);
        }
    }
}
