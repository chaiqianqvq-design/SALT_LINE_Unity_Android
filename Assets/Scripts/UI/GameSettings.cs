using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
namespace SaltLine
{
    public static class GameSettings
    {
        const string QualityKey="visualQualitySixTiers";
        const string ResolutionKey="sceneRenderLongEdge";
        static UniversalRenderPipelineAsset runtimePipeline;
        static int displayLongEdge;
        static int resolution=ValidResolution(PlayerPrefs.GetInt(ResolutionKey,1024));

        public static IReadOnlyList<int> ResolutionOptions { get; } =
            Array.AsReadOnly(new[]{512,1024,2048});

        public static int Resolution
        {
            get => resolution;
            set
            {
                resolution=ValidResolution(value);
                PlayerPrefs.SetInt(ResolutionKey,resolution);
                PlayerPrefs.Save();
                UpdateRenderScale();
            }
        }

        public static int EffectiveResolution => runtimePipeline==null?displayLongEdge:
            Mathf.FloorToInt(displayLongEdge*runtimePipeline.renderScale);

        public const int LowestQuality=1;
        public const int HighestQuality=6;
        public static float VerticalTouch { get => PlayerPrefs.GetFloat("touchVertical",Touch); set => PlayerPrefs.SetFloat("touchVertical",Mathf.Clamp(value,.25f,3f)); }
        public static float FieldOfView { get => PlayerPrefs.GetFloat("cameraVerticalFov",76f); set => PlayerPrefs.SetFloat("cameraVerticalFov",Mathf.Clamp(value,60f,90f)); }
        public static float StickDeadZone { get => PlayerPrefs.GetFloat("stickDeadZone",.12f); set => PlayerPrefs.SetFloat("stickDeadZone",Mathf.Clamp(value,0f,.4f)); }
        public static bool FloatingStick { get => PlayerPrefs.GetInt("stickFloating",1)==1; set => PlayerPrefs.SetInt("stickFloating",value?1:0); }
        public static bool FireDrag { get => PlayerPrefs.GetInt("fireDrag",0)==1; set => PlayerPrefs.SetInt("fireDrag",value?1:0); }
        public static bool AimDrag { get => PlayerPrefs.GetInt("aimDrag",0)==1; set => PlayerPrefs.SetInt("aimDrag",value?1:0); }
        public static float Touch { get => PlayerPrefs.GetFloat("touch",1f); set => PlayerPrefs.SetFloat("touch",Mathf.Clamp(value,.25f,3f)); }
        public static float Scope { get => PlayerPrefs.GetFloat("scope",.55f); set => PlayerPrefs.SetFloat("scope",Mathf.Clamp(value,.2f,1.6f)); }
        public static float Mouse { get => PlayerPrefs.GetFloat("mouse",1f); set => PlayerPrefs.SetFloat("mouse",Mathf.Clamp(value,.2f,3f)); }
        public static float Volume { get => PlayerPrefs.GetFloat("volume",.7f); set {PlayerPrefs.SetFloat("volume",Mathf.Clamp01(value));AudioListener.volume=Mathf.Clamp01(value);} }
        public static float EffectsVolume { get => PlayerPrefs.GetFloat("effectsVolume",.75f); set => PlayerPrefs.SetFloat("effectsVolume",Mathf.Clamp01(value)); }
        public static float MusicVolume { get => PlayerPrefs.GetFloat("musicVolume",.52f); set => PlayerPrefs.SetFloat("musicVolume",Mathf.Clamp01(value)); }
        public static bool AutoSprint { get => PlayerPrefs.GetInt("sprint",1)==1; set => PlayerPrefs.SetInt("sprint",value?1:0); }
        public static bool InvertTouch { get => PlayerPrefs.GetInt("invert",0)==1; set => PlayerPrefs.SetInt("invert",value?1:0); }
        public static byte PrimaryWeapon
        {
            get => (byte)Mathf.Clamp(PlayerPrefs.GetInt("primaryWeapon",0),0,Weapons.FirstPistol-1);
            set
            {
                if(!Weapons.IsPrimary(value))return;
                PlayerPrefs.SetInt("primaryWeapon",value);
                PlayerPrefs.Save();
            }
        }
        public static int CrouchMode { get => Mathf.Clamp(PlayerPrefs.GetInt("crouchMode",0),0,2); set => PlayerPrefs.SetInt("crouchMode",Mathf.Clamp(value,0,2)); }
        public static int AimMode { get => Mathf.Clamp(PlayerPrefs.GetInt("aimMode",1),0,2); set => PlayerPrefs.SetInt("aimMode",Mathf.Clamp(value,0,2)); }
        public static IReadOnlyList<int> FrameRateOptions { get; } =
            Array.AsReadOnly(new[]{60,90,120,144,165,185});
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
        public static int AntiAliasing
        {
            get => Mathf.Clamp(PlayerPrefs.GetInt("antiAliasing",0),0,2);
            set { PlayerPrefs.SetInt("antiAliasing",Mathf.Clamp(value,0,2)); PlayerPrefs.Save(); }
        }
        public static bool VolumetricLighting
        {
            get => PlayerPrefs.GetInt("volumetricLighting",0)==1;
            set { PlayerPrefs.SetInt("volumetricLighting",value?1:0); PlayerPrefs.Save(); }
        }
        public static bool DepthOfField
        {
            get => PlayerPrefs.GetInt("depthOfField",0)==1;
            set { PlayerPrefs.SetInt("depthOfField",value?1:0); PlayerPrefs.Save(); }
        }
        public static bool HighQuality => Quality>=2;
        public static int Quality
        {
            get
            {
                if(PlayerPrefs.HasKey(QualityKey))
                    return Mathf.Clamp(PlayerPrefs.GetInt(QualityKey),LowestQuality,HighestQuality);
                int previous=PlayerPrefs.GetInt("visualQualityV7",2);
                return previous<=0?LowestQuality:previous>=5?2:previous;
            }
            set
            {
                PlayerPrefs.SetInt(QualityKey,Mathf.Clamp(value,LowestQuality,HighestQuality));
                PlayerPrefs.Save();
                ApplyQuality();
            }
        }
        public static bool InvertGyro { get => PlayerPrefs.GetInt("invertGyroscope",0)==1; set => PlayerPrefs.SetInt("invertGyroscope",value?1:0); }
        public static int Gyro { get => Mathf.Clamp(PlayerPrefs.GetInt("gyro",0),0,2); set => PlayerPrefs.SetInt("gyro",Mathf.Clamp(value,0,2)); }
        public static float GyroGain { get => PlayerPrefs.GetFloat("gyroGain",1f); set=>PlayerPrefs.SetFloat("gyroGain",Mathf.Clamp(value,.25f,3f)); }

        static int ValidResolution(int value) => value==512 || value==2048?value:1024;

        public static void RefreshResolution()
        {
            if(displayLongEdge!=Mathf.Max(Screen.width,Screen.height))
                UpdateRenderScale();
        }

        static void UpdateRenderScale()
        {
            displayLongEdge=Mathf.Max(1,Mathf.Max(Screen.width,Screen.height));
            if(runtimePipeline!=null)
                runtimePipeline.renderScale=Mathf.Clamp(resolution/(float)displayLongEdge,.1f,2f);
        }

        static int ValidFps(int value)
        {
            foreach(int fps in FrameRateOptions)
                if(fps==value)return fps;
            return FrameRateOptions[0];
        }

        public static void ApplyFrameRate()
        {
            QualitySettings.vSyncCount=0;
            OnDemandRendering.renderFrameInterval=1;
            Application.targetFrameRate=Fps;
        }

        static void ApplyQuality()
        {
            int preset=Quality;
            var pipeline=Resources.Load<UniversalRenderPipelineAsset>("Quality/Preset"+preset);
            if(pipeline!=null)
            {
                var previous=runtimePipeline;
                runtimePipeline=UnityEngine.Object.Instantiate(pipeline);
                UpdateRenderScale();
                QualitySettings.renderPipeline=runtimePipeline;
                if(previous!=null)UnityEngine.Object.Destroy(previous);
            }
            QualitySettings.globalTextureMipmapLimit=preset==LowestQuality?1:0;
            QualitySettings.anisotropicFiltering=preset==LowestQuality
                ?AnisotropicFiltering.Enable:AnisotropicFiltering.ForceEnable;
            QualitySettings.lodBias=preset==LowestQuality?1.4f:2.5f;
        }

        public static void Apply()
        {
            AudioListener.volume=Volume;
            ApplyQuality();
            ApplyFrameRate();
        }
    }
}
