using System;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        public NetworkVariable<bool> DeveloperAdmin=new NetworkVariable<bool>(false);
        public NetworkVariable<FixedString64Bytes> AdminName=new NetworkVariable<FixedString64Bytes>();
        public NetworkVariable<int> DamagePercent=new NetworkVariable<int>(100);
        public NetworkVariable<bool> HasAdminName=new NetworkVariable<bool>(false);
        public NetworkVariable<bool> DeveloperAuthorized=new NetworkVariable<bool>(false);
        public NetworkVariable<byte> DeveloperFlags=new NetworkVariable<byte>(0);
        public NetworkVariable<FixedString64Bytes> DeveloperChallenge=new NetworkVariable<FixedString64Bytes>();
        public NetworkVariable<FixedString128Bytes> DeveloperModel=new NetworkVariable<FixedString128Bytes>();

        public NetworkVariable<int> GrantedPanels=new NetworkVariable<int>(0);
        public NetworkVariable<FixedString128Bytes> WeaponModel=new NetworkVariable<FixedString128Bytes>();
        public bool HasPanel(MenuPanel panel)=>(GrantedPanels.Value&(int)panel)==(int)panel;
        float classicAccessUntil;
        bool canSpawnClassicBot;

        internal void RefreshClassicAuthorization(int level,bool canAddBot,string[] panels=null)
        {
            if(!IsServer||!IsSpawned||IsBot)return;
            classicAccessUntil=level>0?Time.realtimeSinceStartup+8f:0f;
            GrantedPanels.Value=level>0?MenuPanels.Mask(panels,level,canAddBot):0;
            canSpawnClassicBot=HasPanel(MenuPanel.Training)&&canAddBot;
            DeveloperFlags.Value=(byte)(DeveloperFlags.Value&GrantedPanels.Value&15);
            DeveloperAuthorized.Value=level>0;
            DeveloperAdmin.Value=level==2;
            if(level==0)DeveloperFlags.Value=0;
        }
        void ExpireClassicAuthorization()
        {
            if(IsServer&&DeveloperAuthorized.Value&&Time.realtimeSinceStartup>=classicAccessUntil)
                RefreshClassicAuthorization(0,false);
        }

        void InitializeDeveloper()
        {
            if(IsServer)DeveloperChallenge.Value=new FixedString64Bytes(Guid.NewGuid().ToString("N"));
            DeveloperModel.OnValueChanged+=DeveloperModelChanged;
            WeaponModel.OnValueChanged+=WeaponModelChanged;
        }
        void DisposeDeveloper()
        {
            DeveloperModel.OnValueChanged-=DeveloperModelChanged;
            WeaponModel.OnValueChanged-=WeaponModelChanged;
        }
        void WeaponModelChanged(FixedString128Bytes before,FixedString128Bytes after){if(IsSpawned)RefreshWeaponModels();}
        void RefreshWeaponModels()
        {
            heldWeapon=-1;
            for(int i=0;i<viewWeapons.Length;i++)
                if(viewWeapons[i]!=null)
                {
                    Destroy(viewWeapons[i].Model);
                    viewWeapons[i]=null;
                }
            shownWeapon=-1;
        }
        void TeamChanged(byte before,byte after)=>RefreshCharacter();
        void DeveloperModelChanged(FixedString128Bytes before,FixedString128Bytes after){RefreshCharacter();}
        void RefreshCharacter()
        {
            if(bodyPivot==null)return;
            RestoreUpperPose();
            bodyPivot.gameObject.SetActive(false);
            Destroy(bodyPivot.gameObject);
            rightHand=leftHand=upperBody=worldItem=null;
            heldWeapon=-1;activeClip=null;collapseStarted=-1f;
            characterAnimation=null;
            CreateCharacter();
            if(IsLocalPlayer)RefreshWeaponModels();
            ConfigureBodyShadows(visual,IsLocalPlayer);
        }
        public void RequestDeveloperAccess()=>DeveloperDiagnostics.AccessFailed("旧授权文件已停用");
        [Rpc(SendTo.Server)]
        void VerifyDeveloperRpc(string signature,bool admin,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId==OwnerClientId)DeveloperReplyRpc(false,OwnerClientId);
        }
        [Rpc(SendTo.ClientsAndHost)]
        void DeveloperReplyRpc(bool valid,ulong client)
        {
            if(IsLocalPlayer && OwnerClientId==client)DeveloperDiagnostics.AccessFailed(valid?"":"授权校验失败");
        }
        public void ConfigurePlayerField(ulong target,MenuPanel panel,string value,int number=0)
        {
            if(IsLocalPlayer && HasPanel(panel))ConfigurePlayerFieldRpc(target,(int)panel,value??"",number);
        }
        [Rpc(SendTo.Server)]
        void ConfigurePlayerFieldRpc(ulong target,int field,string value,int number,RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            var panel=(MenuPanel)field;
            if(rpc.Receive.SenderClientId!=OwnerClientId || !HasPanel(panel) || value==null)return;
            foreach(var actor in all)
            {
                if(!actor.IsSpawned || actor.ActorId!=target)continue;
                switch(panel)
                {
                    case MenuPanel.Character:
                        if(!ValidDeveloperModel(value)){ConfigurationResultRpc("人物模型不存在，请重新选择模型文件");return;}
                        actor.DeveloperModel.Value=new FixedString128Bytes(value);
                        break;
                    case MenuPanel.Weapon:
                        if(number==-1)
                        {
                            if(!ValidDeveloperModel(value)){ConfigurationResultRpc("枪械模型不存在，请重新选择模型文件");return;}
                            actor.WeaponModel.Value=new FixedString128Bytes(value);
                            break;
                        }
                        if(number<0 || number>=Weapons.Count ||
                            NetworkRound.Instance!=null && !NetworkRound.Instance.AllowsWeapon(number))
                        {ConfigurationResultRpc("当前玩法限制了这把武器");return;}
                        var state=actor.State;
                        if(Weapons.IsPrimary(number)){state.primary=(byte)number;state.primaryAmmo=new AmmoState(number);}
                        if(number==Weapons.FirstPistol)state.pistol=new AmmoState(number);
                        state.weapon=(byte)number;state.reloadUntil=0;state.nextAttack=state.tick;
                        state.equipUntil=state.tick+6;actor.State=state;
                        actor.serverInputs.Clear();actor.lastInput=default;
                        actor.SnapshotRpc(state);
                        break;
                    case MenuPanel.Players:
                        if(number<0 || number>500 || value.Length>18 || Encoding.UTF8.GetByteCount(value)>60 ||
                            value.IndexOfAny(new[]{'<','>','\n','\r'})>=0)return;
                        actor.AdminName.Value=new FixedString64Bytes(value);actor.HasAdminName.Value=value.Length>0;
                        actor.DamagePercent.Value=number;
                        break;
                    default:return;
                }
                ConfigurationResultRpc("已更新 "+actor.DisplayCallsign);
                return;
            }
            ConfigurationResultRpc("所选玩家已离开房间");
        }
        [Rpc(SendTo.Owner)]
        void ConfigurationResultRpc(string message){if(IsLocalPlayer)DeveloperDiagnostics.AccessFailed(message);}
        static bool ValidDeveloperModel(string model) => model!=null && model.Length<=96 &&
            Encoding.UTF8.GetByteCount(model)<=120 && (model.Length==0 ||
            RuntimeModels.Exists(model) || (model.StartsWith("Models/",StringComparison.Ordinal) &&
            !model.Contains("..") && Resources.Load<GameObject>(model)!=null));
        public void SetDeveloperOptions(byte flags,string model)
        {
            if(IsLocalPlayer && DeveloperAuthorized.Value)DeveloperOptionsRpc(flags,model??"");
        }
        [Rpc(SendTo.Server)]
        void DeveloperOptionsRpc(byte flags,string model,RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAuthorized.Value || flags>15)return;
            DeveloperFlags.Value=(byte)(flags&GrantedPanels.Value&15);
            if(!HasPanel(MenuPanel.Character))return;
            if(model==null || model.Length>96 || Encoding.UTF8.GetByteCount(model)>120)return;
            if(model.Length==0){DeveloperModel.Value=default;return;}
            if(!ValidDeveloperModel(model))return;
            DeveloperModel.Value=new FixedString128Bytes(model);
        }
        void StepWithDeveloper(ref PlayerState body,PlayerInput input)
        {
            ExpireClassicAuthorization();
            if(StepVehicle(ref body,input))return;
            if(!DeveloperAuthorized.Value || (DeveloperFlags.Value&8)==0)
            {
                Vector3 before=body.pos;
                Movement.Step(ref body,input,WorldFactory.Instance.Arena);
                ConstrainVehicleFootMovement(ref body,before);
                return;
            }
            body.yaw=input.yaw;body.pitch=input.pitch;body.vy=0f;body.grounded=false;body.crouch=false;
            Vector3 right=new Vector3(Mathf.Cos(input.yaw),0,-Mathf.Sin(input.yaw));
            Vector3 wish=Movement.Forward(input.yaw,input.pitch)*input.forward+right*input.strafe;
            if((input.flags&Rulebook.Jump)!=0)wish.y+=1f;
            if((input.flags&Rulebook.Crouch)!=0)wish.y-=1f;
            body.pos+=Vector3.ClampMagnitude(wish,1f)*(6f/Rulebook.TickRate);
            var arena=WorldFactory.Instance.Arena;
            body.pos=new Vector3(Mathf.Clamp(body.pos.x,-arena.width*.5f-64f,arena.width*.5f+64f),
                Mathf.Clamp(body.pos.y,.1f,100f),Mathf.Clamp(body.pos.z,-arena.depth*.5f-64f,arena.depth*.5f+64f));
        }
        PlayerState RewoundState(NetworkFpsActor other)
        {
            float travel=NetworkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(OwnerClientId)*.0005f;
            float targetTime=Time.time-Mathf.Clamp(Rulebook.ViewDelay+travel,0f,Rulebook.RewindWindow);
            var history=other.hitHistory;
            if(history.Count==0)return other.State;
            for(int i=0;i+1<history.Count;i++)
            {
                var before=history[i];var after=history[i+1];
                if(after.received<targetTime)continue;
                float span=after.received-before.received;
                float blend=span>0f?Mathf.Clamp01((targetTime-before.received)/span):1f;
                var state=blend<.5f?before.state:after.state;
                state.pos=Vector3.Lerp(before.state.pos,after.state.pos,blend);
                return state;
            }
            return history[history.Count-1].state;
        }
        NetworkFpsActor FindDeveloperTarget(Vector3 origin,Vector3 direction,float range,float angle)
        {
            NetworkFpsActor best=null;
            foreach(var actor in all)
            {
                if(actor==this || !actor.IsSpawned || actor.State.hp==0 || IsTeammate(actor))continue;
                Vector3 to=actor.transform.position+Vector3.up*(actor.State.crouch?1.05f:1.57f)-origin;
                float length=to.magnitude;
                if(length<.01f || length>range)continue;
                float candidate=Vector3.Angle(direction,to);
                if(candidate>=angle || Movement.WorldRay(WorldFactory.Instance.Arena,origin,to/length,length)<length-.05f)continue;
                angle=candidate;best=actor;
            }
            return best;
        }
        void ApplyDeveloperAim(PlayerState state,bool aiming)
        {
            if(!aiming || !DeveloperAuthorized.Value || (DeveloperFlags.Value&2)==0 || (GameLauncher.Instance!=null && GameLauncher.Instance.GameplayOverlay))return;
            Vector3 origin=state.pos+Vector3.up*Rulebook.EyeHeight(state.crouch);
            var actor=FindDeveloperTarget(origin,Movement.Forward(localYaw,localPitch),Weapons.Get(state.weapon).Range,30f);
            if(actor==null)return;
            Vector3 direction=(actor.transform.position+Vector3.up*(actor.State.crouch?1.05f:1.57f)-origin).normalized;
            float yaw=Mathf.Atan2(direction.x,direction.z);
            float delta=Mathf.DeltaAngle(localYaw*Mathf.Rad2Deg,yaw*Mathf.Rad2Deg)*Mathf.Deg2Rad;
            localYaw=Mathf.Repeat(localYaw+Mathf.Clamp(delta,-6f*Time.deltaTime,6f*Time.deltaTime)+Mathf.PI,2f*Mathf.PI)-Mathf.PI;
            localPitch=Mathf.MoveTowards(localPitch,-Mathf.Asin(direction.y),6f*Time.deltaTime);
        }
    }
}
