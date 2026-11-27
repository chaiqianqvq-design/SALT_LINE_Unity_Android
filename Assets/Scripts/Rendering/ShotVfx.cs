using UnityEngine;

namespace SaltLine
{
    /// <summary>
    /// Visible, client-side-only muzzle flash, tracers and impact sparks.
    /// This deliberately never changes hit detection, network state, or damage.
    /// </summary>
    public static class ShotVfx
    {
        static Material tracer;
        static Material spark;
        static Material GetTracer()
        {
            if(tracer!=null)return tracer;
            tracer=LoadMaterial("Tracer","SaltLine_Tracer_Emissive");
            if(tracer.HasProperty("_BaseColor"))tracer.SetColor("_BaseColor",new Color(3.4f,1.7f,.35f,1));
            return tracer;
        }
        static Material GetSpark()
        {
            if(spark!=null)return spark;
            spark=LoadMaterial("ImpactSparks","SaltLine_ImpactSparks");
            if(spark.HasProperty("_BaseColor"))spark.SetColor("_BaseColor",new Color(2.1f,1.15f,.25f,1));
            return spark;
        }
        static Material LoadMaterial(string assetName,string instanceName)
        {
            var material=Resources.Load<Material>("RuntimeMaterials/"+assetName);
            if(material==null)
                throw new System.InvalidOperationException("Missing generated SaltLine effect material: "+assetName);
            return new Material(material){name=instanceName};
        }
        public static void Spawn(Vector3 origin,Vector3 impact)
        {
            if(!Application.isPlaying)return;
            var go=new GameObject("Ballistic_Tracer_VisualOnly");
            var line=go.AddComponent<LineRenderer>();
            line.useWorldSpace=true;
            line.positionCount=2;
            line.SetPosition(0,origin);
            line.SetPosition(1,impact);
            line.sharedMaterial=GetTracer();
            line.startWidth=.027f;line.endWidth=.006f;
            line.numCapVertices=3;
            line.startColor=new Color(2.7f,1.65f,.4f,1);
            line.endColor=new Color(.95f,.36f,.12f,.35f);
            line.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows=false;
            Object.Destroy(go,.085f);
            var flash=new GameObject("MuzzleFlashLight_VisualOnly");
            flash.transform.position=origin;
            var l=flash.AddComponent<Light>();
            l.type=LightType.Point;
            l.color=new Color(1f,.71f,.35f);
            l.intensity=3.6f;l.range=3f;
            l.shadows=LightShadows.None;
            Object.Destroy(flash,.055f);
            // Surface impact effect is cosmetic; the server raycast remains unchanged.
            var sfx=new GameObject("ImpactSparks_VisualOnly");
            sfx.transform.position=impact;
            var particles=sfx.AddComponent<ParticleSystem>();
            particles.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
            var main=particles.main;
            main.loop=false;main.duration=.3f;
            main.startLifetime=new ParticleSystem.MinMaxCurve(.12f,.31f);
            main.startSpeed=new ParticleSystem.MinMaxCurve(1.4f,3.8f);
            main.startSize=new ParticleSystem.MinMaxCurve(.012f,.039f);
            main.startColor=new ParticleSystem.MinMaxGradient(new Color(2.8f,1.4f,.26f,1f));
            main.gravityModifier=.6f;
            var emit=particles.emission;
            emit.rateOverTime=0;
            var shape=particles.shape;
            shape.shapeType=ParticleSystemShapeType.Hemisphere;
            shape.radius=.035f;
            var ren=sfx.GetComponent<ParticleSystemRenderer>();
            ren.sharedMaterial=GetSpark();
            particles.Emit(9);
            particles.Play();
            Object.Destroy(sfx,.75f);
        }
    }
}
