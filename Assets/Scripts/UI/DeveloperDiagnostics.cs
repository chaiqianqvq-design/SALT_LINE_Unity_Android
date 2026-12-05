using UnityEngine;

namespace SaltLine
{
    public sealed class DeveloperDiagnostics : MonoBehaviour
    {
        public static bool Visible {get;private set;}
        static float heldAt=-1f;
        static Vector2 heldPosition;
        static string accessStatus="";
        string activeRoom="",session="",code="",botName="小冉",ack="";
        int level,botLevel=2,requestId;
        bool checkedSession,busy,canAddBot,statsAllowed,statsForced,statsLocal;
        float retryAt,lastOk,latency;
        bool connectionDelayed,showFps;

        float sampledFps;
        Vector2 scroll;
        bool StatsActive=>!connectionDelayed&&level>0&&statsAllowed&&statsLocal;
        Rect window;
        NetworkFpsActor selected;
        byte options;
        string targetName="",targetModel="";
        Vector2 modelScroll;
        string[] localModels=System.Array.Empty<string>();
        ulong? targetId;
        ulong pickerTarget;bool pickerWeapon,pickerOpen;string pickerRoom;
        int targetDamage=100;

        void Awake()
        {
            statsLocal=PlayerPrefs.GetInt("saltline.access.showLatency",1)==1;
            showFps=PlayerPrefs.GetInt("saltline.access.showFps",0)==1;
        }
        static void Remember(string key,bool value)
        {
            PlayerPrefs.SetInt("saltline.access."+key,value?1:0);
            PlayerPrefs.Save();
        }
        void ApplyFeatures(GameLauncher game)
        {
            if(game==null)return;
            float frame=Time.unscaledDeltaTime;
            if(frame>0.0001f)sampledFps=Mathf.Lerp(sampledFps,1f/frame,Mathf.Clamp01(frame*4f));
        }
        void ApplyGrant(RoomReply reply)
        {

            level=reply.level;canAddBot=reply.canAddBot;statsAllowed=reply.netStats;
            if(reply.forceStats&&!statsForced)statsLocal=true;
            statsForced=reply.forceStats;
            if(level==0)targetId=null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go=new GameObject("DeveloperDiagnostics");
            DontDestroyOnLoad(go);go.AddComponent<DeveloperDiagnostics>();
        }
        public static void SettingsGesture(Rect title)
        {
            if(Visible||!GUI.enabled){heldAt=-1f;return;}
            var e=Event.current;
            if(e.type==EventType.MouseDown && e.button==0 && title.Contains(e.mousePosition))
            {heldAt=Time.unscaledTime;heldPosition=e.mousePosition;}
            if(e.type==EventType.MouseUp || (e.type==EventType.MouseDrag &&
                Vector2.Distance(heldPosition,e.mousePosition)>15f))heldAt=-1f;
            if(heldAt>=0f && Time.unscaledTime-heldAt>=2.5f)
            {Visible=true;heldAt=-1f;accessStatus="";}
        }
        public static void AccessFailed(string message="授权不可用")=>accessStatus=message;

        void Update()
        {
            var game=GameLauncher.Instance;
            ApplyFeatures(game);
            NetworkFpsActor local=null;
            foreach(var actor in NetworkFpsActor.All)
                if(actor.IsLocalPlayer&&actor.IsSpawned&&!actor.IsBot){local=actor;break;}
            if(selected!=local)
            {
                selected=local;options=0;
                targetId=null;localModels=System.Array.Empty<string>();
            }
            if(local!=null)options=(byte)(options&local.GrantedPanels.Value&15);
            string current=game==null?"":game.AuthorizationRoom;
            if(current!=activeRoom)
            {
                activeRoom=current;requestId++;ClearAccess();busy=false;retryAt=0;ack="";connectionDelayed=false;accessStatus=current.Length==0&&Visible?"正在恢复房间连接":"";
            }
            if(current.Length==0)return;
            if(!checkedSession){session=game.LoadRoomAuthorization();checkedSession=true;}
            var manager=Unity.Netcode.NetworkManager.Singleton;
            if(!Application.isFocused&&(manager==null||!manager.IsHost))return;
            if(level>0 && Time.unscaledTime-lastOk>18f && !connectionDelayed)
            {connectionDelayed=true;accessStatus="授权同步暂时中断 正在重试";}
            if(busy || Time.unscaledTime<retryAt)return;
            busy=true;
            int id=++requestId;
            float started=Time.unscaledTime;
            game.SyncRoomAuthorization(session,ack,Visible,level,StatsActive,canAddBot&&Visible,reply=>{
                if(id!=requestId)return;
                busy=false;retryAt=Time.unscaledTime+1.8f;
                if(reply==null||!reply.ok)
                {
                    if(level>0&&(Visible||Time.unscaledTime-lastOk>18f))
                    {connectionDelayed=true;accessStatus="授权同步暂时中断 正在重试";}
                    return;
                }
                lastOk=Time.unscaledTime;latency=(lastOk-started)*1000f;
                if(connectionDelayed){connectionDelayed=false;accessStatus="授权已恢复";}
                if(level>0 && reply.level==0)accessStatus="授权已停用";
                ApplyGrant(reply);
                if(level>0&&!string.IsNullOrEmpty(reply.notice)&&reply.notice!=ack)
                {
                    ack=reply.notice;Visible=true;accessStatus="授权已更新";
                    retryAt=0;
                }
            });
        }
        void ClearAccess()
        {
            level=0;canAddBot=false;statsAllowed=false;statsForced=false;
            options=0;targetId=null;
        }
        void Request(bool redeem,bool bot)
        {
            if(busy || activeRoom.Length==0 || (bot && (!canAddBot||connectionDelayed)))return;
            var game=GameLauncher.Instance;
            if(game==null)return;
            if(redeem&&code.Trim().Length!=32){accessStatus="授权码应为 32 个字符";return;}
            busy=true;
            int id=++requestId;
            string requestedBot=botName;int difficulty=botLevel;
            game.CheckRoomAuthorization(session,redeem?code.Trim():"",bot,reply=>{
                if(id!=requestId)return;
                busy=false;retryAt=0;
                if(reply==null || !reply.ok)
                {
                    if(!redeem){canAddBot=false;}
                    accessStatus=reply==null?"连不上授权服务器":reply.error??"授权不可用";
                    return;
                }
                if(redeem)
                {
                    session=reply.session??"";code="";Visible=true;
                    connectionDelayed=false;
                    accessStatus=game.SaveRoomAuthorization(session)?"已绑定":"已绑定，但此设备未能记住授权";
                }
                ApplyGrant(reply);lastOk=Time.unscaledTime;
                if(bot)
                {
                    if(selected==null||!selected.HasPanel(MenuPanel.Training)){accessStatus="正在同步二级授权 请稍后再试";return;}
                    accessStatus="正在添加小冉";
                    selected.AddBot(requestedBot,difficulty);
                }
                else if(!redeem)accessStatus="";
            });
        }
        void OnGUI()
        {
            if(StatsActive)GUI.Box(new Rect(12,12,146,28),"授权延迟  "+Mathf.RoundToInt(latency)+" ms");
            if(level>0&&showFps)GUI.Box(new Rect(12,StatsActive?44:12,112,28),"帧率  "+Mathf.RoundToInt(sampledFps));
            if(selected!=null&&selected.DeveloperAuthorized.Value&&
                (selected.DeveloperFlags.Value&1)!=0)DrawActors();
            if(!Visible)return;
            var previous=GUI.matrix;
            int depth=GUI.depth;GUI.depth=-100;
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f);
            GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            if(window.width==0)window=new Rect(Mathf.Max(12,Screen.width/scale*.5f-202),36,404,408);
            window.x=Mathf.Clamp(window.x,0,Mathf.Max(0,Screen.width/scale-window.width));
            window.y=Mathf.Clamp(window.y,0,Mathf.Max(0,Screen.height/scale-window.height));
            window=GUILayout.Window(795381,window,DrawWindow,level>0?(level==2?"二级菜单":"一级菜单"):"服务器授权");
            GUI.depth=depth;GUI.matrix=previous;
        }
        void DrawWindow(int id)
        {
            GUILayout.Space(8);
            if(activeRoom.Length==0)GUILayout.Label(string.IsNullOrEmpty(accessStatus)?"请先进入通过大厅创建的房间":accessStatus);
            else
            {
                GUILayout.Label(level>0?"当前权限："+(level==2?"二级":"一级"):"还没有可用授权");
                if(!string.IsNullOrEmpty(accessStatus))GUILayout.Label(accessStatus);
                if(level==0)
                {
                    code=GUILayout.PasswordField(code,'•',64,GUILayout.Height(36));
                    bool old=GUI.enabled;GUI.enabled=old&&!busy;
                    if(GUILayout.Button("绑定授权码",GUILayout.Height(36)))Request(true,false);
                    GUI.enabled=old;
                }
                else
                {

                    scroll=GUILayout.BeginScrollView(scroll,false,false);
                    DrawClassicMenu();
                    DrawPlayerManagement();
                    GUILayout.EndScrollView();
                }
            }
            if(level==0||activeRoom.Length==0)GUILayout.FlexibleSpace();
            if(GUILayout.Button("关闭",GUILayout.Height(38)))Visible=false;
            GUI.DragWindow(new Rect(0,0,window.width,28));
        }

        void DrawClassicMenu()
        {
            if(selected==null || !selected.DeveloperAuthorized.Value||connectionDelayed)
            {GUILayout.Label("等待房主同步授权");return;}
            byte before=options;
            if(selected.HasPanel(MenuPanel.Overlay))Toggle("绘制",1);
            if(selected.HasPanel(MenuPanel.Aim))Toggle("自瞄",2);
            if(selected.HasPanel(MenuPanel.Tracking))Toggle("子弹追踪",4);
            if(selected.HasPanel(MenuPanel.Flight))Toggle("自由飞行",8);
            if(before!=options)selected.SetDeveloperOptions(options,selected.DeveloperModel.Value.ToString());
        }
        void PickModel(ulong target,bool weapon)
        {
            if(pickerOpen)return;
            pickerTarget=target;pickerWeapon=weapon;pickerRoom=activeRoom;pickerOpen=true;
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using(var player=new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using(var activity=player.GetStatic<AndroidJavaObject>("currentActivity"))
                using(var picker=new AndroidJavaClass("com.saltline.models.ModelPicker"))
                    picker.CallStatic("pick",activity,RuntimeModels.Folder);
            }
            catch(System.Exception){pickerOpen=false;AccessFailed("系统文件选择器启动失败");}
#elif UNITY_EDITOR
            string path=UnityEditor.EditorUtility.OpenFilePanel("选择 GLB 模型","","glb");
            if(path.Length==0){OnModelPicked("");return;}
            try
            {
                System.IO.Directory.CreateDirectory(RuntimeModels.Folder);
                if(new System.IO.FileInfo(path).Length>RuntimeModels.MaxBytes)throw new System.IO.IOException();
                string file="local-"+System.Guid.NewGuid().ToString("N")+".glb";
                System.IO.File.Copy(path,System.IO.Path.Combine(RuntimeModels.Folder,file));OnModelPicked(file);
            }
            catch(System.Exception){pickerOpen=false;AccessFailed("模型导入失败，请检查格式和大小");}
#else
            pickerOpen=false;
            try{localModels=RuntimeModels.Files();}catch(System.Exception){AccessFailed("模型目录读取失败");}
#endif
        }
        public void OnModelPicked(string filename)
        {
            pickerOpen=false;
            if(string.IsNullOrEmpty(filename))return;
            if(filename.StartsWith("ERROR:")){AccessFailed(filename.Substring(6));return;}
            if(activeRoom!=pickerRoom || selected==null || !selected.IsSpawned)return;
            selected.UploadModel(filename,pickerTarget,pickerWeapon);
            AccessFailed("正在校验并上传所选模型");
        }
        void DrawLocalModels(ulong target,bool weapon)
        {
            if(GUILayout.Button("选择本地 GLB 模型"))PickModel(target,weapon);
            if(GUILayout.Button("浏览已导入模型"))
            {
                try{localModels=RuntimeModels.Files();}
                catch(System.Exception){AccessFailed("模型目录读取失败");}
            }
            if(localModels.Length==0)return;
            GUILayout.Label(RuntimeModels.Folder);
            modelScroll=GUILayout.BeginScrollView(modelScroll,GUILayout.Height(100));
            foreach(var file in localModels)
                if(GUILayout.Button(System.IO.Path.GetFileName(file)))
                    selected.UploadModel(System.IO.Path.GetFileName(file),target,weapon);
            GUILayout.EndScrollView();
        }
        void DrawPlayerManagement()
        {
            if(selected==null || !selected.DeveloperAuthorized.Value || connectionDelayed)return;
            bool character=selected.HasPanel(MenuPanel.Character),weapon=selected.HasPanel(MenuPanel.Weapon);
            bool players=selected.HasPanel(MenuPanel.Players);
            if(character || weapon || players)
            {
                GUILayout.Space(10);GUILayout.Label("选择玩家");
                bool present=false;
                foreach(var actor in NetworkFpsActor.All)
                {
                    if(!actor.IsSpawned)continue;
                    if(targetId==actor.ActorId)present=true;
                    if(GUILayout.Button((targetId==actor.ActorId?"选中  ":"")+actor.DisplayCallsign))
                    {
                        targetId=actor.ActorId;present=true;targetName=actor.DisplayCallsign;
                        targetModel=actor.DeveloperModel.Value.ToString();
                        targetDamage=actor.DamagePercent.Value;
                    }
                }
                if(!present)targetId=null;
                if(targetId.HasValue)
                {
                    ulong target=targetId.Value;
                    if(character)
                    {
                        GUILayout.Space(8);GUILayout.Label("人物模型");
                        targetModel=GUILayout.TextField(targetModel,96);
                        GUILayout.BeginHorizontal();
                        if(GUILayout.Button("SAS"))targetModel="Models/Loadout/ct-sas";
                        if(GUILayout.Button("Phoenix"))targetModel="Models/Loadout/t-phoenix";
                        GUILayout.EndHorizontal();
                        if(GUILayout.Button("应用人物模型"))selected.ConfigurePlayerField(target,MenuPanel.Character,targetModel);
                        if(GUILayout.Button("还原人物模型"))selected.ConfigurePlayerField(target,MenuPanel.Character,"");
                        DrawLocalModels(target,false);
                    }
                    if(weapon)
                    {
                        GUILayout.Space(8);GUILayout.Label("枪械切换");
                        for(int i=0;i<Weapons.Count;i++)
                        {
                            var round=NetworkRound.Instance;
                            if(round!=null && !round.AllowsWeapon(i))continue;
                            if(GUILayout.Button(Weapons.Get(i).Name))selected.ConfigurePlayerField(target,MenuPanel.Weapon,"",i);
                        }
                        GUILayout.Label("枪械外观模型");
                        DrawLocalModels(target,true);
                        if(GUILayout.Button("还原枪械外观"))selected.ConfigurePlayerField(target,MenuPanel.Weapon,"",-1);
                    }
                    if(players)
                    {
                        GUILayout.Space(8);GUILayout.Label("名称");targetName=GUILayout.TextField(targetName,18);
                        GUILayout.Label("伤害倍率 "+targetDamage+"%");
                        targetDamage=Mathf.RoundToInt(GUILayout.HorizontalSlider(targetDamage,0,500));
                        if(GUILayout.Button("应用名称与伤害"))selected.ConfigurePlayerField(target,MenuPanel.Players,targetName,targetDamage);
                    }
                }
            }
            if(selected.DeveloperAdmin.Value && selected.HasPanel(MenuPanel.Vehicles))
            {
                GUILayout.Space(14);GUILayout.Label("载具召唤");
                if(GUILayout.Button("召唤侦察车"))selected.SummonVehicle();
                if(selected.VehicleExists.Value && GUILayout.Button("收回侦察车"))selected.RecallVehicle();
            }
            if(selected.HasPanel(MenuPanel.Training)){GUILayout.Space(14);DrawTraining();}
        }
        void Toggle(string name,byte flag)
        {
            bool enabled=GUILayout.Toggle((options&flag)!=0,name,GUILayout.Height(34));
            options=enabled?(byte)(options|flag):(byte)(options&~flag);
        }
        void DrawActors()
        {
            var camera=Camera.main;
            if(camera==null)return;
            Color previous=GUI.color;
            foreach(var actor in NetworkFpsActor.All)
            {
                if(actor==selected || !actor.IsSpawned || actor.State.hp==0)continue;
                Vector3 feet=camera.WorldToScreenPoint(actor.transform.position);
                Vector3 head=camera.WorldToScreenPoint(actor.transform.position+Vector3.up*(actor.State.crouch?1.27f:1.76f));
                if(feet.z<=.1f || head.z<=.1f)continue;
                float height=Mathf.Abs(head.y-feet.y),width=height*.42f;
                var box=new Rect(feet.x-width*.5f,Screen.height-Mathf.Max(head.y,feet.y),width,height);
                GUI.color=selected.IsTeammate(actor)?Color.cyan:new Color(1f,.42f,.22f);
                GUI.DrawTexture(new Rect(box.x,box.y,box.width,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(box.x,box.yMax-2,box.width,2),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(box.x,box.y,2,box.height),Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(box.xMax-2,box.y,2,box.height),Texture2D.whiteTexture);
                GUI.Label(new Rect(box.x,box.y-22,180,22),actor.DisplayCallsign+"  "+actor.State.hp+" HP");
            }
            GUI.color=previous;
        }
        void DrawTraining()
        {
            GUILayout.Label("添加小冉");
            if(connectionDelayed){GUILayout.Label("等待服务器恢复授权同步");return;}
            if(!canAddBot){GUILayout.Label("后台已停用「添加小冉」");return;}
            var game=GameLauncher.Instance;
            if(game==null)return;
            int count=0;
            foreach(var actor in NetworkFpsActor.All)if(actor.IsSpawned)count++;
            GUILayout.Label("房间人数 "+count+" / "+game.RoomCapacity);
            if(count>=game.RoomCapacity){GUILayout.Label("房间已满  留出一个空位才能添加");return;}
            botName=GUILayout.TextField(botName,15,GUILayout.Height(34));
            botLevel=GUILayout.Toolbar(botLevel,new[]{"1 入门","2 简单","3 标准","4 困难","5 最强"},GUILayout.Height(34));
            var enabled=GUI.enabled;
            GUI.enabled=enabled&&!busy&&!string.IsNullOrWhiteSpace(botName);
            if(GUILayout.Button("添加到房间",GUILayout.Height(36)))Request(false,true);
            GUI.enabled=enabled;
        }
    }
}
