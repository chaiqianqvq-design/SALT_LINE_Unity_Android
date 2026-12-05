using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        const ulong NoVehicle=ulong.MaxValue;
        const float VehicleSeatHeight=.4f;
        public NetworkVariable<bool> VehicleExists=new NetworkVariable<bool>(false);
        public NetworkVariable<Vector3> VehiclePosition=new NetworkVariable<Vector3>();
        public NetworkVariable<float> VehicleYaw=new NetworkVariable<float>(0f);
        public NetworkVariable<float> VehicleSpeed=new NetworkVariable<float>(0f);
        public NetworkVariable<ulong> VehicleDriver=new NetworkVariable<ulong>(NoVehicle);
        public NetworkVariable<ulong> RidingVehicle=new NetworkVariable<ulong>(NoVehicle);
        public bool IsDriving=>RidingVehicle.Value!=NoVehicle;
        GameObject vehicleVisual;
        readonly Transform[] vehicleWheels=new Transform[4];
        float nextVehicleAction,nextVehicleSummon;
        Rect vehicleActionRect;

        public static bool LocalDriving
        {
            get{foreach(var actor in all)if(actor.IsLocalPlayer)return actor.IsDriving;return false;}
        }
        void ConstrainVehicleFootMovement(ref PlayerState body,Vector3 before)
        {
            foreach(var car in all)
            {
                if(!car.IsSpawned || !car.VehicleExists.Value || body.pos.y>1.8f || body.pos.y+1.27f<.2f)continue;
                Vector3 delta=body.pos-car.VehiclePosition.Value;
                float sin=Mathf.Sin(car.VehicleYaw.Value),cos=Mathf.Cos(car.VehicleYaw.Value);
                float x=delta.x*cos-delta.z*sin,z=delta.x*sin+delta.z*cos;
                if(Mathf.Abs(x)<1.15f && Mathf.Abs(z)<1.7f)
                {
                    Vector3 previous=before-car.VehiclePosition.Value;
                    float oldX=previous.x*cos-previous.z*sin,oldZ=previous.x*sin+previous.z*cos;
                    if(Mathf.Abs(oldX)<1.15f && Mathf.Abs(oldZ)<1.7f)continue;
                    body.pos=new Vector3(before.x,body.pos.y,before.z);return;
                }
            }
        }
        static NetworkFpsActor VehicleActor(ulong objectId)
        {
            foreach(var actor in all)
                if(actor.IsSpawned && actor.NetworkObjectId==objectId)return actor;
            return null;
        }
        bool VehicleGameplayActive=>NetworkRound.Instance!=null && NetworkRound.Instance.Phase.Value==1 &&
            !NetworkRound.Instance.BombIntermission;
        public void SummonVehicle()
        {
            if(IsLocalPlayer && DeveloperAdmin.Value && HasPanel(MenuPanel.Vehicles))SummonVehicleRpc();
        }
        [Rpc(SendTo.Server)]
        void SummonVehicleRpc(RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAdmin.Value || !HasPanel(MenuPanel.Vehicles))return;
            if(!VehicleGameplayActive || State.hp==0){ConfigurationResultRpc("请在存活的对局中召唤载具");return;}
            if(Time.unscaledTime<nextVehicleSummon)return;
            nextVehicleSummon=Time.unscaledTime+2f;
            if(VehicleExists.Value){ConfigurationResultRpc("你的侦察车已在场，请先收回");return;}
            for(int i=0;i<8;i++)
            {
                float yaw=State.yaw+i*Mathf.PI*.25f;
                Vector3 position=State.pos+new Vector3(Mathf.Sin(yaw),0,Mathf.Cos(yaw))*3.4f;
                position.y=0;
                if(!VehicleSpaceClear(position,State.yaw,this))continue;
                VehiclePosition.Value=position;VehicleYaw.Value=State.yaw;
                VehicleSpeed.Value=0;VehicleDriver.Value=NoVehicle;VehicleExists.Value=true;
                ConfigurationResultRpc("侦察车已召唤，靠近后可驾驶");return;
            }
            ConfigurationResultRpc("附近空间不足，请到开阔地召唤");
        }
        public void RecallVehicle()
        {
            if(IsLocalPlayer && DeveloperAdmin.Value && HasPanel(MenuPanel.Vehicles))RecallVehicleRpc();
        }
        [Rpc(SendTo.Server)]
        void RecallVehicleRpc(RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAdmin.Value || !HasPanel(MenuPanel.Vehicles))return;
            if(VehicleDriver.Value!=NoVehicle){ConfigurationResultRpc("载具有人驾驶，请先下车");return;}
            ClearVehicle(false);ConfigurationResultRpc("载具已收回");
        }
        NetworkFpsActor NearbyVehicle()
        {
            NetworkFpsActor best=null;float distance=9f;
            foreach(var actor in all)
            {
                if(!actor.IsSpawned || !actor.VehicleExists.Value || actor.VehicleDriver.Value!=NoVehicle)continue;
                float candidate=(State.pos-actor.VehiclePosition.Value).sqrMagnitude;
                if(candidate<distance){best=actor;distance=candidate;}
            }
            return best;
        }
        void ToggleVehicle()
        {
            if(Time.unscaledTime<nextVehicleAction)return;
            nextVehicleAction=Time.unscaledTime+.4f;
            var car=IsDriving?VehicleActor(RidingVehicle.Value):NearbyVehicle();
            if(car!=null)ToggleVehicleRpc(car.NetworkObjectId);
        }
        [Rpc(SendTo.Server)]
        void ToggleVehicleRpc(ulong carId,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId || State.hp==0 || !VehicleGameplayActive)return;
            var car=VehicleActor(carId);
            if(car==null || !car.VehicleExists.Value)return;
            if(IsDriving)
            {
                if(RidingVehicle.Value==carId)ExitVehicle(false);
                return;
            }
            if(car.VehicleDriver.Value!=NoVehicle || (State.pos-car.VehiclePosition.Value).sqrMagnitude>9f)return;
            Vector3 delta=car.VehiclePosition.Value-State.pos;
            if(Movement.WorldRay(WorldFactory.Instance.Arena,State.pos+Vector3.up,delta.normalized,delta.magnitude)<delta.magnitude-.1f)return;
            car.VehicleDriver.Value=NetworkObjectId;car.VehicleSpeed.Value=0;
            RidingVehicle.Value=carId;
            var seated=State;seated.pos=car.VehiclePosition.Value+Vector3.up*VehicleSeatHeight;
            seated.yaw=car.VehicleYaw.Value;seated.crouch=true;seated.reloadUntil=0;State=seated;
            serverInputs.Clear();lastInput=default;
            SnapshotRpc(State);
        }
        void ExitVehicle(bool force)
        {
            if(!IsServer || !IsDriving)return;
            var car=VehicleActor(RidingVehicle.Value);
            if(car==null){RidingVehicle.Value=NoVehicle;return;}
            if(WorldFactory.Instance==null || WorldFactory.Instance.Arena==null)
            {
                car.VehicleDriver.Value=NoVehicle;car.VehicleSpeed.Value=0;RidingVehicle.Value=NoVehicle;return;
            }
            var position=car.VehiclePosition.Value;bool found=false;Vector3 exit=position;
            for(int i=0;i<8;i++)
            {
                float yaw=car.VehicleYaw.Value+Mathf.PI*.5f+i*Mathf.PI*.25f;
                var candidate=position+new Vector3(Mathf.Sin(yaw),0,Mathf.Cos(yaw))*2.4f;
                if(!VehiclePointClear(WorldFactory.Instance.Arena,candidate,.4f))continue;
                Vector3 ray=candidate-position;
                if(Movement.WorldRay(WorldFactory.Instance.Arena,position+Vector3.up,ray.normalized,ray.magnitude)<ray.magnitude-.1f)continue;
                bool occupied=false;
                foreach(var actor in all)
                    if(actor!=this && actor.IsSpawned && actor.State.hp>0 && (actor.State.pos-candidate).sqrMagnitude<1f)occupied=true;
                if(occupied)continue;
                exit=candidate;found=true;break;
            }
            if(!found && !force){ConfigurationResultRpc("车旁空间不足，请挪车后下车");return;}
            if(car.VehicleDriver.Value==NetworkObjectId){car.VehicleDriver.Value=NoVehicle;car.VehicleSpeed.Value=0;}
            RidingVehicle.Value=NoVehicle;
            var state=State;state.pos=exit;state.vy=0;state.crouch=false;State=state;
            serverInputs.Clear();lastInput=default;SnapshotRpc(State);
        }
        void ClearVehicle(bool eject)
        {
            if(!IsServer)return;
            var driver=VehicleActor(VehicleDriver.Value);
            if(driver!=null && driver.RidingVehicle.Value==NetworkObjectId)
            {
                if(eject)driver.ExitVehicle(true);
                else driver.RidingVehicle.Value=NoVehicle;
            }
            VehicleDriver.Value=NoVehicle;VehicleExists.Value=false;VehicleSpeed.Value=0;
        }
        void ValidateVehicle()
        {
            if(!IsServer)return;
            if(IsDriving && (State.hp==0 || !VehicleGameplayActive))ExitVehicle(true);
            if(!VehicleExists.Value)return;
            var driver=VehicleActor(VehicleDriver.Value);
            if(driver==null || driver.State.hp==0 || driver.RidingVehicle.Value!=NetworkObjectId)
            {VehicleDriver.Value=NoVehicle;VehicleSpeed.Value=0;}
        }
        static bool VehiclePointClear(ArenaSpec arena,Vector3 point,float radius)
        {
            if(Mathf.Abs(point.x)>arena.width*.5f-radius || Mathf.Abs(point.z)>arena.depth*.5f-radius)return false;
            foreach(var block in arena.solids)
                if(block.bottom<1.8f && block.bottom+block.h>.1f && block.Overlaps(point.x,point.z,radius))return false;
            foreach(var block in arena.overhead)
                if(block.bottom<1.8f && block.h>.1f && block.Overlaps(point.x,point.z,radius))return false;
            return true;
        }
        static bool VehicleSpaceClear(Vector3 position,float yaw,NetworkFpsActor car)
        {
            var map=WorldFactory.Instance.Arena;
            var forward=new Vector3(Mathf.Sin(yaw),0,Mathf.Cos(yaw));
            for(int i=-1;i<=1;i++)
                if(!VehiclePointClear(map,position+forward*(i*.75f),.85f))return false;
            foreach(var actor in all)
            {
                if(!actor.IsSpawned)continue;
                if(actor.VehicleExists.Value && actor!=car && (actor.VehiclePosition.Value-position).sqrMagnitude<7.3f)return false;
                if(actor.State.hp>0 && actor.NetworkObjectId!=car.VehicleDriver.Value &&
                    (actor.State.pos-position).sqrMagnitude<2.89f)return false;
            }
            return true;
        }
        bool StepVehicle(ref PlayerState body,PlayerInput input)
        {
            if(!IsDriving)return false;
            var car=VehicleActor(RidingVehicle.Value);
            if(car==null || !car.VehicleExists.Value || car.VehicleDriver.Value!=NetworkObjectId)
            {
                if(IsServer)RidingVehicle.Value=NoVehicle;
                return false;
            }
            float dt=1f/Rulebook.TickRate;
            float speed=IsServer?car.VehicleSpeed.Value:predictedVehicleSpeed;
            float target=input.forward*(input.forward>=0f?9f:4f);
            speed=Mathf.MoveTowards(speed,target,dt*(Mathf.Abs(target)<Mathf.Abs(speed)?9f:4f));
            float yaw=body.yaw+input.strafe*1.5f*dt*Mathf.Clamp(speed/3f,-1f,1f);
            var position=body.pos-Vector3.up*VehicleSeatHeight;position.y=0;
            if(!VehicleSpaceClear(position,yaw,car))yaw=body.yaw;
            var motion=new Vector3(Mathf.Sin(yaw),0,Mathf.Cos(yaw))*speed*dt;
            int steps=Mathf.Max(1,Mathf.CeilToInt(motion.magnitude/.12f));
            for(int i=0;i<steps;i++)
            {
                var next=position+motion/steps;
                if(!VehicleSpaceClear(next,yaw,car)){speed=0f;break;}
                position=next;
            }
            body.pos=position+Vector3.up*VehicleSeatHeight;body.yaw=WrapYaw(yaw);body.pitch=input.pitch;
            body.vy=0;body.grounded=true;body.crouch=true;
            if(IsServer){car.VehiclePosition.Value=position;car.VehicleYaw.Value=body.yaw;car.VehicleSpeed.Value=speed;}
            else predictedVehicleSpeed=speed;
            return true;
        }
        float predictedVehicleSpeed;
        void UpdateVehiclePresentation()
        {
            if(!VehicleExists.Value)
            {
                if(vehicleVisual!=null){Destroy(vehicleVisual);vehicleVisual=null;}
            }
            else
            {
                if(vehicleVisual==null)CreateVehicleVisual();
                var target=VehiclePosition.Value;float yaw=VehicleYaw.Value;
                var driver=VehicleActor(VehicleDriver.Value);
                if(driver!=null && driver.IsLocalPlayer && !driver.IsServer && driver.RidingVehicle.Value==NetworkObjectId)
                {target=driver.predicted.pos-Vector3.up*VehicleSeatHeight;yaw=driver.predicted.yaw;}
                float blend=1f-Mathf.Exp(-18f*Time.deltaTime);
                if((vehicleVisual.transform.position-target).sqrMagnitude>25f)vehicleVisual.transform.position=target;
                else vehicleVisual.transform.position=Vector3.Lerp(vehicleVisual.transform.position,target,blend);
                vehicleVisual.transform.rotation=Quaternion.Slerp(vehicleVisual.transform.rotation,Quaternion.Euler(0,yaw*Mathf.Rad2Deg,0),blend);
                foreach(var wheel in vehicleWheels)wheel.Rotate(Vector3.up,VehicleSpeed.Value*Time.deltaTime*150f,Space.Self);
            }
            if(IsLocalPlayer && GameLauncher.Instance!=null && !GameLauncher.Instance.GameplayOverlay && VehicleGameplayActive && State.hp>0 && Input.GetKeyDown(KeyCode.E))ToggleVehicle();
        }
        void CreateVehicleVisual()
        {
            vehicleVisual=new GameObject("SummonedScoutVehicle");
            vehicleVisual.transform.position=VehiclePosition.Value;
            vehicleVisual.transform.rotation=Quaternion.Euler(0,VehicleYaw.Value*Mathf.Rad2Deg,0);
            Part("Chassis",PrimitiveType.Cube,new Vector3(0,.48f,0),new Vector3(1.25f,.3f,2.2f),"painted");
            Part("Hood",PrimitiveType.Cube,new Vector3(0,.79f,.65f),new Vector3(1.18f,.28f,.8f),"steel");
            Part("Seat",PrimitiveType.Cube,new Vector3(0,.65f,-.45f),new Vector3(.65f,.65f,.2f),"fabric");
            Part("RearRack",PrimitiveType.Cube,new Vector3(0,.83f,-.95f),new Vector3(1.2f,.12f,.4f),"steel");
            for(int side=0;side<2;side++)
            {
                float x=side==0?-.57f:.57f;
                Part("RollBar",PrimitiveType.Cube,new Vector3(x,1.15f,-.55f),new Vector3(.08f,1.2f,.08f),"steel");
                Part("Bumper",PrimitiveType.Cube,new Vector3(0,.45f,side==0?-1.2f:1.2f),new Vector3(1.45f,.13f,.12f),"steel");
                for(int axle=0;axle<2;axle++)
                {
                    var wheel=Part("Wheel",PrimitiveType.Cylinder,new Vector3(x*1.22f,.36f,axle==0?-.77f:.77f),new Vector3(.68f,.13f,.68f),"fabric");
                    wheel.localRotation=Quaternion.Euler(0,0,90);vehicleWheels[side*2+axle]=wheel;
                }
            }
            Part("RoofBar",PrimitiveType.Cube,new Vector3(0,1.73f,-.55f),new Vector3(1.2f,.08f,.08f),"steel");
        }
        Transform Part(string name,PrimitiveType shape,Vector3 position,Vector3 size,string material)
        {
            var part=GameObject.CreatePrimitive(shape);part.name=name;part.transform.SetParent(vehicleVisual.transform,false);
            part.transform.localPosition=position;part.transform.localScale=size;
            Destroy(part.GetComponent<Collider>());
            part.GetComponent<Renderer>().sharedMaterial=Resources.Load<Material>("RuntimeMaterials/"+material);
            return part.transform;
        }
        void DisposeVehicle()
        {
            if(IsServer){ExitVehicle(true);ClearVehicle(true);}
            if(vehicleVisual!=null)Destroy(vehicleVisual);
        }
        void OnGUI()
        {
            if(!IsLocalPlayer)return;
            vehicleActionRect=Rect.zero;
            if(GameLauncher.Instance==null || GameLauncher.Instance.GameplayOverlay || !VehicleGameplayActive || State.hp==0)return;
            if(!IsDriving && NearbyVehicle()==null)return;
            float scale=Mathf.Clamp(Screen.height/720f,.6f,3f),w=Screen.width/scale,h=Screen.height/scale;
            var previous=GUI.matrix;int depth=GUI.depth;GUI.depth=-30;
            GUI.matrix=Matrix4x4.TRS(Vector3.zero,Quaternion.identity,new Vector3(scale,scale,1));
            var rect=new Rect(w*.5f-85,h*.76f,170,44);
            vehicleActionRect=new Rect(rect.x*scale,Screen.height-rect.yMax*scale,rect.width*scale,rect.height*scale);
            if(GUI.Button(rect,IsDriving?"下车 / E":"驾驶侦察车 / E"))ToggleVehicle();
            if(IsDriving)GUI.Label(new Rect(w*.5f-180,h*.76f+49,360,30),"摇杆前后控制油门，左右控制转向");
            GUI.matrix=previous;GUI.depth=depth;
        }
        public static bool VehicleButtonContains(Vector2 point)
        {
            foreach(var actor in all)if(actor.IsLocalPlayer)return actor.vehicleActionRect.Contains(point);
            return false;
        }
    }
}
