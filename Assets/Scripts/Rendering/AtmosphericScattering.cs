using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SaltLine
{
    [RequireComponent(typeof(Camera))]
    public sealed class AtmosphericScattering : MonoBehaviour
    {
        Material material;
        Mesh mesh;
        GameObject screen;
        Camera owner;
        const int AtmosphereLayer=28;
        void Awake()
        {
            owner=GetComponent<Camera>();
            var shader=Resources.Load<Shader>("Shaders/AtmosphericScattering");
            if(shader==null){enabled=false;return;}
            material=new Material(shader);
            mesh=new Mesh {name="Atmosphere fullscreen surface"};
            mesh.vertices=new[]{new Vector3(-1,-1,0),new Vector3(-1,1,0),new Vector3(1,1,0),new Vector3(1,-1,0)};
            mesh.triangles=new[]{0,1,2,0,2,3};
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*100000f);
            screen=new GameObject("Atmospheric scattering",typeof(MeshFilter),typeof(MeshRenderer));
            screen.layer=AtmosphereLayer;
            screen.transform.SetParent(transform,false);
            screen.GetComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=screen.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            renderer.lightProbeUsage=LightProbeUsage.Off;
            renderer.reflectionProbeUsage=ReflectionProbeUsage.Off;
            owner.cullingMask|=1<<AtmosphereLayer;
            owner.GetUniversalAdditionalCameraData().requiresDepthOption=CameraOverrideOption.On;
        }
        void LateUpdate()
        {
            if(screen==null)return;
            int aa=GameSettings.AntiAliasing;
            owner.allowMSAA=aa==0;
            var data=owner.GetUniversalAdditionalCameraData();
            data.antialiasing=aa==1?AntialiasingMode.FastApproximateAntialiasing:aa==2
                ?AntialiasingMode.SubpixelMorphologicalAntiAliasing:AntialiasingMode.None;
            data.antialiasingQuality=AntialiasingQuality.Medium;
            screen.SetActive(GameSettings.VolumetricLighting);
            if(!GameSettings.VolumetricLighting)return;
            material.SetInt("_Steps",GameSettings.Quality<=2?8:GameSettings.Quality<=4?12:16);
            material.SetFloat("_Density",WorldFactory.Instance!=null && WorldFactory.Instance.Index==1?.009f:.003f);
        }
        void OnDisable(){if(screen!=null)screen.SetActive(false);}
        void OnDestroy()
        {
            if(screen!=null)Destroy(screen);
            if(mesh!=null)Destroy(mesh);
            if(material!=null)Destroy(material);
        }
    }
}
