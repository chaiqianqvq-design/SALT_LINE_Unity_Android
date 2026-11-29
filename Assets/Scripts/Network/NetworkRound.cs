using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    // In-scene NetworkObject. Only the host increments time or declares a winner.
    public class NetworkRound : NetworkBehaviour
    {
        public static NetworkRound Instance { get; private set; }
        public NetworkVariable<int> ArenaIndex = new NetworkVariable<int>(0);
        public NetworkVariable<int> Phase = new NetworkVariable<int>(0); // 0 lobby, 1 live, 2 ended
        public NetworkVariable<int> Tick = new NetworkVariable<int>(0);
        public NetworkVariable<int> Winner = new NetworkVariable<int>(-1);
        public NetworkVariable<int> DurationSeconds = new NetworkVariable<int>(240);
        public NetworkVariable<int> KillTarget = new NetworkVariable<int>(12);
        private float elapsed;
        public int SecondsLeft => Mathf.Max(0,DurationSeconds.Value-Tick.Value/Rulebook.TickRate);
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
        public void ConfigureHost(int map,int seconds=240,int kills=12)
        {
            if(!IsServer) return;
            ArenaIndex.Value=Mathf.Clamp(map,0,Arenas.Count-1);
            DurationSeconds.Value=Mathf.Clamp(seconds,60,1800);
            KillTarget.Value=Mathf.Clamp(kills,5,100);
            Phase.Value=0;Tick.Value=0;Winner.Value=-1;
            WorldFactory.Instance?.Build(map);
        }
        public void StartMatch()
        {
            if(!IsServer) return;
            int connected=NetworkManager.ConnectedClientsIds.Count;
            if(connected<2 && !GameLauncher.Practice) return;
            Winner.Value=-1; Tick.Value=0;Phase.Value=1;elapsed=0;
            AnnounceRoundRpc(true);
            foreach(NetworkFpsActor actor in FindObjectsByType<NetworkFpsActor>(FindObjectsSortMode.None))
                actor.ResetForMatch();
        }
        void FixedUpdate()
        {
            if(!IsSpawned || !IsServer || Phase.Value!=1) return;
            Tick.Value++;
            if(Tick.Value>=DurationSeconds.Value*Rulebook.TickRate) Finish();
        }
        public void CheckWinner(NetworkFpsActor actor)
        {
            if(IsServer && Phase.Value==1 && actor.State.kills>=KillTarget.Value) Finish();
        }
        void Finish()
        {
            if(!IsServer || Phase.Value!=1) return;
            Phase.Value=2;
            int highest=-1, winner=-1;
            foreach(var p in FindObjectsByType<NetworkFpsActor>(FindObjectsSortMode.None))
                if(p.State.kills>highest) {highest=p.State.kills;winner=(int)p.OwnerClientId;}
            Winner.Value=winner;
            AnnounceRoundRpc(false);
        }
        [Rpc(SendTo.ClientsAndHost)]
        void AnnounceRoundRpc(bool start) {CombatFeedback.Round(start);}
    }
}
