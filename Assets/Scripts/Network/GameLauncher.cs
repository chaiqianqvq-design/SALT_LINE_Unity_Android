using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.Networking;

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
        private string nameText="游骑兵",codeText="",ipText="127.0.0.1";
        private string status="选择训练或创建/加入房间";
        private string roomCode="",roomToken="",hostAddress="";
        private int mapIndex=0,capacity=8;
        private bool listed=true,showSettings=false,showPause=false,busy=false;
        private bool reconnecting=false,shouldReconnect=false;
        private Coroutine heartbeatRoutine;
        private RoomRecord[] rooms=Array.Empty<RoomRecord>();
        private Vector2 lobbyScroll;
        private bool showOnline;
        private GUISkin readableSkin;
        private NetworkManager manager;
        private Camera menuCamera;
        void Awake(){Instance=this;Application.runInBackground=true;Time.fixedDeltaTime=1f/Rulebook.TickRate;}
        void Start()
        {
            Screen.orientation=ScreenOrientation.LandscapeLeft;
            GameSettings.Apply();manager=NetworkManager.Singleton;
            menuCamera=GameObject.Find("MenuCamera")?.GetComponent<Camera>();
            manager.NetworkConfig.ConnectionApproval=true;
            manager.ConnectionApprovalCallback=ApproveConnection;
            manager.OnClientDisconnectCallback+=ClientDisconnected;
            WorldFactory.Instance.Build(mapIndex);
            StartCoroutine(GetRooms());
        }
        void OnDestroy()
        {
            if(manager!=null)manager.OnClientDisconnectCallback-=ClientDisconnected;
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
            var req=new RoomRequest{name=nameText,map=mapIndex==1?"tidal":"junction",capacity=capacity,port=GamePort,listed=listed};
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
            roomCode=found.code;roomToken=found.token;hostAddress=found.hostIp;
            GamePort=(ushort)found.port;
            shouldReconnect=true;
            WorldFactory.Instance.Build(found.map=="tidal"?1:0);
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
        void Update()
        {
            if(menuCamera!=null)
            {
                menuCamera.gameObject.SetActive(!manager.IsListening);
                menuCamera.enabled=!manager.IsListening;
            }
            if(!manager.IsListening)MobileInput.Deactivate();
            if(Input.GetKeyDown(KeyCode.Escape))showPause=!showPause;
        }
        void OnGUI()
        {
            if(manager==null)return;
            Matrix4x4 oldMatrix=GUI.matrix;
            GUISkin oldSkin=GUI.skin;
            if(readableSkin==null)
            {
                readableSkin=Instantiate(oldSkin);
                readableSkin.label.fontSize=20;readableSkin.label.wordWrap=true;
                readableSkin.button.fontSize=20;readableSkin.button.fixedHeight=44;
                readableSkin.textField.fontSize=20;readableSkin.textField.fixedHeight=38;
                readableSkin.toggle.fontSize=20;readableSkin.toggle.fixedHeight=36;
                readableSkin.box.fontSize=20;
            }
            Rect safe=Screen.safeArea;
            float scale=safe.height/720f;
            GUI.matrix=Matrix4x4.TRS(new Vector3(safe.x,Screen.height-safe.yMax,0),Quaternion.identity,new Vector3(scale,scale,1));
            GUI.skin=readableSkin;
            try {DrawInterface(safe.width/scale,720f);}
            finally {GUI.matrix=oldMatrix;GUI.skin=oldSkin;}
        }
        void DrawInterface(float w,float h)
        {
            if(!manager.IsListening&&!reconnecting)
            {
                GUILayout.BeginArea(new Rect(28,24,Mathf.Min(660,w-56),h-48),GUI.skin.box);
                lobbyScroll=GUILayout.BeginScrollView(lobbyScroll);
                GUILayout.Label("SALT LINE · 盐线");
                GUILayout.Label("地图: "+(mapIndex==0?"铸轨街区":"沉降渠 · 潮汐泵厅"));
                GUILayout.BeginHorizontal();if(GUILayout.Button("铸轨街区",GUILayout.Width(180))){mapIndex=0;WorldFactory.Instance.Build(mapIndex);}
                if(GUILayout.Button("潮汐泵厅",GUILayout.Width(180))){mapIndex=1;WorldFactory.Instance.Build(mapIndex);}GUILayout.EndHorizontal();
                if(GUILayout.Button("单人训练",GUILayout.Width(320),GUILayout.Height(44)))StartTraining();
                GUILayout.Space(12);
                if(GUILayout.Button(showOnline?"收起联机大厅":"联机大厅"))showOnline=!showOnline;
                if(showOnline)
                {
                GUILayout.Label("玩家代号");nameText=GUILayout.TextField(nameText,18,GUILayout.Width(330));
                GUILayout.Label("大厅协调服务 HTTPS/HTTP 地址（不是游戏服务器）");
                CoordinatorUrl=GUILayout.TextField(CoordinatorUrl,GUILayout.Width(600));
                GUILayout.BeginHorizontal();GUILayout.Label("容量: "+capacity,GUILayout.Width(70));capacity=Mathf.RoundToInt(GUILayout.HorizontalSlider(capacity,2,8,GUILayout.Width(200)));listed=GUILayout.Toggle(listed,"公开房间");GUILayout.EndHorizontal();
                if(GUILayout.Button("建立联机房间（UDP "+GamePort+"）",GUILayout.Width(320),GUILayout.Height(44)))CreateRoom();
                GUILayout.BeginHorizontal();GUILayout.Label("房码:",GUILayout.Width(60));codeText=GUILayout.TextField(codeText,5,GUILayout.Width(140));
                if(GUILayout.Button("加入房间",GUILayout.Width(150)))JoinRoom(codeText);
                if(GUILayout.Button("刷新公开房间",GUILayout.Width(160)))StartCoroutine(GetRooms());GUILayout.EndHorizontal();
                foreach(var r in rooms)
                {
                    GUILayout.BeginHorizontal();GUILayout.Label($"{r.code}  {r.map}   {r.players}/{r.capacity}",GUILayout.Width(310));
                    if(GUILayout.Button("加入",GUILayout.Width(70)))JoinRoom(r.code);GUILayout.EndHorizontal();
                }
                }
                GUILayout.Label(status);
                if(GUILayout.Button(showSettings?"收起设置":"操作 / 画质设置",GUILayout.Width(260)))showSettings=!showSettings;
                if(showSettings)DrawSettings();
                GUILayout.EndScrollView();
                GUILayout.EndArea();
                return;
            }
            var local=FindLocal();
            if(local!=null)
            {
                GUILayout.BeginArea(new Rect(12,12,350,158),GUI.skin.box);
                var s=local.State;
                GUILayout.Label($"HP {s.hp}   击杀 {s.kills} / 阵亡 {s.deaths}");
                GUILayout.Label($"{(s.weapon==0?"DL-24":"AWM")}  {s.Ammo} / {s.Reserve}");
                if(NetworkRound.Instance!=null)
                    GUILayout.Label($"剩余 {NetworkRound.Instance.SecondsLeft/60:00}:{NetworkRound.Instance.SecondsLeft%60:00}  阶段 {NetworkRound.Instance.Phase.Value}");
                GUILayout.Label(roomCode==""?"单人训练":"房间码: "+roomCode);
                GUILayout.EndArea();
                GUI.Label(new Rect(w/2-15,h/2-14,60,60),"+");
            }
            if(manager.IsHost && !Practice && NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value!=1)
                if(GUI.Button(new Rect(w-220,10,200,58),"房主开始对局"))StartOnlineMatch();
            if(GUI.Button(new Rect(w-90,10,80,48),"菜单"))showPause=!showPause;
            if(showPause)
            {
                GUI.Box(new Rect(w*.36f,h*.16f,w*.28f,h*.63f),"对局菜单");
                GUILayout.BeginArea(new Rect(w*.39f,h*.23f,w*.22f,h*.50f));
                if(GUILayout.Button("继续",GUILayout.Height(44)))showPause=false;
                if(GUILayout.Button("设置",GUILayout.Height(44)))showSettings=!showSettings;
                if(showSettings)DrawSettings();
                if(GUILayout.Button("退出对局",GUILayout.Height(44)))LeaveGame();
                GUILayout.EndArea();
            }
            if(reconnecting)GUI.Label(new Rect(w/2-160,h/2-30,360,60),status);
        }
        NetworkFpsActor FindLocal()
        {
            foreach(var p in NetworkFpsActor.All)if(p!=null&&p.IsSpawned&&p.IsOwner)return p;
            return null;
        }
        void DrawSettings()
        {
            GUILayout.Label("触控灵敏度 "+GameSettings.Touch.ToString("F2"));GameSettings.Touch=GUILayout.HorizontalSlider(GameSettings.Touch,.25f,3f);
            GUILayout.Label("开镜灵敏度 "+GameSettings.Scope.ToString("F2"));GameSettings.Scope=GUILayout.HorizontalSlider(GameSettings.Scope,.2f,1.6f);
            GUILayout.Label("开镜模式 "+new[]{"点击切换","按住","混合"}[GameSettings.AimMode]);
            if(GUILayout.Button("切换开镜模式"))GameSettings.AimMode=(GameSettings.AimMode+1)%3;
            GameSettings.AutoSprint=GUILayout.Toggle(GameSettings.AutoSprint,"摇杆自动疾跑");
            GameSettings.InvertTouch=GUILayout.Toggle(GameSettings.InvertTouch,"反转触控视角");
            GUILayout.Label("陀螺仪模式 "+GameSettings.Gyro);if(GUILayout.Button("切换陀螺仪: 关/开镜/总是"))GameSettings.Gyro=(GameSettings.Gyro+1)%3;
            GUILayout.Label("音量 "+GameSettings.Volume.ToString("F2"));GameSettings.Volume=GUILayout.HorizontalSlider(GameSettings.Volume,0,1);
            GUILayout.Label("触控控件透明度");PlayerPrefs.SetFloat("hudAlpha",GUILayout.HorizontalSlider(PlayerPrefs.GetFloat("hudAlpha",.68f),.24f,1f));
            if(GUILayout.Button("画质档位: "+GameSettings.Quality))GameSettings.Quality=(GameSettings.Quality+1)%Mathf.Max(1,QualitySettings.names.Length);
            if(GUILayout.Button("目标帧率: "+GameSettings.Fps))GameSettings.Fps=GameSettings.Fps==60?90:GameSettings.Fps==90?120:30;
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
