using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    [Serializable] public sealed class DeveloperKey
    {
        public string modulus,exponent,d,p,q,dp,dq,inverseQ,role;
        static byte[] Bytes(string value)=>string.IsNullOrEmpty(value)?null:Convert.FromBase64String(value);
        public RSAParameters Parameters()=>new RSAParameters {
            Modulus=Bytes(modulus),Exponent=Bytes(exponent),D=Bytes(d),P=Bytes(p),Q=Bytes(q),
            DP=Bytes(dp),DQ=Bytes(dq),InverseQ=Bytes(inverseQ)};
    }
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
        float nextDeveloperProof,nextServerProof;
        public static string DeveloperKeyPath=>Path.Combine(Application.persistentDataPath,"developer-key.json");

        void InitializeDeveloper()
        {
            if(IsServer)DeveloperChallenge.Value=new FixedString64Bytes(Guid.NewGuid().ToString("N"));
            DeveloperModel.OnValueChanged+=DeveloperModelChanged;
        }
        void DisposeDeveloper()=>DeveloperModel.OnValueChanged-=DeveloperModelChanged;
        void TeamChanged(byte before,byte after)=>RefreshCharacter();
        void DeveloperModelChanged(FixedString128Bytes before,FixedString128Bytes after){requestingModel=false;RefreshCharacter();}
        void RefreshCharacter()
        {
            if(bodyPivot==null)return;
            RestoreUpperPose();
            bodyPivot.gameObject.SetActive(false);
            Destroy(bodyPivot.gameObject);
            rightHand=leftHand=upperBody=worldItem=null;
            heldWeapon=-1;activeClip=null;collapseStarted=-1f;
            CreateCharacter();
            ConfigureBodyShadows(visual,IsLocalPlayer);
        }
        public void RequestDeveloperAccess()
        {
            if(!IsLocalPlayer || !IsSpawned || DeveloperChallenge.Value.IsEmpty ||
                Time.unscaledTime<nextDeveloperProof)return;
            nextDeveloperProof=Time.unscaledTime+3f;
            try
            {
                if(!File.Exists(DeveloperKeyPath)){DeveloperDiagnostics.AccessFailed("未找到授权文件");return;}
                var key=JsonUtility.FromJson<DeveloperKey>(File.ReadAllText(DeveloperKeyPath));
                bool admin=key.role=="admin";
                DeveloperDiagnostics.AccessFailed("正在验证");
                using(var rsa=RSA.Create())
                {
                    rsa.ImportParameters(key.Parameters());
                    byte[] signature=rsa.SignData(DeveloperPayload(admin),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                    VerifyDeveloperRpc(Convert.ToBase64String(signature),admin);
                }
            }
            catch(UnauthorizedAccessException){DeveloperDiagnostics.AccessFailed("无法读取授权文件");}
            catch(NotSupportedException){DeveloperDiagnostics.AccessFailed("设备签名服务不可用");}
            catch(CryptographicException){DeveloperDiagnostics.AccessFailed("授权密钥无效");}
            catch(Exception){DeveloperDiagnostics.AccessFailed("授权文件格式错误");}
        }
        byte[] DeveloperPayload(bool admin)=>Encoding.UTF8.GetBytes("saltline-developer|"+OwnerClientId+"|"+DeveloperChallenge.Value+(admin?"|admin":""));
        [Rpc(SendTo.Server)]
        void VerifyDeveloperRpc(string signature,bool admin,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId ||
                signature==null || signature.Length>512 || Time.unscaledTime<nextServerProof)return;
            nextServerProof=Time.unscaledTime+2f;
            try
            {
                var authority=Resources.Load<TextAsset>(admin?"AdminAuthority":"DeveloperAuthority");
                if(authority==null){DeveloperReplyRpc(false,OwnerClientId);return;}
                using(var rsa=RSA.Create())
                {
                    rsa.ImportParameters(JsonUtility.FromJson<DeveloperKey>(authority.text).Parameters());
                    bool valid=rsa.VerifyData(DeveloperPayload(admin),Convert.FromBase64String(signature),
                        HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                    if(valid){DeveloperAuthorized.Value=true;DeveloperAdmin.Value=admin;}
                    DeveloperReplyRpc(valid,OwnerClientId);
                }
            }
            catch(Exception){DeveloperReplyRpc(false,OwnerClientId);}
        }
        [Rpc(SendTo.ClientsAndHost)]
        void DeveloperReplyRpc(bool valid,ulong client)
        {
            if(IsLocalPlayer && OwnerClientId==client)DeveloperDiagnostics.AccessFailed(valid?"":"授权校验失败");
        }
        public void ConfigurePlayer(ulong target,string name,string model,int weapon,int damage,bool restore=false)
        {
            if(IsLocalPlayer && DeveloperAdmin.Value)ConfigurePlayerRpc(target,name,model,weapon,damage,restore);
        }
        [Rpc(SendTo.Server)]
        void ConfigurePlayerRpc(ulong target,string name,string model,int weapon,int damage,bool restore,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAdmin.Value)return;
            foreach(var actor in all)
            {
                if(!actor.IsSpawned || actor.ActorId!=target)continue;
                if(restore)
                {
                    actor.HasAdminName.Value=false;actor.AdminName.Value=default;
                    actor.DeveloperModel.Value=default;actor.DamagePercent.Value=100;return;
                }
                if(name==null || name.Length>18 || Encoding.UTF8.GetByteCount(name)>60 ||
                    name.Contains("<") || name.Contains(">") || name.Contains("\n") || name.Contains("\r"))return;
                if(NetworkRound.Instance!=null && !NetworkRound.Instance.AllowsWeapon(weapon))return;
                if(!ValidDeveloperModel(model) || weapon<0 || weapon>=Weapons.Count || damage<0 || damage>500)return;
                actor.AdminName.Value=new FixedString64Bytes(name);actor.HasAdminName.Value=true;
                actor.DeveloperModel.Value=new FixedString128Bytes(model);actor.DamagePercent.Value=damage;
                var state=actor.State;var spec=Weapons.Get(weapon);
                if(Weapons.IsPrimary((byte)weapon)){state.primary=(byte)weapon;state.primaryAmmo=new AmmoState(weapon);}
                state.weapon=(byte)weapon;state.reloadUntil=0;state.equipUntil=state.tick+6;
                if(spec.Kind==WeaponClass.Pistol)state.pistol=new AmmoState(weapon);
                actor.State=state;return;
            }
        }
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
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAuthorized.Value || flags>15)return;
            DeveloperFlags.Value=flags;
            if(model==null || model.Length>96 || Encoding.UTF8.GetByteCount(model)>120)return;
            if(model.Length==0){DeveloperModel.Value=default;return;}
            if(!ValidDeveloperModel(model))return;
            DeveloperModel.Value=new FixedString128Bytes(model);
        }
        void StepWithDeveloper(ref PlayerState body,PlayerInput input)
        {
            if(!DeveloperAuthorized.Value || (DeveloperFlags.Value&8)==0)
            {
                Movement.Step(ref body,input,WorldFactory.Instance.Arena);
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
