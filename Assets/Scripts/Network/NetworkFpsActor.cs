using UnityEngine.Rendering.Universal;
using System;
using System.Collections.Generic;
using Unity.Netcode;
using Unity.Collections;
using UnityEngine;

namespace SaltLine
{
    // Host authoritative at 30Hz. Local remote-client prediction/replay; other players 105ms interpolation.
    // Direct-IP NGO transport is intentionally independent from the Node lobby coordinator.
    [RequireComponent(typeof(NetworkObject))]
    public partial class NetworkFpsActor : NetworkBehaviour
    {
        private struct Sample { public PlayerState state; public float received; }
        private readonly List<PlayerInput> pending = new List<PlayerInput>(128);
        private readonly List<PlayerInput> serverInputs = new List<PlayerInput>(12);
        private readonly List<Sample> remoteSamples = new List<Sample>(16);
        private readonly List<Sample> hitHistory = new List<Sample>(12);
        public PlayerState State { get; private set; }
        internal void ResetMatchScore()
        {
            if(!IsServer)return;
            var clean=State;clean.kills=0;clean.deaths=0;State=clean;
        }
        private PlayerState predicted;
        private PlayerInput lastInput;
        private int nextSequence, lastAcceptedSequence, lastAppliedSequence;
        private float localYaw, localPitch;
        private const int ViewModelLayer=29;
        private Camera viewCam, weaponCam;
        private Vector2 weaponSway, swayVelocity;
        private float wallWeight, switchWeight, landing, landingVelocity;
        private bool wasGrounded;
        private int displayedShotCount, knifeAttackSequence;
        readonly HashSet<int> locallyPresentedShots=new HashSet<int>();
        readonly Dictionary<int,byte> unconfirmedShots=new Dictionary<int,byte>();
        readonly List<int> shotScratch=new List<int>();
        int nextPredictedShot;
        byte predictedShotWeapon=255;
        private int lastAudioWeapon=-1, lastReloadTick;
        private float stepDistance;
        private Vector3 audioPosition;
        private bool hasAudioPosition;
        private GameObject visual;
        private Animation characterAnimation;
        private Transform bodyPivot;
        private float collapseStarted=-1f;
        private string activeClip;
        private Transform upperBody;
        private int lastKillTick=-10000, killChain;
        public NetworkVariable<FixedString64Bytes> Callsign = new NetworkVariable<FixedString64Bytes>(
            default,NetworkVariableReadPermission.Everyone,NetworkVariableWritePermission.Owner);
        public string DisplayCallsign => HasAdminName.Value?AdminName.Value.ToString():Callsign.Value.IsEmpty?$"玩家 {ActorId+1}":Callsign.Value.ToString();
        private readonly ViewWeapon[] viewWeapons=new ViewWeapon[Weapons.Count];
        private int shownWeapon=-1, heldWeapon=-1;
        private Transform rightHand,leftHand,worldItem;
        private float viewLift, sideKick, attackUntil;
        int contactTick, serverAimTicks;
        float boltUntil;
        byte contactWeapon;
        float recoilSideSign=1f;
        public float SightProgress => sightBlend;
        public NetworkVariable<byte> Team = new NetworkVariable<byte>(0);
        public bool IsCt => Team.Value==0;
        public bool IsTeammate(NetworkFpsActor other) => other!=null &&
            (NetworkRound.Instance==null || !NetworkRound.Instance.FreeForAll) && Team.Value==other.Team.Value;
        private const float ViewModelFov=58f;
        private float sightBlend, shotBloom, hudBloom;
        private int lastShotTick;
        public bool ScopedView { get; private set; }
        public bool IronSightView { get; private set; }
        private float simulationSpeed;
        private Vector2 movementIntent;
        public float ReticleSpread { get; private set; }
        public float HitMarkerUntil { get; private set; }
        public bool HeadHit { get; private set; }
        public float DamageFlashUntil { get; private set; }
        public string LastAttackerName { get; private set; }
        private bool viewReady,wasAliveForInput;
        private float eyeHeight, stridePhase, weaponMotion, recoil, wallRetraction, remoteShotUntil;

        private sealed class ViewWeapon
        {
            public GameObject Model;
            public Transform SupportPalm, TriggerPalm;
            public Vector3 SupportRest, TriggerRest;
            public Quaternion ActionRotation;
            public Vector3 BoltAxis;
            public Vector3 HipPosition;
            public Vector3 AimPosition;
            public Vector3 RearSight;
            public Quaternion HipRotation;
            public Quaternion AimRotation;
            public bool HasIronSights;
            public Bounds Bounds;
            public Animation Motion;
            public Transform Action,Magazine;
            public Vector3 ActionRest,MagazineRest;
            public Vector3 ActionDirection,MagazineDirection;
        }
        private int lastSnapshotTick;
        private static readonly List<NetworkFpsActor> all = new List<NetworkFpsActor>(8);
        public static IReadOnlyList<NetworkFpsActor> All => all;

        void CreateCharacter()
        {
            bodyPivot=new GameObject("CharacterPose").transform;
            bodyPivot.SetParent(transform,false);
            string model=DeveloperModel.Value.IsEmpty?(IsCt?"Models/Loadout/ct-sas":"Models/Loadout/t-phoenix"):
                DeveloperModel.Value.ToString();
            var imported=RuntimeModels.IsId(model)?RuntimeModels.Prefab(model):Resources.Load<GameObject>(model);
            RequestCustomModel(model);
            if(imported!=null)
            {
                visual=Instantiate(imported,bodyPivot);visual.SetActive(true);
                visual.name=IsCt?"SAS":"Phoenix";
                visual.transform.localPosition=Vector3.zero;
                visual.transform.localScale=Vector3.one*.88f;
                foreach(var bone in visual.GetComponentsInChildren<Transform>(true))
                    {
                        if(bone.name=="hand_R")rightHand=bone;
                        if(bone.name=="hand_L")leftHand=bone;
                        if(bone.name=="spine_1")upperBody=bone;
                    }
                characterAnimation=visual.GetComponentInChildren<Animation>();
                if(characterAnimation!=null)
                {
                    characterAnimation.playAutomatically=false;
                    if(IsLocalPlayer)characterAnimation.cullingType=AnimationCullingType.AlwaysAnimate;
                    characterAnimation.wrapMode=WrapMode.Loop;
                    foreach(AnimationState clip in characterAnimation)
                        clip.wrapMode=clip.name.EndsWith("_shoot")||clip.name.EndsWith("_reload")||
                            clip.name.EndsWith("_jump")?WrapMode.ClampForever:WrapMode.Loop;
                    // Retain source clips, but do not play their additive transform tracks at runtime.
                    // Third-person recoil is a bounded post-animation rotation instead.
                    characterAnimation.Play("rifle_idle");
                }
                foreach(var collider in visual.GetComponentsInChildren<Collider>()) Destroy(collider);
            }
            else
            {
                visual=GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name="FallbackCharacter";visual.transform.SetParent(bodyPivot,false);
                visual.transform.localScale=new Vector3(.58f,.85f,.58f);
                visual.transform.localPosition=new Vector3(0,.85f,0);
                Destroy(visual.GetComponent<Collider>());
            }
        }
        public override void OnNetworkSpawn()
        {
            if(IsServer && pendingBot){Bot.Value=true;BotDifficulty.Value=pendingDifficulty;HasAdminName.Value=true;AdminName.Value=new FixedString64Bytes(pendingName);}
            all.Add(this);
            if(IsServer)StartCoroutine(AnnouncePlayerJoin());
            if(IsLocalPlayer)
            {
                string label=PlayerPrefs.GetString("lobbyPlayerNameV2","").Trim()
                    .Replace("<","").Replace(">","").Replace("\n","").Replace("\r","");
                // Cap UTF-8 payload conservatively, including non-BMP characters.
                if(label.Length>16)label=label.Substring(0,16);
                if(label.Length>0 && char.IsHighSurrogate(label[label.Length-1]))label=label.Substring(0,label.Length-1);
                Callsign.Value=new FixedString64Bytes(label);
            }
            if(IsServer)
            {
                int ct=0,t=0;
                foreach(var actor in all)
                    if(actor!=this && actor.IsSpawned){if(actor.IsCt)ct++;else t++;}
                Team.Value=(byte)(ct<=t?0:1);
            }
            Team.OnValueChanged+=TeamChanged;
            InitializeDeveloper();
            CreateCharacter();
            if(IsServer)
            {
                SpawnPoint sp=SelectSpawn();
                State=PlayerState.Spawn(sp,IsBot?BotPrimary():IsLocalPlayer?GameSettings.PrimaryWeapon:RejoinState.PrimaryFor(OwnerClientId));
                if(!IsBot && RejoinState.TryResume(OwnerClientId,out var previous)) State=previous;
                var loadout=State;NetworkRound.Instance?.ApplyLoadout(ref loadout);State=loadout;
                if(NetworkRound.Instance!=null && NetworkRound.Instance.Demolition && NetworkRound.Instance.Phase.Value==1)
                {var waiting=State;waiting.hp=0;waiting.respawnAt=int.MaxValue;State=waiting;}
                predicted=State;
                if(IsLocalPlayer) {localYaw=State.yaw;localPitch=State.pitch;}
            }
            if(!IsLocalPlayer)ConfigureBodyShadows(visual,false);
            if(IsLocalPlayer)
            {
                if(!IsServer)
                {
                    var spawn=WorldFactory.Instance.Arena.spawns[(int)(ActorId%8)];
                    predicted=PlayerState.Spawn(spawn,GameSettings.PrimaryWeapon);
                    localYaw=predicted.yaw;
                }
                ConfigureBodyShadows(visual,true);
                var cameraObject=new GameObject("FPSCamera");
                cameraObject.transform.SetParent(transform,false);
                cameraObject.tag="MainCamera";
                viewCam=cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<AudioListener>();
                viewCam.fieldOfView=76f;viewCam.nearClipPlane=.035f;viewCam.farClipPlane=180f;
                viewCam.allowHDR=true;viewCam.allowMSAA=true;
                var urpCam=cameraObject.GetComponent<UniversalAdditionalCameraData>();
                if(urpCam==null)urpCam=cameraObject.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing=true;
                cameraObject.AddComponent<AtmosphericScattering>();
                var weaponView=new GameObject("ViewModelCamera");
                weaponView.transform.SetParent(cameraObject.transform,false);
                weaponCam=weaponView.AddComponent<Camera>();
                weaponCam.fieldOfView=ViewModelFov;
                weaponCam.nearClipPlane=.015f;
                weaponCam.farClipPlane=4f;
                weaponCam.useOcclusionCulling=false;
                weaponCam.cullingMask=1<<ViewModelLayer;
                weaponCam.allowHDR=true;
                weaponCam.allowMSAA=true;
                var weaponData=weaponCam.GetUniversalAdditionalCameraData();
                weaponData.renderType=CameraRenderType.Overlay;
                weaponData.renderPostProcessing=false;
                weaponData.renderShadows=false;
                weaponData.requiresDepthOption=CameraOverrideOption.Off;
                weaponData.requiresColorOption=CameraOverrideOption.Off;
                viewCam.cullingMask&=~(1<<ViewModelLayer);
                urpCam.cameraStack.Add(weaponCam);

                var menuCamera=GameObject.Find("MenuCamera");
                if(menuCamera!=null)menuCamera.SetActive(false);
                viewReady=false;
                MobileInput.Activate(predicted.primary);
            }
        }
        public override void OnNetworkDespawn()
        {
            if(IsServer && !IsBot && (State.hp>0 || State.respawnAt>0))RejoinState.Save(OwnerClientId,State);
            Team.OnValueChanged-=TeamChanged;
            DisposeVehicle();
            DisposeDeveloper();
            if(IsLocalPlayer)RefreshWeaponModels();
            all.Remove(this);
            if(IsLocalPlayer)
            {
                MobileInput.Deactivate();
                var menuCamera=GameObject.Find("MenuCamera");
                if(menuCamera!=null)menuCamera.SetActive(true);
            }
        }
        void Update()
        {
            RestoreUpperPose();
            if(!IsSpawned || WorldFactory.Instance==null || WorldFactory.Instance.Arena==null) return;
            UpdateVehiclePresentation();
            if(IsLocalPlayer)
            {
                if(viewCam==null) return;
                PlayerState current=IsServer?State:predicted;
                bool alive=current.hp>0;
                if(alive && !wasAliveForInput)
                {
                    movementIntent=Vector2.zero;
                    simulationSpeed=0f;
                    MobileInput.Activate(current.primary);
                }
                wasAliveForInput=alive;
                Vector2 look=MobileInput.GetLook();
                bool aim=alive && !IsDriving && MobileInput.Aiming && !Weapons.Get(current.weapon).Melee;
                float baseFov=GameSettings.FieldOfView;
                float visibleScale=Mathf.Tan(viewCam.fieldOfView*.5f*Mathf.Deg2Rad)/
                    Mathf.Tan(baseFov*.5f*Mathf.Deg2Rad);
                float factor=Mathf.Lerp(1f,Mathf.Clamp(visibleScale/.78f,.35f,1f)*GameSettings.Scope,
                    Mathf.SmoothStep(0f,1f,sightBlend));
                localYaw=IsDriving?current.yaw:Mathf.Repeat(localYaw+look.x*factor+Mathf.PI,2*Mathf.PI)-Mathf.PI;
                float pitchDelta=look.y*factor;
                // Manual downward input spends the remaining kick first, so releasing
                // the trigger cannot pull an already compensated sight below the aim.
                float compensation=Mathf.Min(Mathf.Max(0f,pitchDelta),viewLift*Mathf.Deg2Rad);
                viewLift=Mathf.Max(0f,viewLift-compensation*Mathf.Rad2Deg);
                localPitch=Mathf.Clamp(localPitch+pitchDelta-compensation,-1.49f,1.49f);
                ApplyDeveloperAim(current,aim);
                UpdateLocalPresentation(current,aim,look);
            }
            else
            {
                UpdateRemotePresentation(IsServer?hitHistory:remoteSamples);
            }
        }

        void UpdateLocalPresentation(PlayerState current,bool aim,Vector2 look)
        {
            float dt=Time.deltaTime;
            float bodyBlend=1f-Mathf.Exp(-25f*dt);
            Vector3 previous=transform.position;
            float desiredEye=current.hp==0?.48f:Rulebook.EyeHeight(current.crouch);
            bool snap=!viewReady||(previous-current.pos).sqrMagnitude>4f;
            transform.position=snap?current.pos:Vector3.Lerp(previous,current.pos,bodyBlend);
            eyeHeight=snap?desiredEye:Mathf.Lerp(eyeHeight,desiredEye,bodyBlend);
            viewReady=true;
            transform.rotation=Quaternion.Euler(0,localYaw*Mathf.Rad2Deg,0);
            viewCam.transform.localPosition=new Vector3(0,eyeHeight,0);
            var spec=Weapons.Get(current.weapon);
            MobileInput.ShowWeapon(current.weapon,current.primary);
            float settle=1f-Mathf.Exp(-dt*(spec.Kind==WeaponClass.Sniper?6f:9f));
            viewLift=Mathf.Lerp(viewLift,0f,settle);
            sideKick=Mathf.Lerp(sideKick,0f,settle);
            viewCam.transform.localRotation=Quaternion.Euler(Mathf.Clamp(localPitch*Mathf.Rad2Deg-viewLift,-85.4f,85.4f),sideKick,0);
            float baseFov=GameSettings.FieldOfView;
            float scopedFov=spec.Kind==WeaponClass.Sniper?spec.AimFov:
                Mathf.Min(spec.AimFov,baseFov*.90f);
            PlayMovementAudio(current,transform.position,true);
            float boltPhase=spec.Kind==WeaponClass.Sniper && boltUntil>Time.time
                ?Mathf.Clamp01(1f-(boltUntil-Time.time)/spec.CycleSeconds):0f;
            bool cycling=boltPhase>0f && boltPhase<.75f;
            bool aiming=!cycling && aim && current.hp>0 && current.reloadUntil<=current.tick && current.equipUntil<=current.tick;
            sightBlend=Mathf.MoveTowards(sightBlend,aiming?1f:0f,dt*Rulebook.TickRate/(aiming?spec.AimTicks:Mathf.Max(3f,spec.AimTicks*.7f)));
            float ads=spec.Melee?0f:Mathf.SmoothStep(0f,1f,sightBlend);
            viewCam.fieldOfView=Mathf.Lerp(baseFov,scopedFov,ads);

            Vector3 movement=snap?Vector3.zero:transform.position-previous;
            float speed=new Vector2(movement.x,movement.z).magnitude/Mathf.Max(.001f,dt);
            movement.y=0f;
            PoseCharacter(current,movement,speed);
            weaponMotion=Mathf.Lerp(weaponMotion,current.grounded?Mathf.Clamp01(speed/5f):0f,bodyBlend);
            stridePhase=Mathf.Repeat(stridePhase+dt*Mathf.Lerp(4f,11f,weaponMotion),2f*Mathf.PI);
            recoil*=Mathf.Exp(-dt*14f);
            if(shownWeapon!=current.weapon)
            {
                if(shownWeapon>=0 && viewWeapons[shownWeapon]!=null) viewWeapons[shownWeapon].Model.SetActive(false);
                shownWeapon=current.weapon;
                if(viewWeapons[shownWeapon]==null)viewWeapons[shownWeapon]=CreateFirstPersonModel(spec,viewCam.transform);
                switchWeight=1f;
                knifeAttackSequence=0;
                boltUntil=0f;boltPhase=0f;attackUntil=0f;recoil=0f;sideKick=0f;viewLift=0f;
                hudBloom=0f;
                sightBlend=0f;
                ads=0f;
                viewCam.fieldOfView=baseFov;
                var equipped=viewWeapons[shownWeapon];
                if(equipped!=null && current.hp>0)
                {
                    equipped.Model.SetActive(true);
                    if(spec.Melee)PlayKnifeClip(equipped.Motion,"butterfly_draw",.04f);
                }
            }
            var active=viewWeapons[shownWeapon];
            ScopedView=spec.Kind==WeaponClass.Sniper && ads>.82f;
            IronSightView=false;
            weaponCam.enabled=!ScopedView&&!IsDriving;
            hudBloom=Mathf.MoveTowards(hudBloom,0f,dt*BloomRecoveryPerSecond);
            float cone=SpreadAngle(spec,current,sightBlend,simulationSpeed,hudBloom);
            ReticleSpread=Mathf.Tan(cone*Mathf.Deg2Rad)/
                Mathf.Tan(viewCam.fieldOfView*.5f*Mathf.Deg2Rad);
            if(active==null)return;
            Vector2 swayTarget=Vector2.ClampMagnitude(look/Mathf.Max(.008f,dt),8f)*(1f-.82f*ads);
            weaponSway=Vector2.SmoothDamp(weaponSway,swayTarget,ref swayVelocity,.09f,18f,dt);
            if(!snap && current.grounded && !wasGrounded) landing=-.043f;
            wasGrounded=current.grounded;
            landing=Mathf.SmoothDamp(landing,0,ref landingVelocity,.13f,1f,dt);
            switchWeight=Mathf.MoveTowards(switchWeight,0,dt*(spec.Melee?1f/KnifeMotion.For(spec.Model).DrawSeconds:5.5f));
            float equipDip=Mathf.SmoothStep(0f,1f,switchWeight);
            Vector3 bob=new Vector3(Mathf.Sin(stridePhase),Mathf.Cos(2f*stridePhase),0)*
                (.016f*weaponMotion*(1f-ads));
            float reloadPhase=current.reloadUntil>current.tick && spec.ReloadTicks>0
                ?1f-(current.reloadUntil-current.tick)/(float)spec.ReloadTicks:0f;
            float lower=ActionEnvelope(reloadPhase,.22f,.72f);
            float boltKick=Mathf.SmoothStep(0f,1f,recoil);
            AnimateWeaponHands(active,spec,reloadPhase,boltPhase,boltKick);

            float viewScale=Mathf.Lerp(1f,spec.Kind==WeaponClass.Rifle?.72f:1f,ads);
            active.Model.transform.localScale=Vector3.one*viewScale;
            Vector3 scaledAim=active.AimPosition+active.AimRotation*active.RearSight*(1f-viewScale);
            Vector3 pose=Vector3.Lerp(active.HipPosition,scaledAim,ads)+bob;
            float sightSway=1f-ads;
            float dip=spec.Melee?0f:equipDip;
            pose+=new Vector3(-weaponSway.x*.002f*sightSway,landing*sightSway-.15f*dip-.105f*lower,
                -spec.Kick*recoil*Mathf.Lerp(1f,.38f,ads));
            var angles=new Vector3(-spec.Lift*recoil*(1f-.80f*ads)+20f*lower+20f*dip-weaponSway.y*.82f*sightSway,
                -weaponSway.x*.6f*sightSway,-movementIntent.x*weaponMotion*3f*sightSway-15f*lower);
            if(spec.Melee)
            {
                var motion=KnifeMotion.For(spec.Model);
                float progress=Mathf.Clamp01(1f-(attackUntil-Time.time)/spec.CycleSeconds);
                float contact=spec.ContactTicks/(float)spec.FireTicks;
                float drawWeight=equipDip;
                if(attackUntil>Time.time)
                    drawWeight*=1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,contact,progress));
                motion.Sample(progress,contact,(knifeAttackSequence&1)==0,drawWeight,out var offset,out var wrist);
                pose+=offset;
                angles+=wrist;
            }
            var actionRotation=Quaternion.Euler(angles);
            actionRotation*=Quaternion.Slerp(active.HipRotation,active.AimRotation,ads);
            Bounds scaledBounds=new Bounds(active.Bounds.center*viewScale,active.Bounds.size*viewScale);
            Bounds bounds=RotatedBounds(scaledBounds,actionRotation);
            float clearance=WeaponClearance(bounds,pose);
            float compression=Mathf.InverseLerp(.015f,Mathf.Max(.19f,pose.z+bounds.max.z)*.70f,clearance);
            wallRetraction=Mathf.Lerp(wallRetraction,clearance,1f-Mathf.Exp(-(clearance>wallRetraction?48f:16f)*dt));
            wallWeight=Mathf.Lerp(wallWeight,compression,1f-Mathf.Exp(-(compression>wallWeight?37f:14f)*dt));
            var finalRotation=Quaternion.Euler(-62f*wallWeight,20f*wallWeight,-11f*wallWeight)*actionRotation;
            Bounds finalBounds=RotatedBounds(scaledBounds,finalRotation);
            const float hipNear=.015f;
            float minDepth=hipNear+.026f-finalBounds.min.z;
            if(active.HasIronSights)
            {
                // The stock can pass behind the camera in ADS. Keep the rear sight in front.
                float closeAim=ads*(1f-Mathf.SmoothStep(0f,1f,Mathf.Clamp01(wallWeight*5f)));
                minDepth=Mathf.Lerp(minDepth,scaledAim.z-.085f,closeAim);
            }
            float travel=Mathf.Max(0f,pose.z-minDepth);
            Vector3 finalPose=pose+new Vector3(.055f*wallWeight,-.07f*wallWeight,0)
                -Vector3.forward*Mathf.Min(wallRetraction,travel);
            finalPose.z=Mathf.Max(finalPose.z,minDepth);
            active.Model.transform.SetLocalPositionAndRotation(finalPose,finalRotation);
            // Trim the stock on the weapon overlay only. Follow the sight through recoil.
            float rifleAim=active.HasIronSights && spec.Kind==WeaponClass.Rifle
                ? ads*(1f-wallWeight)*(1f-equipDip)*(1f-lower) : 0f;
            float rearDepth=(finalPose+finalRotation*(active.RearSight*viewScale)).z;
            weaponCam.nearClipPlane=Mathf.Lerp(hipNear,Mathf.Max(hipNear,rearDepth-.008f),rifleAim);
            IronSightView=active.HasIronSights && ads>.97f && wallWeight<.065f;
            bool alive=current.hp>0;
            if(active.Model.activeSelf!=(alive&&!IsDriving))active.Model.SetActive(alive&&!IsDriving);
        }

        void PlayMovementAudio(PlayerState state,Vector3 position,bool local)
        {
            if(IsDriving || state.hp==0 || NetworkRound.Instance==null || NetworkRound.Instance.Phase.Value!=1)
            {
                hasAudioPosition=false;
                return;
            }
            if(lastAudioWeapon>=0 && state.weapon!=lastAudioWeapon)
                CombatAudio.Play(CombatAudio.Cue.Equip,position,local,state.weapon);
            lastAudioWeapon=state.weapon;
            if(state.reloadUntil>state.tick && state.reloadUntil!=lastReloadTick)
            {
                lastReloadTick=state.reloadUntil;
                CombatAudio.Play(CombatAudio.Cue.Reload,position,local);
            }
            if(state.reloadUntil==0)lastReloadTick=0;

            Vector3 movement=position-audioPosition;
            movement.y=0;
            audioPosition=position;
            if(!hasAudioPosition || movement.sqrMagnitude>2f || !state.grounded)
            {
                hasAudioPosition=true;
                stepDistance=0;
                return;
            }
            stepDistance+=movement.magnitude;
            float stride=state.crouch?1.08f:1.55f;
            if(stepDistance>=stride)
            {
                stepDistance-=stride;
                CombatAudio.Play(CombatAudio.Cue.Step,position,local,WorldFactory.Instance.Index);
                if(GameSettings.Quality>=3 && WorldFactory.Instance.Index==2 && Mathf.Abs(position.y)<.12f)
                    ShotVfx.SandStep(position,movement.normalized,state.crouch);
            }
        }

        static float ActionEnvelope(float progress,float peak,float release)
        {
            float enter=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(0f,peak,progress));
            float exit=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(release,1f,progress));
            return enter*(1f-exit);
        }

        static void PlayKnifeClip(Animation motion,string clip,float blend,float duration=0f)
        {
            if(motion==null || !motion.gameObject.activeInHierarchy || motion.GetClip(clip)==null)return;
            motion[clip].speed=duration>0f?motion[clip].length/duration:1f;
            motion.CrossFade(clip,blend,PlayMode.StopSameLayer);
            motion.CrossFadeQueued("butterfly_idle",.10f,QueueMode.CompleteOthers,PlayMode.StopSameLayer);
        }

        static Bounds RotatedBounds(Bounds bounds,Quaternion rotation)
        {
            var result=new Bounds(rotation*bounds.center,Vector3.zero);
            for(int i=0;i<8;i++)
            {
                var point=new Vector3((i&1)==0?bounds.min.x:bounds.max.x,
                    (i&2)==0?bounds.min.y:bounds.max.y,(i&4)==0?bounds.min.z:bounds.max.z);
                result.Encapsulate(rotation*point);
            }
            return result;
        }

        float WeaponClearance(Bounds bounds,Vector3 pose)
        {
            // Check the muzzle-side bounds against the same map solids used by movement.
            Vector3 from=viewCam.transform.position;
            float end=pose.z+bounds.max.z+.025f;
            float retraction=0f;
            for(int sample=0;sample<5;sample++)
            {
                float x=sample==0?bounds.center.x:(sample%2==0?bounds.max.x:bounds.min.x);
                float y=sample==0?bounds.center.y:(sample<=2?bounds.min.y:bounds.max.y);
                Vector3 ray=viewCam.transform.TransformVector(new Vector3(pose.x+x,pose.y+y,end));
                float length=ray.magnitude;
                if(length<.001f)continue;
                float clear=Movement.WorldRay(WorldFactory.Instance.Arena,from,ray/length,length);
                retraction=Mathf.Max(retraction,end*(1f-clear/length));
            }
            return retraction;
        }

        void UpdateRemotePresentation(List<Sample> samples)
        {
            if(samples.Count==0)return;
            float time=Time.time-Rulebook.ViewDelay;
            Sample b=samples[samples.Count-1],a=samples.Count>1?samples[samples.Count-2]:b;
            for(int i=0;i<samples.Count-1;i++)
                if(samples[i+1].received>=time){a=samples[i];b=samples[i+1];break;}
            float span=b.received-a.received;
            float t=span<.0001f?1f:Mathf.Clamp01((time-a.received)/span);
            transform.position=Vector3.Lerp(a.state.pos,b.state.pos,t);
            transform.rotation=Quaternion.Euler(0,Mathf.LerpAngle(a.state.yaw*Mathf.Rad2Deg,b.state.yaw*Mathf.Rad2Deg,t),0);
            if(a.state.hp==0 && b.state.hp>0)transform.position=b.state.pos;
            PlayMovementAudio(b.state,transform.position,false);

            Vector3 movement=b.state.pos-a.state.pos;
            movement.y=0;
            float speed=span>.0001f?movement.magnitude/span:0;
            PoseCharacter(b.state,movement,speed);
        }

        void ConfigureBodyShadows(GameObject model,bool shadowsOnly)
        {
            foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))
                renderer.shadowCastingMode=shadowsOnly
                    ?UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly
                    :UnityEngine.Rendering.ShadowCastingMode.On;
        }

        void PoseCharacter(PlayerState state,Vector3 movement,float speed)
        {
            var spec=Weapons.Get(state.weapon);
            string stance=spec.Melee?"knife":spec.Kind==WeaponClass.Pistol?"pistol":"rifle";
            if(heldWeapon!=state.weapon)AttachWorldItem(spec,state.weapon);
            if(worldItem!=null)worldItem.gameObject.SetActive(!IsDriving);
            if(state.hp==0)
            {
                if(collapseStarted<0f)
                {
                    collapseStarted=Time.time;
                    string crouch=stance+"_crouchIdle";
                    if(characterAnimation!=null && characterAnimation.GetClip(crouch)!=null)
                        characterAnimation.CrossFade(crouch,.16f);
                    activeClip=null;
                }
                float fall=Mathf.SmoothStep(0f,1f,(Time.time-collapseStarted)/.58f);
                float side=IsCt?1f:-1f;
                bodyPivot.localRotation=Quaternion.Euler(-12f*fall,0f,side*82f*fall);
                bodyPivot.localPosition=new Vector3(0f,.18f*fall,0f);
                if(fall>=1f && characterAnimation!=null)characterAnimation.enabled=false;
                return;
            }
            if(collapseStarted>=0f)
            {
                collapseStarted=-1f;
                if(characterAnimation!=null)characterAnimation.enabled=true;
                bodyPivot.SetLocalPositionAndRotation(Vector3.zero,Quaternion.identity);
            }
            if(characterAnimation==null)return;
            if(IsDriving){speed=0f;movement=Vector3.zero;}
            string action=state.reloadUntil>state.tick&& !spec.Melee?"reload":
                spec.Melee && Time.time<remoteShotUntil?"shoot":
                !state.grounded?"jump":state.crouch?(speed>.6f?"crouchMove":"crouchIdle"):
                speed>.6f?RunDirection(movement):"idle";
            string clip=stance+"_"+action;
            if(activeClip==clip || characterAnimation.GetClip(clip)==null)return;
            characterAnimation.CrossFade(clip,.10f);
            activeClip=clip;
        }

        string RunDirection(Vector3 movement)
        {
            var local=transform.InverseTransformDirection(movement);
            return Mathf.Abs(local.z)>=Mathf.Abs(local.x)?(local.z>=0?"run_n":"run_s"):
                (local.x>=0?"run_e":"run_w");
        }

        void AttachWorldItem(WeaponSpec spec,int id)
        {
            heldWeapon=id;
            if(worldItem!=null){worldItem.gameObject.SetActive(false);Destroy(worldItem.gameObject);}
            if(rightHand==null)rightHand=bodyPivot;
            if(rightHand==null)return;
            var prefab=WeaponPrefab(spec);
            if(prefab==null)return;
            var holder=new GameObject("Held_"+spec.Model);
            worldItem=holder.transform;
            worldItem.SetParent(rightHand,false);
            worldItem.localRotation=Quaternion.identity;
            if(rightHand==bodyPivot)worldItem.localPosition=new Vector3(.25f,1.05f,.28f);
            worldItem.localScale=Vector3.one*1.11f;
            var item=Instantiate(prefab,worldItem,false);
            item.SetActive(true);FitCustomWeapon(item);
            foreach(var animation in item.GetComponentsInChildren<Animation>(true))
            {
                animation.playAutomatically=false;
                animation.Stop();
                animation.enabled=false;
            }
            if(spec.Melee)CenterItemOnGrip(item,worldItem,true);
            else if(WeaponModel.Value.IsEmpty && rightHand!=bodyPivot)AlignWorldFirearm(item,spec);
            ConfigureBodyShadows(item,IsLocalPlayer);
            var motion=item.GetComponentInChildren<Animation>();
            if(motion!=null)motion.playAutomatically=false;
        }

        static void CenterItemOnGrip(GameObject model,Transform holder,bool blade)
        {
            if(blade)model.transform.localRotation=Quaternion.Euler(90,0,0);
            foreach(var bone in model.GetComponentsInChildren<Transform>(true))
                if(bone.name=="ag1_hand_r")
                {
                    model.transform.localPosition-=holder.InverseTransformPoint(bone.position);
                    break;
                }
        }

        ViewWeapon CreateFirstPersonModel(WeaponSpec spec,Transform parent)
        {
            var prefab=WeaponPrefab(spec);
            if(prefab==null)return null;
            var holder=new GameObject("FirstPerson_"+spec.Model);
            holder.transform.SetParent(parent,false);
            holder.layer=ViewModelLayer;
            var model=Instantiate(prefab,holder.transform,false);
            model.SetActive(true);
            if(!spec.Melee)
                foreach(var animation in model.GetComponentsInChildren<Animation>(true))
                {
                    animation.playAutomatically=false;
                    animation.Stop();
                    animation.enabled=false;
                }
            float modelScale=spec.Kind switch
            {
                WeaponClass.Pistol=>.82f,
                WeaponClass.Sniper=>.64f,
                WeaponClass.Rifle=>.78f,
                _=>.88f
            };
            model.transform.localScale=Vector3.one*modelScale;
            FitCustomWeapon(model);
            // The supplied firearm GLBs normalize their barrel to -Z. The view camera looks along +Z.
            if(!spec.Melee)model.transform.localRotation=Quaternion.Euler(0f,180f,0f)*model.transform.localRotation;
            CenterItemOnGrip(model,holder.transform,spec.Melee);
            Transform action=null,magazine=null;
            foreach(var child in model.GetComponentsInChildren<Transform>(true))
            {
                child.gameObject.layer=ViewModelLayer;
                if(spec.Melee)continue;
                if(child.name=="bolt"||child.name=="slide"||child.name=="bolt_action")action=child;
                if(child.name=="clip")magazine=child;
            }
            var bounds=new Bounds(Vector3.zero,Vector3.zero);
            var renderers=model.GetComponentsInChildren<Renderer>();
            foreach(var renderer in renderers)
            {
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                Bounds local=renderer.localBounds;
                if(renderer is SkinnedMeshRenderer skin)
                {
                    var baked=new Mesh();
                    skin.BakeMesh(baked);
                    local=baked.bounds;
                    Destroy(baked);
                }
                for(int corner=0;corner<8;corner++)
                {
                    var p=new Vector3((corner&1)==0?local.min.x:local.max.x,
                        (corner&2)==0?local.min.y:local.max.y,(corner&4)==0?local.min.z:local.max.z);
                    bounds.Encapsulate(parent.InverseTransformPoint(renderer.transform.TransformPoint(p)));
                }
            }
            var motion=model.GetComponentInChildren<Animation>();
            if(motion!=null)
            {
                motion.playAutomatically=false;
                foreach(AnimationState clip in motion)clip.wrapMode=WrapMode.Once;
                if(motion.GetClip("butterfly_idle")!=null)motion["butterfly_idle"].wrapMode=WrapMode.Loop;
            }
            float depth=spec.Melee?Mathf.Max(.36f,.12f-bounds.min.z):
                Mathf.Max(.49f,.30f-bounds.min.z);
            bool pistol=spec.Kind==WeaponClass.Pistol;
            var hip=new Vector3(pistol?.19f:.26f,pistol?-.21f:-.24f,depth);
            var hipRotation=spec.Melee?Quaternion.identity:Quaternion.Euler(-4f,pistol?-6f:-12f,-5f);
            var aim=new Vector3(-bounds.center.x,-(bounds.max.y+.008f),depth+.06f);
            var aimRotation=Quaternion.identity;
            Vector3 rear=Vector3.zero,front=Vector3.zero;
            bool hasIronSights=WeaponModel.Value.IsEmpty && FindIronSights(spec.Model,out rear,out front) && renderers.Length>0;
            if(hasIronSights)
            {
                // Anchors were sampled in glTF vertex space, BEFORE inverse-bind skinning.
                // Apply the same bind matrix and bone transform as the sight geometry.
                rear=SkinnedSightPoint(renderers[0],holder.transform,rear);
                front=SkinnedSightPoint(renderers[0],holder.transform,front);
                aimRotation=Quaternion.FromToRotation(front-rear,Vector3.forward);
                Vector3 sight=aimRotation*rear;
                // Place the rear sight at eye relief independently of stock length.
                float eyeRelief=pistol?.27f:spec.Model=="ak47-vulcan"?.14f:.12f;
                float aimDepth=eyeRelief-sight.z;
                aim=new Vector3(-sight.x,-sight.y,aimDepth);
            }

            holder.SetActive(false);
            var view=new ViewWeapon {
                Model=holder,HipPosition=hip,AimPosition=aim,HipRotation=hipRotation,AimRotation=aimRotation,
                HasIronSights=hasIronSights,RearSight=rear,Bounds=bounds,Motion=motion,
                Action=action,Magazine=magazine,
                ActionRotation=action==null?Quaternion.identity:action.localRotation,
                BoltAxis=action==null?Vector3.forward:action.parent.InverseTransformDirection(holder.transform.forward),
                ActionRest=action==null?Vector3.zero:action.localPosition,
                MagazineRest=magazine==null?Vector3.zero:magazine.localPosition,
                ActionDirection=action==null?Vector3.zero:action.parent.InverseTransformVector(-holder.transform.forward),
                MagazineDirection=magazine==null?Vector3.zero:magazine.parent.InverseTransformVector(-holder.transform.up)
            };
            AttachViewGloves(view,spec,modelScale);
            return view;
        }
        static Vector3 SkinnedSightPoint(Renderer renderer,Transform holder,Vector3 gltfPoint)
        {
            Vector3 imported=new Vector3(-gltfPoint.x,gltfPoint.y,gltfPoint.z);
            if(renderer is SkinnedMeshRenderer skin && skin.sharedMesh!=null)
            {
                var bones=skin.bones;
                var binds=skin.sharedMesh.bindposes;
                for(int i=0;i<bones.Length && i<binds.Length;i++)
                    if(bones[i]!=null && bones[i].name=="weapon_offset")
                        return holder.InverseTransformPoint(bones[i].TransformPoint(binds[i].MultiplyPoint3x4(imported)));
            }
            return holder.InverseTransformPoint(renderer.transform.TransformPoint(imported));
        }

        static bool FindIronSights(string model,out Vector3 rear,out Vector3 front)
        {
            // Sight line clears the rear notch and front post; it must not run through receiver metal.
            switch(model)
            {
                case "ak47-vulcan":
                    rear=new Vector3(0f,.1125f,.235f);
                    front=new Vector3(0f,.114f,.620f);
                    return true;
                case "m4a1-printstream":
                    rear=new Vector3(0f,.205f,.029f);
                    front=new Vector3(0f,.197f,.452f);
                    return true;
                case "deagle-printstream":
                    rear=new Vector3(.001f,.115f,-.020f);
                    front=new Vector3(.001f,.1145f,.215f);
                    return true;
                default:
                    rear=front=Vector3.zero;
                    return false;
            }
        }

        void FixedUpdate()
        {
            if(!IsSpawned || WorldFactory.Instance==null || WorldFactory.Instance.Arena==null) return;
            ValidateVehicle();
            bool active=NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value==1 && !NetworkRound.Instance.BombIntermission;
            if(IsServer && active && IsBot && State.hp>0)serverInputs.Add(BuildBotInput());
            if(IsLocalPlayer && active && (IsServer?State:predicted).hp>0)
            {
                PlayerInput input=MobileInput.GetMovement(++nextSequence,Mathf.Repeat(localYaw+sideKick*Mathf.Deg2Rad+Mathf.PI,2f*Mathf.PI)-Mathf.PI,Mathf.Clamp(localPitch-viewLift*Mathf.Deg2Rad,-1.49f,1.49f));
                if(!input.IsValid()) return;
                // Shape the input before both prediction and transmission.
                Vector2 target=Vector2.ClampMagnitude(new Vector2(input.strafe,input.forward),1f);
                var handling=Weapons.Get((IsServer?State:predicted).weapon);
                float rate=target.sqrMagnitude<movementIntent.sqrMagnitude ||
                    Vector2.Dot(target,movementIntent)<0f ? 16f : 7.5f*handling.Mobility;
                movementIntent=Vector2.MoveTowards(movementIntent,target,rate/Rulebook.TickRate);
                input.strafe=movementIntent.x;
                input.forward=movementIntent.y;
                if(IsServer) { serverInputs.Add(input); }
                else
                {
                    if(pending.Count>120) pending.RemoveAt(0);
                    pending.Add(input);
                    PredictLocalShot(input);
                    Vector3 beforeStep=predicted.pos;
                    StepWithDeveloper(ref predicted,input);
                    Vector3 step=predicted.pos-beforeStep;
                    simulationSpeed=new Vector2(step.x,step.z).magnitude*Rulebook.TickRate;
                    predicted.ack=input.sequence;
                    SubmitInputRpc(input);
                }
            }
            if(IsServer && active)
            {
                int tick=NetworkRound.Instance.Tick.Value;
                if(State.hp==0)
                {
                    if(!NetworkRound.Instance.Demolition && tick>=State.respawnAt) Respawn();
                }
                else
                {
                    PlayerInput input=lastInput;
                    if(serverInputs.Count>0)
                    {
                        input=serverInputs[0];serverInputs.RemoveAt(0);
                        lastInput=input;lastAcceptedSequence=input.sequence;
                        lastAppliedSequence=tick;
                    }
                    if(lastAppliedSequence!=tick)
                        input.flags=(byte)(input.flags&~(Rulebook.Trigger|Rulebook.Jump|Rulebook.Reload));
                    if(tick-lastAppliedSequence>4) input=new PlayerInput { sequence=lastAcceptedSequence,yaw=State.yaw,pitch=State.pitch };
                    if(input.sequence>0)
                    {
                        Vector3 previous=State.pos;
                        SimulateServer(input);
                        Vector3 displacement=State.pos-previous;
                        float speed=new Vector2(displacement.x,displacement.z).magnitude*Rulebook.TickRate;
                        if(IsLocalPlayer)simulationSpeed=speed;
                        ProcessWeapon(input,tick,speed);
                    }
                }
                PlayerState snapshot=State;snapshot.tick=tick;snapshot.ack=lastAcceptedSequence;State=snapshot;
                hitHistory.Add(new Sample {state=State,received=Time.time});
                if(hitHistory.Count>12) hitHistory.RemoveAt(0);
                if(tick%Rulebook.SnapshotStride==0) SnapshotRpc(State);
            }
        }
        // Properties cannot be passed by ref. Use a local state copy and assign it back after movement.
        private void SimulateServer(PlayerInput input)
        {
            PlayerState copy=State;StepWithDeveloper(ref copy,input);State=copy;
        }
        [Rpc(SendTo.Server)]
        private void SubmitInputRpc(PlayerInput input,RpcParams rpcParams=default)
        {
            if(!input.IsValid() || rpcParams.Receive.SenderClientId!=OwnerClientId || input.sequence<=lastAcceptedSequence ||
               input.sequence>lastAcceptedSequence+120 || serverInputs.Count>=12) return;
            serverInputs.Add(input);
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void SnapshotRpc(PlayerState snapshot)
        {
            if(IsServer) return;
            State=snapshot;
            if(!IsLocalPlayer)
            {
                if(snapshot.tick<=lastSnapshotTick) return;
                lastSnapshotTick=snapshot.tick;
                remoteSamples.Add(new Sample {state=snapshot,received=Time.time});
                if(remoteSamples.Count>16) remoteSamples.RemoveAt(0);
                return;
            }
            // Host acknowledges the last consumed command. Reapply only the unacknowledged commands.
            if(snapshot.ack==0 && nextSequence>0 && viewReady && predicted.hp>0 && snapshot.primary==predicted.primary && snapshot.weapon==predicted.weapon) return;
            pending.RemoveAll(p=>p.sequence<=snapshot.ack);
            shotScratch.Clear();
            foreach(var shot in unconfirmedShots)
                if(shot.Key<=snapshot.ack)shotScratch.Add(shot.Key);
            foreach(int sequence in shotScratch)unconfirmedShots.Remove(sequence);
            predictedVehicleSpeed=VehicleActor(RidingVehicle.Value)?.VehicleSpeed.Value??0f;
            PlayerState replay=snapshot;
            if(replay.hp>0)
                foreach(var input in pending) StepWithDeveloper(ref replay,input);
            predicted=replay;
        }
        private void ProcessWeapon(PlayerInput input,int tick,float speed)
        {
            if(IsDriving){contactTick=serverAimTicks=0;return;}
            PlayerState s=State;
            NetworkRound.Instance?.ApplyLoadout(ref s);
            var spec=Weapons.Get(s.weapon);
            if(s.reloadUntil>0 && tick>=s.reloadUntil)
            {
                var ammo=s.CurrentAmmo();
                int rounds=Mathf.Min(spec.Magazine-ammo.Loaded,ammo.Reserve);
                ammo.Loaded+=(ushort)rounds;
                ammo.Reserve-=(ushort)rounds;
                s.SetCurrentAmmo(ammo);
                s.reloadUntil=0;
            }
            int requestedWeapon=input.equip-1;
            if(s.equipUntil<=tick && requestedWeapon!=s.weapon && Weapons.CanEquip(s.primary,requestedWeapon))
            {
                contactTick=serverAimTicks=0;
                s.weapon=(byte)requestedWeapon;
                shotBloom=0f;
                s.equipUntil=tick+(Weapons.Get(s.weapon).Melee?4:Weapons.Get(s.weapon).AimTicks);
                s.reloadUntil=0;
                spec=Weapons.Get(s.weapon);
            }
            bool pressed=(input.flags&Rulebook.Trigger)!=0;
            bool fire=pressed || (spec.Automatic&&(input.flags&Rulebook.Fire)!=0);
            if(!spec.Melee && s.equipUntil<=tick && s.reloadUntil==0 && s.Reserve>0 && s.Ammo<spec.Magazine &&
                ((input.flags&Rulebook.Reload)!=0 || (s.Ammo==0&&fire)))
                s.reloadUntil=tick+spec.ReloadTicks;
            bool aiming=!spec.Melee && s.reloadUntil==0 && s.equipUntil<=tick && (input.flags&Rulebook.Aim)!=0;
            serverAimTicks=Mathf.Clamp(serverAimTicks+(aiming?1:-2),0,spec.AimTicks);
            if(contactTick>0 && tick>=contactTick)
            {
                int late=tick-contactTick;
                contactTick=0;
                if(contactWeapon==s.weapon && late<=1)
                {
                    ResolveKnifeContact(s,spec,tick);
                    s.kills=State.kills;
                }
            }
            if(fire && s.equipUntil<=tick && s.reloadUntil==0 && tick>=s.nextAttack && (spec.Melee||s.Ammo>0))
            {
                if(!spec.Melee)
                {
                    var ammo=s.CurrentAmmo();
                    ammo.Loaded--;
                    s.SetCurrentAmmo(ammo);
                }
                s.nextAttack=tick+spec.FireTicks;
                State=s;
                if(spec.Melee)
                {
                    contactTick=tick+spec.ContactTicks;
                    contactWeapon=s.weapon;
                    ShotFxRpc(s.weapon,s.pos,s.pos,0,input.sequence);
                }
                else Shoot(s,spec,tick,serverAimTicks/(float)spec.AimTicks,speed,input.sequence);
                return;
            }
            State=s;
        }
        const float BloomRecoveryPerSecond=2.6f;

        static float SpreadAngle(WeaponSpec gun,PlayerState shooter,float aim,float speed,float bloom)
        {
            if(gun.Melee)return 0f;
            float angle=gun.Kind switch
            {
                WeaponClass.Sniper=>Mathf.Lerp(4.5f,.12f,aim),
                WeaponClass.Pistol=>Mathf.Lerp(2.4f,.45f,aim),
                _=>Mathf.Lerp(1.9f,.30f,aim)
            };
            // Moving, jumping and repeated shots widen the gameplay cone.
            float movement=Mathf.Clamp01(speed/4.5f);
            float stance=shooter.crouch && shooter.grounded?.78f:1f;
            return stance*(angle+movement*Mathf.Lerp(3f,1.6f,aim)+(shooter.grounded?0f:3.4f))+
                bloom*Mathf.Lerp(2.1f,1.2f,aim);
        }

        static uint MixShotSeed(uint seed)
        {
            unchecked
            {
                seed^=seed>>16;
                seed*=0x7feb352du;
                seed^=seed>>15;
                seed*=0x846ca68bu;
                return seed^(seed>>16);
            }
        }

        static Vector3 ApplySpread(Vector3 direction,float angle,uint seed)
        {
            // Two independent samples produce equal probability per unit area on the cone's disk.
            const float unit=1f/16777216f;
            float radius=Mathf.Sqrt((MixShotSeed(seed)>>8)*unit)*Mathf.Tan(angle*Mathf.Deg2Rad);
            float theta=(MixShotSeed(seed^0x9e3779b9u)>>8)*unit*(2f*Mathf.PI);
            Vector3 right=Vector3.Cross(Vector3.up,direction).normalized;
            Vector3 up=Vector3.Cross(direction,right);
            return (direction+radius*(Mathf.Cos(theta)*right+Mathf.Sin(theta)*up)).normalized;
        }

        private void Shoot(PlayerState shooter,WeaponSpec gun,int tick,float aim,float speed,int sequence)
        {
            Vector3 origin=shooter.pos+Vector3.up*Rulebook.EyeHeight(shooter.crouch);
            Vector3 dir=Movement.Forward(shooter.yaw,shooter.pitch);
            float elapsed=Mathf.Max(0,tick-lastShotTick)/(float)Rulebook.TickRate;
            shotBloom=Mathf.MoveTowards(shotBloom,0f,elapsed*BloomRecoveryPerSecond);
            float angle=SpreadAngle(gun,shooter,aim,speed,shotBloom);
            uint seed=unchecked((uint)tick*0x9e3779b9u^(uint)ActorId*0x85ebca6bu^shooter.weapon);
            dir=ApplySpread(dir,angle,seed);
            shotBloom=Mathf.Clamp01(shotBloom+gun.Bloom*(IsBot?1f-CurrentBrainTuning.recoil*.55f:1f));
            lastShotTick=tick;
            if(DeveloperAuthorized.Value && (DeveloperFlags.Value&4)!=0 && !gun.Melee)
            {
                var tracked=FindDeveloperTarget(origin,dir,gun.Range,20f);
                if(tracked!=null)
                {
                    var aimState=RewoundState(tracked);
                    dir=(aimState.pos+Vector3.up*(aimState.crouch?1.05f:1.57f)-origin).normalized;
                }
            }
            float nearest=Movement.WorldRay(WorldFactory.Instance.Arena,origin,dir,gun.Range);
            NetworkFpsActor target=null;bool headshot=false;
            foreach(var other in all)
            {
                if(other==this || IsTeammate(other) || !other.IsSpawned || other.State.hp==0) continue;
                // Bounded history lookup for visual-time compensation on the host.
                PlayerState p=RewoundState(other);
                float neck=p.pos.y+(p.crouch?.91f:1.43f);
                float head=Movement.RayAabb(origin,dir,
                    new Vector3(p.pos.x-.19f,neck,p.pos.z-.19f),
                    new Vector3(p.pos.x+.19f,neck+.32f,p.pos.z+.19f),nearest);
                float body=Movement.RayAabb(origin,dir,
                    new Vector3(p.pos.x-.31f,p.pos.y+.08f,p.pos.z-.29f),
                    new Vector3(p.pos.x+.31f,neck,p.pos.z+.29f),nearest);
                if(Mathf.Min(head,body)<nearest) {nearest=Mathf.Min(head,body);target=other;headshot=head<=body;}
            }
            bool hitSurface=target==null && nearest<gun.Range-.001f;
            byte hit=target!=null?(headshot?(byte)3:(byte)2):hitSurface?(byte)1:(byte)0;
            ShotFxRpc(shooter.weapon,origin,origin+dir*nearest,hit,sequence);
            if(target!=null) target.Damage(headshot?gun.HeadDamage:gun.BodyDamage,this,tick,headshot);
        }
        void ResolveKnifeContact(PlayerState shooter,WeaponSpec knife,int tick)
        {
            Vector3 origin=shooter.pos+Vector3.up*(shooter.crouch?.95f:1.32f);
            Vector3 forward=Movement.Forward(shooter.yaw,shooter.pitch);
            NetworkFpsActor closest=null;
            float distance=knife.Range;
            // Each sample has its own obstruction distance. Damage at most one actor.
            for(int ray=-2;ray<=2;ray++)
            {
                Vector3 dir=Quaternion.AngleAxis(knife.SweepDegrees*ray*.5f,Vector3.up)*forward;
                float limit=Movement.WorldRay(WorldFactory.Instance.Arena,origin,dir,distance);
                foreach(var other in all)
                {
                    if(other==this || !other.IsSpawned || other.State.hp==0 || IsTeammate(other))continue;
                    var p=RewoundState(other);
                    float hit=Movement.RayAabb(origin,dir,p.pos+new Vector3(-.31f,.08f,-.29f),
                        p.pos+new Vector3(.31f,p.crouch?1.23f:1.75f,.29f),limit);
                    if(hit>=limit)continue;
                    closest=other;
                    distance=limit=hit;
                }
            }
            if(closest==null)return;
            closest.Damage(knife.BodyDamage,this,tick,false);
            KnifeContactRpc();
        }

        [Rpc(SendTo.ClientsAndHost)]
        void KnifeContactRpc()
        {
            if(IsLocalPlayer){HeadHit=false;HitMarkerUntil=Time.unscaledTime+.15f;}
        }

        private void Damage(int amount,NetworkFpsActor attacker,int tick,bool headshot)
        {
            PlayerState p=State;
            if(!IsServer || p.hp==0)return;
            amount=Mathf.RoundToInt(amount*attacker.DamagePercent.Value/100f);
            if(amount<=0)return;
            p.hp=(byte)Mathf.Max(0,p.hp-amount);
            DamageFeedbackRpc(new FixedString64Bytes(attacker.DisplayCallsign),attacker.ActorId);
            if(p.hp==0)
            {
                LastKillerId=attacker.ActorId.ToString();
                p.deaths++;p.respawnAt=tick+Rulebook.TickRate*5;p.reloadUntil=0;
                PlayerState a=attacker.State;a.kills++;attacker.State=a;
                killChain=0;
                attacker.killChain=tick-attacker.lastKillTick<=Rulebook.TickRate*6?attacker.killChain+1:1;
                attacker.lastKillTick=tick;
                attacker.KillConfirmedRpc(new FixedString64Bytes(DisplayCallsign),ActorId,headshot,attacker.killChain,a.weapon);
                NetworkRound.Instance?.RecordKill(attacker);
            }
            State=p;
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void DamageFeedbackRpc(FixedString64Bytes attacker,ulong attackerId)
        {
            if(!IsLocalPlayer)return;
            DamageFlashUntil=Time.unscaledTime+.28f;
            LastAttackerName=attacker.IsEmpty?$"玩家 {attackerId+1}":attacker.ToString();
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void KillConfirmedRpc(FixedString64Bytes victim,ulong victimId,bool headshot,int chain,byte weapon)
        {
            string victimName=victim.IsEmpty?$"玩家 {victimId+1}":victim.ToString();
            CombatFeedback.Record(DisplayCallsign,victimName,weapon,headshot,IsLocalPlayer,chain);
        }

        void PredictLocalShot(PlayerInput input)
        {
            var state=predicted;
            var spec=Weapons.Get(state.weapon);
            int estimatedTick=state.tick+pending.Count;
            if(predictedShotWeapon!=state.weapon){predictedShotWeapon=state.weapon;nextPredictedShot=0;}
            bool fire=(input.flags&Rulebook.Trigger)!=0 ||
                (spec.Automatic && (input.flags&Rulebook.Fire)!=0);
            if(IsDriving || !fire || state.hp==0 || input.equip!=0 || (input.flags&Rulebook.Reload)!=0 ||
                state.reloadUntil>estimatedTick || state.equipUntil>estimatedTick ||
                state.nextAttack>estimatedTick || input.sequence<nextPredictedShot)return;
            int outstanding=0;
            foreach(var shot in unconfirmedShots)if(shot.Value==state.weapon)outstanding++;
            if(!spec.Melee && state.Ammo<=outstanding)return;
            if(locallyPresentedShots.Count>=256)locallyPresentedShots.Clear();
            locallyPresentedShots.Add(input.sequence);
            unconfirmedShots[input.sequence]=state.weapon;
            nextPredictedShot=input.sequence+spec.FireTicks;
            PlayLocalAttack(state.weapon);
            CombatAudio.Play(spec.Melee?CombatAudio.Cue.Swing:CombatAudio.Cue.Shot,
                viewCam!=null?viewCam.transform.position:transform.position,true,state.weapon);
        }
        void PlayLocalAttack(byte weapon)
        {
            var spec=Weapons.Get(weapon);
            if(spec.Melee)
            {
                attackUntil=Time.time+spec.CycleSeconds;
                knifeAttackSequence++;
                if(shownWeapon==weapon)
                {
                    string clip=(knifeAttackSequence&1)==1?"butterfly_shoot":"butterfly_shoot2";
                    PlayKnifeClip(viewWeapons[weapon]?.Motion,clip,.025f,spec.CycleSeconds);
                }
            }
            else
            {
                if(spec.Kind==WeaponClass.Sniper)boltUntil=Time.time+spec.CycleSeconds;
                recoil=Mathf.Min(1.35f,recoil+1f);
                recoilSideSign=-recoilSideSign;
                sideKick+=spec.Lift*recoilSideSign*(.10f+.18f*hudBloom);
                hudBloom=Mathf.Clamp01(hudBloom+spec.Bloom);
                viewLift=Mathf.Min(8f,viewLift+spec.Lift*Mathf.Lerp(1f,.81f,sightBlend));
            }
        }

        [Rpc(SendTo.ClientsAndHost)]
        private void ShotFxRpc(byte weapon,Vector3 from,Vector3 to,byte hit,int sequence)
        {
            var spec=Weapons.Get(weapon);
            remoteShotUntil=Time.time+(spec.Melee?.31f:.16f);
            if(IsLocalPlayer)
            {
                if(hit>=2)
                {
                    HeadHit=hit==3;
                    HitMarkerUntil=Time.unscaledTime+(HeadHit?.20f:.15f);
                }
                if(!locallyPresentedShots.Contains(sequence))PlayLocalAttack(weapon);

            }
            if(spec.Melee && !(IsLocalPlayer && locallyPresentedShots.Contains(sequence)))CombatAudio.Play(CombatAudio.Cue.Swing,from,IsLocalPlayer);
            if(!spec.Melee)
            {
                var direction=(to-from).normalized;
                Vector3 muzzle=from+direction*Mathf.Min(.55f,(to-from).magnitude*.4f);
                if(IsLocalPlayer && shownWeapon==weapon && viewWeapons[weapon] is ViewWeapon view)
                {
                    Vector3 candidate=view.Model.transform.TransformPoint(
                        new Vector3(view.Bounds.center.x,view.Bounds.center.y,view.Bounds.max.z));
                    Vector3 delta=candidate-from;
                    float length=delta.magnitude;
                    if(length>.01f && Vector3.Dot(delta,direction)<(to-from).magnitude &&
                        Movement.WorldRay(WorldFactory.Instance.Arena,from,delta/length,length)>=length-.005f)
                        muzzle=candidate;
                }
                ShotVfx.Spawn(muzzle,to,hit==1,spec.Kind,++displayedShotCount);
                if(!(IsLocalPlayer && locallyPresentedShots.Contains(sequence)))
                    CombatAudio.Play(CombatAudio.Cue.Shot,muzzle,IsLocalPlayer,weapon);
            }
        }
        public void ChooseRespawnPrimary(byte primary)
        {
            if(!IsSpawned || !IsLocalPlayer || State.hp!=0 || State.respawnAt<=0 ||
                !Weapons.IsPrimary(primary))return;
            if(IsServer)ApplyRespawnPrimary(primary);
            else SelectRespawnPrimaryRpc(primary);
        }

        [Rpc(SendTo.Server)]
        private void SelectRespawnPrimaryRpc(byte primary,RpcParams rpcParams=default)
        {
            if(rpcParams.Receive.SenderClientId==OwnerClientId)ApplyRespawnPrimary(primary);
        }

        void ApplyRespawnPrimary(byte primary)
        {
            var round=NetworkRound.Instance;
            if(!Weapons.IsPrimary(primary) || round==null || round.Phase.Value!=1 ||
                State.hp!=0 || State.respawnAt<=round.Tick.Value)return;
            PlayerState selection=State;
            selection.primary=primary;
            State=selection;
        }

        SpawnPoint SelectSpawn()
        {
            var points=WorldFactory.Instance.Arena.spawns;
            var round=NetworkRound.Instance;
            if(round!=null && round.Demolition)
            {
                int side=round.IsAttacker(this)?0:4;
                return points[side+(int)(ActorId%4)];
            }
            int start=(int)(ActorId%(ulong)points.Length),chosen=start;
            float best=-1f;
            for(int offset=0;offset<points.Length;offset++)
            {
                int index=(start+offset)%points.Length;
                var point=points[index];
                Vector3 position=new Vector3(point.x,point.y,point.z);
                float nearest=float.PositiveInfinity;
                foreach(var actor in all)
                {
                    if(actor==this || !actor.IsSpawned || actor.State.hp==0)continue;
                    float distance=(position-actor.State.pos).sqrMagnitude;
                    // Avoid spawning inside a teammate as well as in front of an opponent.
                    if(!IsTeammate(actor) || distance<4f)nearest=Mathf.Min(nearest,distance);
                }
                if(nearest>best){best=nearest;chosen=index;}
            }
            return points[chosen];
        }
        void Respawn()
        {
            PlayerState s=State;
            SpawnPoint spawn=SelectSpawn();
            var fresh=PlayerState.Spawn(spawn,IsBot?BotPrimary():s.primary);
            NetworkRound.Instance?.ApplyLoadout(ref fresh);
            fresh.kills=s.kills;fresh.deaths=s.deaths;
            State=fresh;serverInputs.Clear();lastInput=default;
            shotBloom=0f;
        }
        public void ResetForMatch()
        {
            if(!IsServer) return;
            RidingVehicle.Value=NoVehicle;ClearVehicle(false);
            SpawnPoint sp=SelectSpawn();
            var initial=PlayerState.Spawn(sp,IsBot?BotPrimary():State.primary);
            NetworkRound.Instance?.ApplyLoadout(ref initial);State=initial;serverInputs.Clear();lastInput=default;
            killChain=0;lastKillTick=-10000;
            lastAcceptedSequence=0;lastAppliedSequence=0;
            contactTick=serverAimTicks=0;
            shotBloom=0f;
            ResetInputSequenceRpc(State);
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void ResetInputSequenceRpc(PlayerState initial)
        {
            if(!IsLocalPlayer)return;
            pending.Clear();nextSequence=0;
            locallyPresentedShots.Clear();unconfirmedShots.Clear();nextPredictedShot=0;
            State=initial;predicted=initial;localYaw=initial.yaw;localPitch=initial.pitch;
            viewReady=false;boltUntil=attackUntil=viewLift=sideKick=recoil=sightBlend=0f;
            HitMarkerUntil=0f;DamageFlashUntil=0f;LastAttackerName=null;
            lastSnapshotTick=0;
        }
    }
}
