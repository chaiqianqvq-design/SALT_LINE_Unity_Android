using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    public sealed class RoomCommunications:MonoBehaviour
    {
        public static bool Visible {get;private set;}
        sealed class ChatLine
        {
            public string Text;
            public bool Team;
            public float Received;
        }
        static readonly List<ChatLine> messages=new List<ChatLine>();
        static int unread;
        static int escapeFrame=-1;
        GUIStyle feedStyle;
        bool focusInput;
        float nextSend;
        static readonly HashSet<ulong> muted=new HashSet<ulong>();
        NetworkFpsActor local;
        string text="",notice="";bool team,mic,wasConnected;
        bool brainListening=true;
        AudioClip capture;string device;int cursor;readonly float[] samples=new float[320];
        Vector2 scroll;float nextPoll;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install(){var go=new GameObject("RoomCommunications");DontDestroyOnLoad(go);go.AddComponent<RoomCommunications>();}
        public static bool Muted(ulong id)=>muted.Contains(id);
        public static void ReceiveText(string name,string message,bool team)
        {
            messages.Add(new ChatLine{Text=(team?"[阵营] ":"[全体] ")+name+"："+message,
                Team=team,Received=Time.unscaledTime});
            if(!Visible)unread=Mathf.Min(99,unread+1);
            if(messages.Count>50)messages.RemoveAt(0);
        }
        void Update()
        {
            local=null;
            foreach(var actor in NetworkFpsActor.All)if(actor.IsSpawned && actor.IsLocalPlayer){local=actor;break;}
            if(local==null)
            {
                if(wasConnected){messages.Clear();muted.Clear();unread=0;Visible=false;StopMic();}
                wasConnected=false;return;
            }
            wasConnected=true;
            if(Input.GetKeyDown(KeyCode.Return))
            {
                if(Visible){if(text.Trim().Length==0 || SendCurrent())Visible=false;}
                else {Visible=true;focusInput=true;}
            }
            if(Visible){unread=0;if(Input.GetKeyDown(KeyCode.Escape))CloseForEscape();}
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
                local.SendVoice(packet,team,brainListening);
            }
        }
        public static bool CloseForEscape()
        {
            if(escapeFrame==Time.frameCount)return true;
            if(!Visible)return false;
            Visible=false;escapeFrame=Time.frameCount;return true;
        }
        bool SendCurrent()
        {
            if(local==null || text.Trim().Length==0 || Time.unscaledTime<nextSend)return false;
            local.SendChat(text,team);text="";nextSend=Time.unscaledTime+.75f;
            scroll.y=float.MaxValue;return true;
        }
        void DrawFeed(float width,float height)
        {
            if(feedStyle==null)feedStyle=new GUIStyle(GUI.skin.label){fontSize=14,wordWrap=true,richText=false};
            float feedWidth=Mathf.Min(380f,width*.32f);
            float bottom=Mathf.Min(height*.45f,330f);
            Color previous=GUI.color;
            int shown=0;
            for(int i=messages.Count-1;i>=0 && shown<3;i--)
            {
                var line=messages[i];float age=Time.unscaledTime-line.Received;
                if(age>=11f)break;
                float alpha=Mathf.Clamp01((11f-age)/2f);
                var content=new GUIContent(line.Text);
                float lineHeight=Mathf.Min(58f,feedStyle.CalcHeight(content,feedWidth));
                bottom-=lineHeight;
                var rect=new Rect(18,bottom,feedWidth,lineHeight);
                GUI.color=new Color(0,0,0,.85f*alpha);
                GUI.Label(new Rect(rect.x+1,rect.y+1,rect.width,rect.height),content,feedStyle);
                GUI.color=line.Team?new Color(.52f,.88f,1f,alpha):new Color(1f,1f,1f,alpha);
                GUI.Label(rect,content,feedStyle);
                bottom-=4;shown++;
            }
            GUI.color=previous;
        }
        public static bool ChatButtonContains(Vector2 screenPoint)
        {
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f);
            var point=new Vector2(screenPoint.x/scale,(Screen.height-screenPoint.y)/scale);
            return new Rect(Screen.width/scale-114,96,96,38).Contains(point);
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
        void StopMic(){if(mic&&local!=null&&local.IsSpawned)local.EndBrainVoice();if(capture!=null){Microphone.End(device);Destroy(capture);capture=null;}mic=false;}
        void OnApplicationPause(bool pause){if(pause)StopMic();}
        void OnGUI()
        {
            if(local==null)return;
            var previous=GUI.matrix;int depth=GUI.depth;GUI.depth=-80;
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f),w=Screen.width/scale,h=Screen.height/scale;
            GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            if(GUI.Button(new Rect(w-114,96,96,38),unread>0?"聊天 "+unread:"聊天"))
            {Visible=!Visible;focusInput=Visible;}
            if(!Visible)DrawFeed(w,h);
            if(Visible)
            {
                GUILayout.BeginArea(new Rect(24,90,440,Mathf.Min(540,h-110)),GUI.skin.box);
                GUILayout.BeginHorizontal();
                if(GUILayout.Button(team?"阵营频道":"全体频道"))team=!team;
                if(GUILayout.Button(mic?"关闭麦克风":"开启麦克风")){if(mic)StopMic();else StartMic();}
                if(GUILayout.Button(brainListening?"小冉听令 开":"小冉听令 关"))brainListening=!brainListening;
                if(GUILayout.Button("收起"))Visible=false;
                GUILayout.EndHorizontal();
                scroll=GUILayout.BeginScrollView(scroll,GUILayout.Height(240));
                foreach(var message in messages)GUILayout.Label(message.Text);
                GUILayout.EndScrollView();
                GUI.SetNextControlName("RoomChatInput");
                text=GUILayout.TextField(text,160,GUILayout.Height(38));
                if(focusInput){GUI.FocusControl("RoomChatInput");focusInput=false;}
                if(GUILayout.Button("发送",GUILayout.Height(36)))SendCurrent();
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
        void OnDestroy(){StopMic();Visible=false;messages.Clear();muted.Clear();unread=0;}
    }
}
