using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        Quaternion upperPoseBase;
        bool upperPoseApplied;

        void AlignWorldFirearm(GameObject item,WeaponSpec spec)
        {
            string idle=spec.Kind==WeaponClass.Pistol?"pistol_idle":"rifle_idle";
            string resume=activeClip;
            bool sampled=characterAnimation!=null && characterAnimation.GetClip(idle)!=null;
            if(sampled)
            {
                characterAnimation.Play(idle);
                characterAnimation[idle].time=0f;
                characterAnimation.Sample();
            }
            // The supplied firearms have a -Z barrel. Calibrate in a known holding pose,
            // then retain the socket's local transform while the hand animates.
            Vector3 forward=transform.forward;
            if(sampled && spec.Kind!=WeaponClass.Pistol && leftHand!=null)
            {
                Vector3 support=leftHand.position-rightHand.position;
                if(support.sqrMagnitude>.01f && Vector3.Dot(support,transform.forward)>0f)
                    forward=support.normalized;
            }
            worldItem.rotation=Quaternion.LookRotation(forward,transform.up);
            item.transform.localRotation=Quaternion.Euler(0,180f,0)*item.transform.localRotation;
            CenterItemOnGrip(item,worldItem,false);
            if(sampled && !string.IsNullOrEmpty(resume) && characterAnimation.GetClip(resume)!=null)
                characterAnimation.Play(resume);
        }

        void RestoreUpperPose()
        {
            if(upperPoseApplied && upperBody!=null)upperBody.localRotation=upperPoseBase;
            upperPoseApplied=false;
        }

        void LateUpdate()
        {
            if(!IsSpawned || upperBody==null || characterAnimation==null || !characterAnimation.enabled)return;
            var state=IsOwner && !IsServer?predicted:State;
            if(state.hp==0)return;
            upperPoseBase=upperBody.localRotation;
            float left=Mathf.Clamp01((remoteShotUntil-Time.time)/.16f);
            float kick=Weapons.Get(state.weapon).Melee?0f:Mathf.Sin((1f-left)*Mathf.PI)*1.6f;
            float pitch=Mathf.Clamp(state.pitch*Mathf.Rad2Deg,-55f,55f)*.65f-kick;
            upperBody.rotation=Quaternion.AngleAxis(pitch,transform.right)*upperBody.rotation;
            upperPoseApplied=true;
        }
    }
}
