using UnityEngine;

namespace SaltLine
{
    public sealed class DeveloperDiagnostics : MonoBehaviour
    {
        public static bool Visible {get;private set;}
        static float heldAt=-1f;
        static Vector2 heldPosition;
        static bool accessFailed;
        Rect window;
        NetworkFpsActor selected;
        byte options;
        string model="";
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            var go=new GameObject("DeveloperDiagnostics");
            DontDestroyOnLoad(go);go.AddComponent<DeveloperDiagnostics>();
        }
        public static void SettingsGesture(Rect title)
        {
            var e=Event.current;
            if(e.type==EventType.MouseDown && e.button==0 && title.Contains(e.mousePosition))
            {heldAt=Time.unscaledTime;heldPosition=e.mousePosition;}
            if(e.type==EventType.MouseUp || (e.type==EventType.MouseDrag &&
                Vector2.Distance(heldPosition,e.mousePosition)>15f))heldAt=-1f;
            if(heldAt>=0f && Time.unscaledTime-heldAt>=2.5f)
            {Visible=true;accessFailed=false;heldAt=-1f;}
        }
        public static void AccessFailed()=>accessFailed=true;
        void Update()
        {
            NetworkFpsActor local=null;
            foreach(var actor in NetworkFpsActor.All)
                if(actor.IsOwner && actor.IsSpawned){local=actor;break;}
            if(local!=selected)
            {
                selected=local;options=0;model="";accessFailed=false;
                if(local!=null && local.DeveloperAuthorized.Value)
                {options=local.DeveloperFlags.Value;model=local.DeveloperModel.Value.ToString();}
            }
        }
        void OnGUI()
        {
            var previous=GUI.matrix;
            GUI.matrix=Matrix4x4.identity;
            int depth=GUI.depth;GUI.depth=-100;
            if(selected!=null && selected.DeveloperAuthorized.Value && (selected.DeveloperFlags.Value&1)!=0)
                DrawActors();
            if(Visible)
            {
                float scale=Mathf.Clamp(Screen.height/720f,.6f,3f);
                GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
                if(window.width==0)window=new Rect(Mathf.Max(12,Screen.width/scale*.5f-190),24,380,430);
                window=GUILayout.Window(795381,window,DrawWindow,"开发者");
            }
            GUI.depth=depth;GUI.matrix=previous;
        }
        void DrawWindow(int id)
        {
            GUILayout.Space(12);
            if(selected==null)GUILayout.Label("进入房间后可用");
            else if(!selected.DeveloperAuthorized.Value)
            {
                GUILayout.Label(accessFailed?"授权不可用":"未授权");
                if(GUILayout.Button("授权",GUILayout.Height(42)))selected.RequestDeveloperAccess();
            }
            else
            {
                byte before=options;
                Toggle("绘制",1);Toggle("自瞄",2);Toggle("子弹追踪",4);Toggle("自由飞行",8);
                if(before!=options)selected.SetDeveloperOptions(options,model);
                GUILayout.Space(12);
                GUILayout.Label("人物模型");
                model=GUILayout.TextField(model,96,GUILayout.Height(32));
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("SAS",GUILayout.Height(36)))SetModel("Models/Loadout/ct-sas");
                if(GUILayout.Button("Phoenix",GUILayout.Height(36)))SetModel("Models/Loadout/t-phoenix");
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if(GUILayout.Button("应用",GUILayout.Height(36)))SetModel(model);
                if(GUILayout.Button("还原",GUILayout.Height(36)))SetModel("");
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(16);
            if(GUILayout.Button("关闭",GUILayout.Height(42)))Visible=false;
            GUI.DragWindow(new Rect(0,0,window.width,28));
        }
        void Toggle(string name,byte flag)
        {
            bool enabled=GUILayout.Toggle((options&flag)!=0,name,GUILayout.Height(34));
            options=enabled?(byte)(options|flag):(byte)(options&~flag);
        }
        void SetModel(string path){model=path;selected.SetDeveloperOptions(options,model);}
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
        void OnDestroy(){Visible=false;heldAt=-1f;}
    }
}
