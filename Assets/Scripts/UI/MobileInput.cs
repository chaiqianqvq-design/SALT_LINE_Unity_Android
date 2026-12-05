using UnityEngine;

namespace SaltLine
{
    // Touch input and the drawn controls share a safe-area layout in screen coordinates.
    public sealed partial class MobileInput : MonoBehaviour
    {
        public static MobileInput Instance { get; private set; }
        private static bool active;
        private static Vector2 move, look;
        private static bool fire, aimHold, aimToggle, jump, crouch, sprint, reload;
        private static byte nextEquip,selectedWeapon,primaryWeapon;
        private static bool trigger;
        static readonly KeyCode[] EquipKeys={KeyCode.Alpha1,KeyCode.Alpha2,KeyCode.Alpha3};
        private static int moveFinger=-1, lookFinger=-1, fireFinger=-1, aimFinger=-1, sprintFinger=-1, crouchFinger=-1;
        private static int lastCrouchMode=-1;
        private static bool crouchToggle;
        private static float crouchPressedAt;
        private const float TapMaxSeconds=.22f;
        private static float aimPressedAt;
        private static bool aimDragged;
        private static Vector2 moveStart;
        private static int readFrame=-1;
        public static bool Aiming => !Application.isMobilePlatform || GameSettings.AimMode==1 ? aimHold : aimHold||aimToggle;
        public static void Activate() { ClearTouches(); active=true; readFrame=-1; }
        public static void Activate(byte primary){ShowWeapon(primary,primary);Activate();}
        public static void ShowWeapon(byte weapon,byte primary){selectedWeapon=weapon;primaryWeapon=primary;}
        static void EquipSlot(int slot){nextEquip=(byte)(Weapons.SlotWeapon(slot,primaryWeapon)+1);}
        public static void Deactivate()
        {
            active=false;
            ClearTouches();
        }

        static void ClearTouches()
        {
            trigger=fire=aimHold=aimToggle=aimDragged=jump=crouch=crouchToggle=sprint=reload=false;
            move=look=Vector2.zero;
            moveFinger=lookFinger=fireFinger=aimFinger=sprintFinger=crouchFinger=-1;
            nextEquip=0;
        }

        void Awake() {Instance=this;}
        void OnApplicationFocus(bool focused) { if(!focused)ClearTouches(); }
        void OnApplicationPause(bool paused) { if(paused)ClearTouches(); }
        struct TouchLayout
        {
            public Rect Safe, Aim, Fire, Jump, Crouch, Reload, Primary, Sidearm, Knife, Sprint;
            public Vector2 Stick;
            public float StickRadius;

            public Rect GetKey(int index) => index switch
            {
                0=>Fire, 1=>Aim, 2=>Jump, 3=>Crouch, 4=>Reload, 5=>Sprint, 6=>Primary, 7=>Sidearm, 8=>Knife, _=>Centered(Stick.x,Stick.y,StickRadius*2f,StickRadius*2f)
            };

            public void SetKey(int index,Rect rect)
            {
                switch(index)
                {
                    case 0: Fire=rect;break;
                    case 1: Aim=rect;break;
                    case 2: Jump=rect;break;
                    case 3: Crouch=rect;break;
                    case 4: Reload=rect;break;
                    case 5: Sprint=rect;break;
                    case 6: Primary=rect;break;
                    case 7: Sidearm=rect;break;
                    case 8: Knife=rect;break;
                    case 9: Stick=rect.center;StickRadius=rect.width*.5f;break;
                }
            }

            public static TouchLayout Create(Rect area)
            {
                float h=Mathf.Min(area.height,area.width*.66f);
                float right=area.xMax;
                float left=area.xMin;
                float bottom=area.yMin;
                var result=new TouchLayout
                {
                    Safe=area,
                    Fire=Centered(right-.135f*h,bottom+.27f*h,.188f*h,.188f*h),
                    Aim=Centered(right-.145f*h,bottom+.47f*h,.148f*h,.148f*h),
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
                for(int i=0;i<Keys.Length;i++)
                    result.SetKey(i,PlaceKey(result.GetKey(i),area,i));
                return result;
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
            region.width>0f&&(point-region.center).sqrMagnitude<=region.width*region.width*.25f;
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
                bool overButton=RoomCommunications.ChatButtonContains(Input.mousePosition) || NetworkFpsActor.VehicleButtonContains(Input.mousePosition);
                trigger|=Input.GetMouseButtonDown(0)&&!overButton;
                fire=Input.GetMouseButton(0)&&!overButton;
                aimHold=Input.GetMouseButton(1);
                if(Input.GetKeyDown(KeyCode.Space)) jump=true;
                crouch=Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.C);
                sprint=Input.GetKey(KeyCode.LeftShift)||Input.GetKey(KeyCode.RightShift);
                if(Input.GetKeyDown(KeyCode.R)) reload=true;
                for(int i=0;i<EquipKeys.Length;i++)
                    if(Input.GetKeyDown(EquipKeys[i]))EquipSlot(i);
                if(Input.GetKeyDown(KeyCode.Q))EquipSlot(selectedWeapon==primaryWeapon?1:
                    selectedWeapon==Weapons.FirstPistol?2:0);
                return;
            }
            var controls=Layout();
            if(NetworkFpsActor.LocalDriving)
                controls.Fire=controls.Aim=controls.Jump=controls.Crouch=controls.Reload=controls.Sprint=
                    controls.Primary=controls.Sidearm=controls.Knife=Rect.zero;
            int crouchMode=GameSettings.CrouchMode;
            if(lastCrouchMode!=crouchMode)
            {
                lastCrouchMode=crouchMode;
                crouchToggle=false;
                crouchFinger=-1;
            }
            for(int i=0;i<Input.touchCount;i++)
            {
                Touch touch=Input.GetTouch(i);
                int id=touch.fingerId;
                Vector2 p=touch.position;
                if(touch.phase==TouchPhase.Ended || touch.phase==TouchPhase.Canceled)
                {
                    if(id==moveFinger){moveFinger=-1;move=Vector2.zero;}
                    if(id==lookFinger)lookFinger=-1;
                    if(id==fireFinger)fireFinger=-1;
                    if(id==sprintFinger)sprintFinger=-1;
                    if(id==crouchFinger)
                    {
                        if(touch.phase==TouchPhase.Ended && crouchMode==2 &&
                            Time.unscaledTime-crouchPressedAt<TapMaxSeconds)crouchToggle=!crouchToggle;
                        crouchFinger=-1;
                    }
                    if(id==aimFinger)
                    {
                        if(touch.phase==TouchPhase.Ended && GameSettings.AimMode==2 &&
                            Time.unscaledTime-aimPressedAt<TapMaxSeconds && !aimDragged)aimToggle=!aimToggle;
                        aimFinger=-1;
                    }
                    continue;
                }
                if(touch.phase==TouchPhase.Began)
                {
                    if(RoomCommunications.ChatButtonContains(p) || NetworkFpsActor.VehicleButtonContains(p))continue;
                    if(InCircle(p,controls.Fire))
                    {
                        if(fireFinger<0){fireFinger=id;trigger=true;}
                    }
                    else if(!Weapons.Get(selectedWeapon).Melee && InCircle(p,controls.Aim))
                    {
                        if(aimFinger<0)
                        {
                            aimFinger=id;
                            aimPressedAt=Time.unscaledTime;
                            aimDragged=false;
                            if(GameSettings.AimMode==0)aimToggle=!aimToggle;
                        }
                    }
                    else if(InCircle(p,controls.Sprint)){if(sprintFinger<0)sprintFinger=id;}
                    else if(InCircle(p,controls.Jump))jump=true;
                    else if(InCircle(p,controls.Crouch))
                    {
                        if(crouchFinger<0)
                        {
                            crouchFinger=id;
                            crouchPressedAt=Time.unscaledTime;
                            if(crouchMode==0)crouchToggle=!crouchToggle;
                        }
                    }
                    else if(!Weapons.Get(selectedWeapon).Melee && InCircle(p,controls.Reload))reload=true;
                    else if(controls.Primary.Contains(p))EquipSlot(0);
                    else if(controls.Sidearm.Contains(p))EquipSlot(1);
                    else if(controls.Knife.Contains(p))EquipSlot(2);
                    else if(controls.Safe.Contains(p) && p.y<controls.Safe.yMin+controls.Safe.height*.87f)
                    {
                        if(moveFinger<0 && (p-controls.Stick).sqrMagnitude<
                            controls.StickRadius*controls.StickRadius*4.84f)
                        {
                            moveFinger=id;
                            moveStart=GameSettings.FloatingStick?p:controls.Stick;
                        }
                        else if(lookFinger<0)lookFinger=id;
                    }
                }
                if(id==moveFinger)
                {
                    Vector2 direction=(p-moveStart)/controls.StickRadius;
                    float dead=GameSettings.StickDeadZone;
                    float response=Mathf.InverseLerp(dead,1f,direction.magnitude);
                    move=direction.normalized*response;
                }
                else if(touch.phase==TouchPhase.Moved)
                {
                    if(id==aimFinger && touch.deltaPosition.sqrMagnitude>1f)aimDragged=true;
                    if(id==lookFinger || (id==fireFinger && GameSettings.FireDrag) ||
                        (id==aimFinger && GameSettings.AimDrag))
                    {
                        Vector2 delta=touch.deltaPosition;
                        float scale=720f/Mathf.Max(1f,controls.Safe.height)*.0031f;
                        look+=new Vector2(delta.x*GameSettings.Touch,
                            -delta.y*GameSettings.VerticalTouch*(GameSettings.InvertTouch?-1:1))*scale;
                    }
                }
            }
            fire=fireFinger>=0;
            aimHold=aimFinger>=0 && GameSettings.AimMode!=0;
            crouch=crouchToggle || (crouchMode!=0 && crouchFinger>=0);
            sprint=sprintFinger>=0;
            if(moveFinger<0)move=Vector2.zero;
            if(GameSettings.AutoSprint && move.y>.83f) sprint=true;
            if(SystemInfo.supportsGyroscope && GameSettings.Gyro>0 && (GameSettings.Gyro==2 || Aiming))
            {
                Input.gyro.enabled=true;
                Vector3 speed=Input.gyro.rotationRateUnbiased;
                float pitch=GameSettings.InvertGyro?-speed.x:speed.x;
                look+=new Vector2(-speed.y,pitch)*Time.deltaTime*GameSettings.GyroGain;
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
            if(Aiming && !Weapons.Get(selectedWeapon).Melee)flags|=Rulebook.Aim;
            if(fire)flags|=Rulebook.Fire;
            if(trigger)flags|=Rulebook.Trigger;
            if(reload)flags|=Rulebook.Reload;
            if(NetworkFpsActor.LocalDriving){flags=0;nextEquip=0;}
            var p=new PlayerInput {sequence=sequence,strafe=move.x,forward=move.y,yaw=yaw,pitch=pitch,flags=flags,equip=nextEquip};
            jump=false;reload=false;trigger=false;nextEquip=0;
            return p;
        }
        Texture2D disc, rim;
        static readonly Color Glass=new Color(.064f,.079f,.098f);
        static readonly Color Edge=new Color(.67f,.73f,.79f);
        static readonly Color Active=new Color(.96f,.739f,.344f);

        void OnDestroy()
        {
            if(disc!=null)Destroy(disc);
            if(rim!=null)Destroy(rim);
            if(glyphs!=null)foreach(var glyph in glyphs)Destroy(glyph);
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
            int previousDepth=GUI.depth;
            GUI.depth=-10;
            var controls=Layout();
            float alpha=Mathf.Clamp(PlayerPrefs.GetFloat("hudAlpha",.68f),.24f,1f);
            if(disc==null){disc=CircleMask(false);rim=CircleMask(true);CreateGlyphs();}
            Color previous=GUI.color;
            if(!NetworkFpsActor.LocalDriving)
            {
                bool blade=Weapons.Get(selectedWeapon).Melee;
                DrawKey(controls.Fire,blade?8:0,fire,alpha,true);
                if(!blade)DrawKey(controls.Aim,1,Aiming,alpha);
                DrawKey(controls.Jump,2,jump,alpha);
                DrawKey(controls.Crouch,3,crouch,alpha);
                if(!blade)DrawKey(controls.Reload,4,reload,alpha);
                DrawKey(controls.Sprint,5,sprint,alpha);

                DrawWeapon(controls.Primary,6,selectedWeapon<3,alpha);
                DrawWeapon(controls.Sidearm,7,selectedWeapon==Weapons.FirstPistol,alpha);
                DrawWeapon(controls.Knife,8,selectedWeapon>=Weapons.FirstKnife,alpha);
            }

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
            GUI.depth=previousDepth;
        }

        void DrawKey(Rect screenRect,int key,bool pressed,float alpha,bool main=false)
        {
            if(screenRect.width<=0f)return;
            Rect rect=GuiRect(screenRect);
            Tint(rect,disc,pressed||main?Active:Glass,pressed?alpha:main?alpha*.69f:alpha*.85f);
            Tint(rect,rim,pressed||main?Active:Edge,alpha);
            float glyphSize=rect.width*.57f;
            Tint(Centered(rect.center.x,rect.center.y,glyphSize,glyphSize),glyphs[key],
                pressed||main?Glass:Color.white,alpha);
        }

        void DrawWeapon(Rect screenRect,int key,bool selected,float alpha)
        {
            if(screenRect.width<=0f)return;
            Rect rect=GuiRect(screenRect);
            Tint(rect,Texture2D.whiteTexture,Glass,alpha*.88f);
            Tint(new Rect(rect.x,rect.yMax-Mathf.Max(2f,rect.height*.06f),rect.width,Mathf.Max(2f,rect.height*.06f)),
                Texture2D.whiteTexture,selected?Active:Edge,alpha);
            float glyphSize=rect.height*.76f;
            Tint(Centered(rect.center.x,rect.center.y,glyphSize,glyphSize),glyphs[key],
                selected?Active:Color.white,alpha);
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
