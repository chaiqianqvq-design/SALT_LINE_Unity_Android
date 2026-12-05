using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    // In-scene NetworkObject. Only the host increments time or declares a winner.
    public partial class NetworkRound : NetworkBehaviour
    {
        public static NetworkRound Instance { get; private set; }
        public NetworkVariable<int> ArenaIndex = new NetworkVariable<int>(0);
        public NetworkVariable<int> Phase = new NetworkVariable<int>(0); // 0 lobby, 1 live, 2 ended
        public NetworkVariable<int> Tick = new NetworkVariable<int>(0);
        public NetworkVariable<int> Winner = new NetworkVariable<int>(-1);
        public NetworkVariable<int> DurationSeconds = new NetworkVariable<int>(240);
        public NetworkVariable<int> KillTarget = new NetworkVariable<int>(12);
        public NetworkVariable<int> Mode = new NetworkVariable<int>(0);
        public NetworkVariable<int> CtScore = new NetworkVariable<int>(0);
        public NetworkVariable<int> TScore = new NetworkVariable<int>(0);
        public NetworkVariable<int> WinningTeam = new NetworkVariable<int>(-1);
        public NetworkVariable<int> WeaponRule=new NetworkVariable<int>(0);
        public string RuleName => WeaponRule.Value==1?"刀战":WeaponRule.Value==2?"狙击战":"标准";
        public bool AllowsWeapon(int id)=>id>=0 && id<Weapons.Count && (WeaponRule.Value==1?id>=Weapons.FirstKnife:WeaponRule.Value==2?id==2 || id>=Weapons.FirstKnife:true);
        public void SetHostWeaponRule(int rule){if(IsServer && Phase.Value==0)WeaponRule.Value=Mathf.Clamp(rule,0,2);}
        public void ApplyLoadout(ref PlayerState state)
        {
            if(WeaponRule.Value==2 && state.primary!=2){state.primary=2;state.primaryAmmo=new AmmoState(2);}
            if(!AllowsWeapon(state.weapon))state.weapon=WeaponRule.Value==1?Weapons.FirstKnife:(byte)2;
        }
        public bool FreeForAll => Mode.Value==1;
        public bool Demolition=>Mode.Value==2;
        public string ModeName => Demolition?"爆破":FreeForAll?"个人乱斗":"阵营作战";
        public void SetHostMode(int mode)
        {
            if(IsServer && Phase.Value==0)Mode.Value=Mathf.Clamp(mode,0,2);
        }
        public int SecondsLeft => Demolition?BombSecondsLeft:Mathf.Max(0,DurationSeconds.Value-Tick.Value/Rulebook.TickRate);
        void Awake() { Instance=this; }
        public override void OnNetworkSpawn()
        {
            if(IsServer && WorldFactory.Instance!=null && WorldFactory.Instance.Index>=0)
                ArenaIndex.Value=WorldFactory.Instance.Index;
            ArenaIndex.OnValueChanged += MapChanged;
            MapChanged(-1,ArenaIndex.Value);
        }
        public override void OnNetworkDespawn() { ArenaIndex.OnValueChanged -= MapChanged; }
        void MapChanged(int before,int after) { WorldFactory.Instance?.Build(after); }
        public void ConfigureHost(int map,int seconds=240,int kills=12,int mode=0,int weaponRule=0)
        {
            if(!IsServer) return;
            ArenaIndex.Value=Mathf.Clamp(map,0,Arenas.Count-1);
            DurationSeconds.Value=Mathf.Clamp(seconds,60,1800);
            KillTarget.Value=Mathf.Clamp(kills,5,100);
            Phase.Value=0;Tick.Value=0;Winner.Value=-1;WinningTeam.Value=-1;
            WeaponRule.Value=Mathf.Clamp(weaponRule,0,2);
            Mode.Value=Mathf.Clamp(mode,0,2);CtScore.Value=0;TScore.Value=0;
            WorldFactory.Instance?.Build(map);
        }
        public void StartMatch()
        {
            if(!IsServer) return;
            if(Phase.Value==1)return;
            Winner.Value=-1;WinningTeam.Value=-1;CtScore.Value=0;TScore.Value=0;
            Tick.Value=0;Phase.Value=1;
            if(Demolition)
            {
                foreach(var actor in NetworkFpsActor.All)
                    if(actor.IsSpawned){var clean=actor.State;clean.kills=0;clean.deaths=0;actor.State=clean;}
                BombRound.Value=0;BeginBombRound();AnnounceRoundRpc(true);return;
            }
            AnnounceRoundRpc(true);
            foreach(NetworkFpsActor actor in FindObjectsByType<NetworkFpsActor>(FindObjectsSortMode.None))
                actor.ResetForMatch();
        }
        void FixedUpdate()
        {
            if(!IsSpawned || !IsServer || Phase.Value!=1) return;
            Tick.Value++;
            if(Demolition){StepBombRound();return;}
            if(Tick.Value>=DurationSeconds.Value*Rulebook.TickRate) Finish();
        }
        public void RecordKill(NetworkFpsActor actor)
        {
            if(!IsServer || Phase.Value!=1 || Demolition)return;
            int score=actor.State.kills;
            if(!FreeForAll)
            {
                if(actor.IsCt){CtScore.Value++;score=CtScore.Value;}
                else {TScore.Value++;score=TScore.Value;}
            }
            if(score>=KillTarget.Value)Finish();
        }
        void Finish()
        {
            if(!IsServer || Phase.Value!=1) return;
            Phase.Value=2;
            Winner.Value=-1;WinningTeam.Value=-1;
            if(FreeForAll)
            {
                int highest=-1,winner=-1;
                foreach(var p in NetworkFpsActor.All)
                {
                    if(!p.IsSpawned)continue;
                    if(p.State.kills>highest){highest=p.State.kills;winner=(int)p.ActorId;}
                    else if(p.State.kills==highest)winner=-1;
                }
                Winner.Value=winner;
            }
            else if(CtScore.Value!=TScore.Value)WinningTeam.Value=CtScore.Value>TScore.Value?0:1;
            AnnounceRoundRpc(false);
        }
        [Rpc(SendTo.ClientsAndHost)]
        void AnnounceRoundRpc(bool start) {CombatFeedback.Round(start);}
    }
}
