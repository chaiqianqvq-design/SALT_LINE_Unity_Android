using System;
using System.Collections.Generic;
using UnityEngine;

namespace SaltLine
{
    [Serializable] public class BrainTuning
    {
        public float reactionMs,aimError,turnRate,burst,strafe,recoil;
    }
    [Serializable] public class BrainOrder
    {
        public int id,team,difficulty;
        public string action,targetId;
        public string[] botIds;
        public float x,z;
        public BrainTuning tuning;
    }
    [Serializable] public class BrainReport {public int id;public bool ok;public string message;}
    [Serializable] public class BrainPlayer
    {
        public string id,name,member,lastKiller;
        public int team,difficulty;
        public bool bot,alive;
        public float x,z;
    }
    [Serializable] public class BrainState
    {
        public BrainPlayer[] players;
        public string mode;
        public bool freeForAll;
        public float width,depth;
        public Vector3 siteA,siteB;
    }
    [Serializable] public class BrainCommandRequest
    {
        public string room,roomToken,speaker,text,wav;
        public BrainState brainState;
    }
    public sealed partial class GameLauncher
    {
        public bool BrainEnabled {get;private set;}
        public bool BrainVoiceEnabled {get;private set;}
        int brainAck;
        string brainRoom="";
        readonly List<BrainReport> brainReports=new List<BrainReport>();
        BrainState CollectBrainState()
        {
            if(manager==null || !manager.IsHost || WorldFactory.Instance?.Arena==null)return null;
            if(brainRoom!=AuthorizationRoom)
            {brainRoom=AuthorizationRoom;brainAck=0;brainReports.Clear();BrainEnabled=BrainVoiceEnabled=false;}
            var players=new List<BrainPlayer>();
            foreach(var actor in NetworkFpsActor.All)
            {
                if(!actor.IsSpawned)continue;
                string token="";
                if(!actor.IsBot)
                {
                    if(actor.IsLocalPlayer)token=roomToken;
                    else RejoinState.TryGetToken(actor.OwnerClientId,out token);
                }
                players.Add(new BrainPlayer{id=actor.ActorId.ToString(),name=actor.DisplayCallsign,
                    member=token??"",team=actor.Team.Value,bot=actor.IsBot,alive=actor.State.hp>0,
                    x=actor.State.pos.x,z=actor.State.pos.z,lastKiller=actor.LastKillerId,
                    difficulty=actor.IsBot?actor.BotDifficulty.Value+1:0});
            }
            var map=WorldFactory.Instance.Arena;
            return new BrainState{players=players.ToArray(),width=map.width,depth=map.depth,
                mode=NetworkRound.Instance?.ModeName??"",freeForAll=NetworkRound.Instance!=null&&NetworkRound.Instance.FreeForAll,siteA=map.bombSites[0],siteB=map.bombSites[1]};
        }
        void ApplyBrainOrders(RoomReply reply)
        {
            if(manager==null || !manager.IsHost || reply==null || !reply.ok)return;
            BrainEnabled=reply.brainEnabled;BrainVoiceEnabled=reply.brainVoiceEnabled;
            if(reply.brainOrders==null)return;
            foreach(var order in reply.brainOrders)
            {
                if(order==null || order.id<=brainAck)continue;
                int applied=0,requested=order.botIds?.Length??0;
                if(order.botIds!=null)
                    foreach(string id in order.botIds)
                        foreach(var actor in NetworkFpsActor.All)
                            if(actor.IsSpawned && actor.IsBot && actor.ActorId.ToString()==id && actor.ApplyBrainOrder(order))
                            {applied++;break;}
                brainReports.Add(new BrainReport{id=order.id,ok=applied>0&&applied==requested,
                    message=$"已执行 {applied}/{requested} 个小冉"});
                if(brainReports.Count>16)brainReports.RemoveAt(0);
                brainAck=order.id;
            }
        }
        public void SubmitBrainText(NetworkFpsActor speaker,string text)
        {
            if(manager==null || !manager.IsHost || !CanUseRoomAuthorization || speaker==null ||
                (!text.Contains("小冉")&&!text.StartsWith("/qd",StringComparison.OrdinalIgnoreCase)))return;
            if(!BrainEnabled&&!text.StartsWith("/qd",StringComparison.OrdinalIgnoreCase))return;
            var request=new BrainCommandRequest{room=roomCode,roomToken=roomToken,speaker=speaker.ActorId.ToString(),
                text=text,brainState=CollectBrainState()};
            StartCoroutine(Post("/v1/brain/command",request,reply=>{}));
        }
        public void SubmitBrainVoice(NetworkFpsActor speaker,byte[] wav)
        {
            if(manager==null || !manager.IsHost || !CanUseRoomAuthorization || !BrainVoiceEnabled || speaker==null)return;
            var request=new BrainCommandRequest{room=roomCode,roomToken=roomToken,speaker=speaker.ActorId.ToString(),
                wav=Convert.ToBase64String(wav),brainState=CollectBrainState()};
            StartCoroutine(Post("/v1/brain/voice",request,reply=>{}));
        }
    }
}
