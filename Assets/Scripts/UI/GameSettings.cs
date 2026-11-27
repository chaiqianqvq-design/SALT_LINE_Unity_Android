using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
namespace SaltLine
{
    public static class GameSettings
    {
        const string QualityKey="visualQualityV7";
        static UniversalRenderPipelineAsset customPipeline;
        public const int CustomQuality=5;
        public static float VerticalTouch { get => PlayerPrefs.GetFloat("touchVertical",Touch); set => PlayerPrefs.SetFloat("touchVertical",Mathf.Clamp(value,.25f,3f)); }
        public static float FieldOfView { get => PlayerPrefs.GetFloat("cameraVerticalFov",76f); set => PlayerPrefs.SetFloat("cameraVerticalFov",Mathf.Clamp(value,60f,90f)); }
        public static float StickDeadZone { get => PlayerPrefs.GetFloat("stickDeadZone",.12f); set => PlayerPrefs.SetFloat("stickDeadZone",Mathf.Clamp(value,0f,.4f)); }
        public static bool FloatingStick { get => PlayerPrefs.GetInt("stickFloating",1)==1; set => PlayerPrefs.SetInt("stickFloating",value?1:0); }
        public static bool FireDrag { get => PlayerPrefs.GetInt("fireDrag",0)==1; set => PlayerPrefs.SetInt("fireDrag",value?1:0); }
        public static bool AimDrag { get => PlayerPrefs.GetInt("aimDrag",0)==1; set => PlayerPrefs.SetInt("aimDrag",value?1:0); }
        public static float RenderScale
        {
            get => PlayerPrefs.GetFloat("renderScaleV7",1.15f);
            set
            {
                PlayerPrefs.SetFloat("renderScaleV7",Mathf.Clamp(value,.64f,1.35f));
                if(customPipeline!=null)customPipeline.renderScale=RenderScale;
            }
        }
        public static float Touch { get => PlayerPrefs.GetFloat("touch",1f); set => PlayerPrefs.SetFloat("touch",Mathf.Clamp(value,.25f,3f)); }
        public static float Scope { get => PlayerPrefs.GetFloat("scope",.55f); set => PlayerPrefs.SetFloat("scope",Mathf.Clamp(value,.2f,1.6f)); }
        public static float Mouse { get => PlayerPrefs.GetFloat("mouse",1f); set => PlayerPrefs.SetFloat("mouse",Mathf.Clamp(value,.2f,3f)); }
        public static float Volume { get => PlayerPrefs.GetFloat("volume",.7f); set {PlayerPrefs.SetFloat("volume",Mathf.Clamp01(value));AudioListener.volume=Mathf.Clamp01(value);} }
        public static bool AutoSprint { get => PlayerPrefs.GetInt("sprint",1)==1; set => PlayerPrefs.SetInt("sprint",value?1:0); }
        public static bool InvertTouch { get => PlayerPrefs.GetInt("invert",0)==1; set => PlayerPrefs.SetInt("invert",value?1:0); }
        public static int AimMode { get => Mathf.Clamp(PlayerPrefs.GetInt("aimMode",1),0,2); set => PlayerPrefs.SetInt("aimMode",Mathf.Clamp(value,0,2)); }
        public static int Fps
        {
            get => ValidFps(PlayerPrefs.GetInt("fps",60));
            set
            {
                PlayerPrefs.SetInt("fps",ValidFps(value));
                PlayerPrefs.Save();
                ApplyFrameRate();
            }
        }
        public static bool HighQuality => Quality>=2;
        public static int Quality
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt(QualityKey,2),0,CustomQuality);
            set
            {
                PlayerPrefs.SetInt(QualityKey,Mathf.Clamp(value,0,CustomQuality));
                PlayerPrefs.Save();
                ApplyQuality();
            }
        }
        public static int Gyro { get => Mathf.Clamp(PlayerPrefs.GetInt("gyro",0),0,2); set => PlayerPrefs.SetInt("gyro",Mathf.Clamp(value,0,2)); }
        public static float GyroGain { get => PlayerPrefs.GetFloat("gyroGain",1f); set=>PlayerPrefs.SetFloat("gyroGain",Mathf.Clamp(value,.25f,3f)); }

        static int ValidFps(int value) => value==30||value==60||value==90||value==120 ? value : 60;

        public static void ApplyFrameRate()
        {
            QualitySettings.vSyncCount=0;
            OnDemandRendering.renderFrameInterval=1;
            Application.targetFrameRate=Fps;
        }

        static void ApplyQuality()
        {
            int preset=Quality;
            var pipeline=Resources.Load<UniversalRenderPipelineAsset>("Quality/Preset"+Mathf.Min(preset,4));
            if(preset==CustomQuality)
            {
                if(customPipeline==null && pipeline!=null)
                    customPipeline=Object.Instantiate(pipeline);
                if(customPipeline!=null)customPipeline.renderScale=RenderScale;
                pipeline=customPipeline;
            }
            if(pipeline!=null)QualitySettings.renderPipeline=pipeline;
            QualitySettings.globalTextureMipmapLimit=preset==0?2:preset==1?1:0;
            QualitySettings.anisotropicFiltering=preset==0?AnisotropicFiltering.Enable:AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias=preset==0?.9f:preset==1?1.4f:2.5f;
            ApplyFrameRate();
        }

        public static void Apply()
        {
            AudioListener.volume=Volume;
            ApplyQuality();
        }
    }
}
