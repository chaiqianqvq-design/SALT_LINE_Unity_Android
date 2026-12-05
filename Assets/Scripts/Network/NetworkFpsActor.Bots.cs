using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        public NetworkVariable<bool> Bot=new NetworkVariable<bool>(false);
        public NetworkVariable<byte> BotDifficulty=new NetworkVariable<byte>(1);
        public bool IsBot=>Bot.Value;
        public ulong ActorId=>IsBot?(ulong)(int.MaxValue-(int)NetworkObjectId):OwnerClientId;
        bool pendingBot;byte pendingDifficulty;string pendingName;
        NetworkFpsActor botTarget;Vector3 destination,lastBotPosition;
        readonly Queue<Vector3> botRoute=new Queue<Vector3>();
        float nextSense,nextPath,nextStrafe,strafe,reactAt,lastSeen,stuckTime,nextJump,botAimErrorYaw,botAimErrorPitch;
        bool hasDestination;int botSequence;
        float nextAimDrift;
        public void AddBot(string name,int difficulty)
        {
            if(IsLocalPlayer && HasPanel(MenuPanel.Training))AddBotRpc(name,difficulty);
        }
        [Rpc(SendTo.Server)]
        void AddBotRpc(string name,int difficulty,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId||IsBot)return;
            ExpireClassicAuthorization();
            if(!HasPanel(MenuPanel.Training)||!canSpawnClassicBot){BotAddedRpc(false,"添加小冉 的授权未同步或已停用");return;}
            bool added=SpawnBot((name??"").Trim(),difficulty);
            BotAddedRpc(added,added?"小冉已加入房间":"房间已满或名称不符合格式");
        }
        [Rpc(SendTo.Owner)]
        void BotAddedRpc(bool added,string message)
        {
            if(IsLocalPlayer)DeveloperDiagnostics.AccessFailed(message);
        }
        bool SpawnBot(string name,int difficulty)
        {
            if(!IsServer || difficulty<0 || difficulty>4 || GameLauncher.Instance==null ||
                all.Count>=GameLauncher.Instance.RoomCapacity || name==null)return false;
            name=name.Trim();
            if(name.Length==0 || name.Length>18 || System.Text.Encoding.UTF8.GetByteCount(name)>60 ||
                name.IndexOfAny(new[]{'<','>','\n','\r'})>=0)return false;
            var go=Instantiate(NetworkManager.NetworkConfig.PlayerPrefab);
            var actor=go.GetComponent<NetworkFpsActor>();
            actor.pendingBot=true;actor.pendingName=name;actor.pendingDifficulty=(byte)difficulty;
            go.GetComponent<NetworkObject>().Spawn();
            return true;
        }
        System.Collections.IEnumerator AnnouncePlayerJoin()
        {
            yield return null;
            float until=Time.realtimeSinceStartup+3f;
            while(IsSpawned && Callsign.Value.IsEmpty && !HasAdminName.Value && Time.realtimeSinceStartup<until)
                yield return null;
            if(IsSpawned && IsServer)JoinNoticeRpc(DisplayCallsign);
        }
        [Rpc(SendTo.ClientsAndHost)]
        void JoinNoticeRpc(string name)=>RoomCommunications.ReceiveText("房间",name+" 加入了房间",false);
        byte BotPrimary()=>NetworkRound.Instance!=null && NetworkRound.Instance.WeaponRule.Value==2?(byte)2:(byte)UnityEngine.Random.Range(0,3);
        PlayerInput BuildBotInput()
        {
            var state=State;float now=Time.time,dt=1f/Rulebook.TickRate;
            int level=BotDifficulty.Value;
            var tuning=CurrentBrainTuning;
            Vector3 eye=state.pos+Vector3.up*Rulebook.EyeHeight(state.crouch);
            if(now>=nextSense)
            {
                nextSense=now+.12f;
                NetworkFpsActor candidate=null;float best=float.PositiveInfinity;
                foreach(var actor in all)
                {
                    if(actor==this || !actor.IsSpawned || actor.State.hp==0 || IsTeammate(actor) ||
                        brainTask=="follow"&&actor.ActorId.ToString()==brainTarget)continue;
                    Vector3 point=actor.State.pos+Vector3.up*Rulebook.EyeHeight(actor.State.crouch);
                    Vector3 delta=point-eye;float distance=delta.magnitude;
                    float score=distance-(brainTask=="focus"&&actor.ActorId.ToString()==brainTarget?1000f:0f);
                    if(distance<70f && score<best && Movement.WorldRay(WorldFactory.Instance.Arena,eye,delta.normalized,distance)>=distance-.05f)
                    {
                        candidate=actor;best=score;
                        if(brainTask=="focus"&&actor.ActorId.ToString()==brainTarget)
                        {focusLastPosition=actor.State.pos;focusLastSeen=now;}
                    }
                }
                if(candidate!=botTarget)
                {
                    botTarget=candidate;reactAt=now+tuning.reactionMs*.001f;
                    float error=tuning.aimError;
                    botAimErrorYaw=UnityEngine.Random.Range(-error,error)*Mathf.Deg2Rad;
                    botAimErrorPitch=UnityEngine.Random.Range(-error,error)*Mathf.Deg2Rad;
                }
                if(candidate!=null){destination=candidate.State.pos;lastSeen=now;hasDestination=true;}
            }
            if(now>=nextAimDrift)
            {
                nextAimDrift=now+.45f;
                float drift=tuning.aimError*Mathf.Deg2Rad;
                botAimErrorYaw=UnityEngine.Random.Range(-drift,drift);
                botAimErrorPitch=UnityEngine.Random.Range(-drift,drift);
            }
            var input=new PlayerInput {sequence=++botSequence,yaw=state.yaw,pitch=state.pitch};
            bool visible=botTarget!=null && botTarget.IsSpawned && botTarget.State.hp>0;
            if(visible){var ray=botTarget.State.pos+Vector3.up*1.2f-eye;visible=Movement.WorldRay(WorldFactory.Instance.Arena,eye,ray.normalized,ray.magnitude)>=ray.magnitude-.05f;}
            var gun=Weapons.Get(state.weapon);
            if(visible)
            {
                Vector3 aim=botTarget.State.pos+Vector3.up*(botTarget.State.crouch?.95f:1.45f);
                Vector3 delta=aim-eye;float distance=delta.magnitude;
                float desiredYaw=Mathf.Atan2(delta.x,delta.z)+botAimErrorYaw;
                float desiredPitch=-Mathf.Atan2(delta.y,new Vector2(delta.x,delta.z).magnitude)+botAimErrorPitch;
                float speed=tuning.turnRate*dt;
                input.yaw=WrapYaw(state.yaw+Mathf.Clamp(Mathf.DeltaAngle(state.yaw*Mathf.Rad2Deg,desiredYaw*Mathf.Rad2Deg)*Mathf.Deg2Rad,-speed,speed));
                input.pitch=Mathf.Clamp(Mathf.MoveTowards(state.pitch,desiredPitch,speed),-1.49f,1.49f);
                int desiredWeapon=state.weapon;
                if(NetworkRound.Instance.WeaponRule.Value==1)desiredWeapon=Weapons.FirstKnife;
                else if(NetworkRound.Instance.WeaponRule.Value==2)desiredWeapon=distance<1.4f?Weapons.FirstKnife:2;
                else if(distance<1.3f)desiredWeapon=Weapons.FirstKnife;
                else if(distance<9f && state.primary==2 || state.primaryAmmo.Loaded==0 && state.pistol.Loaded>0)desiredWeapon=Weapons.FirstPistol;
                else desiredWeapon=state.primary;
                if(desiredWeapon!=state.weapon)input.equip=(byte)(desiredWeapon+1);
                if(!gun.Melee)input.flags|=Rulebook.Aim;
                float errorAngle=Vector3.Angle(Movement.Forward(input.yaw,input.pitch),delta.normalized);
                if(now>=reactAt && (gun.Melee || now%(tuning.burst+.22f+ActorId%3*.035f)<tuning.burst) && errorAngle<(gun.Melee?32f:level==0?4f:2.4f) && distance<gun.Range)
                    input.flags|=(byte)(Rulebook.Fire|Rulebook.Trigger);
                if(now>=nextStrafe){nextStrafe=now+UnityEngine.Random.Range(.6f,1.6f);strafe=UnityEngine.Random.value<.5f?-1f:1f;}
                if(gun.Melee || distance>42f)MoveBot(ref input,destination);
                else if(state.reloadUntil>state.tick || state.hp<35 || state.primary==2 && state.nextAttack>state.tick+6)
                {
                    if(now>=nextPath){destination=FindBotCover(eye,botTarget.State.pos);botRoute.Clear();nextPath=now+.9f;}
                    MoveBot(ref input,destination);
                }
                else {input.strafe=strafe*tuning.strafe;if(level>0 && Mathf.Sin(now*.8f+ActorId%7)>.5f)input.flags|=Rulebook.Crouch;}
            }
            else
            {
                if(!hasDestination || Vector3.Distance(state.pos,destination)<1.5f || now-lastSeen>6f)
                {
                    var points=WorldFactory.Instance.Arena.spawns;var point=points[UnityEngine.Random.Range(0,points.Length)];
                    destination=new Vector3(point.x,point.y,point.z);hasDestination=true;lastSeen=now;botRoute.Clear();
                }
                var objective=NetworkRound.Instance;
                if(objective!=null && objective.Demolition)
                {
                    if(objective.BombStage.Value==1)destination=objective.BombPosition.Value;
                    else if(objective.IsAttacker(this) && objective.Carrier.Value==ulong.MaxValue)destination=objective.BombPosition.Value;
                    else if(objective.Sites!=null && objective.Sites.Length>0)
                        destination=objective.Sites[(int)(ActorId%(ulong)objective.Sites.Length)];
                    if(objective.CanInteract(this)&&!HasBrainTask)return input;
                }
                MoveBot(ref input,destination);
                if(input.forward!=0 || input.strafe!=0)
                {
                    Vector3 look=BotWaypoint(destination)-state.pos;
                    input.yaw=WrapYaw(state.yaw+Mathf.Clamp(Mathf.DeltaAngle(state.yaw*Mathf.Rad2Deg,Mathf.Atan2(look.x,look.z)*Mathf.Rad2Deg)*Mathf.Deg2Rad,-.12f,.12f));
                    input.pitch=Mathf.MoveTowards(state.pitch,0f,.05f);
                }
                if(state.weapon!=state.primary && NetworkRound.Instance.WeaponRule.Value!=1)input.equip=(byte)(state.primary+1);
            }
            if(BrainDestination(out var instructedGoal,out bool holding) &&
                !(brainTask=="focus"&&visible&&botTarget.ActorId.ToString()==brainTarget))
            {
                input.forward=input.strafe=0f;
                if(!holding)
                {
                    MoveBot(ref input,instructedGoal);
                    if(!visible)
                    {
                        Vector3 look=BotWaypoint(instructedGoal)-state.pos;
                        input.yaw=WrapYaw(state.yaw+Mathf.Clamp(Mathf.DeltaAngle(state.yaw*Mathf.Rad2Deg,Mathf.Atan2(look.x,look.z)*Mathf.Rad2Deg)*Mathf.Deg2Rad,-.12f,.12f));
                    }
                }
            }
            if(!gun.Melee && state.Ammo<gun.Magazine && state.Reserve>0 && (state.Ammo==0 || !visible && state.Ammo<gun.Magazine*.6f))input.flags|=Rulebook.Reload;
            if((state.pos-lastBotPosition).sqrMagnitude<.0005f && Mathf.Abs(input.forward)+Mathf.Abs(input.strafe)>.3f)stuckTime+=dt;else stuckTime=0f;
            if(stuckTime>.7f && now>=nextJump){input.flags|=Rulebook.Jump;nextJump=now+2f;botRoute.Clear();}
            lastBotPosition=state.pos;return input;
        }
        static float WrapYaw(float value)=>Mathf.Repeat(value+Mathf.PI,Mathf.PI*2f)-Mathf.PI;
        Vector3 BotWaypoint(Vector3 goal)
        {
            if(botRoute.Count>0 && Vector3.Distance(State.pos,botRoute.Peek())<.7f)botRoute.Dequeue();
            return botRoute.Count>0?botRoute.Peek():goal;
        }
        void MoveBot(ref PlayerInput input,Vector3 goal)
        {
            var arena=WorldFactory.Instance.Arena;
            if(Time.time>=nextPath)
            {
                nextPath=Time.time+.7f;botRoute.Clear();
                foreach(var point in BotNavigation.Route(arena,State.pos,goal))botRoute.Enqueue(point);
            }
            Vector3 delta=BotWaypoint(goal)-State.pos;delta.y=0;
            if(delta.sqrMagnitude<.16f)return;
            delta.Normalize();float sin=Mathf.Sin(input.yaw),cos=Mathf.Cos(input.yaw);
            input.forward=delta.x*sin+delta.z*cos;input.strafe=delta.x*cos-delta.z*sin;
            if(botTarget==null || Weapons.Get(State.weapon).Melee)input.flags|=Rulebook.Sprint;
        }
        Vector3 FindBotCover(Vector3 eye,Vector3 enemy)
        {
            Vector3 best=State.pos;float distance=float.PositiveInfinity;
            for(int i=0;i<20;i++)
            {
                Vector3 point=State.pos+new Vector3(UnityEngine.Random.Range(-7f,7f),0,UnityEngine.Random.Range(-7f,7f));
                if(!BotNavigation.Clear(WorldFactory.Instance.Arena,point))continue;
                Vector3 ray=point+Vector3.up*.9f-(enemy+Vector3.up*1.5f);
                if(Movement.WorldRay(WorldFactory.Instance.Arena,enemy+Vector3.up*1.5f,ray.normalized,ray.magnitude)>=ray.magnitude-.1f)continue;
                float score=(point-State.pos).sqrMagnitude;if(score<distance){distance=score;best=point;}
            }
            return best;
        }
    }
    static class BotNavigation
    {
        static ArenaSpec cachedArena;
        static bool[] walkable;
        public static bool Clear(ArenaSpec map,Vector3 p)
        {
            if(Mathf.Abs(p.x)>map.width*.5f-.6f || Mathf.Abs(p.z)>map.depth*.5f-.6f)return false;
            foreach(var block in map.solids)
                if(block.bottom<1.8f && block.bottom+block.h>.1f && block.Overlaps(p.x,p.z,.42f))return false;
            return true;
        }
        public static List<Vector3> Route(ArenaSpec map,Vector3 from,Vector3 to)
        {
            int width=Mathf.CeilToInt(map.width),depth=Mathf.CeilToInt(map.depth);
            int Cell(Vector3 p)=>Mathf.Clamp(Mathf.FloorToInt(p.z+map.depth*.5f),0,depth-1)*width+Mathf.Clamp(Mathf.FloorToInt(p.x+map.width*.5f),0,width-1);
            Vector3 Point(int cell)=>new Vector3(cell%width+.5f-map.width*.5f,0,cell/width+.5f-map.depth*.5f);
            if(cachedArena!=map)
            {
                cachedArena=map;walkable=new bool[width*depth];
                for(int cell=0;cell<walkable.Length;cell++)walkable[cell]=Clear(map,Point(cell));
            }
            int start=Cell(from),goal=Cell(to),best=start;float bestDistance=(Point(start)-to).sqrMagnitude;
            var parent=new int[width*depth];for(int i=0;i<parent.Length;i++)parent[i]=-1;
            var queue=new Queue<int>();queue.Enqueue(start);parent[start]=start;
            while(queue.Count>0)
            {
                int cell=queue.Dequeue();float distance=(Point(cell)-to).sqrMagnitude;
                if(distance<bestDistance){best=cell;bestDistance=distance;}if(cell==goal)break;
                for(int direction=0;direction<4;direction++)
                {
                    int next=direction==0?cell-1:direction==1?cell+1:direction==2?cell-width:cell+width;
                    if(next<0 || next>=parent.Length || parent[next]>=0 || Mathf.Abs(next%width-cell%width)+Mathf.Abs(next/width-cell/width)!=1 || !walkable[next])continue;
                    parent[next]=cell;queue.Enqueue(next);
                }
            }
            var result=new List<Vector3>();for(int cell=best;cell!=start;cell=parent[cell])result.Add(Point(cell));
            result.Reverse();return result;
        }
    }
}
