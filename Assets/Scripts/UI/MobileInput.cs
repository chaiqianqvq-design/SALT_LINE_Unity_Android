using UnityEngine;

namespace SaltLine
{
    // Touch input and the drawn controls share a safe-area layout in screen coordinates.
    public sealed class MobileInput : MonoBehaviour
    {
        public static MobileInput Instance { get; private set; }
        private static bool active;
        private static Vector2 move, look;
        private static bool fire, aimHold, aimToggle, jump, crouch, sprint, reload;
        private static byte nextEquip,selectedWeapon;
        private static bool trigger;
        static readonly KeyCode[] EquipKeys={KeyCode.Alpha1,KeyCode.Alpha2,KeyCode.Alpha3,
            KeyCode.Alpha4,KeyCode.Alpha5,KeyCode.Alpha6,KeyCode.Alpha7};
        private static int moveFinger=-1, lookFinger=-1;
        private static Vector2 moveStart, prevLook;
        private static int readFrame=-1;
        public static bool Aiming => GameSettings.AimMode==1?aimHold:GameSettings.AimMode==2?(aimHold||aimToggle):aimToggle;
        public static void Activate() {active=true;moveFinger=lookFinger=-1;readFrame=-1;}
        public static void Activate(byte weapon){selectedWeapon=weapon;Activate();}
        public static void ShowWeapon(byte weapon){selectedWeapon=weapon;}
        public static void Deactivate()
        {
            active=false;trigger=fire=aimHold=aimToggle=jump=crouch=sprint=reload=false;
            move=look=Vector2.zero;moveFinger=lookFinger=-1;nextEquip=0;
        }
        void Awake() {Instance=this;}
        struct TouchLayout
        {
            public Rect Safe, Aim, Fire, Jump, Crouch, Reload, Primary, Sidearm, Knife, Sprint;
            public Vector2 Stick;
            public float StickRadius;

            public static TouchLayout Create(Rect area)
            {
                float h=Mathf.Min(area.height,area.width*.66f);
                float right=area.xMax;
                float left=area.xMin;
                float bottom=area.yMin;
                return new TouchLayout
                {
                    Safe=area,
                    Fire=Centered(right-.135f*h,bottom+.27f*h,.162f*h,.162f*h),
                    Aim=Centered(right-.145f*h,bottom+.47f*h,.118f*h,.118f*h),
                    Jump=Centered(right-.325f*h,bottom+.32f*h,.116f*h,.116f*h),
                    Crouch=Centered(right-.300f*h,bottom+.155f*h,.112f*h,.112f*h),
                    Reload=Centered(right-.145f*h,bottom+.102f*h,.108f*h,.108f*h),
                    Primary=Centered(area.center.x-.174f*h,bottom+.064f*h,.154f*h,.086f*h),
                    Sidearm=Centered(area.center.x,bottom+.064f*h,.154f*h,.086f*h),
                    Knife=Centered(area.center.x+.174f*h,bottom+.064f*h,.154f*h,.086f*h),
                    Sprint=Centered(left+.31f*h,bottom+.44f*h,.113f*h,.113f*h),
                    Stick=new Vector2(left+.18f*h,bottom+.2f*h),
                    StickRadius=.091f*h,
                };
            }
        }

        static int layoutFrame=-1;
        static TouchLayout layout;
        static TouchLayout Layout()
        {
            if(layoutFrame!=Time.frameCount)
            {
                layout=TouchLayout.Create(Screen.safeArea);
                layoutFrame=Time.frameCount;
            }
            return layout;
        }

        static Rect Centered(float x,float y,float w,float h) => new Rect(x-w*.5f,y-h*.5f,w,h);
        static bool InCircle(Vector2 point,Rect region) =>
            (point-region.center).sqrMagnitude<=region.width*region.width*.25f;
        static bool GameplayBlocked => GameLauncher.Instance!=null && GameLauncher.Instance.GameplayOverlay;
        private static void Read()
        {
            if(!active || GameplayBlocked || readFrame==Time.frameCount) return;
            readFrame=Time.frameCount;
            if(!Application.isMobilePlatform)
            {
                move=new Vector2(Input.GetAxisRaw("Horizontal"),Input.GetAxisRaw("Vertical"));
                float s=GameSettings.Mouse*.0031f;
                look+=new Vector2(Input.GetAxis("Mouse X")*s,-Input.GetAxis("Mouse Y")*s);
                trigger|=Input.GetMouseButtonDown(0);
                fire=Input.GetMouseButton(0);
                aimHold=Input.GetMouseButton(1);
                if(Input.GetKeyDown(KeyCode.Space)) jump=true;
                crouch=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.C);
                sprint=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
                if(Input.GetKeyDown(KeyCode.R)) reload=true;
                for(int i=0;i<EquipKeys.Length;i++)
                    if(Input.GetKeyDown(EquipKeys[i]))nextEquip=(byte)(i+1);
                if(Input.GetKeyDown(KeyCode.Q))nextEquip=(byte)((selectedWeapon+1)%Weapons.Count+1);
                return;
            }
            fire=false;aimHold=false;sprint=false;
            var controls=Layout();
            for(int i=0;i<Input.touchCount;i++)
            {
                Touch touch=Input.GetTouch(i);
                Vector2 p=touch.position;
                if(touch.phase==TouchPhase.Ended || touch.phase==TouchPhase.Canceled)
                {
                    if(touch.fingerId==moveFinger){moveFinger=-1;move=Vector2.zero;}
                    if(touch.fingerId==lookFinger)lookFinger=-1;
                    continue;
                }
                if(touch.phase==TouchPhase.Began)
                {
                    if(InCircle(p,controls.Fire))trigger=true;
                    else if(InCircle(p,controls.Aim)){if(GameSettings.AimMode!=1)aimToggle=!aimToggle;}
                    else if(InCircle(p,controls.Jump))jump=true;
                    else if(InCircle(p,controls.Crouch))crouch=!crouch;
                    else if(InCircle(p,controls.Reload))reload=true;
                    else if(controls.Primary.Contains(p))nextEquip=(byte)(selectedWeapon<3?(selectedWeapon+1)%3+1:1);
                    else if(controls.Sidearm.Contains(p))nextEquip=(byte)(Weapons.FirstPistol+1);
                    else if(controls.Knife.Contains(p))nextEquip=(byte)(selectedWeapon>=Weapons.FirstKnife
                        ?Weapons.FirstKnife+(selectedWeapon-Weapons.FirstKnife+1)%3+1:Weapons.FirstKnife+1);
                    else if(!InCircle(p,controls.Fire) && !InCircle(p,controls.Sprint)
                        && controls.Safe.Contains(p) && p.y<controls.Safe.yMin+controls.Safe.height*.87f)
                    {
                        if(moveFinger<0 && p.x<controls.Stick.x+controls.StickRadius*2f
                            && p.y<controls.Stick.y+controls.StickRadius*2.2f)
                        {
                            moveFinger=touch.fingerId;
                            moveStart=p;
                        }
                        else if(lookFinger<0){lookFinger=touch.fingerId;prevLook=p;}
                    }
                }
                if(touch.fingerId==moveFinger)
                {
                    move=Vector2.ClampMagnitude((p-moveStart)/controls.StickRadius,1f);
                    continue;
                }
                if(touch.fingerId==lookFinger)
                {
                    Vector2 delta=p-prevLook;prevLook=p;
                    look+=new Vector2(delta.x,-delta.y*(GameSettings.InvertTouch?-1:1))*GameSettings.Touch*.0031f;
                    continue;
                }
                if(InCircle(p,controls.Fire))fire=true;
                if(InCircle(p,controls.Aim))aimHold=true;
                if(InCircle(p,controls.Sprint))sprint=true;
            }
            if(moveFinger<0)move=Vector2.zero;
            if(GameSettings.AutoSprint && move.y>.83f) sprint=true;
            if(GameSettings.Gyro>0 && (GameSettings.Gyro==2 || Aiming))
            {
                Input.gyro.enabled=true;
                Vector3 speed=Input.gyro.rotationRateUnbiased;
                look+=new Vector2(-speed.y,speed.x)*Time.deltaTime*GameSettings.GyroGain;
            }
        }
        public static Vector2 GetLook() {if(GameplayBlocked)return Vector2.zero;Read();Vector2 output=look;look=Vector2.zero;return output;}
        public static PlayerInput GetMovement(int sequence,float yaw,float pitch)
        {
            if(GameplayBlocked)return new PlayerInput {sequence=sequence,yaw=yaw,pitch=pitch};
            Read();
            byte flags=0;
            if(jump)flags|=Rulebook.Jump;
            if(crouch)flags|=Rulebook.Crouch;
            if(sprint)flags|=Rulebook.Sprint;
            if(Aiming)flags|=Rulebook.Aim;
            if(fire)flags|=Rulebook.Fire;
            if(trigger)flags|=Rulebook.Trigger;
            if(reload)flags|=Rulebook.Reload;
            var p=new PlayerInput {sequence=sequence,strafe=move.x,forward=move.y,yaw=yaw,pitch=pitch,flags=flags,equip=nextEquip};
            jump=false;reload=false;trigger=false;nextEquip=0;
            return p;
        }
        GUIStyle touchStyle;
        Texture2D disc, rim;
        static readonly Color Glass=new Color(.041f,.082f,.10f);
        static readonly Color Edge=new Color(.65f,.81f,.83f);
        static readonly Color Active=new Color(.99f,.69f,.34f);

        void OnDestroy()
        {
            if(disc!=null)Destroy(disc);
            if(rim!=null)Destroy(rim);
            if(Instance==this)Instance=null;
        }

        static Texture2D CircleMask(bool outline)
        {
            const int size=96;
            var texture=new Texture2D(size,size,TextureFormat.RGBA32,false);
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    float distance=new Vector2(x-(size-1)*.5f,y-(size-1)*.5f).magnitude;
                    float alpha=Mathf.Clamp01(47.5f-distance);
                    if(outline)alpha*=Mathf.Clamp01(distance-44.5f);
                    pixels[y*size+x]=new Color32(255,255,255,(byte)Mathf.RoundToInt(255*alpha));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false,true);
            return texture;
        }

        void OnGUI()
        {
            if(!active || GameplayBlocked || !Application.isMobilePlatform || Event.current.type!=EventType.Repaint)return;
            var controls=Layout();
            float alpha=Mathf.Clamp(PlayerPrefs.GetFloat("hudAlpha",.68f),.24f,1f);
            if(touchStyle==null)
                touchStyle=new GUIStyle(GUI.skin.label){alignment=TextAnchor.MiddleCenter,fontStyle=FontStyle.Bold,wordWrap=false};
            if(disc==null){disc=CircleMask(false);rim=CircleMask(true);}
            touchStyle.fontSize=Mathf.RoundToInt(Mathf.Clamp(controls.Fire.width*.19f,13f,34f));
            Color previous=GUI.color;
            DrawKey(controls.Fire,"射击",fire,alpha,true);
            DrawKey(controls.Aim,"开镜",Aiming,alpha);
            DrawKey(controls.Jump,"跳跃",jump,alpha);
            DrawKey(controls.Crouch,"蹲下",crouch,alpha);
            DrawKey(controls.Reload,"换弹",reload,alpha);
            DrawKey(controls.Sprint,"疾跑",sprint,alpha);

            DrawWeapon(controls.Primary,selectedWeapon<3?Weapons.Get(selectedWeapon).Name:"主武器",selectedWeapon<3,alpha);
            DrawWeapon(controls.Sidearm,"手枪",selectedWeapon==Weapons.FirstPistol,alpha);
            DrawWeapon(controls.Knife,selectedWeapon>=Weapons.FirstKnife?Weapons.Get(selectedWeapon).Name:"刀具",
                selectedWeapon>=Weapons.FirstKnife,alpha);

            Vector2 origin=moveFinger<0?controls.Stick:moveStart;
            float radius=controls.StickRadius;
            origin.x=Mathf.Clamp(origin.x,controls.Safe.xMin+radius,controls.Safe.xMax-radius);
            origin.y=Mathf.Clamp(origin.y,controls.Safe.yMin+radius,controls.Safe.yMax-radius);
            Rect stick=GuiRect(Centered(origin.x,origin.y,2f*radius,2f*radius));
            Tint(stick,disc,Glass,alpha*.72f);
            Tint(stick,rim,Edge,alpha*.72f);
            Vector2 knob=origin+move*radius*.66f;
            Tint(GuiRect(Centered(knob.x,knob.y,radius*.73f,radius*.73f)),disc,
                moveFinger<0?Edge:Active,alpha*.9f);
            GUI.color=previous;
        }

        void DrawKey(Rect screenRect,string label,bool pressed,float alpha,bool main=false)
        {
            Rect rect=GuiRect(screenRect);
            Tint(rect,disc,pressed||main?Active:Glass,pressed?alpha:main?alpha*.69f:alpha*.85f);
            Tint(rect,rim,pressed||main?Active:Edge,alpha);
            touchStyle.normal.textColor=pressed||main?Glass:Color.white;
            GUI.color=new Color(1f,1f,1f,alpha);
            GUI.Label(rect,label,touchStyle);
        }

        void DrawWeapon(Rect screenRect,string label,bool selected,float alpha)
        {
            Rect rect=GuiRect(screenRect);
            Tint(rect,Texture2D.whiteTexture,Glass,alpha*.88f);
            Tint(new Rect(rect.x,rect.yMax-Mathf.Max(2f,rect.height*.06f),rect.width,Mathf.Max(2f,rect.height*.06f)),
                Texture2D.whiteTexture,selected?Active:Edge,alpha);
            touchStyle.normal.textColor=selected?Active:Color.white;
            int size=touchStyle.fontSize;
            touchStyle.fontSize=Mathf.Min(size,Mathf.RoundToInt(rect.width*.15f));
            GUI.color=new Color(1f,1f,1f,alpha);
            GUI.Label(rect,label,touchStyle);
            touchStyle.fontSize=size;
        }

        static void Tint(Rect rect,Texture texture,Color color,float alpha)
        {
            color.a=alpha;
            GUI.color=color;
            GUI.DrawTexture(rect,texture);
        }

        static Rect GuiRect(Rect screenRect) =>
            new Rect(screenRect.x,Screen.height-screenRect.yMax,screenRect.width,screenRect.height);
    }
}
