using UnityEngine;
namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        float nextBombRequest;
        public bool ObjectiveInteractionAllowed=>!IsDriving && State.grounded && State.reloadUntil<=State.tick &&
            (lastInput.flags&(Rulebook.Fire|Rulebook.Trigger|Rulebook.Jump))==0 &&
            Mathf.Abs(lastInput.forward)+Mathf.Abs(lastInput.strafe)<.2f;
        public void HoldBombInteraction()
        {
            if(!IsLocalPlayer || Time.unscaledTime<nextBombRequest)return;
            nextBombRequest=Time.unscaledTime+.10f;
            NetworkRound.Instance?.HoldBombRpc();
        }
        public void ResetForBombRound()
        {
            if(!IsServer)return;
            var previous=State;ResetForMatch();var fresh=State;
            fresh.kills=previous.kills;fresh.deaths=previous.deaths;State=fresh;
        }
    }
}
