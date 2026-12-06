using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SaltLine
{
    [Serializable] public class ClassicRoleSnapshot { public int level; public bool canAddBot; public string[] panels; }
    [Serializable] public class RoomReply
    {
        public bool ok,relayAvailable,canAddBot,netStats,forceStats;
        public int level;
        public string[] panels;
        public bool classicTraining;
        public ClassicRoleSnapshot[] classicRoster;
        public BrainOrder[] brainOrders;
        public bool brainEnabled,brainVoiceEnabled;
        public string session,notice;
        public RoomOverlay overlay;
        public string error,code,token,map,hostIp,phase,challenge,punchTicket;
        public int port,capacity,players,punchPort;
    }
    [Serializable] public class RoomRecord
    {
        public string code,map,phase,hostName;
        public int players,capacity,protocol;
        public bool full;
        public RoomPlayer[] roster;
    }
    [Serializable] public class RoomPlayer { public string name; public bool host; }
    [Serializable] public class RoomList {public bool ok;public RoomRecord[] rooms;}
    [Serializable] public class RoomRequest { public string name,map;public int capacity,port,protocol;public bool listed=true,confirmRoster=true,relayCapable=true; }
    [Serializable] public class TokenRequest {public string name,token;public int protocol;}
    [Serializable] public class ApproveMemberRequest {public string token,member;}
    [Serializable] public class HostHeartbeat {public string token;public string[] connected;public int probePort;public bool ready;public LobbyBot[] bots;}
    [Serializable] public class LobbyBot {public string id,name;}

    // Gameplay always runs on the room host, including when packets are relayed.
    public sealed partial class GameLauncher : MonoBehaviour
    {
        public const int NetworkProtocol=9;
        public static GameLauncher Instance {get;private set;}
        public static bool Practice {get;private set;}
        private const string CoordinatorIp="156.254.6.107";
        private const string CoordinatorUrl="https://"+CoordinatorIp+"/gameapi";
        public ushort GamePort=7777;
        const string PlayerNameKey="lobbyPlayerNameV2";
        string activeConnectionLabel="";
        private string nameText="",codeText="";
        private string PlayerName => string.IsNullOrWhiteSpace(nameText)?"玩家":nameText.Trim();
        private string status="";
        private string roomCode="",roomToken="",hostAddress="";
        private string loadingStage="正在准备地图";
        private int loadingPercent;
        private float loadingStartedAt;
        private bool loadingMap;

        [Serializable]
        sealed class ClientConfig
        {
            public int schema;
            public int udpHandshakeSeconds;
            public int transportTimeoutSeconds;
        }

        ClientConfig clientConfig=new ClientConfig { udpHandshakeSeconds=8, transportTimeoutSeconds=8 };

        IEnumerator RefreshClientConfig()
        {
            using(var request=UnityWebRequest.Get(CoordinatorUrl+"/client-config.json"))
            {
                request.redirectLimit=0;
                request.timeout=4;
                yield return request.SendWebRequest();
                if(request.result!=UnityWebRequest.Result.Success || request.downloadedBytes>4096)yield break;
                ClientConfig next=null;
                try { next=JsonUtility.FromJson<ClientConfig>(request.downloadHandler.text); }
                catch(ArgumentException) {}
                if(next!=null && next.schema==1 && next.udpHandshakeSeconds>=4 && next.udpHandshakeSeconds<=16 &&
                    next.transportTimeoutSeconds>=4 && next.transportTimeoutSeconds<=12)
                    clientConfig=next;
            }
        }

        void SetLoadingStage(int percent,string stage)
        {
            if(percent==0)loadingStartedAt=Time.realtimeSinceStartup;
            loadingPercent=Mathf.Clamp(percent,0,100);
            loadingStage=stage;
        }

        IEnumerator PrepareMap(int index,int from,int to)
        {
            loadingMap=true;
            try
            {
                SetLoadingStage(from,"地图加载中 · 准备本地场景");
                yield return new WaitForEndOfFrame();
                SetLoadingStage(from,"地图加载中 · 生成场景与碰撞体");
                yield return new WaitForEndOfFrame();
                WorldFactory.Instance.Build(index);
                SetLoadingStage(to,"地图加载中 · 准备首帧画面");
                yield return new WaitForEndOfFrame();
            }
            finally { loadingMap=false; }
        }
        private ushort roomPort;
        private int mapIndex=0,capacity=8,settingsTab;
        private int roomMinutes=4,roomKillTarget=12,roomMode=0,roomWeaponRule=0;
        private bool listed=true,showSettings=false,showPause=false,busy=false;
        private bool reconnecting=false,shouldReconnect=false,hostReady=false;
        private Coroutine heartbeatRoutine, reconnectRoutine;
        private readonly IntegratedRoomNetwork integratedNetwork=new IntegratedRoomNetwork();
        private string directFailure;
        private RoomLatency hostProbe;
        private float gamePing;
        private float samplePingAt;
        private RoomRecord[] rooms=Array.Empty<RoomRecord>();
        private Vector2 lobbyScroll;
        private bool showOnline,wasListening;
        private int lightingTier;
        private Texture2D scopeMask;
        private GUISkin menuSkin;
        private GUIStyle titleStyle, sectionStyle, primaryStyle, selectedStyle, captionStyle;
        private GUIStyle combatNumber,combatSmall,combatCenter,combatFeed;
        private readonly List<Texture2D> uiTextures=new List<Texture2D>();
        private Volume highGrade;
        private float frameSampleSeconds;
        private int frameSampleCount, measuredFps;
        private static readonly string[] SettingsTabs={"画面","视角","按键","陀螺仪","声音","特效"};
        private static readonly string[] PressModes={"点击","长按","混合"};
        private static readonly string[] GyroModes={"关闭","开镜时","始终开启"};
        private static readonly string[] QualityPresets={"低","中","高","超高","极高","极致"};
        public bool GameplayOverlay => RoomCommunications.Visible || DeveloperDiagnostics.Visible || busy || reconnecting || showPause || showSettings ||
            WaitingForMatch || (manager!=null && manager.IsListening && CanChooseRespawnPrimary(FindLocal()));

        static bool CanChooseRespawnPrimary(NetworkFpsActor local) =>
            local!=null && local.State.hp==0 && local.State.respawnAt>0 &&
            NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value==1;
        private bool WaitingForMatch => !Practice && NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value==0 && roomCode.Length>0;
        private static readonly Color Panel=new Color(.064f,.079f,.098f,.98f);
        private static readonly Color Card=new Color(.103f,.126f,.151f,1f);
        private static readonly Color Accent=new Color(.96f,.739f,.344f,1f);
        private static readonly Color Ink=new Color(.91f,.95f,.95f,1f);
        private static readonly Color Muted=new Color(.68f,.73f,.78f,1f);
        private NetworkManager manager;
        private Camera menuCamera;
        private Vector3 yardCameraPosition;
        private Quaternion yardCameraRotation;
        private int menuCameraMap=-1;
        public int RoomCapacity=>capacity;
        void Awake(){Instance=this;Application.runInBackground=true;Time.fixedDeltaTime=1f/Rulebook.TickRate;}
        IEnumerator Start()
        {
            busy=true;
            SetLoadingStage(0,"正在初始化游戏");
            StartCoroutine(RefreshClientConfig());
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
            // Gameplay schema changed; reject old clients without changing the deployed lobby protocol.
            manager.NetworkConfig.ProtocolVersion=19;
            manager.ConnectionApprovalCallback=ApproveConnection;
            manager.OnClientDisconnectCallback+=ClientDisconnected;
            string previousName=PlayerPrefs.GetString("lobbyPlayerName","");
            nameText=PlayerPrefs.GetString(PlayerNameKey,previousName=="游骑兵"?"":previousName);
            yield return CaptureMapPreviews();
            busy=false;
        }
        void OnDestroy()
        {
            if(Instance==this)Instance=null;
            if(manager!=null)manager.OnClientDisconnectCallback-=ClientDisconnected;
            hostProbe?.Dispose();
            integratedNetwork.Dispose();
            if(lobbyOperator!=null)Destroy(lobbyOperator);
            ReleaseMapPreviews();
            if(menuSkin!=null)Destroy(menuSkin);
            if(scopeMask!=null)Destroy(scopeMask);
            foreach(var texture in uiTextures)Destroy(texture);
        }
        void ApproveConnection(NetworkManager.ConnectionApprovalRequest req, NetworkManager.ConnectionApprovalResponse response)
        {
            response.Approved=req.ClientNetworkId==NetworkManager.ServerClientId;
            response.CreatePlayerObject=response.Approved;
            if(response.Approved)return;
            if(roomCode.Length==0 || roomToken.Length==0 || NetworkFpsActor.All.Count>=capacity ||
                req.Payload==null || req.Payload.Length!=33 || !Weapons.IsPrimary(req.Payload[32]))
            {
                response.Reason="房间暂不可加入";
                return;
            }
            response.Pending=true;
            StartCoroutine(VerifyRoomMember(req.ClientNetworkId,Encoding.UTF8.GetString(req.Payload,0,32),
                req.Payload[32],response));
        }

        IEnumerator VerifyRoomMember(ulong client,string token,byte primary,NetworkManager.ConnectionApprovalResponse response)
        {
            string code=roomCode;
            yield return Post($"/v1/rooms/{code}/approve",new ApproveMemberRequest{token=roomToken,member=token},reply=>
            {
                bool unique=true;
                if(manager.IsServer)
                    foreach(ulong connected in manager.ConnectedClientsIds)
                        if(RejoinState.TryGetToken(connected,out string member) && member==token) {unique=false;break;}
                bool allowed=reply!=null && reply.ok && code==roomCode && manager.IsServer && unique
                    && NetworkFpsActor.All.Count<capacity;
                response.Approved=allowed;
                response.CreatePlayerObject=allowed;
                if(allowed)RejoinState.RememberMember(client,token,primary);
                else response.Reason="房间验证失败，请重新加入";
                response.Pending=false;
            });
        }
        void ClientDisconnected(ulong clientId)
        {
            if(manager==null || manager.IsServer || !shouldReconnect || reconnecting)return;
            status="网络连接断开，尝试在 45 秒内重连";
            reconnectRoutine=StartCoroutine(ReconnectLoop());
        }
        IEnumerator ReconnectLoop()
        {
            reconnecting=true;
            float until=Time.realtimeSinceStartup+Rulebook.GraceSeconds;
            while(shouldReconnect && Time.realtimeSinceStartup<until)
            {
                if(manager.IsListening || manager.ShutdownInProgress)
                {
                    yield return new WaitForSecondsRealtime(1f);
                    continue;
                }
                SetLoadingStage(0,"正在恢复房间会话");
                RoomReply room=null;
                yield return Post($"/v1/rooms/{roomCode}/resume",new TokenRequest{token=roomToken},reply=>room=reply);
                if(room!=null && room.ok)
                {
                    hostAddress=room.hostIp;
                    roomPort=(ushort)room.port;
                    yield return ConnectToHost(room,until);
                    if(manager.IsConnectedClient)
                    {
                        status="重连成功";
                        reconnecting=false;
                        reconnectRoutine=null;
                        if(heartbeatRoutine!=null)StopCoroutine(heartbeatRoutine);
                        heartbeatRoutine=StartCoroutine(HeartbeatLoop());
                        yield break;
                    }
                }
                yield return new WaitForSecondsRealtime(2f);
            }
            integratedNetwork.Dispose();
            status="超过 45 秒重连窗口，需重新加入房间";
            reconnectRoutine=null;
            reconnecting=false;
            shouldReconnect=false;
        }

        IEnumerator ConnectToHost(RoomReply room,float until)
        {
            directFailure="";
            activeConnectionLabel="";
            SetLoadingStage(40,"正在自动连接房间，首次使用请允许系统连接请求");
            yield return integratedNetwork.Start(room.overlay,Mathf.Min(until,Time.realtimeSinceStartup+25f),
                stage=>SetLoadingStage(stage=="permission"?40:55,stage=="permission"?
                    "等待系统联机授权":"正在建立房间网络"));
            if(!integratedNetwork.Ready)
            {
                directFailure=integratedNetwork.Failure;
                yield break;
            }
            SetLoadingStage(75,"正在建立玩家连接");
            directFailure="房主连接未建立，请检查双方网络后重试";
            yield return TryTransport(room.overlay.hostAddress,roomPort,until,20);
            if(manager.IsConnectedClient)activeConnectionLabel="自动组网";
            else integratedNetwork.Dispose();
        }

        IEnumerator TryTransport(string address,ushort port,float until,int timeoutSeconds)
        {
            ConfigureClient(address,port);
            manager.NetworkConfig.ConnectionData=ClientPayload();
            if(!manager.StartClient())yield break;
            float deadline=Mathf.Min(until,Time.realtimeSinceStartup+timeoutSeconds);
            while(manager.IsListening && !manager.IsConnectedClient && Time.realtimeSinceStartup<deadline)
                yield return null;
            if(manager.IsConnectedClient)yield break;
            string reason=manager.DisconnectReason;
            if(reason=="房间暂不可加入" || reason=="房间验证失败，请重新加入")
                directFailure=reason;
            if(manager.IsListening && !manager.ShutdownInProgress)manager.Shutdown();
            while(manager.ShutdownInProgress)
                yield return null;
        }

        void ConfigureHost()
        {
            var transport=manager.GetComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1",GamePort,"0.0.0.0");
            manager.NetworkConfig.ConnectionData=Array.Empty<byte>();
        }
        byte[] ClientPayload()
        {
            var payload=new byte[33];
            if(roomToken.Length!=32)return Array.Empty<byte>();
            Encoding.UTF8.GetBytes(roomToken,0,32,payload,0);
            payload[32]=GameSettings.PrimaryWeapon;
            return payload;
        }

        void ConfigureClient(string ip,ushort port)
        {
            manager.GetComponent<UnityTransport>().SetConnectionData(ip,port);
        }
        void StartTraining() => RequestHost(false);
        void CreateRoom() => RequestHost(true);

        void RequestHost(bool online)
        {
            if(busy||manager.IsListening)return;
            Practice=!online;
            hostReady=false;
            roomToken="";
            capacity=online?Mathf.Clamp(capacity,2,8):8;
            busy=true;
            SetLoadingStage(0,"正在生成地图");
            StartCoroutine(BeginHost());
        }

        IEnumerator BeginHost()
        {
            yield return PrepareMap(mapIndex,0,45);
            if(!Practice)
            {
                // Create transport sockets after the app's VPN route is installed.
                yield return PrepareOnlineHost();
                if(!integratedNetwork.Ready)yield break;
            }
            SetLoadingStage(80,"正在启动对局");
            yield return new WaitForEndOfFrame();
            ConfigureHost();
            if(!manager.StartHost())
            {
                string failure=Practice?"训练启动失败":"主机启动失败";
                LeaveGame();
                status=failure;
                yield break;
            }
            yield return AfterHostStarted(!Practice);
        }
        IEnumerator AfterHostStarted(bool online)
        {
            float deadline=Time.realtimeSinceStartup+5f;
            while((NetworkRound.Instance==null||!NetworkRound.Instance.IsSpawned) && Time.realtimeSinceStartup<deadline)
                yield return null;
            if(NetworkRound.Instance==null||!NetworkRound.Instance.IsSpawned)
            {
                LeaveGame();
                status="对局初始化超时，请重试";
                yield break;
            }
            NetworkRound.Instance.ConfigureHost(mapIndex,roomMinutes*60,roomKillTarget,roomMode,roomWeaponRule);
            hostReady=online;
            if(!online)
            {
                NetworkRound.Instance?.StartMatch();busy=false;status="单人训练";yield break;
            }
            SetLoadingStage(95,"正在发布可加入房间");
            bool published=false;
            yield return Post($"/v1/rooms/{roomCode}/heartbeat",
                new HostHeartbeat{token=roomToken,connected=Array.Empty<string>(),ready=true},
                reply=>published=reply!=null && reply.ok && reply.phase=="lobby");
            if(!published)
            {
                LeaveGame();
                status="房间发布未完成，请重新创建";
                yield break;
            }
            SetLoadingStage(100,"房间已就绪");
            busy=false;
        }

        IEnumerator PrepareOnlineHost()
        {
            SetLoadingStage(50,"正在向大厅发布房间");
            RoomReply hostRoom=null;
            bool registered=false;
            string publishFailure="未能发布房间，请检查连接后重试";
            var req=new RoomRequest{name=PlayerName,map=Arenas.Id(mapIndex),capacity=capacity,port=GamePort,listed=listed,protocol=NetworkProtocol};
            yield return Post("/v1/rooms",req,reply=>{
                if(reply==null||!reply.ok)
                {
                    if(reply!=null && reply.error=="integrated networking unavailable")
                        publishFailure="大厅尚未部署内置组网服务";
                    return;
                }
                registered=true;
                creatingRoom=false;
                roomCode=reply.code;roomToken=reply.token;
                hostRoom=reply;
                status="房间 "+roomCode+" 已创建，等待至少一位玩家加入";
                heartbeatRoutine=StartCoroutine(HeartbeatLoop());
            });
            if(registered)
            {
                SetLoadingStage(60,"正在自动连接房间，首次使用请允许系统连接请求");
                yield return integratedNetwork.Start(hostRoom.overlay,Time.realtimeSinceStartup+30f,
                    stage=>SetLoadingStage(stage=="permission"?60:70,stage=="permission"?
                        "等待系统联机授权":"正在建立房间网络"));
                if(!integratedNetwork.Ready)
                {
                    string failure=integratedNetwork.Failure;
                    LeaveGame();
                    status=failure;
                    yield break;
                }
            }
            if(!registered)
            {
                status=publishFailure;
                creatingRoom=false;
                busy=false;
            }
        }
        void JoinRoom(string code)
        {
            if(busy||manager.IsListening||string.IsNullOrWhiteSpace(code))return;
            code=code.Trim().ToUpperInvariant();
            if(code.Length!=5 || Array.Exists(code.ToCharArray(),c=>!(c>='A'&&c<='Z')&&!(c>='2'&&c<='9')))
            {
                status="请输入有效的房间码";
                codeEntry=false;
                return;
            }
            busy=true;Practice=false;
            SetLoadingStage(0,"正在验证房间和版本");
            StartCoroutine(JoinRoutine(code));
        }
        IEnumerator JoinRoutine(string code)
        {
            RoomReply found=null;
            yield return Post($"/v1/rooms/{code}/join",new TokenRequest{name=PlayerName,protocol=NetworkProtocol},reply=>found=reply);
            if(found==null||!found.ok)
            {
                busy=false;
                codeEntry=false;
                status=found?.error switch
                {
                    "room full"=>"房间已满",
                    "incompatible version"=>"房间版本不兼容",
                    "integrated networking unavailable"=>"大厅需要升级自动组网服务",
                    "room missing"=>"房间已关闭",
                    "round already started; resume only"=>"房间已开局",
                    "room preparing"=>"房主正在准备房间，请稍后加入",
                    _=>"未能加入房间，请重试"
                };
                yield break;
            }
            codeEntry=false;
            int joinedMap=Arenas.IndexOf(found.map);
            if(joinedMap<0)
            {
                busy=false;
                status="此房间的地图需要更新游戏版本";
                yield break;
            }
            roomCode=found.code;roomToken=found.token;hostAddress=found.hostIp;
            capacity=Mathf.Clamp(found.capacity,2,8);
            confirmedPlayers=1;
            roomPort=(ushort)found.port;
            mapIndex=joinedMap;
            heartbeatRoutine=StartCoroutine(HeartbeatLoop());
            SetLoadingStage(20,"房间已验证，正在生成地图");
            yield return PrepareMap(mapIndex,20,35);
            shouldReconnect=false;
            yield return ConnectToHost(found,Time.realtimeSinceStartup+40f);
            if(!manager.IsConnectedClient)
            {
                LeaveGame();
                status=directFailure;
                yield break;
            }
            shouldReconnect=true;
            SetLoadingStage(100,"已连接房主");
            busy=false;
            status="";
        }
        void StartOnlineMatch()
        {
            if(!manager.IsHost || Practice)return;
            NetworkRound.Instance?.StartMatch();
            StartCoroutine(Post($"/v1/rooms/{roomCode}/start",new TokenRequest{token=roomToken},reply=>
            {if(reply==null||!reply.ok)status="大厅开局状态同步失败";}));
        }
        IEnumerator HeartbeatLoop()
        {
            while((manager.IsListening || (busy && !Practice)) && roomCode!="" && roomToken!="")
            {
                object request=new TokenRequest{token=roomToken};
                if(manager.IsHost)
                {
                    var connected=new List<string>(capacity);
                    var bots=new List<LobbyBot>();
                    foreach(var actor in NetworkFpsActor.All)if(actor.IsSpawned && actor.IsBot)bots.Add(new LobbyBot{id=actor.ActorId.ToString(),name=actor.DisplayCallsign});
                    foreach(ulong client in manager.ConnectedClientsIds)
                        if(RejoinState.TryGetToken(client,out string token))connected.Add(token);
                    request=new HostHeartbeat{token=roomToken,bots=bots.ToArray(),connected=connected.ToArray(),probePort=hostProbe==null?0:GamePort+1,ready=hostReady};
                }
                yield return Post($"/v1/rooms/{roomCode}/heartbeat",request,reply=>
                {
                    if(reply!=null&&reply.ok)confirmedPlayers=reply.players;
                });
                yield return new WaitForSecondsRealtime(5f);
            }
        }
        IEnumerator GetRooms()
        {
            if(roomsLoading)yield break;
            roomsLoading=true;
            using(var req=UnityWebRequest.Get(CoordinatorUrl+"/v1/rooms?view=all"))
            {
                req.timeout=5;
                req.redirectLimit=0;
                yield return req.SendWebRequest();
                RoomList result=null;
                if(req.result==UnityWebRequest.Result.Success)
                {
                    try {result=JsonUtility.FromJson<RoomList>(req.downloadHandler.text);}
                    catch(ArgumentException) {}
                }
                if(result!=null && result.ok)
                {
                    rooms=result.rooms??Array.Empty<RoomRecord>();
                    roomsError="";
                    if(selectedRoomCode!="" && Array.Find(rooms,room=>room!=null && room.code==selectedRoomCode)==null)
                    {
                        selectedRoomCode="";
                        status="所选房间已关闭";
                    }
                }
                else roomsError="无法刷新房间，请检查连接";
                refreshAt=Time.unscaledTime+8f;
            }
            roomsLoading=false;
        }
        [Serializable] sealed class RoomAuthorizationRequest
        {
            public string room,roomToken,session,code,ack,device;
            public bool menu,netStats,testBots;
            public string[] classicMembers;
            public BrainState brainState;
            public int brainAck;
            public BrainReport[] brainReports;
            public int applied;
        }
        public bool CanUseRoomAuthorization => !Practice && roomCode.Length>0 && roomToken.Length>0 && manager!=null && manager.IsListening;
        public string AuthorizationRoom => CanUseRoomAuthorization ? roomCode+"|"+roomToken : "";
        static string AuthorizationFile(string name="saltline-room-authorization")
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using(var unity=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using(var activity=unity.GetStatic<AndroidJavaObject>("currentActivity"))
            using(var folder=activity.Call<AndroidJavaObject>("getNoBackupFilesDir"))
                return System.IO.Path.Combine(folder.Call<string>("getAbsolutePath"),name);
#else
            return System.IO.Path.Combine(Application.persistentDataPath,name);
#endif
        }
        public string LoadRoomAuthorization()
        {
            try{
                string file=AuthorizationFile();
                if(!System.IO.File.Exists(file) || new System.IO.FileInfo(file).Length>64)return "";
                return System.IO.File.ReadAllText(file).Trim();
            }catch{return "";}
        }
        public bool SaveRoomAuthorization(string value)
        {
            try{
                if(string.IsNullOrEmpty(value)){System.IO.File.Delete(AuthorizationFile());return true;}
                if(value.Length!=32)return false;
                string file=AuthorizationFile(), temp=file+".tmp";
                System.IO.File.WriteAllText(temp,value,Encoding.ASCII);
                System.IO.File.Copy(temp,file,true);
                System.IO.File.Delete(temp);
                return true;
            }catch{return false;}
        }
        string authorizationDevice="";
        string RoomAuthorizationDevice()
        {
            if(authorizationDevice.Length==32)return authorizationDevice;
            try
            {
                string file=AuthorizationFile("saltline-authorization-device");
                if(System.IO.File.Exists(file)&&new System.IO.FileInfo(file).Length<=64)
                {
                    string old=System.IO.File.ReadAllText(file).Trim();
                    if(System.Text.RegularExpressions.Regex.IsMatch(old,@"\A[A-Za-z0-9_-]{32}\z"))return authorizationDevice=old;
                }
                byte[] bytes=new byte[24];
                using(var rng=System.Security.Cryptography.RandomNumberGenerator.Create())rng.GetBytes(bytes);
                string created=Convert.ToBase64String(bytes).Replace('+','-').Replace('/','_');
                string temporary=file+".tmp";
                System.IO.File.WriteAllText(temporary,created,Encoding.ASCII);
                if(System.IO.File.Exists(file))System.IO.File.Replace(temporary,file,null);
                else System.IO.File.Move(temporary,file);
                return authorizationDevice=created;
            }
            catch{return "";}
        }
        public void CheckRoomAuthorization(string session,string code,bool bot,Action<RoomReply> done)
        {
            string current=AuthorizationRoom;
            if(current.Length==0){done?.Invoke(null);return;}
            string action=bot?"test-bot":string.IsNullOrEmpty(code)?"status":"redeem";
            var body=new RoomAuthorizationRequest{room=roomCode,roomToken=roomToken,session=session,code=code,device=RoomAuthorizationDevice()};
            StartCoroutine(Post("/v1/access/"+action,body,reply=>{
                if(AuthorizationRoom==current)done?.Invoke(reply);else done?.Invoke(null);
            }));
        }
        public void SyncRoomAuthorization(string session,string ack,bool menu,int applied,bool netStats,bool testBots,Action<RoomReply> done)
        {
            string current=AuthorizationRoom;
            if(current.Length==0){done?.Invoke(null);return;}
            var body=new RoomAuthorizationRequest{room=roomCode,roomToken=roomToken,session=session,ack=ack,menu=menu,applied=applied,netStats=netStats,testBots=testBots,device=RoomAuthorizationDevice()};
            var actors=new List<NetworkFpsActor>();
            var tokens=new List<string>();
            if(manager.IsHost)
            {
                foreach(var actor in NetworkFpsActor.All)
                {
                    if(!actor.IsSpawned||actor.IsBot)continue;
                    string token=roomToken;
                    if(!actor.IsLocalPlayer&&!RejoinState.TryGetToken(actor.OwnerClientId,out token))continue;
                    actors.Add(actor);tokens.Add(token);
                }
                body.classicMembers=tokens.ToArray();
                body.brainState=CollectBrainState();body.brainAck=brainAck;body.brainReports=brainReports.ToArray();
            }
            StartCoroutine(Post("/v1/access/presence",body,reply=>{
                if(AuthorizationRoom!=current){done?.Invoke(null);return;}
                if(manager.IsHost&&reply!=null&&reply.ok&&reply.classicRoster?.Length==actors.Count)
                    for(int i=0;i<actors.Count;i++)
                    {
                        var actor=actors[i];
                        if(actor==null||!actor.IsSpawned)continue;
                        if(!actor.IsLocalPlayer&&(!RejoinState.TryGetToken(actor.OwnerClientId,out string token)||token!=tokens[i]))continue;
                        actor.RefreshClassicAuthorization(reply.classicRoster[i]?.level??0,reply.classicRoster[i]?.canAddBot??false,reply.classicRoster[i]?.panels);
                    }
                ApplyBrainOrders(reply);
                done?.Invoke(reply);
            }));
        }
        IEnumerator Post(string path,object body,Action<RoomReply> done)
        {
            byte[] bytes=Encoding.UTF8.GetBytes(JsonUtility.ToJson(body));
            using(var req=new UnityWebRequest(CoordinatorUrl+path,"POST"))
            {
                req.uploadHandler=new UploadHandlerRaw(bytes);
                req.downloadHandler=new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type","application/json");
                req.redirectLimit=0;
                req.timeout=path.StartsWith("/v1/brain/")?45:7;yield return req.SendWebRequest();
                RoomReply reply=null;
                try {reply=JsonUtility.FromJson<RoomReply>(req.downloadHandler.text);} catch {}
                done?.Invoke(reply);
            }
        }
        void LeaveGame()
        {
            shouldReconnect=false;reconnecting=false;hostReady=false;
            if(reconnectRoutine!=null)
            {
                StopCoroutine(reconnectRoutine);
                reconnectRoutine=null;
            }
            integratedNetwork.Dispose();
            hostProbe?.Dispose();
            hostProbe=null;
            if(heartbeatRoutine!=null)
            {
                StopCoroutine(heartbeatRoutine);
                heartbeatRoutine=null;
            }
            if(!string.IsNullOrEmpty(roomCode)&&!string.IsNullOrEmpty(roomToken))
                StartCoroutine(Post($"/v1/rooms/{roomCode}/leave",new TokenRequest{token=roomToken},_=>{}));
            MobileInput.Deactivate();
            if(manager.IsListening&&!manager.ShutdownInProgress)manager.Shutdown();
            roomCode="";roomToken="";activeConnectionLabel="";Practice=false;showPause=false;busy=false;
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
            lightingTier=GameSettings.Quality;
            if(highGrade!=null)highGrade.weight=Mathf.InverseLerp(GameSettings.LowestQuality,
                GameSettings.HighestQuality,lightingTier);
            WorldFactory.Instance?.ApplyLighting(GameSettings.HighQuality);
        }

        void Update()
        {
            GameSettings.RefreshResolution();
            UpdateDepthOfField();
            if(manager==null)return;
            bool listening=manager.IsListening;
            CombatAudio.SetScene(WorldFactory.Instance.Index,listening && !busy && !WaitingForMatch);
            if(manager.IsConnectedClient && !manager.IsHost && Time.unscaledTime>=samplePingAt)
            {
                ulong ping=manager.NetworkConfig.NetworkTransport.GetCurrentRtt(
                    manager.NetworkConfig.NetworkTransport.ServerClientId);
                if(ping>0 && ping<10000) gamePing=gamePing<=0?ping:Mathf.Lerp(gamePing,ping,.35f);
                samplePingAt=Time.unscaledTime+1f;
            }
            else if(!manager.IsConnectedClient || manager.IsHost)gamePing=0;
            if(wasListening!=listening)
            {
                wasListening=listening;
                showPause=false;
                showSettings=false;
                GameSettings.ApplyFrameRate();
            }
            if(menuCamera!=null && menuCamera.gameObject.activeSelf==listening)
                menuCamera.gameObject.SetActive(!listening);
            UpdateLobbyOperator(!listening && !busy && !showSettings && !reconnecting && (choosingLoadout || (!showOnline && !selectingTrainingMap)));
            if(!listening)
            {
                MobileInput.Deactivate();
                UpdateMenuCamera();
                if(showOnline&&!showSettings&&!creatingRoom&&!codeEntry&&!busy&&!roomsLoading&&Time.unscaledTime>=refreshAt)
                    StartCoroutine(GetRooms());
            }
            if(Input.GetKeyDown(KeyCode.Escape) && !RoomCommunications.CloseForEscape())
            {
                if(showSettings)CloseSettings();
                else if(listening&&!busy&&!reconnecting)TogglePause();
                else if(creatingRoom||codeEntry||choosingLoadout)creatingRoom=codeEntry=choosingLoadout=false;
                else if(selectingTrainingMap)selectingTrainingMap=false;
                else if(showOnline)showOnline=false;
            }
            if(lightingTier!=GameSettings.Quality)SyncLighting();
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
            Paint(menuSkin.button,Card,new Color(.18f,.22f,.27f),Ink);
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
            Paint(selectedStyle,GoldDark,new Color(.34f,.26f,.15f),Accent);
            titleStyle=new GUIStyle(menuSkin.label){fontSize=46,fontStyle=FontStyle.Bold};
            sectionStyle=new GUIStyle(menuSkin.label){fontSize=25,fontStyle=FontStyle.Bold};
            captionStyle=new GUIStyle(menuSkin.label){fontSize=16};
            captionStyle.normal.textColor=Muted;
            CreateFrontendStyles();
        }

        void OnGUI()
        {
            if(manager==null)return;
            Matrix4x4 oldMatrix=GUI.matrix;
            GUISkin oldSkin=GUI.skin;
            bool oldEnabled=GUI.enabled;
            int oldDepth=GUI.depth;
            GUI.depth=0;
            if(menuSkin==null)CreateMenuStyles(oldSkin);
            Rect safe=Screen.safeArea;
            float scale=Mathf.Min(safe.height/720f,safe.width/700f);
            if(scale<=0f){GUI.depth=oldDepth;return;}
            GUI.matrix=Matrix4x4.TRS(new Vector3(safe.x,Screen.height-safe.yMax,0),Quaternion.identity,new Vector3(scale,scale,1));
            GUI.skin=menuSkin;
            var aimPoint=new Vector2((Screen.width*.5f-safe.xMin)/scale,(safe.yMax-Screen.height*.5f)/scale);
            var viewport=new Rect(-safe.xMin/scale,(safe.yMax-Screen.height)/scale,
                Screen.width/scale,Screen.height/scale);
            if(DeveloperDiagnostics.Visible)GUI.enabled=false;
            try {DrawInterface(safe.width/scale,safe.height/scale,aimPoint,viewport);}
            finally {GUI.matrix=oldMatrix;GUI.skin=oldSkin;GUI.depth=oldDepth;GUI.enabled=oldEnabled;}
        }

        void DrawInterface(float w,float h,Vector2 aimPoint,Rect viewport)
        {
            bool inGame=manager.IsListening;
            var local=inGame?FindLocal():null;
            if(busy||reconnecting||(inGame&&local==null))
            {
                DrawLoading(w,h);
                return;
            }
            if(!inGame)
            {
                if(showSettings)DrawSettingsPanel(w,h);
                else DrawLobby(w,h);
                return;
            }
            if(showSettings)
            {
                DrawSettingsPanel(w,h);
                return;
            }
            if(showPause)
            {
                Fill(new Rect(0,0,w,h),new Color(0,0,0,.62f));
                var area=new Rect((w-368)*.5f,(h-265)*.5f,368,265);
                GUI.Box(area,"");
                Fill(new Rect(area.x,area.y,area.width,3),Accent);
                GUILayout.BeginArea(new Rect(area.x+24,area.y+16,area.width-48,area.height-32));
                GUILayout.Label("对局菜单",sectionStyle);
                GUILayout.Space(8);
                if(GUILayout.Button("继续",primaryStyle))TogglePause();
                if(GUILayout.Button("设置"))OpenSettings();
                if(GUILayout.Button("退出对局"))LeaveGame();
                GUILayout.EndArea();
                return;
            }
            if(WaitingForMatch)
            {
                DrawReadyRoom(w,h);
                return;
            }
            if(local.ScopedView && local.State.hp>0)DrawScope(viewport,aimPoint);
            DrawCombatHud(w,h,local,aimPoint);
            if(CanChooseRespawnPrimary(local))DrawRespawnLoadout(w,h,local);
            if(GUI.Button(new Rect(w-109,17,91,46),"菜单"))TogglePause();
        }

        void DrawRespawnLoadout(float w,float h,NetworkFpsActor local)
        {
            const float height=186f;
            float width=Mathf.Min(w-48f,586f);
            var panel=new Rect((w-width)*.5f,(h-height)*.5f,width,height);
            PanelFrame(panel,Panel,Edge);
            var state=local.State;
            if(NetworkRound.Instance!=null && NetworkRound.Instance.Demolition)
            {GUI.Label(new Rect((w-360)*.5f,h*.65f,360,40),"本回合已阵亡，等待下一回合",combatCenter);return;}
            float seconds=Mathf.Max(0f,(state.respawnAt-state.tick)/(float)Rulebook.TickRate);
            GUI.Label(new Rect(panel.x+22,panel.y+17,width-44,37),string.IsNullOrEmpty(local.LastAttackerName)?"复活配装":$"被 {FeedName(local.LastAttackerName)} 淘汰",sectionStyle);
            GUI.Label(new Rect(panel.x+22,panel.y+60,width-44,29),
                $"选择下一次复活的主武器    {seconds:0.0} 秒",captionStyle);
            float buttonWidth=(width-56f)/3f;
            for(byte i=0;i<Weapons.FirstPistol;i++)
            {
                var button=new Rect(panel.x+22+i*(buttonWidth+6),panel.y+108,buttonWidth,49);
                if(GUI.Button(button,Weapons.Get(i).Name,i==state.primary?selectedStyle:quietStyle))
                    local.ChooseRespawnPrimary(i);
            }
        }

        void DrawBombMarkers(NetworkRound round,NetworkFpsActor local,float w,float h)
        {
            var camera=Camera.main;
            if(camera==null)return;
            var sites=round.Sites;
            if(sites!=null)
                for(int i=0;i<sites.Length;i++)Marker(sites[i],i==0?"A":"B");
            if(round.BombStage.Value==1 || round.Carrier.Value==ulong.MaxValue && round.IsAttacker(local))
                Marker(round.BombPosition.Value,"炸弹");
            void Marker(Vector3 position,string label)
            {
                var point=camera.WorldToScreenPoint(position+Vector3.up*1.2f);
                if(point.z<=0)return;
                float x=Mathf.Clamp(point.x/Screen.width*w,40,w-40);
                float y=Mathf.Clamp((1-point.y/Screen.height)*h,150,h-130);
                GUI.Box(new Rect(x-34,y-15,68,30),label);
            }
        }
        void DrawCombatHud(float w,float h,NetworkFpsActor local,Vector2 aimPoint)
        {
            EnsureCombatStyles();
            float damageFade=Mathf.Clamp01((local.DamageFlashUntil-Time.unscaledTime)/.28f);
            if(damageFade>0f)
            {
                var damageTint=new Color(.85f,.08f,.055f,damageFade*.32f);
                Fill(new Rect(0,0,w,7),damageTint);Fill(new Rect(0,h-7,w,7),damageTint);
                Fill(new Rect(0,0,7,h),damageTint);Fill(new Rect(w-7,0,7,h),damageTint);
            }
            var state=local.State;
            Color team=local.IsCt?new Color(.46f,.77f,.86f):Accent;
            if(!local.ScopedView)DrawTacticalMap(local,team);
            Color vital=state.hp<=25?new Color(1f,.42f,.31f):team;
            const float padding=18f, panelHeight=57f;
            var health=new Rect(padding,h-panelHeight-14f,159f,panelHeight);
            DrawCombatPanel(health,vital);
            Fill(new Rect(health.x+12,health.y+20,14,4),vital);
            Fill(new Rect(health.x+17,health.y+15,4,14),vital);
            GUI.Label(new Rect(health.x+34,health.y+2,76,37),state.hp.ToString(),combatNumber);
            GUI.Label(new Rect(health.xMax-45,health.y+11,36,25),"HP",combatSmall);
            var healthTrack=new Rect(health.x+12,health.yMax-12,health.width-24,4);
            Fill(healthTrack,Card);
            Fill(new Rect(healthTrack.x,healthTrack.y,healthTrack.width*Mathf.Clamp01(state.hp/100f),4),vital);

            var round=NetworkRound.Instance;
            float rowWidth=267f;
            var statusArea=new Rect((w-rowWidth)*.5f,16f,rowWidth,42f);
            DrawCombatPanel(statusArea,team);
            string time=round==null?"--:--":round.Phase.Value==2?"对局结束":
                $"{round.SecondsLeft/60:00}:{round.SecondsLeft%60:00}";
            GUI.Label(new Rect(statusArea.x+72,statusArea.y,123,39),time,combatCenter);
            GUI.Label(new Rect(statusArea.x+8,statusArea.y+1,79,37),$"击杀 {state.kills}",combatSmall);
            GUI.Label(new Rect(statusArea.xMax-74,statusArea.y+1,66,37),$"阵亡 {state.deaths}",combatSmall);
            Fill(new Rect(statusArea.x+72,statusArea.y+10,1,22),Card);
            Fill(new Rect(statusArea.xMax-72,statusArea.y+10,1,22),Card);

            if(round!=null)
            {
                string scores=round.FreeForAll?"个人乱斗":$"{round.ModeName}　{round.CtScore.Value} : {round.TScore.Value}";
                if(round.Phase.Value==2)
                {
                    if(round.FreeForAll)
                    {
                        scores="平局";
                        foreach(var actor in NetworkFpsActor.All)
                            if(actor.IsSpawned && (int)actor.ActorId==round.Winner.Value)
                                scores=actor.DisplayCallsign+" 获胜";
                    }
                    else scores=round.WinningTeam.Value<0?"平局":round.WinningTeam.Value==0?"蓝方获胜":"橙方获胜";
                }
                GUI.Label(new Rect((w-400)*.5f,59,400,28),scores,combatCenter);
                if(round.Demolition)
                {
                    GUI.Label(new Rect((w-560)*.5f,90,560,28),$"第 {round.BombRound.Value+1} 回合 · "+round.ObjectiveText,combatCenter);
                    if(round.Carrier.Value==local.NetworkObjectId)
                        GUI.Label(new Rect((w-360)*.5f,119,360,26),"你携带炸弹 · 前往 A 或 B 包点",combatCenter);
                    DrawBombMarkers(round,local,w,h);
                    if(round.CanInteract(local))
                    {
                        string objectiveAction=round.BombStage.Value==1?"长按拆除 / F":"长按安装 / F";
                        if(GUI.RepeatButton(new Rect(w*.5f-105,h*.66f,210,52),objectiveAction)||Input.GetKey(KeyCode.F))local.HoldBombInteraction();
                        float progress=round.Interactor.Value==local.NetworkObjectId?
                            round.InteractionTicks.Value/(float)((round.BombStage.Value==1?7:3)*Rulebook.TickRate):0f;
                        Fill(new Rect(w*.5f-105,h*.66f+56,210*progress,5),Accent);
                    }
                }
            }
            var weapon=Weapons.Get(state.weapon);
            if(gamePing>0)
                GUI.Label(new Rect(w-167,65,145,25),
                    $"网络 {Mathf.RoundToInt(gamePing)} ms",rightValueStyle);

            float left=w-padding-179f;
            float ammoY=h-panelHeight-14f;
            if(Application.isMobilePlatform)
            {
                left-=Mathf.Min(h*.39f,w*.23f);
                ammoY-=h*.19f;
            }
            var ammo=new Rect(left,ammoY,179f,panelHeight);
            DrawCombatPanel(ammo,team);
            int remaining=Mathf.Max(0,state.nextAttack-state.tick);
            bool reloading=state.reloadUntil>state.tick;
            bool equipping=state.equipUntil>state.tick;
            bool low=!weapon.Melee && state.Ammo<=Mathf.Max(1,weapon.Magazine/4);
            Color meter=low?new Color(1f,.61f,.25f):team;
            float fraction;
            string action;
            if(weapon.Melee)
            {
                action=remaining==0?"就绪":remaining>weapon.FireTicks-weapon.ContactTicks?"起手":"收刀";
                GUI.Label(new Rect(ammo.x+11,ammo.y+3,160,27),weapon.Name,combatSmall);
                GUI.Label(new Rect(ammo.x+11,ammo.y+28,160,23),equipping?"拔刀":action,captionStyle);
                fraction=1f-remaining/(float)weapon.FireTicks;
            }
            else
            {
                GUI.Label(new Rect(ammo.x+10,ammo.y-1,73,36),state.Ammo.ToString("00"),combatNumber);
                GUI.Label(new Rect(ammo.x+77,ammo.y+3,90,32),$"/  {state.Reserve}",combatSmall);
                action=reloading?"换弹中":equipping?"举枪":state.Ammo==0?"弹匣已空":weapon.Name;
                GUI.Label(new Rect(ammo.x+11,ammo.y+31,156,23),action,captionStyle);
                fraction=reloading?1f-(state.reloadUntil-state.tick)/(float)weapon.ReloadTicks:
                    state.Ammo/(float)weapon.Magazine;
            }
            var track=new Rect(ammo.x+9,ammo.yMax-4,ammo.width-18,3);
            Fill(track,Card);
            track.width*=Mathf.Clamp01(fraction);
            Fill(track,reloading?team:meter);

            float feedY=96f;
            foreach(var entry in CombatFeedback.Feed)
            {
                float fade=Mathf.Clamp01((entry.Until-Time.unscaledTime)*2f);
                Color border=entry.Local?Accent:team;
                var row=new Rect(w-466f,feedY,448f,34f);
                Fill(row,new Color(.035f,.045f,.06f,.82f*fade));
                Fill(new Rect(row.xMax-3f,row.y,3f,row.height),new Color(border.r,border.g,border.b,fade));
                Color textTint=GUI.color;
                GUI.color=new Color(1f,1f,1f,fade);
                GUI.Label(new Rect(row.x+12,row.y+3,132,28),FeedName(entry.Killer),combatFeed);
                DrawFeedWeapon(new Rect(row.x+151,row.y+7,56,20),entry.Weapon);
                GUI.Label(new Rect(row.x+213,row.y+3,60,28),entry.Headshot?"爆头":"KILL",combatFeed);
                GUI.Label(new Rect(row.x+279,row.y+3,156,28),FeedName(entry.Victim),combatFeed);
                GUI.color=textTint;
                feedY+=39f;
            }
            if(Time.unscaledTime<CombatFeedback.BannerUntil)
            {
                var notice=new Rect((w-250f)*.5f,h*.61f,250f,42f);
                DrawCombatPanel(notice,Accent);
                GUI.Label(notice,CombatFeedback.Banner,combatCenter);
            }
            if(state.hp==0)return;
            if(Time.unscaledTime<local.HitMarkerUntil)
            {
                float fade=Mathf.Clamp01((local.HitMarkerUntil-Time.unscaledTime)*15f);
                var hitColor=local.HeadHit?new Color(1f,.56f,.25f,fade):new Color(1f,1f,1f,fade);
                Matrix4x4 projection=GUI.matrix;
                GUIUtility.RotateAroundPivot(45f,aimPoint);
                const float offset=10f, length=6f;
                Fill(new Rect(aimPoint.x-offset-length,aimPoint.y-1,length,2),hitColor);
                Fill(new Rect(aimPoint.x+offset,aimPoint.y-1,length,2),hitColor);
                Fill(new Rect(aimPoint.x-1,aimPoint.y-offset-length,2,length),hitColor);
                Fill(new Rect(aimPoint.x-1,aimPoint.y+offset,2,length),hitColor);
                GUI.matrix=projection;
            }
            if(local.ScopedView || local.IronSightView)return;
            float cx=aimPoint.x,cy=aimPoint.y;
            float gap=Mathf.Clamp(local.ReticleSpread*h*.5f,4f,Mathf.Min(w,h)*.45f);
            var color=new Color(.94f,.97f,.95f,.9f*(1f-.8f*local.SightProgress));
            Fill(new Rect(cx-1,cy-1,2,2),color);
            if(weapon.Melee)return;
            Fill(new Rect(cx-gap-7,cy-1,7,2),color);
            Fill(new Rect(cx+gap,cy-1,7,2),color);
            Fill(new Rect(cx-1,cy-gap-7,2,7),color);
            Fill(new Rect(cx-1,cy+gap,2,7),color);
        }

        void DrawScope(Rect viewport,Vector2 point)
        {
            if(Event.current.type!=EventType.Repaint)return;
            if(scopeMask==null)
            {
                const int size=128;
                scopeMask=new Texture2D(size,size,TextureFormat.RGBA32,false)
                    {name="Scope Mask",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
                var pixels=new Color32[size*size];
                for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    float radius=new Vector2((x+.5f)*2/size-1f,(y+.5f)*2/size-1f).magnitude;
                    byte alpha=(byte)Mathf.RoundToInt(255*Mathf.InverseLerp(.93f,.98f,radius));
                    pixels[y*size+x]=new Color32(0,0,0,alpha);
                }
                scopeMask.SetPixels32(pixels);
                scopeMask.Apply(false,true);
            }
            float radiusInUi=Mathf.Min(viewport.width,viewport.height)*.46f;
            float diameter=2f*radiusInUi;
            var previous=GUI.color;
            GUI.color=Color.white;
            // Clamp samples past the circle texture to opaque black across the full viewport.
            GUI.DrawTextureWithTexCoords(viewport,scopeMask,new Rect(
                (viewport.x-point.x+radiusInUi)/diameter,
                (point.y+radiusInUi-viewport.yMax)/diameter,
                viewport.width/diameter,viewport.height/diameter));
            GUI.color=previous;
            var hair=new Color(0f,0f,0f,.92f);
            Fill(new Rect(point.x-radiusInUi*.91f,point.y-1,diameter*.91f,2),hair);
            Fill(new Rect(point.x-1,point.y-radiusInUi*.91f,2,diameter*.91f),hair);
            Fill(new Rect(point.x-1,point.y-1,2,2),new Color(.9f,.43f,.22f));
        }

        void EnsureCombatStyles()
        {
            if(combatNumber!=null)return;
            combatNumber=new GUIStyle(sectionStyle){fontSize=33,fontStyle=FontStyle.Bold,wordWrap=false};
            combatSmall=new GUIStyle(menuSkin.label){fontSize=17,alignment=TextAnchor.MiddleLeft,wordWrap=false};
            combatFeed=new GUIStyle(combatSmall){fontSize=16,clipping=TextClipping.Clip,richText=false};
            combatCenter=new GUIStyle(sectionStyle){fontSize=24,alignment=TextAnchor.MiddleCenter,wordWrap=false};
        }

        void DrawTacticalMap(NetworkFpsActor local,Color friendly)
        {
            var arena=WorldFactory.Instance?.Arena;
            if(arena==null || Event.current.type!=EventType.Repaint)return;
            var frame=new Rect(18,18,116,116);
            Fill(frame,new Color(.025f,.045f,.055f,.7f));
            float unit=104f/Mathf.Max(arena.width,arena.depth);
            Vector2 center=frame.center;
            foreach(var wall in arena.solids)
                Fill(new Rect(center.x+(wall.x-wall.w*.5f)*unit,center.y-(wall.z+wall.d*.5f)*unit,
                    Mathf.Max(1,wall.w*unit),Mathf.Max(1,wall.d*unit)),new Color(.56f,.62f,.64f,.65f));
            foreach(var actor in NetworkFpsActor.All)
            {
                if(!actor.IsSpawned || actor.State.hp==0)continue;
                if(actor!=local && (NetworkRound.Instance==null || NetworkRound.Instance.FreeForAll || actor.Team.Value!=local.Team.Value))continue;
                var p=actor.State.pos;
                Fill(new Rect(center.x+p.x*unit-2,center.y-p.z*unit-2,5,5),actor==local?Color.white:friendly);
            }
        }

        void DrawCombatPanel(Rect area,Color accent)
        {
            Fill(area,new Color(.025f,.04f,.052f,.62f));
            Fill(new Rect(area.x,area.yMax-2,area.width,2),accent);
        }

        static void Fill(Rect rect,Color color)
        {
            if(Event.current.type!=EventType.Repaint)return;
            Color previous=GUI.color;
            GUI.color=color;
            GUI.DrawTexture(rect,Texture2D.whiteTexture);
            GUI.color=previous;
        }

        void SelectTrainingMap(int index)
        {
            mapIndex=index;
            busy=true;
            SetLoadingStage(0,"正在生成地图");
            StartCoroutine(ChangeMap());
        }

        IEnumerator ChangeMap()
        {
            yield return PrepareMap(mapIndex,0,95);
            SetLoadingStage(100,"地图已就绪");
            busy=false;
        }

        void OpenSettings()
        {
            settingsTab=0;
            showSettings=true;
        }

        void CloseSettings()
        {
            showHudEditor=false;
            showSettings=false;
            PlayerPrefs.Save();
        }

        void UpdateDepthOfField()
        {
            bool enabled=GameSettings.DepthOfField;
            if(depthVolumes==null)depthVolumes=FindObjectsByType<Volume>(FindObjectsSortMode.None);
            foreach(var volume in depthVolumes)
                if(volume!=null && volume.profile.TryGet<DepthOfField>(out var dof))dof.active=enabled;
        }
        private Volume[] depthVolumes;

        void DrawGraphicsSettings()
        {
            GUILayout.Label("画质",sectionStyle);
            GUILayout.BeginHorizontal();
            for(int i=0;i<QualityPresets.Length;i++)
            {
                int preset=GameSettings.LowestQuality+i;
                bool selected=preset==GameSettings.Quality;
                if(SettingsOption(QualityPresets[i],selected) && !selected)
                {
                    GameSettings.Quality=preset;
                    SyncLighting();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(15);
            GUILayout.Label("渲染分辨率",sectionStyle);
            GUILayout.Label($"{GameSettings.EffectiveResolution} px",captionStyle);
            GUILayout.BeginHorizontal();
            foreach(int edge in GameSettings.ResolutionOptions)
            {
                string label=edge==512?"低 512":edge==1024?"中 1K":"高 2K";
                bool selected=GameSettings.Resolution==edge;
                if(SettingsOption(label,selected) && !selected)
                    GameSettings.Resolution=edge;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(15);
            GUILayout.Label("目标帧率",sectionStyle);
            GUILayout.Label($"实测 {measuredFps} FPS    屏幕 {Screen.currentResolution.refreshRateRatio.value:F0} Hz",captionStyle);
            GUILayout.BeginHorizontal();
            foreach(int fps in GameSettings.FrameRateOptions)
                if(SettingsOption(fps.ToString(),GameSettings.Fps==fps)&&GameSettings.Fps!=fps)
                    GameSettings.Fps=fps;
            GUILayout.EndHorizontal();
        }

        void DrawEffectsSettings()
        {
            GUILayout.Label("特效",sectionStyle);
            bool depth=SwitchRow("景深",GameSettings.DepthOfField);
            if(depth!=GameSettings.DepthOfField)GameSettings.DepthOfField=depth;
            bool scattering=SwitchRow("体积光",GameSettings.VolumetricLighting);
            if(scattering!=GameSettings.VolumetricLighting)GameSettings.VolumetricLighting=scattering;
            GUILayout.Space(12);
            GUILayout.Label("抗锯齿",sectionStyle);
            int aa=ModeRow("边缘平滑",new[]{"MSAA 2×","FXAA","SMAA"},GameSettings.AntiAliasing);
            if(aa!=GameSettings.AntiAliasing)GameSettings.AntiAliasing=aa;

        }

        void DrawViewSettings()
        {
            float fieldOfView=Slider("垂直视野",GameSettings.FieldOfView,60f,90f,1f);
            if(!Mathf.Approximately(fieldOfView,GameSettings.FieldOfView))GameSettings.FieldOfView=fieldOfView;
            float touch=Slider("水平视角灵敏度",GameSettings.Touch,.25f,3f);
            if(!Mathf.Approximately(touch,GameSettings.Touch))GameSettings.Touch=touch;
            float verticalTouch=Slider("垂直视角灵敏度",GameSettings.VerticalTouch,.25f,3f);
            if(!Mathf.Approximately(verticalTouch,GameSettings.VerticalTouch))GameSettings.VerticalTouch=verticalTouch;
            float scope=Slider("开镜灵敏度",GameSettings.Scope,.2f,1.6f);
            if(!Mathf.Approximately(scope,GameSettings.Scope))GameSettings.Scope=scope;
            bool invertTouch=SwitchRow("反转触控视角",GameSettings.InvertTouch);
            if(invertTouch!=GameSettings.InvertTouch)GameSettings.InvertTouch=invertTouch;
        }

        void DrawButtonSettings()
        {
            if(MobileInput.Instance!=null && GUILayout.Button("编辑触控布局",primaryStyle,GUILayout.Height(41)))
                showHudEditor=true;
            int aim=ModeRow("开镜模式",PressModes,GameSettings.AimMode);
            if(aim!=GameSettings.AimMode)GameSettings.AimMode=aim;
            int crouch=ModeRow("蹲下模式",PressModes,GameSettings.CrouchMode);
            if(crouch!=GameSettings.CrouchMode)GameSettings.CrouchMode=crouch;

            GUILayout.BeginHorizontal();
            bool aimDrag=SwitchRow("开镜键穿透",GameSettings.AimDrag);
            if(aimDrag!=GameSettings.AimDrag)GameSettings.AimDrag=aimDrag;
            GUILayout.Space(8);
            bool fireDrag=SwitchRow("开火键穿透",GameSettings.FireDrag);
            if(fireDrag!=GameSettings.FireDrag)GameSettings.FireDrag=fireDrag;
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool floatingStick=SwitchRow("浮动摇杆",GameSettings.FloatingStick);
            if(floatingStick!=GameSettings.FloatingStick)GameSettings.FloatingStick=floatingStick;
            GUILayout.Space(8);
            bool autoSprint=SwitchRow("摇杆自动疾跑",GameSettings.AutoSprint);
            if(autoSprint!=GameSettings.AutoSprint)GameSettings.AutoSprint=autoSprint;
            GUILayout.EndHorizontal();
            float stickDeadZone=Slider("摇杆死区",GameSettings.StickDeadZone,0f,.4f,.02f);
            if(!Mathf.Approximately(stickDeadZone,GameSettings.StickDeadZone))GameSettings.StickDeadZone=stickDeadZone;
            float alpha=PlayerPrefs.GetFloat("hudAlpha",.68f);
            float nextAlpha=Slider("按键透明度",alpha,.24f,1f);
            if(!Mathf.Approximately(alpha,nextAlpha))PlayerPrefs.SetFloat("hudAlpha",nextAlpha);
        }

        void DrawGyroSettings()
        {
            int mode=ModeRow("启用方式",GyroModes,GameSettings.Gyro);
            if(mode!=GameSettings.Gyro)GameSettings.Gyro=mode;
            if(mode==0)return;
            float gyroGain=Slider("陀螺仪灵敏度",GameSettings.GyroGain,.25f,3f);
            if(!Mathf.Approximately(gyroGain,GameSettings.GyroGain))GameSettings.GyroGain=gyroGain;
            bool invertGyro=SwitchRow("反向陀螺仪",GameSettings.InvertGyro);
            if(invertGyro!=GameSettings.InvertGyro)GameSettings.InvertGyro=invertGyro;
        }

        bool SettingsOption(string label,bool selected) =>
            GUILayout.Button(label,selected?selectedStyle:navStyle,GUILayout.Height(40),GUILayout.ExpandWidth(true));

        int ModeRow(string title,string[] choices,int selected)
        {
            GUILayout.Label(title,captionStyle);
            GUILayout.BeginHorizontal();
            for(int i=0;i<choices.Length;i++)
                if(SettingsOption(choices[i],i==selected))selected=i;
            GUILayout.EndHorizontal();
            return selected;
        }

        bool SwitchRow(string label,bool enabled)
        {
            string state=enabled?"开":"关";
            return SettingsOption(label+"  "+state,enabled)?!enabled:enabled;
        }

        void DrawAudioSettings()
        {
            float master=Slider("总音量",GameSettings.Volume,0f,1f);
            if(!Mathf.Approximately(master,GameSettings.Volume))GameSettings.Volume=master;
            float effects=Slider("音效音量",GameSettings.EffectsVolume,0f,1f);
            if(!Mathf.Approximately(effects,GameSettings.EffectsVolume))GameSettings.EffectsVolume=effects;
            float music=Slider("音乐音量",GameSettings.MusicVolume,0f,1f);
            if(!Mathf.Approximately(music,GameSettings.MusicVolume))GameSettings.MusicVolume=music;
        }

        float Slider(string label,float value,float min,float max,float step=.05f)
        {
            GUILayout.Label($"{label}    {value:F2}",captionStyle);
            GUILayout.BeginHorizontal();
            bool decrease=GUILayout.Button("−",quietStyle,GUILayout.Width(48),GUILayout.Height(34));
            float next=GUILayout.HorizontalSlider(value,min,max,GUILayout.Height(34),GUILayout.ExpandWidth(true));
            bool increase=GUILayout.Button("+",quietStyle,GUILayout.Width(48),GUILayout.Height(34));
            GUILayout.EndHorizontal();
            if(decrease)next=value-step;
            if(increase)next=value+step;
            return Mathf.Clamp(next,min,max);
        }

        NetworkFpsActor FindLocal()
        {
            foreach(var p in NetworkFpsActor.All)if(p!=null&&p.IsSpawned&&p.IsLocalPlayer)return p;
            return null;
        }
    }
    // Reconnect identity is not based on NGO's transient client id. A token maps to a 45-second state cache.
    public static class RejoinState
    {
        private struct Cache {public PlayerState state;public float until;}
        private static readonly Dictionary<ulong,(string token,byte primary)> identities=new Dictionary<ulong,(string,byte)>();
        private static readonly Dictionary<string,Cache> cache=new Dictionary<string,Cache>();
        public static bool TryGetToken(ulong clientId,out string token)
        {
            bool found=identities.TryGetValue(clientId,out var member);
            token=member.token;
            return found;
        }
        public static byte PrimaryFor(ulong clientId) =>
            identities.TryGetValue(clientId,out var member)?member.primary:(byte)0;
        public static void RememberMember(ulong clientId,string token,byte primary)
        {
            if(!string.IsNullOrEmpty(token))identities[clientId]=(token,primary);
        }
        public static void Save(ulong clientId,PlayerState state)
        {
            if(TryGetToken(clientId,out var token))
                cache[token]=new Cache{state=state,until=Time.realtimeSinceStartup+Rulebook.GraceSeconds};
            identities.Remove(clientId);
        }
        public static bool TryResume(ulong clientId,out PlayerState state)
        {
            state=default;
            if(!TryGetToken(clientId,out string token)||!cache.TryGetValue(token,out var entry))return false;
            if(Time.realtimeSinceStartup>entry.until){cache.Remove(token);return false;}
            cache.Remove(token);state=entry.state;return true;
        }
    }
}
