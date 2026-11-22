using UnityEngine;

namespace SaltLine
{
    // IMGUI is deliberately self-contained for an importable prototype; replace with UI Toolkit/uGUI for production.
    public sealed class MobileInput : MonoBehaviour
    {
        public static MobileInput Instance { get; private set; }
        private static bool active;
        private static Vector2 move, look;
        private static bool fire, aimHold, aimToggle, jump, crouch, sprint, reload;
        private static byte nextEquip;
        private static int moveFinger=-1, lookFinger=-1;
        private static Vector2 moveStart, prevLook;
        private static int readFrame=-1;
        private static int touchPressedButtons;
        private const int BtnAim=1, BtnJump=2, BtnCrouch=4, BtnReload=8, BtnCarbine=16, BtnAwm=32;
        public static bool Aiming => GameSettings.AimMode==1?aimHold:GameSettings.AimMode==2?(aimHold||aimToggle):aimToggle;
        public static void Activate() {active=true;moveFinger=lookFinger=-1;readFrame=-1;}
        public static void Deactivate()
        {
            active=false;fire=aimHold=aimToggle=jump=crouch=sprint=reload=false;
            move=look=Vector2.zero;moveFinger=lookFinger=-1;nextEquip=0;touchPressedButtons=0;
        }
        void Awake() {Instance=this;}
        private static Rect RectBL(float x,float y,float w,float h)
        {return new Rect(Screen.width*x,Screen.height*y,Screen.width*w,Screen.height*h);}
        private static bool Touching(Vector2 p,Rect r) => r.Contains(p);
        private static Rect AimRect => RectBL(.80f,.38f,.12f,.18f);
        private static Rect FireRect => RectBL(.83f,.15f,.16f,.23f);
        private static Rect JumpRect => RectBL(.68f,.20f,.13f,.17f);
        private static Rect CrouchRect => RectBL(.69f,.01f,.13f,.15f);
        private static Rect ReloadRect => RectBL(.86f,.00f,.12f,.14f);
        private static Rect CarbineRect => RectBL(.34f,.01f,.13f,.12f);
        private static Rect AwmRect => RectBL(.48f,.01f,.13f,.12f);
        private static Rect SprintRect => RectBL(.13f,.43f,.12f,.14f);
        private static bool Controls(Vector2 p) => Touching(p,AimRect)||Touching(p,FireRect)||
            Touching(p,JumpRect)||Touching(p,CrouchRect)||Touching(p,ReloadRect)||
            Touching(p,CarbineRect)||Touching(p,AwmRect)||Touching(p,SprintRect);
        private static void Read()
        {
            if(!active || readFrame==Time.frameCount) return;
            readFrame=Time.frameCount;
            if(!Application.isMobilePlatform)
            {
                move=new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));
                float s=GameSettings.Mouse*.0031f;
                look+=new Vector2(Input.GetAxis("Mouse X")*s,-Input.GetAxis("Mouse Y")*s);
                fire=Input.GetMouseButton(0);
                aimHold=Input.GetMouseButton(1);
                if(Input.GetKeyDown(KeyCode.Space)) jump=true;
                crouch=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.C);
                sprint=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
                if(Input.GetKeyDown(KeyCode.R)) reload=true;
                if(Input.GetKeyDown(KeyCode.Alpha1)) nextEquip=1;
                if(Input.GetKeyDown(KeyCode.Alpha2)) nextEquip=2;
                if(Input.GetKeyDown(KeyCode.Q)) nextEquip=nextEquip==1?(byte)2:(byte)1;
                return;
            }
            fire=false;aimHold=false;sprint=false;
            bool moved=false,looked=false;
            foreach(Touch t in Input.touches)
            {
                Vector2 p=t.position;
                if(t.phase==TouchPhase.Began)
                {
                    if(Touching(p,AimRect)) {if((touchPressedButtons&BtnAim)==0 && GameSettings.AimMode!=1) aimToggle=!aimToggle;touchPressedButtons|=BtnAim;}
                    else if(Touching(p,JumpRect)) {jump=true;touchPressedButtons|=BtnJump;}
                    else if(Touching(p,CrouchRect)) {crouch=!crouch;touchPressedButtons|=BtnCrouch;}
                    else if(Touching(p,ReloadRect)) {reload=true;touchPressedButtons|=BtnReload;}
                    else if(Touching(p,CarbineRect)) {nextEquip=1;touchPressedButtons|=BtnCarbine;}
                    else if(Touching(p,AwmRect)) {nextEquip=2;touchPressedButtons|=BtnAwm;}
                    else if(p.x<Screen.width*.44f && p.y<Screen.height*.65f && moveFinger<0)
                    {moveFinger=t.fingerId;moveStart=p;}
                    else if(!Controls(p)&&lookFinger<0){lookFinger=t.fingerId;prevLook=p;}
                }
                if(t.phase==TouchPhase.Ended || t.phase==TouchPhase.Canceled)
                {
                    if(t.fingerId==moveFinger){moveFinger=-1;move=Vector2.zero;}
                    if(t.fingerId==lookFinger) lookFinger=-1;
                    continue;
                }
                if(t.fingerId==moveFinger)
                {
                    Vector2 v=Vector2.ClampMagnitude((p-moveStart)/(Screen.height*.14f),1f);
                    move=v;moved=true;
                }
                else if(t.fingerId==lookFinger)
                {
                    Vector2 delta=p-prevLook;prevLook=p;
                    look+=new Vector2(delta.x,-delta.y*(GameSettings.InvertTouch?-1:1)) * GameSettings.Touch * .0031f;
                    looked=true;
                }
                if(Touching(p,FireRect)) fire=true;
                if(Touching(p,AimRect)) aimHold=true;
                if(Touching(p,SprintRect)) sprint=true;
            }
            if(moveFinger<0)move=Vector2.zero;
            if(GameSettings.AutoSprint && move.y>.83f) sprint=true;
            if(GameSettings.Gyro>0 && (GameSettings.Gyro==2 || Aiming))
            {
                Input.gyro.enabled=true;
                Vector3 speed=Input.gyro.rotationRateUnbiased;
                look+=new Vector2(-speed.y,speed.x)*Time.deltaTime*GameSettings.GyroGain;
            }
            if(Input.touchCount==0) touchPressedButtons=0;
        }
        public static Vector2 GetLook() {Read();Vector2 output=look;look=Vector2.zero;return output;}
        public static PlayerInput GetMovement(int sequence,float yaw,float pitch)
        {
            Read();
            byte flags=0;
            if(jump)flags|=Rulebook.Jump;
            if(crouch)flags|=Rulebook.Crouch;
            if(sprint)flags|=Rulebook.Sprint;
            if(Aiming)flags|=Rulebook.Aim;
            if(fire)flags|=Rulebook.Fire;
            if(reload)flags|=Rulebook.Reload;
            var p=new PlayerInput {sequence=sequence,strafe=move.x,forward=move.y,yaw=yaw,pitch=pitch,flags=flags,equip=nextEquip};
            jump=false;reload=false;nextEquip=0;
            return p;
        }
        private GUIStyle touchStyle;
        private void OnGUI()
        {
            if(!active || !Application.isMobilePlatform) return;
            float alpha=PlayerPrefs.GetFloat("hudAlpha",.68f);
            if(touchStyle==null)touchStyle=new GUIStyle(GUI.skin.box);
            touchStyle.fontSize=Mathf.RoundToInt(Mathf.Clamp(Screen.height*.032f,18f,32f));
            touchStyle.alignment=TextAnchor.MiddleCenter;
            Color old=GUI.color;GUI.color=new Color(.92f,.96f,1f,alpha);
            ButtonBox(FireRect,"射击");ButtonBox(AimRect,"开镜");ButtonBox(JumpRect,"跳跃");
            ButtonBox(CrouchRect,"蹲下");ButtonBox(ReloadRect,"换弹");
            ButtonBox(CarbineRect,"DL-24");ButtonBox(AwmRect,"AWM");ButtonBox(SprintRect,"冲刺");
            ButtonBox(RectBL(.045f,.06f,.22f,.28f),"移动摇杆");
            GUI.color=old;
        }
        private void ButtonBox(Rect source,string label)
        {
            // IMGUI coordinates start at upper left; touch input starts at lower left.
            var r=new Rect(source.x,Screen.height-source.y-source.height,source.width,source.height);
            GUI.Box(r,label,touchStyle);
        }
    }
}
