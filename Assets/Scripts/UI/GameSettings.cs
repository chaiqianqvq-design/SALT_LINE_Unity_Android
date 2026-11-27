using UnityEngine;
using UnityEngine.Rendering;
namespace SaltLine
{
    public static class GameSettings
    {
        const string QualityKey="visualQualityV2";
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
        public static bool HighQuality
        {
            get => PlayerPrefs.GetInt(QualityKey,0)==1;
            set
            {
                PlayerPrefs.SetInt(QualityKey,value?1:0);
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
            int level=HighQuality ? QualitySettings.names.Length-1 : 0;
            if(level>=0 && level!=QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(level,true);
            QualitySettings.globalTextureMipmapLimit=0;
            ApplyFrameRate();
        }

        public static void Apply()
        {
            AudioListener.volume=Volume;
            ApplyQuality();
        }
    }
}
