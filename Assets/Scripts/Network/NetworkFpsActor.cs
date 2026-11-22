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
        private bool wantJump, wantReload, wantEquip;
        private byte selectedEquip;
        private Camera viewCam;
        private GameObject visual;
        private Animation characterAnimation;
        private string activeClip;
        private GameObject firstCarbine,firstAwm;
        private int lastWeapon=-1;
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
                var current=IsServer?State:predicted;
                transform.position=current.pos;
                transform.rotation=Quaternion.Euler(0,localYaw*Mathf.Rad2Deg,0);
                viewCam.transform.localPosition=new Vector3(0,Rulebook.EyeHeight(current.crouch),0);
                viewCam.transform.localRotation=Quaternion.Euler(localPitch*Mathf.Rad2Deg,0,0);
                viewCam.fieldOfView=Mathf.Lerp(viewCam.fieldOfView,aim?(current.weapon==1?25f:57f):76f,Time.deltaTime*12f);
                if(firstCarbine!=null)firstCarbine.SetActive(current.weapon==0);
                if(firstAwm!=null)firstAwm.SetActive(current.weapon==1);
            }
            else if(remoteSamples.Count>0)
            {
                float time=Time.time-Rulebook.ViewDelay;
                Sample a=remoteSamples[0],b=remoteSamples[remoteSamples.Count-1];
                for(int i=0;i<remoteSamples.Count-1;i++)
                    if(remoteSamples[i+1].received>=time) {a=remoteSamples[i];b=remoteSamples[i+1];break;}
                float t=(b.received-a.received)<.0001f?1f:Mathf.Clamp01((time-a.received)/(b.received-a.received));
                transform.position=Vector3.Lerp(a.state.pos,b.state.pos,t);
                transform.rotation=Quaternion.Euler(0,Mathf.LerpAngle(a.state.yaw,b.state.yaw,t)*Mathf.Rad2Deg,0);
                visual.SetActive(b.state.hp>0);
                if(characterAnimation!=null && b.state.hp>0)
                {
                    string clip=b.state.crouch?"Crouch":Vector3.Distance(a.state.pos,b.state.pos)>.045f?"Run":"Idle";
                    if(activeClip!=clip && characterAnimation.GetClip(clip)!=null)
                    { characterAnimation.CrossFade(clip,.15f);activeClip=clip; }
                }
            }
        }
        GameObject CreateFirstPersonModel(string id,Transform parent)
        {
            var prefab=Resources.Load<GameObject>("Models/"+id);
            if(prefab==null)return null;
            var model=Instantiate(prefab,parent);
            model.name="FirstPerson_"+id;
            model.transform.localPosition=new Vector3(.25f,-.28f,.65f);
            model.transform.localRotation=Quaternion.Euler(-4f,180f,0);
            model.transform.localScale=Vector3.one*.6f;
            foreach(var collider in model.GetComponentsInChildren<Collider>())Destroy(collider);
            return model;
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
