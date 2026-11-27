using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

namespace SaltLine
{
    [Serializable] public class RoomReply
    {
        public bool ok;
        public string error,code,token,map,hostIp,phase;
        public int port,capacity,players;
    }
    [Serializable] public class RoomRecord
    {
        public string code,map,phase;
        public int players,capacity;
    }
    [Serializable] public class RoomList {public bool ok;public RoomRecord[] rooms;}
    [Serializable] public class RoomRequest { public string name,map;public int capacity,port;public bool listed=true; }
    [Serializable] public class TokenRequest {public string name,token;}

    // Service only manages room discovery/session tokens. Gameplay always runs on the host's Android/PC client.
    public sealed class GameLauncher : MonoBehaviour
    {
        public static GameLauncher Instance {get;private set;}
        public static bool Practice {get;private set;}
        public string CoordinatorUrl="http://127.0.0.1:3001";
        public ushort GamePort=7777;
        private string nameText="游骑兵",codeText="";
        private string status="选地图后开始训练，或进入联机大厅。";
        private string roomCode="",roomToken="",hostAddress="";
        private int mapIndex=0,capacity=8;
        private bool listed=true,showSettings=false,showPause=false,busy=false;
        private bool reconnecting=false,shouldReconnect=false;
        private Coroutine heartbeatRoutine;
        private RoomRecord[] rooms=Array.Empty<RoomRecord>();
        private Vector2 lobbyScroll,settingsScroll;
        private bool showOnline,wasListening,lightingHigh;
        private GUISkin menuSkin;
        private GUIStyle titleStyle, sectionStyle, primaryStyle, selectedStyle, captionStyle;
        private readonly List<Texture2D> uiTextures=new List<Texture2D>();
        private Volume highGrade;
        private float frameSampleSeconds;
        private int frameSampleCount, measuredFps;
        private static readonly int[] FrameRateOptions={30,60,90,120};
        private static readonly Color Panel=new Color(.037f,.064f,.075f,.98f);
        private static readonly Color Card=new Color(.067f,.111f,.123f,1f);
        private static readonly Color Accent=new Color(.99f,.68f,.34f,1f);
        private static readonly Color Ink=new Color(.91f,.95f,.95f,1f);
        private static readonly Color Muted=new Color(.62f,.74f,.76f,1f);
        private NetworkManager manager;
        private Camera menuCamera;
        private Vector3 yardCameraPosition;
        private Quaternion yardCameraRotation;
        private int menuCameraMap=-1;
        void Awake(){Instance=this;Application.runInBackground=true;Time.fixedDeltaTime=1f/Rulebook.TickRate;}
        void Start()
        {
            Screen.orientation=ScreenOrientation.LandscapeLeft;
            GameSettings.Apply();manager=NetworkManager.Singleton;
            menuCamera=GameObject.Find("MenuCamera")?.GetComponent<Camera>();
            if(menuCamera!=null)
            {
                yardCameraPosition=menuCamera.transform.position;
                yardCameraRotation=menuCamera.transform.rotation;
            }
            highGrade=GameObject.Find("High_ColorGrading")?.GetComponent<Volume>();
            SyncLighting();
            manager.NetworkConfig.ConnectionApproval=true;
            manager.ConnectionApprovalCallback=ApproveConnection;
            manager.OnClientDisconnectCallback+=ClientDisconnected;
            WorldFactory.Instance.Build(mapIndex);
            StartCoroutine(GetRooms());
        }
        void OnDestroy()
        {
            if(manager!=null)manager.OnClientDisconnectCallback-=ClientDisconnected;
            if(menuSkin!=null)Destroy(menuSkin);
            foreach(var texture in uiTextures)Destroy(texture);
        }
        void ApproveConnection(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse response)
        {
            response.Approved=manager.ConnectedClientsIds.Count<capacity;
            response.CreatePlayerObject=response.Approved;
            if(!response.Approved)response.Reason="Room full (2-8)";
            // TODO: verify session token against coordinator; presence checking is not anti-cheat security.
            if(response.Approved&&req.Payload!=null)
                RejoinState.RememberToken(req.ClientNetworkId,Encoding.UTF8.GetString(req.Payload));
        }
        void ClientDisconnected(ulong clientId)
        {
            if(manager==null || manager.IsServer || !shouldReconnect || reconnecting)return;
            status="网络连接断开，尝试在 45 秒内重连";
            StartCoroutine(ReconnectLoop());
        }
        IEnumerator ReconnectLoop()
        {
            reconnecting=true;float until=Time.realtimeSinceStartup+Rulebook.GraceSeconds;
            while(shouldReconnect && Time.realtimeSinceStartup<until)
            {
                if(manager.IsListening || manager.ShutdownInProgress)
                {yield return new WaitForSecondsRealtime(1f);continue;}
                if(roomCode!="" && roomToken!="")
                    yield return Post($"/v1/rooms/{roomCode}/resume",new TokenRequest{token=roomToken},reply=>
                    { if(reply!=null && reply.ok){hostAddress=reply.hostIp;GamePort=(ushort)reply.port;} });
                ConfigureClient(hostAddress,GamePort);
                manager.NetworkConfig.ConnectionData=Encoding.UTF8.GetBytes(roomToken);
                manager.StartClient();
                float started=Time.realtimeSinceStartup;
                while(manager.IsListening && !manager.IsConnectedClient && Time.realtimeSinceStartup-started<5f)
                    yield return null;
                if(manager.IsConnectedClient){status="重连成功";reconnecting=false;yield break;}
                if(manager.IsListening)manager.Shutdown();
                yield return new WaitForSecondsRealtime(3f);
            }
            status="超过 45 秒重连窗口，需重新加入房间";
            reconnecting=false;shouldReconnect=false;
        }
        void ConfigureHost()
        {
            var transport=manager.GetComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1",GamePort,"0.0.0.0");
            manager.NetworkConfig.ConnectionData=Encoding.UTF8.GetBytes(roomToken);
        }
        void ConfigureClient(string ip,ushort port)
        {
            manager.GetComponent<UnityTransport>().SetConnectionData(ip,port);
        }
        void StartTraining()
        {
            if(busy||manager.IsListening)return;
            Practice=true;roomToken="";capacity=8;busy=true;
            WorldFactory.Instance.Build(mapIndex);
            ConfigureHost();
            if(!manager.StartHost()){status="训练启动失败";busy=false;return;}
            StartCoroutine(AfterHostStarted(false));
        }
        void CreateRoom()
        {
            if(busy||manager.IsListening)return;
            Practice=false;busy=true;roomToken="";capacity=Mathf.Clamp(capacity,2,8);
            WorldFactory.Instance.Build(mapIndex);ConfigureHost();
            if(!manager.StartHost()){status="主机启动失败";busy=false;return;}
            StartCoroutine(AfterHostStarted(true));
        }
        IEnumerator AfterHostStarted(bool online)
        {
            float deadline=Time.realtimeSinceStartup+5f;
            while((NetworkRound.Instance==null||!NetworkRound.Instance.IsSpawned) && Time.realtimeSinceStartup<deadline)
                yield return null;
            NetworkRound.Instance?.ConfigureHost(mapIndex);
            if(!online)
            {
                NetworkRound.Instance?.StartMatch();busy=false;status="单人训练";yield break;
            }
            var req=new RoomRequest{name=nameText,map=Arenas.Id(mapIndex),capacity=capacity,port=GamePort,listed=listed};
            yield return Post("/v1/rooms",req,reply=>{
                if(reply==null||!reply.ok) {status="发布房间失败: "+(reply?.error??"无法连接协调服务");return;}
                roomCode=reply.code;roomToken=reply.token;
                status="房间 "+roomCode+" 已创建，等待至少一位玩家加入";
                heartbeatRoutine=StartCoroutine(HeartbeatLoop());
            });
            busy=false;
        }
        void JoinRoom(string code)
        {
            if(busy||manager.IsListening||string.IsNullOrWhiteSpace(code))return;
            busy=true;Practice=false;
            StartCoroutine(JoinRoutine(code.Trim().ToUpperInvariant()));
        }
        IEnumerator JoinRoutine(string code)
        {
            RoomReply found=null;
            yield return Post($"/v1/rooms/{code}/join",new TokenRequest{name=nameText},reply=>found=reply);
            busy=false;
            if(found==null||!found.ok){status="加入失败: "+(found?.error??"无响应");yield break;}
            int joinedMap=Arenas.IndexOf(found.map);
            if(joinedMap<0)
            {
                status="此房间的地图需要更新游戏版本";
                yield break;
            }
            roomCode=found.code;roomToken=found.token;hostAddress=found.hostIp;
            GamePort=(ushort)found.port;
            shouldReconnect=true;
            mapIndex=joinedMap;
            WorldFactory.Instance.Build(mapIndex);
            ConfigureClient(hostAddress,GamePort);
            manager.NetworkConfig.ConnectionData=Encoding.UTF8.GetBytes(roomToken);
            if(!manager.StartClient()){status="网络连接启动失败";yield break;}
            status="尝试直连房主 "+hostAddress+":"+GamePort;
            heartbeatRoutine=StartCoroutine(HeartbeatLoop());
        }
        void StartOnlineMatch()
        {
            if(!manager.IsHost || Practice)return;
            if(manager.ConnectedClientsIds.Count<2){status="至少需要两名已连接的玩家";return;}
            NetworkRound.Instance?.StartMatch();
            StartCoroutine(Post($"/v1/rooms/{roomCode}/start",new TokenRequest{token=roomToken},reply=>
            {if(reply==null||!reply.ok)status="大厅开局状态同步失败";}));
        }
        IEnumerator HeartbeatLoop()
        {
            while(manager.IsListening && roomCode!="" && roomToken!="")
            {
                yield return Post($"/v1/rooms/{roomCode}/heartbeat",new TokenRequest{token=roomToken},_=>{});
                yield return new WaitForSecondsRealtime(8f);
            }
        }
        IEnumerator GetRooms()
        {
            using(var req=UnityWebRequest.Get(CoordinatorUrl.TrimEnd('/')+"/v1/rooms"))
            {
                req.timeout=5;yield return req.SendWebRequest();
                if(req.result==UnityWebRequest.Result.Success)
                {
                    try {rooms=JsonUtility.FromJson<RoomList>(req.downloadHandler.text).rooms??Array.Empty<RoomRecord>();}
                    catch {rooms=Array.Empty<RoomRecord>();}
                }
            }
        }
        IEnumerator Post(string path,object body,Action<RoomReply> done)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(JsonUtility.ToJson(body));
            using(var req=new UnityWebRequest(CoordinatorUrl.TrimEnd('/')+path,"POST"))
            {
                req.uploadHandler=new UploadHandlerRaw(bytes);
                req.downloadHandler=new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type","application/json");
                req.timeout=7;yield return req.SendWebRequest();
                RoomReply reply=null;
                try {reply=JsonUtility.FromJson<RoomReply>(req.downloadHandler.text);} catch {}
                done?.Invoke(reply);
            }
        }
        void LeaveGame()
        {
            shouldReconnect=false;reconnecting=false;
            if(!string.IsNullOrEmpty(roomCode)&&!string.IsNullOrEmpty(roomToken))
                StartCoroutine(Post($"/v1/rooms/{roomCode}/leave",new TokenRequest{token=roomToken},_=>{}));
            MobileInput.Deactivate();
            manager.Shutdown();
            roomCode="";roomToken="";Practice=false;showPause=false;busy=false;
            status="已离开对局";
        }
        void OnApplicationFocus(bool focused)
        {
            if(focused)GameSettings.ApplyFrameRate();
        }

        void OnApplicationPause(bool paused)
        {
            if(!paused)GameSettings.ApplyFrameRate();
        }

        void SyncLighting()
        {
            lightingHigh=GameSettings.HighQuality;
            if(highGrade!=null)highGrade.weight=lightingHigh?1f:0f;
            WorldFactory.Instance?.ApplyLighting(lightingHigh);
        }

        void Update()
        {
            if(manager==null)return;
            bool listening=manager.IsListening;
            if(wasListening!=listening)
            {
                wasListening=listening;
                showPause=false;
                showSettings=false;
                GameSettings.ApplyFrameRate();
            }
            if(menuCamera!=null && menuCamera.gameObject.activeSelf==listening)
                menuCamera.gameObject.SetActive(!listening);
            if(!listening)
            {
                MobileInput.Deactivate();
                UpdateMenuCamera();
            }
            if(Input.GetKeyDown(KeyCode.Escape))
            {
                if(showSettings)showSettings=false;
                else if(listening)TogglePause();
            }
            if(lightingHigh!=GameSettings.HighQuality)SyncLighting();
            frameSampleSeconds+=Time.unscaledDeltaTime;
            frameSampleCount++;
            if(frameSampleSeconds>=.5f)
            {
                measuredFps=Mathf.RoundToInt(frameSampleCount/frameSampleSeconds);
                frameSampleSeconds=0;
                frameSampleCount=0;
            }
        }

        void UpdateMenuCamera()
        {
            int shownMap=WorldFactory.Instance.Index;
            if(menuCamera==null||menuCameraMap==shownMap)return;
            menuCameraMap=shownMap;
            if(shownMap==1)
            {
                menuCamera.transform.position=new Vector3(-10.5f,1.66f,-11.8f);
                menuCamera.transform.LookAt(new Vector3(-5.5f,2.55f,2.6f));
            }
            else if(shownMap==2)
            {
                menuCamera.transform.position=new Vector3(9.2f,1.69f,-19.4f);
                menuCamera.transform.LookAt(new Vector3(7.6f,2.8f,3.4f));
            }
            else menuCamera.transform.SetPositionAndRotation(yardCameraPosition,yardCameraRotation);
        }

        void TogglePause()
        {
            showPause=!showPause;
            showSettings=false;
            if(showPause)MobileInput.Deactivate();
            else if(FindLocal()!=null)MobileInput.Activate();
        }

        Texture2D Swatch(Color color)
        {
            var texture=new Texture2D(1,1,TextureFormat.RGBA32,false);
            texture.SetPixel(0,0,color);
            texture.Apply(false,true);
            uiTextures.Add(texture);
            return texture;
        }

        void Paint(GUIStyle style,Color fill,Color hover,Color text)
        {
            style.border=new RectOffset();
            style.normal.background=Swatch(fill);
            style.hover.background=Swatch(hover);
            style.active.background=style.hover.background;
            style.focused.background=style.normal.background;
            style.normal.textColor=style.hover.textColor=style.active.textColor=style.focused.textColor=text;
        }

        void CreateMenuStyles(GUISkin source)
        {
            menuSkin=Instantiate(source);
            menuSkin.label.fontSize=19;
            menuSkin.label.wordWrap=true;
            menuSkin.label.normal.textColor=Ink;
            menuSkin.button.fontSize=19;
            menuSkin.button.fontStyle=FontStyle.Bold;
            menuSkin.button.fixedHeight=48;
            menuSkin.button.padding=new RectOffset(12,12,6,6);
            Paint(menuSkin.button,Card,new Color(.12f,.21f,.23f),Ink);
            menuSkin.textField.fontSize=19;
            menuSkin.textField.fixedHeight=42;
            menuSkin.textField.padding=new RectOffset(12,12,9,9);
            Paint(menuSkin.textField,new Color(.020f,.046f,.055f),Card,Ink);
            menuSkin.toggle.fontSize=19;
            menuSkin.toggle.normal.textColor=menuSkin.toggle.onNormal.textColor=Ink;
            menuSkin.box.border=new RectOffset();
            menuSkin.box.normal.background=Swatch(Panel);
            menuSkin.box.normal.textColor=Ink;
            primaryStyle=new GUIStyle(menuSkin.button);
            Paint(primaryStyle,Accent,new Color(1f,.77f,.48f),Panel);
            selectedStyle=new GUIStyle(menuSkin.button);
            Paint(selectedStyle,new Color(.15f,.31f,.32f),new Color(.20f,.38f,.38f),Ink);
            titleStyle=new GUIStyle(menuSkin.label){fontSize=46,fontStyle=FontStyle.Bold};
            sectionStyle=new GUIStyle(menuSkin.label){fontSize=25,fontStyle=FontStyle.Bold};
            captionStyle=new GUIStyle(menuSkin.label){fontSize=16};
            captionStyle.normal.textColor=Muted;
        }

        void OnGUI()
        {
            if(manager==null)return;
            Matrix4x4 oldMatrix=GUI.matrix;
            GUISkin oldSkin=GUI.skin;
            if(menuSkin==null)CreateMenuStyles(oldSkin);
            Rect safe=Screen.safeArea;
            float scale=Mathf.Min(safe.height/720f,safe.width/700f);
            if(scale<=0f)return;
            GUI.matrix=Matrix4x4.TRS(new Vector3(safe.x,Screen.height-safe.yMax,0),Quaternion.identity,new Vector3(scale,scale,1));
            GUI.skin=menuSkin;
            try {DrawInterface(safe.width/scale,safe.height/scale);}
            finally {GUI.matrix=oldMatrix;GUI.skin=oldSkin;}
        }

        void DrawInterface(float w,float h)
        {
            bool inGame=manager.IsListening;
            if(!inGame&&!reconnecting)
            {
                if(showSettings)DrawSettingsPanel(w,h);
                else DrawLobby(w,h);
                return;
            }
            var local=FindLocal();
            if(local!=null)
            {
                GUI.Box(new Rect(16,16,306,132),"");
                GUILayout.BeginArea(new Rect(30,24,280,112));
                var s=local.State;
                GUILayout.Label($"{(s.weapon==0?"DL-24":"AWM")}    {s.Ammo} / {s.Reserve}",sectionStyle);
                GUILayout.Label($"生命 {s.hp}  ·  击杀 {s.kills}  /  阵亡 {s.deaths}");
                if(NetworkRound.Instance!=null)
                    GUILayout.Label($"剩余 {NetworkRound.Instance.SecondsLeft/60:00}:{NetworkRound.Instance.SecondsLeft%60:00}   ·   {(roomCode==""?"单人训练":roomCode)}",captionStyle);
                GUILayout.EndArea();
                if(!showPause)GUI.Label(new Rect(w*.5f-5,h*.5f-13,24,30),"+");
            }
            if(manager.IsHost && !Practice && NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value!=1)
                if(GUI.Button(new Rect(w-316,16,190,48),"房主开始对局",primaryStyle))StartOnlineMatch();
            if(GUI.Button(new Rect(w-108,16,92,48),"菜单"))TogglePause();
            if(showSettings)DrawSettingsPanel(w,h);
            else if(showPause)
            {
                var area=new Rect((w-368)*.5f,(h-265)*.5f,368,265);
                GUI.Box(area,"");
                GUILayout.BeginArea(new Rect(area.x+24,area.y+16,area.width-48,area.height-32));
                GUILayout.Label("对局菜单",sectionStyle);
                GUILayout.Space(8);
                if(GUILayout.Button("继续",primaryStyle))TogglePause();
                if(GUILayout.Button("设置"))OpenSettings();
                if(GUILayout.Button("退出对局"))LeaveGame();
                GUILayout.EndArea();
            }
            if(reconnecting)GUI.Label(new Rect(w*.5f-180,h*.5f-30,360,60),status);
        }

        void DrawLobby(float w,float h)
        {
            float width=Mathf.Min(620f,w-48f);
            var area=new Rect(24,24,width,h-48);
            GUI.Box(area,"");
            GUILayout.BeginArea(new Rect(area.x+24,area.y+20,width-48,area.height-40));
            GUILayout.BeginHorizontal();
            GUILayout.Label("SALT LINE",titleStyle);
            if(GUILayout.Button("设置",GUILayout.Width(88)))OpenSettings();
            GUILayout.EndHorizontal();
            GUILayout.Label("盐线  /  选择作战区域",captionStyle);
            GUILayout.Space(18);
            lobbyScroll=GUILayout.BeginScrollView(lobbyScroll);
            GUILayout.BeginHorizontal();
            for(int i=0;i<Arenas.Count;i++)MapButton(Arenas.Name(i),i);
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("开始单人训练",primaryStyle))StartTraining();
            if(GUILayout.Button(showOnline?"收起联机":"联机大厅"))showOnline=!showOnline;
            GUILayout.EndHorizontal();
            if(showOnline)
            {
                GUILayout.Space(16);
                GUILayout.Label("联机大厅",sectionStyle);
                GUILayout.Label("玩家代号",captionStyle);
                nameText=GUILayout.TextField(nameText,18);
                GUILayout.Label("大厅协调服务地址",captionStyle);
                CoordinatorUrl=GUILayout.TextField(CoordinatorUrl);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"容量 {capacity}",GUILayout.Width(70));
                capacity=Mathf.RoundToInt(GUILayout.HorizontalSlider(capacity,2,8));
                listed=GUILayout.Toggle(listed,"公开房间",GUILayout.Width(120));
                GUILayout.EndHorizontal();
                if(GUILayout.Button("创建联机房间"))CreateRoom();
                GUILayout.BeginHorizontal();
                codeText=GUILayout.TextField(codeText,5,GUILayout.MinWidth(85));
                if(GUILayout.Button("加入房间",GUILayout.Width(132)))JoinRoom(codeText);
                if(GUILayout.Button("刷新房间",GUILayout.Width(132)))StartCoroutine(GetRooms());
                GUILayout.EndHorizontal();
                foreach(var room in rooms)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label($"{room.code}  ·  {(Arenas.IndexOf(room.map)>=0?Arenas.Name(Arenas.IndexOf(room.map)):room.map)}  ·  {room.players}/{room.capacity}");
                    if(GUILayout.Button("加入",GUILayout.Width(82)))JoinRoom(room.code);
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.Space(12);
            GUILayout.Label(status,captionStyle);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void MapButton(string title,int index)
        {
            if(GUILayout.Button(title,mapIndex==index?selectedStyle:GUI.skin.button)&&mapIndex!=index)
            {
                mapIndex=index;
                WorldFactory.Instance.Build(mapIndex);
            }
        }

        void OpenSettings()
        {
            settingsScroll=Vector2.zero;
            showSettings=true;
        }

        void DrawSettingsPanel(float w,float h)
        {
            var area=new Rect((w-Mathf.Min(720,w-48))*.5f,24,Mathf.Min(720,w-48),h-48);
            GUI.Box(area,"");
            GUILayout.BeginArea(new Rect(area.x+24,area.y+20,area.width-48,area.height-40));
            GUILayout.BeginHorizontal();
            GUILayout.Label("设置",titleStyle);
            if(GUILayout.Button("返回",GUILayout.Width(96)))showSettings=false;
            GUILayout.EndHorizontal();
            GUILayout.Space(8);
            settingsScroll=GUILayout.BeginScrollView(settingsScroll);
            GUILayout.Label("画面",sectionStyle);
            GUILayout.BeginHorizontal();
            QualityButton("中等 · 原最高画质",false);
            QualityButton("高 · 超采样 / 强光影",true);
            GUILayout.EndHorizontal();
            GUILayout.Label($"目标帧率  ·  实测 {measuredFps} FPS  ·  屏幕 {Screen.currentResolution.refreshRateRatio.value:F0} Hz",captionStyle);
            GUILayout.BeginHorizontal();
            foreach(int fps in FrameRateOptions)
                if(GUILayout.Button(fps.ToString(),GameSettings.Fps==fps?selectedStyle:GUI.skin.button)&&GameSettings.Fps!=fps)
                    GameSettings.Fps=fps;
            GUILayout.EndHorizontal();
            GUILayout.Space(16);
            GUILayout.Label("操控与声音",sectionStyle);
            float touch=Slider("触控灵敏度",GameSettings.Touch,.25f,3f);
            if(!Mathf.Approximately(touch,GameSettings.Touch))GameSettings.Touch=touch;
            float scope=Slider("开镜灵敏度",GameSettings.Scope,.2f,1.6f);
            if(!Mathf.Approximately(scope,GameSettings.Scope))GameSettings.Scope=scope;
            GUILayout.BeginHorizontal();
            if(GUILayout.Button("开镜 · "+AimLabel(GameSettings.AimMode)))GameSettings.AimMode=(GameSettings.AimMode+1)%3;
            if(GUILayout.Button("陀螺仪 · "+GyroLabel(GameSettings.Gyro)))GameSettings.Gyro=(GameSettings.Gyro+1)%3;
            GUILayout.EndHorizontal();
            bool autoSprint=GUILayout.Toggle(GameSettings.AutoSprint,"摇杆自动疾跑");
            if(autoSprint!=GameSettings.AutoSprint)GameSettings.AutoSprint=autoSprint;
            bool invert=GUILayout.Toggle(GameSettings.InvertTouch,"反转触控视角");
            if(invert!=GameSettings.InvertTouch)GameSettings.InvertTouch=invert;
            float volume=Slider("音量",GameSettings.Volume,0f,1f);
            if(!Mathf.Approximately(volume,GameSettings.Volume))GameSettings.Volume=volume;
            float alpha=PlayerPrefs.GetFloat("hudAlpha",.68f);
            float nextAlpha=Slider("触控控件透明度",alpha,.24f,1f);
            if(!Mathf.Approximately(alpha,nextAlpha))PlayerPrefs.SetFloat("hudAlpha",nextAlpha);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        void QualityButton(string title,bool high)
        {
            if(GUILayout.Button(title,GameSettings.HighQuality==high?selectedStyle:GUI.skin.button)
                && GameSettings.HighQuality!=high)
            {
                GameSettings.HighQuality=high;
                SyncLighting();
            }
        }

        float Slider(string label,float value,float min,float max)
        {
            GUILayout.Label($"{label}    {value:F2}",captionStyle);
            return GUILayout.HorizontalSlider(value,min,max,GUILayout.Height(24));
        }

        static string AimLabel(int mode) => mode==0?"点击":mode==1?"按住":"混合";
        static string GyroLabel(int mode) => mode==0?"关闭":mode==1?"开镜":"总是";

        NetworkFpsActor FindLocal()
        {
            foreach(var p in NetworkFpsActor.All)if(p!=null&&p.IsSpawned&&p.IsOwner)return p;
            return null;
        }
    }
    // Reconnect identity is not based on NGO's transient client id. A token maps to a 45-second state cache.
    public static class RejoinState
    {
        private struct Cache {public PlayerState state;public float until;}
        private static readonly Dictionary<ulong,string> identities=new Dictionary<ulong,string>();
        private static readonly Dictionary<string,Cache> cache=new Dictionary<string,Cache>();
        public static void RememberToken(ulong clientId,string token)
        {if(!string.IsNullOrEmpty(token))identities[clientId]=token;}
        public static void Save(ulong clientId,PlayerState state)
        {
            if(identities.TryGetValue(clientId,out var token))
                cache[token]=new Cache{state=state,until=Time.realtimeSinceStartup+Rulebook.GraceSeconds};
            identities.Remove(clientId);
        }
        public static bool TryResume(ulong clientId,out PlayerState state)
        {
            state=default;
            if(!identities.TryGetValue(clientId,out string token)||!cache.TryGetValue(token,out var entry))return false;
            if(Time.realtimeSinceStartup>entry.until){cache.Remove(token);return false;}
            cache.Remove(token);state=entry.state;return true;
        }
    }
}
