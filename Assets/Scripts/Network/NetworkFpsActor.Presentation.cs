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

        // Camera-space grip positions and wrist angles. The contact pose is crossed at
        // speed, then the hand decelerates into the follow-through before returning.
        sealed class KnifeMotion
        {
            readonly struct Pose
            {
                public readonly Vector3 Position,Angles;
                public Pose(Vector3 position,Vector3 angles){Position=position;Angles=angles;}
                public Pose(float x,float y,float z,float pitch,float yaw,float roll)
                    :this(new Vector3(x,y,z),new Vector3(pitch,yaw,roll)){}
                public static Pose operator +(Pose a,Pose b)=>new Pose(a.Position+b.Position,a.Angles+b.Angles);
                public static Pose operator -(Pose a,Pose b)=>new Pose(a.Position-b.Position,a.Angles-b.Angles);
                public static Pose operator *(Pose a,float t)=>new Pose(a.Position*t,a.Angles*t);
            }

            readonly Pose draw,windup,contact,finish;
            readonly bool alternate;
            public readonly float DrawSeconds;
            KnifeMotion(float drawSeconds,bool alternate,Pose draw,Pose windup,Pose contact,Pose finish)
            {
                DrawSeconds=drawSeconds;
                this.alternate=alternate;
                this.draw=draw;
                this.windup=windup;
                this.contact=contact;
                this.finish=finish;
            }

            // The butterfly's blade and handles also play the imported folding clips.
            static readonly KnifeMotion Butterfly=new KnifeMotion(.32f,true,
                new Pose(.045f,-.14f,-.06f,28,-14,33),new Pose(.036f,-.018f,-.035f,10,-14,17),
                new Pose(-.075f,.048f,.070f,-12,21,-18),new Pose(-.13f,.032f,.035f,-8,37,-32));
            static readonly KnifeMotion Karambit=new KnifeMotion(.21f,true,
                new Pose(.075f,-.10f,.012f,4,32,-65),new Pose(-.043f,.024f,-.015f,-8,25,-26),
                new Pose(.066f,-.024f,.070f,4,-28,30),new Pose(.118f,.009f,.025f,-4,-49,61));
            static readonly KnifeMotion Bayonet=new KnifeMotion(.29f,false,
                new Pose(.035f,-.15f,-.09f,36,8,12),new Pose(.019f,-.035f,-.075f,14,-7,8),
                new Pose(-.027f,.018f,.140f,-7,3,-4),new Pose(-.030f,.024f,.182f,-9,4,-6));

            public static KnifeMotion For(string model)=>model=="m9"?Bayonet:
                model=="karambit-sapphire"?Karambit:Butterfly;

            static Pose Hermite(Pose start,Pose end,Pose tangentIn,Pose tangentOut,float t)
            {
                float t2=t*t,t3=t2*t;
                return start*(2*t3-3*t2+1)+end*(3*t2-2*t3)+tangentIn*(t3-2*t2+t)+tangentOut*(t3-t2);
            }

            public void Sample(float t,float contactTime,bool reverse,float drawWeight,out Vector3 position,out Vector3 angles)
            {
                float ready=contactTime*.48f;
                float end=contactTime+.18f;
                Pose velocity=(finish-windup)*(1f/(end-ready));
                Pose action;
                if(t<ready)action=windup*Mathf.SmoothStep(0f,1f,t/ready);
                else if(t<contactTime)action=Hermite(windup,contact,default,velocity*(contactTime-ready),
                    Mathf.InverseLerp(ready,contactTime,t));
                else if(t<end)action=Hermite(contact,finish,velocity*(end-contactTime),default,
                    Mathf.InverseLerp(contactTime,end,t));
                else action=finish*(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(end,1f,t)));

                position=action.Position;
                angles=action.Angles;
                if(alternate && reverse){position.x=-position.x;angles.y=-angles.y;angles.z=-angles.z;}
                position+=draw.Position*drawWeight;
                angles+=draw.Angles*drawWeight;
            }
        }

        void AttachViewGloves(ViewWeapon view,WeaponSpec spec,float scale)
        {
            if(characterAnimation==null || !characterAnimation.enabled || rightHand==null || leftHand==null)return;
            string pose=spec.Melee?"knife_idle":spec.Kind==WeaponClass.Pistol?"pistol_idle":"rifle_idle";
            var clip=characterAnimation.GetClip(pose);
            if(clip==null)return;
            foreach(var skin in visual.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if(!skin.name.Contains("default_gloves"))continue;
                clip.SampleAnimation(characterAnimation.gameObject,0f);
                Vector3 forward=transform.forward;
                Vector3 support=leftHand.position-rightHand.position;
                if((spec.Kind==WeaponClass.Rifle || spec.Kind==WeaponClass.Sniper) &&
                    Vector3.Dot(support,forward)>.01f)forward=support.normalized;
                Quaternion inverse=Quaternion.Inverse(Quaternion.LookRotation(forward,transform.up));
                Transform holder=view.Model.transform;
                Transform[] bones=skin.bones;
                Vector3 PalmCenter(Transform wrist,string finger)
                {
                    foreach(var bone in bones)
                        if(bone!=null && bone.name==finger)return Vector3.Lerp(wrist.position,bone.position,.75f);
                    return wrist.position;
                }
                Transform MakePalm(string name,Vector3 center)
                {
                    var palm=new GameObject(name).transform;
                    palm.SetParent(holder,false);
                    palm.localPosition=inverse*(center-rightHand.position)*scale;
                    return palm;
                }
                view.SupportPalm=MakePalm("SupportPalm",PalmCenter(leftHand,"finger_middle_0_L"));
                view.TriggerPalm=MakePalm("TriggerPalm",PalmCenter(rightHand,"finger_middle_0_R"));
                view.SupportRest=view.SupportPalm.localPosition;
                view.TriggerRest=view.TriggerPalm.localPosition;

                // Keep the imported bind poses and material. Copy the sampled finger bones
                // once so the view can move each hand without animating the world character.
                var copies=new Transform[bones.Length];
                for(int i=0;i<bones.Length;i++)
                {
                    var bone=bones[i];
                    if(bone==null)continue;
                    var palm=bone.name.Contains("_L")?view.SupportPalm:view.TriggerPalm;
                    var copy=new GameObject(bone.name).transform;
                    copy.SetParent(palm,false);
                    copy.localPosition=inverse*(bone.position-rightHand.position)*scale-palm.localPosition;
                    copy.localRotation=inverse*bone.rotation;
                    copy.localScale=bone.lossyScale*scale;
                    copies[i]=copy;
                }
                var hands=new GameObject("ViewGloves");
                hands.layer=ViewModelLayer;
                hands.transform.SetParent(holder,false);
                hands.transform.localPosition=inverse*(skin.transform.position-rightHand.position)*scale;
                hands.transform.localRotation=inverse*skin.transform.rotation;
                hands.transform.localScale=skin.transform.lossyScale*scale;
                var renderer=hands.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh=skin.sharedMesh;
                renderer.bones=copies;
                renderer.rootBone=holder;
                renderer.sharedMaterials=skin.sharedMaterials;
                renderer.updateWhenOffscreen=true;
                renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
                characterAnimation.Sample();
                return;
            }
        }

        static float Window(float t,float enter,float held,float release,float end)
        {
            return Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(enter,held,t))*
                (1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(release,end,t)));
        }

        static void AnimateWeaponHands(ViewWeapon view,WeaponSpec spec,float reload,float cycle,float kick)
        {
            if(spec.Melee)return;
            var holder=view.Model.transform;
            float catchMag=Window(reload,.04f,.22f,.77f,.96f);
            float extract=Window(reload,.23f,.43f,.57f,.76f);
            if(view.Magazine!=null)
            {
                float travel=spec.Kind==WeaponClass.Pistol?.14f:.19f;
                view.Magazine.localPosition=view.MagazineRest+view.MagazineDirection*(travel*extract);
                if(view.SupportPalm!=null)
                {
                    Vector3 grip=holder.InverseTransformPoint(view.Magazine.position)+new Vector3(-.015f,-.025f,0);
                    view.SupportPalm.localPosition=Vector3.Lerp(view.SupportRest,grip,catchMag);
                    view.SupportPalm.localRotation=Quaternion.Euler(-12f*catchMag,6f*catchMag,18f*catchMag);
                }
            }
            if(view.Action==null)return;
            if(spec.Kind!=WeaponClass.Sniper)
            {
                view.Action.localPosition=view.ActionRest+view.ActionDirection*(.028f*kick);
                return;
            }
            // Reload can supersede a shot cycle. Finish the magazine gesture first.
            float phase=reload>0f?Mathf.InverseLerp(.77f,1f,reload):cycle;
            float grasp=Window(phase,.07f,.21f,.72f,.91f);
            float lift=Window(phase,.21f,.32f,.61f,.72f);
            float pull=Window(phase,.32f,.45f,.49f,.61f);
            view.Action.localPosition=view.ActionRest+view.ActionDirection*(.085f*pull);
            view.Action.localRotation=Quaternion.AngleAxis(-54f*lift,view.BoltAxis)*view.ActionRotation;
            if(view.TriggerPalm==null)return;
            Vector3 knob=holder.InverseTransformPoint(view.Action.position)+
                Quaternion.AngleAxis(-54f*lift,Vector3.forward)*new Vector3(.042f,.003f,0);
            view.TriggerPalm.localPosition=Vector3.Lerp(view.TriggerRest,knob,grasp);
            view.TriggerPalm.localRotation=Quaternion.Euler(-10f*grasp,12f*grasp,-28f*lift);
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
