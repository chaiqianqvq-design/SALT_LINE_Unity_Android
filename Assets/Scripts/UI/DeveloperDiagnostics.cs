using UnityEngine;

namespace SaltLine
{
    public sealed class DeveloperDiagnostics : MonoBehaviour
    {
        public static bool Visible {get;private set;}
        static float heldAt=-1f;
        static Vector2 heldPosition;
        static string accessStatus="";
        string activeRoom="",session="",code="",botName="训练员",ack="";
        int level,botLevel=1,requestId;
        bool checkedSession,busy,canAddBot,statsAllowed,statsForced,statsLocal;
        float retryAt,lastOk,latency;
        bool connectionDelayed;
        bool StatsActive=>!connectionDelayed&&level>0&&statsAllowed&&(statsForced||statsLocal);
        Rect window;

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
            string current=game==null?"":game.AuthorizationRoom;
            if(current!=activeRoom)
            {
                activeRoom=current;requestId++;ClearAccess();busy=false;retryAt=0;ack="";connectionDelayed=false;accessStatus=current.Length==0&&Visible?"正在恢复房间连接":"";
            }
            if(current.Length==0)return;
            if(!checkedSession){session=game.LoadRoomAuthorization();checkedSession=true;}
            if(!Application.isFocused)return;
            if(level>0 && Time.unscaledTime-lastOk>18f && !connectionDelayed)
            {connectionDelayed=true;accessStatus="授权同步暂时中断 正在重试";}
            if(busy || Time.unscaledTime<retryAt)return;
            busy=true;
            int id=++requestId;
            float started=Time.unscaledTime;
            game.SyncRoomAuthorization(session,ack,Visible,level,StatsActive,canAddBot,reply=>{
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
                level=reply.level;canAddBot=reply.canAddBot;statsAllowed=reply.netStats;statsForced=reply.forceStats;
                if(level==0)statsLocal=false;
                if(level>0&&!string.IsNullOrEmpty(reply.notice)&&reply.notice!=ack)
                {
                    ack=reply.notice;Visible=true;accessStatus="授权已更新";
                    retryAt=0;
                }
            });
        }
        void ClearAccess()
        {
            level=0;canAddBot=false;statsAllowed=false;statsForced=false;statsLocal=false;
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
                    statsAllowed=reply.netStats;statsForced=reply.forceStats;connectionDelayed=false;
                    accessStatus=game.SaveRoomAuthorization(session)?"已绑定":"已绑定，但此设备未能记住授权";
                }
                level=reply.level;canAddBot=reply.canAddBot;lastOk=Time.unscaledTime;
                if(bot)
                    accessStatus=game.SpawnAuthorizedTestBot(requestedBot,difficulty)?"AI 已加入测试房":"房间已满或名称格式不对";
                else if(!redeem)accessStatus="";
            });
        }
        void OnGUI()
        {
            if(StatsActive)GUI.Box(new Rect(12,12,146,28),"授权延迟  "+Mathf.RoundToInt(latency)+" ms");
            if(!Visible)return;
            var previous=GUI.matrix;
            int depth=GUI.depth;GUI.depth=-100;
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f);
            GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            if(window.width==0)window=new Rect(Mathf.Max(12,Screen.width/scale*.5f-180),36,360,390);
            window=GUILayout.Window(795381,window,DrawWindow,level>0?(level==2?"二级菜单":"一级菜单"):"服务器授权");
            GUI.depth=depth;GUI.matrix=previous;
        }
        void DrawWindow(int id)
        {
            GUILayout.Space(10);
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
                if(level>0 && statsAllowed)
                {
                    if(statsForced)GUILayout.Label("网络诊断已由后台开启");
                    else statsLocal=GUILayout.Toggle(statsLocal,"显示授权延迟");
                }
                if(level==2 && canAddBot && !connectionDelayed)
                {
                    GUILayout.Space(10);GUILayout.Label("添加 AI");
                    botName=GUILayout.TextField(botName,15,GUILayout.Height(34));
                    botLevel=GUILayout.Toolbar(botLevel,new[]{"Low","Medium","High"});
                    bool old=GUI.enabled;GUI.enabled=old&&!busy;
                    if(GUILayout.Button("添加到测试房",GUILayout.Height(36)))Request(false,true);
                    GUI.enabled=old;
                }
                else if(level==2 && !connectionDelayed)GUILayout.Label("测试工具仅对私密测试房房主开放");
            }
            GUILayout.FlexibleSpace();
            if(GUILayout.Button("关闭",GUILayout.Height(38)))Visible=false;
            GUI.DragWindow(new Rect(0,0,window.width,28));
        }
    }
}
