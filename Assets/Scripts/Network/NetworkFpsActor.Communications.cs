using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        float nextChat,voiceWindow;int voicePackets;
        ulong[] Recipients(bool team)
        {
            var ids=new List<ulong>(8);
            foreach(var actor in all)
                if(actor.IsSpawned && !actor.IsBot && (!team || actor==this || IsTeammate(actor)))ids.Add(actor.OwnerClientId);
            return ids.ToArray();
        }
        public void SendChat(string message,bool team){if(IsLocalPlayer)ChatRpc(message,team);}
        [Rpc(SendTo.Server)]
        void ChatRpc(string message,bool team,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId || Time.unscaledTime<nextChat || message==null)return;
            message=message.Replace("\r"," ").Replace("\n"," ").Replace("<","").Replace(">","").Trim();
            if(message.Length==0 || message.Length>160)return;
            nextChat=Time.unscaledTime+.7f;
            GameLauncher.Instance?.SubmitBrainText(this,message);
            ChatClientRpc(DisplayCallsign,message,team,new ClientRpcParams{Send=new ClientRpcSendParams{TargetClientIds=Recipients(team)}});
        }
        [ClientRpc]
        void ChatClientRpc(string name,string message,bool team,ClientRpcParams delivery=default)
            =>RoomCommunications.ReceiveText(name,message,team);
        public void SendVoice(byte[] data,bool team,bool listening)
        {
            if(IsLocalPlayer && data!=null && data.Length==320)VoiceRpc(data,team,listening);
        }
        [Rpc(SendTo.Server,Delivery=RpcDelivery.Unreliable)]
        void VoiceRpc(byte[] data,bool team,bool listening,RpcParams rpc=default)
        {
            if(rpc.Receive.SenderClientId!=OwnerClientId || data==null || data.Length!=320)return;
            if(Time.unscaledTime-voiceWindow>=1f){voiceWindow=Time.unscaledTime;voicePackets=0;}
            if(++voicePackets>55)return;
            CaptureBrainVoice(data,listening);
            VoiceClientRpc(data,new ClientRpcParams{Send=new ClientRpcSendParams{TargetClientIds=Recipients(team)}});
        }
        [ClientRpc(Delivery=RpcDelivery.Unreliable)]
        void VoiceClientRpc(byte[] data,ClientRpcParams delivery=default)
        {
            if(IsLocalPlayer || data==null || data.Length!=320 || RoomCommunications.Muted(OwnerClientId))return;
            var player=GetComponent<RoomVoicePlayback>();
            if(player==null)player=gameObject.AddComponent<RoomVoicePlayback>();
            player.Push(data);
        }
    }
    public sealed class RoomVoicePlayback:MonoBehaviour
    {
        readonly float[] ring=new float[16000];readonly object guard=new object();
        int read,write,count;bool primed;
        AudioClip clip;AudioSource source;
        void Awake()
        {
            clip=AudioClip.Create("Room voice",16000,1,16000,true,ReadSamples);
            source=gameObject.AddComponent<AudioSource>();source.clip=clip;source.loop=true;source.spatialBlend=0f;source.Play();
        }
        public void Push(byte[] data)
        {
            lock(guard)
            {
                if(count>6400){read=write;count=0;primed=false;}
                foreach(byte value in data)
                {
                    ring[write]=Decode(value);write=(write+1)%ring.Length;count++;
                }
            }
        }
        void ReadSamples(float[] output)
        {
            lock(guard)
            {
                if(!primed && count>=960)primed=true;
                for(int i=0;i<output.Length;i++)
                {
                    if(!primed || count==0){output[i]=0f;primed=false;continue;}
                    output[i]=ring[read];read=(read+1)%ring.Length;count--;
                }
            }
        }
        public static byte Encode(float value)
        {
            float x=Mathf.Clamp(value,-1f,1f);
            float y=Mathf.Sign(x)*Mathf.Log(1f+255f*Mathf.Abs(x))/Mathf.Log(256f);
            return (byte)Mathf.RoundToInt((y+1f)*127.5f);
        }
        public static float Decode(byte value)
        {
            float y=value/127.5f-1f;
            return Mathf.Sign(y)*(Mathf.Pow(256f,Mathf.Abs(y))-1f)/255f;
        }
        void OnDestroy(){if(clip!=null)Destroy(clip);if(source!=null)Destroy(source);}
    }
}
