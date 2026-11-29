using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    public sealed class RoomCommunications:MonoBehaviour
    {
        public static bool Visible {get;private set;}
        static readonly List<string> messages=new List<string>();
        static readonly HashSet<ulong> muted=new HashSet<ulong>();
        NetworkFpsActor local;
        string text="",notice="";bool team,mic,wasConnected;
        AudioClip capture;string device;int cursor;readonly float[] samples=new float[320];
        Vector2 scroll;float nextPoll;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install(){var go=new GameObject("RoomCommunications");DontDestroyOnLoad(go);go.AddComponent<RoomCommunications>();}
        public static bool Muted(ulong id)=>muted.Contains(id);
        public static void ReceiveText(string name,string message,bool team)
        {
            messages.Add((team?"[阵营] ":"[全体] ")+name+"："+message);
            if(messages.Count>50)messages.RemoveAt(0);
        }
        void Update()
        {
            local=null;
            foreach(var actor in NetworkFpsActor.All)if(actor.IsSpawned && actor.IsLocalPlayer){local=actor;break;}
            if(local==null)
            {
                if(wasConnected){messages.Clear();muted.Clear();Visible=false;StopMic();}
                wasConnected=false;return;
            }
            wasConnected=true;
            if(Input.GetKeyDown(KeyCode.Return))Visible=!Visible;
            if(!mic || capture==null || Time.unscaledTime<nextPoll)return;
            nextPoll=Time.unscaledTime+.01f;
            int position=Microphone.GetPosition(device);
            if(position<0){StopMic();notice="麦克风已断开";return;}
            int available=(position-cursor+capture.samples)%capture.samples;
            if(available>3200){cursor=position;return;}
            for(int frame=0;frame<3 && available>=320;frame++,available-=320)
            {
                capture.GetData(samples,cursor);cursor=(cursor+320)%capture.samples;
                var packet=new byte[320];for(int i=0;i<320;i++)packet[i]=RoomVoicePlayback.Encode(samples[i]);
                local.SendVoice(packet,team);
            }
        }
        void StartMic()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if(!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone))
            {UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.Microphone);notice="允许麦克风后再次开启";return;}
#endif
            if(Microphone.devices.Length==0){notice="没有可用麦克风";return;}
            device=Microphone.devices[0];cursor=0;
            capture=Microphone.Start(device,true,1,16000);mic=capture!=null;
            notice=mic?"":"麦克风启动失败";
        }
        void StopMic(){if(capture!=null){Microphone.End(device);Destroy(capture);capture=null;}mic=false;}
        void OnApplicationPause(bool pause){if(pause)StopMic();}
        void OnGUI()
        {
            if(local==null)return;
            var previous=GUI.matrix;int depth=GUI.depth;GUI.depth=-80;
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f),w=Screen.width/scale,h=Screen.height/scale;
            GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            if(GUI.Button(new Rect(w-94,96,76,38),"聊天"))Visible=!Visible;
            if(Visible)
            {
                GUILayout.BeginArea(new Rect(24,90,440,Mathf.Min(540,h-110)),GUI.skin.box);
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(team?"阵营频道":"全体频道"))team=!team;
                if(GUILayout.Button(mic?"关闭麦克风":"开启麦克风")){if(mic)StopMic();else StartMic();}
                if(GUILayout.Button("收起"))Visible=false;
                GUILayout.EndHorizontal();
                scroll=GUILayout.BeginScrollView(scroll,GUILayout.Height(240));
                foreach(var message in messages)GUILayout.Label(message);
                GUILayout.EndScrollView();
                text=GUILayout.TextField(text,160,GUILayout.Height(38));
                if(GUILayout.Button("发送",GUILayout.Height(36)) && text.Trim().Length>0){local.SendChat(text,team);text="";scroll.y=float.MaxValue;}
                if(notice.Length>0)GUILayout.Label(notice);
                foreach(var actor in NetworkFpsActor.All)
                    if(actor!=local && actor.IsSpawned && !actor.IsBot)
                    {
                        bool off=GUILayout.Toggle(muted.Contains(actor.OwnerClientId),"静音 "+actor.DisplayCallsign);
                        if(off)muted.Add(actor.OwnerClientId);else muted.Remove(actor.OwnerClientId);
                    }
                GUILayout.EndArea();
            }
            GUI.matrix=previous;GUI.depth=depth;
        }
        void OnDestroy(){StopMic();Visible=false;messages.Clear();muted.Clear();}
    }
}
