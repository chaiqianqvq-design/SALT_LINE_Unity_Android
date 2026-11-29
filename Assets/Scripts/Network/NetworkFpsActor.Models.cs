using System;
using System.Collections;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace SaltLine
{
    public partial class NetworkFpsActor
    {
        byte[] receivingModel;int receivedBytes;float modelDeadline,nextModelUpload;
        bool uploadingModel,requestingModel;
        readonly System.Collections.Generic.Dictionary<ulong,float> modelRequests=new System.Collections.Generic.Dictionary<ulong,float>();
        public void CustomModelReady(string id){if(IsSpawned && DeveloperModel.Value.ToString()==id)RefreshCharacter();}
        public void UploadModel(string filename)
        {
            if(!IsLocalPlayer || !DeveloperAuthorized.Value || uploadingModel)return;
            try
            {
                var id=RuntimeModels.ImportFile(filename);
                StartCoroutine(UploadModelRoutine(RuntimeModels.Read(id)));
            }
            catch(Exception){DeveloperDiagnostics.AccessFailed("模型需为内嵌资源的 GLB，最大 16 MB");}
        }
        IEnumerator UploadModelRoutine(byte[] data)
        {
            uploadingModel=true;ModelBeginRpc(data.Length);
            for(int offset=0;offset<data.Length && IsSpawned;offset+=8192)
            {
                int size=Math.Min(8192,data.Length-offset);var chunk=new byte[size];Buffer.BlockCopy(data,offset,chunk,0,size);
                ModelChunkRpc(offset,chunk);yield return new WaitForSecondsRealtime(.04f);
            }
            uploadingModel=false;
        }
        [Rpc(SendTo.Server)]
        void ModelBeginRpc(int size,RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAuthorized.Value ||
                size<20 || size>RuntimeModels.MaxBytes || Time.unscaledTime<nextModelUpload)return;
            if(receivingModel!=null && Time.unscaledTime<modelDeadline)return;
            receivingModel=new byte[size];receivedBytes=0;modelDeadline=Time.unscaledTime+180f;nextModelUpload=Time.unscaledTime+3f;
        }
        [Rpc(SendTo.Server)]
        void ModelChunkRpc(int offset,byte[] chunk,RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAuthorized.Value || receivingModel==null ||
                Time.unscaledTime>modelDeadline || chunk==null || chunk.Length==0 || chunk.Length>8192 ||
                offset!=receivedBytes || offset>receivingModel.Length-chunk.Length)return;
            Buffer.BlockCopy(chunk,0,receivingModel,offset,chunk.Length);receivedBytes+=chunk.Length;
            if(receivedBytes!=receivingModel.Length)return;
            var complete=receivingModel;receivingModel=null;
            try{DeveloperModel.Value=new FixedString128Bytes(RuntimeModels.Store(complete));}
            catch(Exception){DeveloperReplyRpc(false,OwnerClientId);}
        }
        void RequestCustomModel(string id)
        {
            if(!RuntimeModels.IsId(id))return;
            if(RuntimeModels.Exists(id)){RuntimeModels.Prepare(id);return;}
            if(!requestingModel && IsClient){requestingModel=true;RequestModelRpc(id);}
        }
        [Rpc(SendTo.Server,RequireOwnership=false)]
        void RequestModelRpc(string id,RpcParams rpc=default)
        {
            if(id!=DeveloperModel.Value.ToString() || !RuntimeModels.Exists(id) ||
                !NetworkManager.ConnectedClients.ContainsKey(rpc.Receive.SenderClientId))return;
            ulong client=rpc.Receive.SenderClientId;
            if(modelRequests.TryGetValue(client,out float until) && Time.unscaledTime<until)return;
            modelRequests[client]=Time.unscaledTime+180f;
            StartCoroutine(SendCustomModel(id,client));
        }
        IEnumerator SendCustomModel(string id,ulong client)
        {
            var data=RuntimeModels.Read(id);if(data==null)yield break;
            var delivery=new ClientRpcParams{Send=new ClientRpcSendParams{TargetClientIds=new[]{client}}};
            ModelBeginClientRpc(id,data.Length,delivery);
            for(int offset=0;offset<data.Length && IsSpawned;offset+=8192)
            {
                if(!NetworkManager.ConnectedClients.ContainsKey(client))yield break;
                int size=Math.Min(8192,data.Length-offset);var chunk=new byte[size];Buffer.BlockCopy(data,offset,chunk,0,size);
                ModelChunkClientRpc(id,offset,chunk,delivery);yield return new WaitForSecondsRealtime(.04f);
            }
        }
        byte[] downloadingModel;string downloadId;int downloadBytes;
        [ClientRpc]
        void ModelBeginClientRpc(string id,int size,ClientRpcParams delivery=default)
        {
            if(!RuntimeModels.IsId(id) || size<20 || size>RuntimeModels.MaxBytes)return;
            downloadId=id;downloadingModel=new byte[size];downloadBytes=0;
        }
        [ClientRpc]
        void ModelChunkClientRpc(string id,int offset,byte[] chunk,ClientRpcParams delivery=default)
        {
            if(downloadingModel==null || id!=downloadId || chunk==null || chunk.Length==0 || chunk.Length>8192 ||
                offset!=downloadBytes || offset>downloadingModel.Length-chunk.Length)return;
            Buffer.BlockCopy(chunk,0,downloadingModel,offset,chunk.Length);downloadBytes+=chunk.Length;
            if(downloadBytes<downloadingModel.Length)return;
            var complete=downloadingModel;downloadingModel=null;requestingModel=false;
            try{if(RuntimeModels.Store(complete)!=id)throw new InvalidOperationException();}
            catch(Exception){DeveloperDiagnostics.AccessFailed("模型校验失败");}
        }
    }
}
