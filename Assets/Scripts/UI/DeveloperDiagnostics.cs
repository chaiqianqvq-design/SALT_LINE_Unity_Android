using UnityEngine;
using Unity.Netcode;

namespace SaltLine
{
    public sealed class DeveloperDiagnostics : MonoBehaviour
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        bool visible;
        float smoothedFrame;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go=new GameObject("DeveloperDiagnostics");
            DontDestroyOnLoad(go);
            go.AddComponent<DeveloperDiagnostics>();
        }
        public static bool Available => GameLauncher.Practice &&
            NetworkManager.Singleton!=null && NetworkManager.Singleton.IsHost &&
            NetworkManager.Singleton.ConnectedClientsIds.Count==1;
        void Update()
        {
            smoothedFrame=Mathf.Lerp(smoothedFrame,Time.unscaledDeltaTime,.08f);
            if(!Available){visible=false;return;}
            if(Input.GetKeyDown(KeyCode.F8) || (Input.touchCount==4 && Input.GetTouch(3).phase==TouchPhase.Began))
                visible=!visible;
        }
        void OnGUI()
        {
            if(!Available || !visible)return;
            GUILayout.BeginArea(new Rect(24,60,360,330),GUI.skin.box);
            GUILayout.Label("开发诊断 · 单人训练");
            GUILayout.Label($"帧耗时 {smoothedFrame*1000f:F1} ms");
            GUILayout.Label($"渲染长边 {GameSettings.EffectiveResolution} px / 画质 {GameSettings.Quality}");
            GUILayout.Label($"目标帧率 {GameSettings.Fps}");
            foreach(int fps in GameSettings.FrameRateOptions)
                if(GUILayout.Button(fps+" FPS"))GameSettings.Fps=fps;
            if(GUILayout.Button("关闭"))visible=false;
            GUILayout.EndArea();
        }
#endif
    }
}
