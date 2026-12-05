using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkRound
    {
        public NetworkVariable<int> BombRound=new NetworkVariable<int>(0);
        public NetworkVariable<int> BombStage=new NetworkVariable<int>(0); // 0 carry/drop, 1 planted, 2 break
        public NetworkVariable<ulong> Carrier=new NetworkVariable<ulong>(ulong.MaxValue);
        public NetworkVariable<Vector3> BombPosition=new NetworkVariable<Vector3>();
        public NetworkVariable<int> BombDeadline=new NetworkVariable<int>(0);
        public NetworkVariable<int> RoundStarted=new NetworkVariable<int>(0);
        public NetworkVariable<int> InteractionTicks=new NetworkVariable<int>(0);
        public NetworkVariable<ulong> Interactor=new NetworkVariable<ulong>(ulong.MaxValue);
        public NetworkVariable<int> RoundWinner=new NetworkVariable<int>(-1);
        readonly Dictionary<ulong,float> interactionUntil=new Dictionary<ulong,float>();
        Vector3 interactionOrigin;
        bool hadAttackers,hadDefenders;
        public bool BombIntermission=>Demolition && BombStage.Value==2;
        public int AttackingTeam=>BombRound.Value<6?1:0;
        public bool IsAttacker(NetworkFpsActor actor)=>actor.Team.Value==AttackingTeam;
        public int BombSecondsLeft=>Mathf.Max(0,((BombStage.Value==1||BombStage.Value==2?BombDeadline.Value:RoundStarted.Value+100*Rulebook.TickRate)-Tick.Value+Rulebook.TickRate-1)/Rulebook.TickRate);
        public Vector3[] Sites=>WorldFactory.Instance?.Arena?.bombSites;
        public bool NearSite(Vector3 position)
        {
            if(Sites==null)return false;
            foreach(var site in Sites)if(Vector3.Distance(position,site)<3f)return true;
            return false;
        }
        public string ObjectiveText=>BombStage.Value==2?(RoundWinner.Value==0?"蓝方赢得本回合":"橙方赢得本回合"):
            BombStage.Value==1?"炸弹已安装 · 防守方前往拆除":"进攻方安装炸弹 · 防守方守住 A / B";
        void BeginBombRound()
        {
            BombStage.Value=0;RoundStarted.Value=Tick.Value;Carrier.Value=ulong.MaxValue;
            InteractionTicks.Value=0;Interactor.Value=ulong.MaxValue;interactionUntil.Clear();
            hadAttackers=hadDefenders=false;RoundWinner.Value=-1;
            foreach(var actor in NetworkFpsActor.All)
            {
                if(!actor.IsSpawned)continue;
                actor.ResetForBombRound();
                if(IsAttacker(actor)){hadAttackers=true;if(Carrier.Value==ulong.MaxValue)Carrier.Value=actor.NetworkObjectId;}
                else hadDefenders=true;
            }
            BombPosition.Value=WorldFactory.Instance.Arena.spawns.Length>0?
                new Vector3(WorldFactory.Instance.Arena.spawns[0].x,0,WorldFactory.Instance.Arena.spawns[0].z):Vector3.zero;
        }
        [Rpc(SendTo.Server,RequireOwnership=false)]
        public void HoldBombRpc(RpcParams rpc=default)
        {
            if(!IsServer || !Demolition || Phase.Value!=1 || BombIntermission)return;
            if(NetworkManager.ConnectedClients.TryGetValue(rpc.Receive.SenderClientId,out var client) && client.PlayerObject!=null)
            {
                var actor=client.PlayerObject.GetComponent<NetworkFpsActor>();
                if(actor!=null && actor.IsSpawned && actor.State.hp>0)interactionUntil[actor.NetworkObjectId]=Time.unscaledTime+.25f;
            }
        }
        public bool CanInteract(NetworkFpsActor actor)
        {
            if(!Demolition || Phase.Value!=1 || BombIntermission || actor.State.hp==0 || actor.IsDriving)return false;
            if(BombStage.Value==0)return IsAttacker(actor) && Carrier.Value==actor.NetworkObjectId && NearSite(actor.State.pos);
            var delta=BombPosition.Value-actor.State.pos;
            return !IsAttacker(actor) && delta.magnitude<2.4f &&
                Movement.WorldRay(WorldFactory.Instance.Arena,actor.State.pos+Vector3.up,delta.normalized,delta.magnitude)>=delta.magnitude-.1f;
        }
        void StepBombRound()
        {
            if(BombIntermission)
            {
                if(Tick.Value>=BombDeadline.Value){BombRound.Value++;BeginBombRound();}
                return;
            }
            int attackers=0,defenders=0;NetworkFpsActor carrier=null,operatorActor=null;
            foreach(var actor in NetworkFpsActor.All)
            {
                if(!actor.IsSpawned)continue;
                if(actor.NetworkObjectId==Carrier.Value)carrier=actor;
                if(actor.State.hp==0)continue;
                if(IsAttacker(actor)){attackers++;hadAttackers=true;}else {defenders++;hadDefenders=true;}
                bool holds=actor.IsBot || interactionUntil.TryGetValue(actor.NetworkObjectId,out float until) && until>=Time.unscaledTime;
                if(holds && actor.ObjectiveInteractionAllowed && CanInteract(actor) && (Interactor.Value==actor.NetworkObjectId || operatorActor==null))operatorActor=actor;
            }
            if(BombStage.Value==0)
            {
                if(carrier!=null)BombPosition.Value=carrier.State.pos;
                if(carrier==null || carrier.State.hp==0)Carrier.Value=ulong.MaxValue;
                if(Carrier.Value==ulong.MaxValue)
                    foreach(var actor in NetworkFpsActor.All)
                        if(actor.IsSpawned && actor.State.hp>0 && IsAttacker(actor) && Vector3.Distance(actor.State.pos,BombPosition.Value)<1.6f)
                        {Carrier.Value=actor.NetworkObjectId;break;}
            }
            if(BombStage.Value==1 && Tick.Value>=BombDeadline.Value){EndBombRound(AttackingTeam);return;}
            if(hadAttackers && hadDefenders)
            {
                if(defenders==0){EndBombRound(AttackingTeam);return;}
                if(attackers==0 && BombStage.Value==0){EndBombRound(1-AttackingTeam);return;}
            }
            if(BombStage.Value==0 && BombSecondsLeft==0){EndBombRound(1-AttackingTeam);return;}
            if(operatorActor==null){Interactor.Value=ulong.MaxValue;InteractionTicks.Value=0;return;}
            if(Interactor.Value!=operatorActor.NetworkObjectId || Vector3.Distance(interactionOrigin,operatorActor.State.pos)>.35f)
            {
                Interactor.Value=operatorActor.NetworkObjectId;InteractionTicks.Value=0;interactionOrigin=operatorActor.State.pos;
            }
            InteractionTicks.Value++;
            int required=(BombStage.Value==0?3:7)*Rulebook.TickRate;
            if(InteractionTicks.Value<required)return;
            InteractionTicks.Value=0;Interactor.Value=ulong.MaxValue;
            if(BombStage.Value==1){EndBombRound(1-AttackingTeam);return;}
            BombPosition.Value=operatorActor.State.pos;Carrier.Value=ulong.MaxValue;
            BombStage.Value=1;BombDeadline.Value=Tick.Value+40*Rulebook.TickRate;
        }
        void EndBombRound(int team)
        {
            RoundWinner.Value=team;
            if(team==0)CtScore.Value++;else TScore.Value++;
            InteractionTicks.Value=0;Interactor.Value=ulong.MaxValue;BombStage.Value=2;
            BombDeadline.Value=Tick.Value+5*Rulebook.TickRate;
            if(CtScore.Value>=7 || TScore.Value>=7)
            {WinningTeam.Value=team;Phase.Value=2;AnnounceRoundRpc(false);}
        }
    }
}
