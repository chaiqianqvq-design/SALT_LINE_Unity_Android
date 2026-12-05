using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        public string LastKillerId {get;private set;}="";
        string brainTask="",brainTarget="";
        Vector3 brainGoal,focusLastPosition;
        float focusLastSeen=-100f;
        BrainTuning commandTuning,defaultTuning;
        int defaultTuningTier=-1;
        static readonly string[] BrainActions={"focus","follow","guard","move","attack_site","defend_site","cancel","difficulty"};
        bool HasBrainTask=>brainTask.Length>0;
        static readonly float[,] BrainRanges={
            {550,850,3.5f,5,1.8f,3,.16f,.35f,.2f,.35f,.15f,.3f},
            {420,650,2.4f,3.8f,2.5f,3.7f,.22f,.42f,.3f,.45f,.3f,.5f},
            {300,450,1.4f,2.4f,3.5f,4.6f,.3f,.55f,.4f,.6f,.4f,.65f},
            {220,340,.9f,1.6f,4.3f,5.5f,.4f,.7f,.5f,.7f,.55f,.8f},
            {180,260,.55f,1,5.1f,6.2f,.55f,.85f,.55f,.8f,.7f,.9f}
        };
        BrainTuning CurrentBrainTuning
        {
            get
            {
                int tier=Mathf.Clamp(BotDifficulty.Value,0,4);
                if(commandTuning!=null)return commandTuning;
                if(defaultTuningTier!=tier)
                {
                    defaultTuning=new BrainTuning{reactionMs=Mid(0),aimError=Mid(2),turnRate=Mid(4),burst=Mid(6),strafe=Mid(8),recoil=Mid(10)};
                    defaultTuningTier=tier;
                }
                return defaultTuning;
                float Mid(int column)=>(BrainRanges[tier,column]+BrainRanges[tier,column+1])*.5f;
            }
        }
        public bool ApplyBrainOrder(BrainOrder order)
        {
            if(!IsServer || !IsBot || !IsSpawned || order==null || order.team>=0&&order.team!=Team.Value)return false;
            if(order.difficulty<0 || order.difficulty>5)return false;
            if(Array.IndexOf(BrainActions,order.action)<0)return false;
            if(order.action=="focus" || order.action=="follow")
            {
                var target=FindBrainTarget(order.targetId);
                if(target==null || (order.action=="focus"?IsTeammate(target):target.Team.Value!=Team.Value))return false;
            }
            if(float.IsNaN(order.x)||float.IsNaN(order.z)||float.IsInfinity(order.x)||float.IsInfinity(order.z))return false;
            var goal=new Vector3(order.x,0,order.z);
            if(order.action!="focus"&&order.action!="follow"&&order.action!="cancel"&&order.action!="difficulty"&&!BotNavigation.Clear(WorldFactory.Instance.Arena,goal))return false;
            if(order.difficulty>0){BotDifficulty.Value=(byte)(order.difficulty-1);commandTuning=null;}
            if(order.tuning!=null)
            {
                int tier=Mathf.Clamp(BotDifficulty.Value,0,4);
                commandTuning=new BrainTuning{reactionMs=Bound(order.tuning.reactionMs,0),aimError=Bound(order.tuning.aimError,2),
                    turnRate=Bound(order.tuning.turnRate,4),burst=Bound(order.tuning.burst,6),strafe=Bound(order.tuning.strafe,8),recoil=Bound(order.tuning.recoil,10)};
                float Bound(float value,int column)=>float.IsNaN(value)||float.IsInfinity(value)?
                    (BrainRanges[tier,column]+BrainRanges[tier,column+1])*.5f:Mathf.Clamp(value,BrainRanges[tier,column],BrainRanges[tier,column+1]);
            }
            if(order.action=="difficulty")return true;
            if(brainTarget!=(order.targetId??""))focusLastSeen=-100f;
            brainTask=order.action=="cancel"?"":order.action;brainTarget=order.targetId??"";brainGoal=goal;
            botTarget=null;nextSense=0;
            hasDestination=false;botRoute.Clear();nextPath=0;
            return true;
        }
        NetworkFpsActor FindBrainTarget(string id)
        {
            foreach(var actor in all)if(actor.IsSpawned && actor.ActorId.ToString()==id)return actor;
            return null;
        }
        bool BrainDestination(out Vector3 goal,out bool hold)
        {
            goal=brainGoal;hold=false;
            if(!HasBrainTask)return false;
            if(brainTask=="focus")
            {
                if(Time.time-focusLastSeen>8f)return false;
                goal=focusLastPosition;
            }
            else if(brainTask=="follow")
            {
                var actor=FindBrainTarget(brainTarget);
                if(actor==null || actor.Team.Value!=Team.Value || actor.State.hp==0)return false;
                goal=actor.State.pos;
            }
            hold=Vector3.Distance(State.pos,goal)<(brainTask=="follow"?3f:1.5f);
            return true;
        }
        readonly List<byte> brainSpeech=new List<byte>(96000);
        int speechSilence;bool speechActive;
        float nextSpeech,lastSpeechPacket=-100f;
        public void EndBrainVoice()
        {
            if(IsLocalPlayer)EndBrainVoiceRpc();
        }
        [Unity.Netcode.Rpc(Unity.Netcode.SendTo.Server)]
        void EndBrainVoiceRpc(Unity.Netcode.RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId==OwnerClientId)FlushBrainSpeech();
        }
        void FlushBrainSpeech()
        {
            if(IsServer && GameLauncher.Instance!=null && GameLauncher.Instance.BrainVoiceEnabled &&
                Time.unscaledTime>=nextSpeech && brainSpeech.Count>=8000)
            {
                using(var buffer=new MemoryStream())
                using(var writer=new BinaryWriter(buffer))
                {
                    int size=Math.Min(brainSpeech.Count,96000)*2;
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(size+36);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);
                    writer.Write((short)1);writer.Write((short)1);writer.Write(16000);writer.Write(32000);
                    writer.Write((short)2);writer.Write((short)16);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(size);
                    for(int i=0;i<size/2;i++)
                    {
                        float sample=RoomVoicePlayback.Decode(brainSpeech[i]);
                        writer.Write((short)Mathf.Clamp(Mathf.RoundToInt(sample*32767f),-32768,32767));
                    }
                    GameLauncher.Instance.SubmitBrainVoice(this,buffer.ToArray());
                }
                nextSpeech=Time.unscaledTime+2f;
            }
            brainSpeech.Clear();speechActive=false;speechSilence=0;
        }
        internal void CaptureBrainVoice(byte[] packet,bool listening)
        {
            if(!IsServer || !listening || GameLauncher.Instance==null || !GameLauncher.Instance.BrainVoiceEnabled || Time.unscaledTime<nextSpeech)
            {brainSpeech.Clear();speechActive=false;speechSilence=0;return;}
            if(Time.unscaledTime-lastSpeechPacket>.6f){brainSpeech.Clear();speechActive=false;speechSilence=0;}
            lastSpeechPacket=Time.unscaledTime;
            float energy=0;
            foreach(byte value in packet){float sample=RoomVoicePlayback.Decode(value);energy+=sample*sample;}
            bool voiced=energy/packet.Length>.00018f;
            if(voiced){speechActive=true;speechSilence=0;}else speechSilence++;
            if(speechActive)brainSpeech.AddRange(packet);
            if(brainSpeech.Count>=96000 || speechActive&&speechSilence>=25)
            {
                FlushBrainSpeech();
            }
        }
    }
}
