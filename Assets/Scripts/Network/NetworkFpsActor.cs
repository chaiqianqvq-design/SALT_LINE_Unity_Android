using UnityEngine.Rendering.Universal;
using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    // Host authoritative at 30Hz. Local remote-client prediction/replay; other players 105ms interpolation.
    // Direct-IP NGO transport is intentionally independent from the Node lobby coordinator.
    [RequireComponent(typeof(NetworkObject))]
    public class NetworkFpsActor : NetworkBehaviour
    {
        private struct Sample { public PlayerState state; public float received; }
        private readonly List<PlayerInput> pending = new List<PlayerInput>(128);
        private readonly List<PlayerInput> serverInputs = new List<PlayerInput>(12);
        private readonly List<Sample> remoteSamples = new List<Sample>(16);
        private readonly List<Sample> hitHistory = new List<Sample>(12);
        public PlayerState State { get; private set; }
        private PlayerState predicted;
        private PlayerInput lastInput;
        private int nextSequence, lastAcceptedSequence, lastAppliedSequence;
        private float localYaw, localPitch;
        private Camera viewCam;
        private GameObject visual;
        private Animation characterAnimation;
        private string activeClip;
        private ViewWeapon firstCarbine,firstAwm;
        private bool viewReady;
        private float eyeHeight, stridePhase, weaponMotion, recoil, wallRetraction, remoteShotUntil;

        private sealed class ViewWeapon
        {
            public GameObject Model;
            public Vector3 HipPosition;
            public Vector3 AimPosition;
            public Bounds Bounds;
        }
        private int lastSnapshotTick;
        private static readonly List<NetworkFpsActor> all = new List<NetworkFpsActor>(8);
        public static IReadOnlyList<NetworkFpsActor> All => all;

        void Awake()
        {
            if(!Application.isPlaying) return;
            var imported=Resources.Load<GameObject>("Models/operative");
            if(imported!=null)
            {
                visual=Instantiate(imported,transform);
                visual.name="ImportedOperative";
                visual.transform.localPosition=Vector3.zero;
                characterAnimation=visual.GetComponentInChildren<Animation>();
                if(characterAnimation!=null)
                {
                    characterAnimation.playAutomatically=false;
                    characterAnimation.wrapMode=WrapMode.Loop;
                    if(characterAnimation["Fire"]!=null)characterAnimation["Fire"].wrapMode=WrapMode.Once;
                }
                foreach(var collider in visual.GetComponentsInChildren<Collider>()) Destroy(collider);
            }
            else
            {
                visual=GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visual.name="FallbackCharacter";visual.transform.SetParent(transform,false);
                visual.transform.localScale=new Vector3(.58f,.85f,.58f);
                visual.transform.localPosition=new Vector3(0,.85f,0);
                Destroy(visual.GetComponent<Collider>());
            }
        }
        public override void OnNetworkSpawn()
        {
            all.Add(this);
            if(IsServer)
            {
                SpawnPoint sp=WorldFactory.Instance.Arena.spawns[(int)(OwnerClientId%8)];
                State=PlayerState.Spawn(sp);
                if(RejoinState.TryResume(OwnerClientId,out var previous)) State=previous;
                predicted=State;
                if(IsOwner) {localYaw=State.yaw;localPitch=State.pitch;}
            }
            if(IsOwner)
            {
                visual.SetActive(false);
                var cameraObject=new GameObject("FPSCamera");
                cameraObject.transform.SetParent(transform,false);
                viewCam=cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<AudioListener>();
                viewCam.fieldOfView=76f;viewCam.nearClipPlane=.035f;viewCam.farClipPlane=180f;
                viewCam.allowHDR=true;viewCam.allowMSAA=true;
                var urpCam=cameraObject.GetComponent<UniversalAdditionalCameraData>();
                if(urpCam==null)urpCam=cameraObject.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing=true;
                var menuCamera=GameObject.Find("MenuCamera");
                if(menuCamera!=null)menuCamera.SetActive(false);
                firstCarbine=CreateFirstPersonModel("carbine",cameraObject.transform);
                firstAwm=CreateFirstPersonModel("awm",cameraObject.transform);
                viewReady=false;
                MobileInput.Activate();
            }
        }
        public override void OnNetworkDespawn()
        {
            if(IsServer && State.hp>0)RejoinState.Save(OwnerClientId,State);
            all.Remove(this);
            if(IsOwner)
            {
                MobileInput.Deactivate();
                var menuCamera=GameObject.Find("MenuCamera");
                if(menuCamera!=null)menuCamera.SetActive(true);
            }
        }
        void Update()
        {
            if(!IsSpawned || WorldFactory.Instance==null || WorldFactory.Instance.Arena==null) return;
            if(IsOwner)
            {
                if(viewCam==null) return;
                Vector2 look=MobileInput.GetLook();
                bool aim=MobileInput.Aiming;
                float factor=aim?GameSettings.Scope:1f;
                localYaw=Mathf.Repeat(localYaw+look.x*factor+Mathf.PI,2*Mathf.PI)-Mathf.PI;
                localPitch=Mathf.Clamp(localPitch+look.y*factor,-1.49f,1.49f);
                UpdateLocalPresentation(IsServer?State:predicted,aim);
            }
            else
            {
                UpdateRemotePresentation(IsServer?hitHistory:remoteSamples);
            }
        }

        void UpdateLocalPresentation(PlayerState current,bool aim)
        {
            float dt=Time.deltaTime;
            float bodyBlend=1f-Mathf.Exp(-25f*dt);
            Vector3 previous=transform.position;
            float desiredEye=Rulebook.EyeHeight(current.crouch);
            bool snap=!viewReady||(previous-current.pos).sqrMagnitude>4f;
            transform.position=snap?current.pos:Vector3.Lerp(previous,current.pos,bodyBlend);
            eyeHeight=snap?desiredEye:Mathf.Lerp(eyeHeight,desiredEye,bodyBlend);
            viewReady=true;
            transform.rotation=Quaternion.Euler(0,localYaw*Mathf.Rad2Deg,0);
            viewCam.transform.localPosition=new Vector3(0,eyeHeight,0);
            viewCam.transform.localRotation=Quaternion.Euler(localPitch*Mathf.Rad2Deg,0,0);
            viewCam.fieldOfView=Mathf.Lerp(viewCam.fieldOfView,aim?(current.weapon==1?25f:57f):76f,1f-Mathf.Exp(-12f*dt));

            Vector3 movement=snap?Vector3.zero:transform.position-previous;
            float speed=new Vector2(movement.x,movement.z).magnitude/Mathf.Max(.001f,dt);
            weaponMotion=Mathf.Lerp(weaponMotion,current.grounded?Mathf.Clamp01(speed/5f):0f,bodyBlend);
            stridePhase=Mathf.Repeat(stridePhase+dt*Mathf.Lerp(4f,11f,weaponMotion),2f*Mathf.PI);
            recoil=Mathf.MoveTowards(recoil,0f,dt*4.5f);
            var active=current.weapon==0?firstCarbine:firstAwm;
            var inactive=current.weapon==0?firstAwm:firstCarbine;
            if(inactive!=null && inactive.Model.activeSelf)inactive.Model.SetActive(false);
            if(active==null)return;
            float aimWeight=Mathf.InverseLerp(76f,current.weapon==1?25f:57f,viewCam.fieldOfView);
            Vector3 bob=new Vector3(Mathf.Sin(stridePhase),Mathf.Cos(2f*stridePhase),0)*
                (.016f*weaponMotion*(1f-.83f*aimWeight));
            bool reloading=current.reloadUntil>current.tick;
            Vector3 pose=Vector3.Lerp(active.HipPosition,active.AimPosition,aimWeight)+bob;
            pose+=new Vector3(0,reloading?-.10f:0f,-.045f*recoil);
            float clearance=WeaponClearance(active,pose);
            wallRetraction=clearance>wallRetraction?clearance:Mathf.MoveTowards(wallRetraction,clearance,dt*2.4f);
            float safeTravel=pose.z+active.Bounds.min.z-viewCam.nearClipPlane-.018f;
            Vector3 finalPose=pose-Vector3.forward*Mathf.Min(wallRetraction,Mathf.Max(0,safeTravel));
            bool visible=current.hp>0 && wallRetraction<=safeTravel &&
                (clearance<.005f||WeaponClearance(active,finalPose)<.014f);
            active.Model.transform.localPosition=finalPose;
            if(active.Model.activeSelf!=visible)active.Model.SetActive(visible);
        }

        float WeaponClearance(ViewWeapon weapon,Vector3 pose)
        {
            // Check the muzzle-side bounds against the same map solids used by movement.
            Vector3 from=viewCam.transform.position;
            Bounds bounds=weapon.Bounds;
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
            Sample a=samples[0],b=samples[samples.Count-1];
            for(int i=0;i<samples.Count-1;i++)
                if(samples[i+1].received>=time){a=samples[i];b=samples[i+1];break;}
            float span=b.received-a.received;
            float t=span<.0001f?1f:Mathf.Clamp01((time-a.received)/span);
            transform.position=Vector3.Lerp(a.state.pos,b.state.pos,t);
            transform.rotation=Quaternion.Euler(0,Mathf.LerpAngle(a.state.yaw*Mathf.Rad2Deg,b.state.yaw*Mathf.Rad2Deg,t),0);
            if(visual.activeSelf!=(b.state.hp>0))visual.SetActive(b.state.hp>0);
            if(characterAnimation==null||b.state.hp==0)return;
            Vector3 movement=b.state.pos-a.state.pos;
            movement.y=0;
            float speed=span>.0001f?movement.magnitude/span:0;
            string clip=Time.time<remoteShotUntil?"Fire":b.state.crouch?"Crouch":speed>.6f?"Run":"Idle";
            if(activeClip==clip)return;
            characterAnimation.CrossFade(clip,.12f);
            activeClip=clip;
        }

        ViewWeapon CreateFirstPersonModel(string id,Transform parent)
        {
            var prefab=Resources.Load<GameObject>("Models/"+id);
            if(prefab==null)return null;
            var model=Instantiate(prefab,parent,false);
            model.name="FirstPerson_"+id;
            model.transform.localPosition=Vector3.zero;
            model.transform.localRotation=Quaternion.identity;
            model.transform.localScale=Vector3.one*(id=="awm"?.50f:.58f);
            var renderers=model.GetComponentsInChildren<Renderer>();
            var bounds=new Bounds(Vector3.zero,Vector3.zero);
            foreach(var renderer in renderers)
            {
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                Bounds local=renderer.localBounds;
                for(int corner=0;corner<8;corner++)
                {
                    Vector3 p=new Vector3((corner&1)==0?local.min.x:local.max.x,
                        (corner&2)==0?local.min.y:local.max.y,(corner&4)==0?local.min.z:local.max.z);
                    bounds.Encapsulate(parent.InverseTransformPoint(renderer.transform.TransformPoint(p)));
                }
            }
            foreach(var collider in model.GetComponentsInChildren<Collider>())Destroy(collider);
            float depth=Mathf.Max(.36f,.12f-bounds.min.z);
            Vector3 hip=new Vector3(.23f,-.24f,depth);
            Vector3 aim=new Vector3(0,-.065f,depth);
            foreach(var child in model.GetComponentsInChildren<Transform>())
            {
                if(child.name!="ADS aperture")continue;
                Vector3 aperture=parent.InverseTransformPoint(child.position);
                aim.x=-aperture.x;
                aim.y=-aperture.y-.018f;
                break;
            }
            model.SetActive(false);
            return new ViewWeapon{Model=model,HipPosition=hip,AimPosition=aim,Bounds=bounds};
        }
        void FixedUpdate()
        {
            if(!IsSpawned || WorldFactory.Instance==null || WorldFactory.Instance.Arena==null) return;
            bool active=NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value==1;
            if(IsOwner && active)
            {
                PlayerInput input=MobileInput.GetMovement(++nextSequence,localYaw,localPitch);
                if(!input.IsValid()) return;
                if(IsServer) { serverInputs.Add(input); }
                else
                {
                    if(pending.Count>120) pending.RemoveAt(0);
                    pending.Add(input);
                    Movement.Step(ref predicted,input,WorldFactory.Instance.Arena);
                    predicted.ack=input.sequence;
                    SubmitInputRpc(input);
                }
            }
            if(IsServer && active)
            {
                int tick=NetworkRound.Instance.Tick.Value;
                if(State.hp==0)
                {
                    if(tick>=State.respawnAt) Respawn();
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
                    if(tick-lastAppliedSequence>4) input=new PlayerInput { sequence=lastAcceptedSequence,yaw=State.yaw,pitch=State.pitch };
                    if(input.sequence>0)
                    {
                        SimulateServer(input);
                        ProcessWeapon(input,tick);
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
            PlayerState copy=State;Movement.Step(ref copy,input,WorldFactory.Instance.Arena);State=copy;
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
            if(!IsOwner)
            {
                if(snapshot.tick<=lastSnapshotTick) return;
                lastSnapshotTick=snapshot.tick;
                remoteSamples.Add(new Sample {state=snapshot,received=Time.time});
                if(remoteSamples.Count>16) remoteSamples.RemoveAt(0);
                return;
            }
            // Host acknowledges the last consumed command. Reapply only the unacknowledged commands.
            if(snapshot.ack==0 && nextSequence>0) return;
            pending.RemoveAll(p=>p.sequence<=snapshot.ack);
            PlayerState replay=snapshot;
            foreach(var input in pending) Movement.Step(ref replay,input,WorldFactory.Instance.Arena);
            predicted=replay;
        }
        private void ProcessWeapon(PlayerInput input,int tick)
        {
            PlayerState s=State;
            if(s.reloadUntil>0 && tick>=s.reloadUntil)
            {
                WeaponSpec ws=Weapons.Get((Gun)s.weapon);
                int need=ws.Magazine - s.Ammo;
                int rounds=Mathf.Min(need,s.Reserve);
                if(s.weapon==0) {s.ammoCarbine+=(ushort)rounds;s.reserveCarbine-=(ushort)rounds;}
                else {s.ammoAwm+=(ushort)rounds;s.reserveAwm-=(ushort)rounds;}
                s.reloadUntil=0;
            }
            if(input.equip!=0 && s.equipUntil<=tick && input.equip-1!=s.weapon)
            {s.weapon=(byte)(input.equip-1);s.equipUntil=tick+9;s.reloadUntil=0;}
            var spec=Weapons.Get((Gun)s.weapon);
            if(s.equipUntil<=tick && s.reloadUntil==0 && s.Reserve>0 && s.Ammo<spec.Magazine &&
                ((input.flags&Rulebook.Reload)!=0 || s.Ammo==0 && (input.flags&Rulebook.Fire)!=0))
                s.reloadUntil=tick+spec.ReloadTicks;
            bool ready=tick>=(s.weapon==0?s.nextCarbineShot:s.nextAwmShot);
            if(s.equipUntil<=tick && s.reloadUntil==0 && ready && s.Ammo>0 && (input.flags&Rulebook.Fire)!=0)
            {
                if(s.weapon==0) {s.ammoCarbine--;s.nextCarbineShot=tick+spec.FireTicks;}
                else {s.ammoAwm--;s.nextAwmShot=tick+spec.FireTicks;}
                State=s;Shoot(s,spec,tick);s=State;
            }
            State=s;
        }
        private void Shoot(PlayerState shooter,WeaponSpec gun,int tick)
        {
            Vector3 origin=shooter.pos+Vector3.up*Rulebook.EyeHeight(shooter.crouch);
            Vector3 dir=Movement.Forward(shooter.yaw,shooter.pitch);
            float nearest=Movement.WorldRay(WorldFactory.Instance.Arena,origin,dir,gun.Range);
            NetworkFpsActor target=null;bool headshot=false;
            foreach(var other in all)
            {
                if(other==this || !other.IsSpawned || other.State.hp==0) continue;
                // Bounded history lookup for visual-time compensation on the host.
                PlayerState p=other.State;
                float targetTime=Time.time-Rulebook.ViewDelay;
                foreach(var sample in other.hitHistory)
                    if(sample.received<=targetTime) p=sample.state;
                float neck=p.pos.y+(p.crouch?.91f:1.43f);
                float head=Movement.RayAabb(origin,dir,
                    new Vector3(p.pos.x-.19f,neck,p.pos.z-.19f),
                    new Vector3(p.pos.x+.19f,neck+.32f,p.pos.z+.19f),nearest);
                float body=Movement.RayAabb(origin,dir,
                    new Vector3(p.pos.x-.31f,p.pos.y+.08f,p.pos.z-.29f),
                    new Vector3(p.pos.x+.31f,neck,p.pos.z+.29f),nearest);
                if(Mathf.Min(head,body)<nearest) {nearest=Mathf.Min(head,body);target=other;headshot=head<=body;}
            }
            ShotFxRpc(origin,origin+dir*nearest);
            if(target!=null) target.Damage(headshot?gun.HeadDamage:gun.BodyDamage,this,tick);
        }
        private void Damage(int amount,NetworkFpsActor attacker,int tick)
        {
            PlayerState p=State;
            p.hp=(byte)Mathf.Max(0,p.hp-amount);
            if(p.hp==0)
            {
                p.deaths++;p.respawnAt=tick+Rulebook.TickRate*3;p.reloadUntil=0;
                PlayerState a=attacker.State;a.kills++;attacker.State=a;
                NetworkRound.Instance?.CheckWinner(attacker);
            }
            State=p;
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void ShotFxRpc(Vector3 from,Vector3 to)
        {
            if(IsOwner)recoil=1f;
            else
            {
                remoteShotUntil=Time.time+.18f;
                if(activeClip=="Fire" && characterAnimation!=null && visual.activeInHierarchy)
                    characterAnimation.Play("Fire",PlayMode.StopSameLayer);
            }
            ShotVfx.Spawn(from,to);
        }
        void Respawn()
        {
            PlayerState s=State;
            SpawnPoint spawn=WorldFactory.Instance.Arena.spawns[(int)(OwnerClientId%8)];
            var fresh=PlayerState.Spawn(spawn);
            fresh.kills=s.kills;fresh.deaths=s.deaths;
            State=fresh;serverInputs.Clear();lastInput=default;
        }
        public void ResetForMatch()
        {
            if(!IsServer) return;
            SpawnPoint sp=WorldFactory.Instance.Arena.spawns[(int)(OwnerClientId%8)];
            State=PlayerState.Spawn(sp);serverInputs.Clear();lastInput=default;
            lastAcceptedSequence=0;lastAppliedSequence=0;
            ResetInputSequenceRpc();
        }
        [Rpc(SendTo.ClientsAndHost)]
        private void ResetInputSequenceRpc()
        {
            if(!IsOwner)return;
            pending.Clear();nextSequence=0;
            lastSnapshotTick=0;
        }
    }
}
