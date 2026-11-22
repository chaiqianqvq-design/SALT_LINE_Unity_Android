using UnityEngine;
namespace SaltLine
{
    public static class GameSettings
    {
        public static float Touch { get => PlayerPrefs.GetFloat("touch",1f); set => PlayerPrefs.SetFloat("touch",Mathf.Clamp(value,.25f,3f)); }
        public static float Scope { get => PlayerPrefs.GetFloat("scope",.55f); set => PlayerPrefs.SetFloat("scope",Mathf.Clamp(value,.2f,1.6f)); }
        public static float Mouse { get => PlayerPrefs.GetFloat("mouse",1f); set => PlayerPrefs.SetFloat("mouse",Mathf.Clamp(value,.2f,3f)); }
        public static float Volume { get => PlayerPrefs.GetFloat("volume",.7f); set {PlayerPrefs.SetFloat("volume",Mathf.Clamp01(value));AudioListener.volume=value;} }
        public static bool AutoSprint { get => PlayerPrefs.GetInt("sprint",1)==1; set => PlayerPrefs.SetInt("sprint",value?1:0); }
        public static bool InvertTouch { get => PlayerPrefs.GetInt("invert",0)==1; set => PlayerPrefs.SetInt("invert",value?1:0); }
        public static int AimMode { get => PlayerPrefs.GetInt("aimMode",1); set => PlayerPrefs.SetInt("aimMode",Mathf.Clamp(value,0,2)); } // tap, hold, hybrid
        public static int Fps { get => PlayerPrefs.GetInt("fps",60); set {PlayerPrefs.SetInt("fps",value);Application.targetFrameRate=value;} }
        public static int Quality { get => PlayerPrefs.GetInt("quality",1); set {PlayerPrefs.SetInt("quality",value);QualitySettings.SetQualityLevel(value,true);} }
        public static int Gyro { get => PlayerPrefs.GetInt("gyro",0); set => PlayerPrefs.SetInt("gyro",value); } // disabled, aim, always
        public static float GyroGain { get => PlayerPrefs.GetFloat("gyroGain",1f); set=>PlayerPrefs.SetFloat("gyroGain",Mathf.Clamp(value,.25f,3f)); }
        public static void Apply() { Application.targetFrameRate=Fps;AudioListener.volume=Volume;QualitySettings.SetQualityLevel(Mathf.Clamp(Quality,0,QualitySettings.names.Length-1),true); }
    }
}
