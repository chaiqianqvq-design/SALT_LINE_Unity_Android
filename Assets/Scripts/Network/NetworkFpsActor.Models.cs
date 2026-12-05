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
        bool uploadingModel;
        ulong uploadTarget;
        bool uploadWeapon;
        readonly System.Collections.Generic.Dictionary<string,float> requestedModels=new System.Collections.Generic.Dictionary<string,float>();
        readonly System.Collections.Generic.Dictionary<string,float> modelRequests=new System.Collections.Generic.Dictionary<string,float>();
        public void CustomModelReady(string id)
        {
            requestedModels.Remove(id);
            if(!IsSpawned)return;
            if(DeveloperModel.Value.ToString()==id)RefreshCharacter();
            if(WeaponModel.Value.ToString()==id)RefreshWeaponModels();
        }
        public void UploadModel(string filename,ulong target,bool weapon=false)
        {
            if(!IsLocalPlayer || !HasPanel(weapon?MenuPanel.Weapon:MenuPanel.Character) || uploadingModel)return;
            try
            {
                var id=RuntimeModels.ImportFile(filename);
                StartCoroutine(UploadModelRoutine(RuntimeModels.Read(id),target,weapon));
            }
            catch(Exception){DeveloperDiagnostics.AccessFailed("模型需为内嵌资源的 GLB，最大 16 MB");}
        }
        IEnumerator UploadModelRoutine(byte[] data,ulong target,bool weapon)
        {
            uploadingModel=true;ModelBeginRpc(data.Length,target,weapon);
            for(int offset=0;offset<data.Length && IsSpawned;offset+=8192)
            {
                int size=Math.Min(8192,data.Length-offset);var chunk=new byte[size];Buffer.BlockCopy(data,offset,chunk,0,size);
                ModelChunkRpc(offset,chunk);yield return new WaitForSecondsRealtime(.04f);
            }
            uploadingModel=false;
        }
        [Rpc(SendTo.Server)]
        void ModelBeginRpc(int size,ulong target,bool weapon,RpcParams rpc=default)
        {
            ExpireClassicAuthorization();
            if(rpc.Receive.SenderClientId!=OwnerClientId || !DeveloperAuthorized.Value ||
                !HasPanel(weapon?MenuPanel.Weapon:MenuPanel.Character) || size<20 || size>RuntimeModels.MaxBytes || Time.unscaledTime<nextModelUpload)return;
            if(receivingModel!=null && Time.unscaledTime<modelDeadline)return;
            uploadTarget=target;uploadWeapon=weapon;receivingModel=new byte[size];receivedBytes=0;modelDeadline=Time.unscaledTime+180f;nextModelUpload=Time.unscaledTime+3f;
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
            try
            {
                if(!HasPanel(uploadWeapon?MenuPanel.Weapon:MenuPanel.Character))return;
                var id=new FixedString128Bytes(RuntimeModels.Store(complete));
                foreach(var actor in all)
                    if(actor.IsSpawned && actor.ActorId==uploadTarget)
                    {
                        if(uploadWeapon)actor.WeaponModel.Value=id;else actor.DeveloperModel.Value=id;
                        ConfigurationResultRpc("模型已同步到 "+actor.DisplayCallsign);
                        break;
                    }
            }
            catch(Exception){DeveloperReplyRpc(false,OwnerClientId);}
        }
        void RequestCustomModel(string id)
        {
            if(!RuntimeModels.IsId(id))return;
            if(RuntimeModels.Exists(id)){RuntimeModels.Prepare(id);return;}
            if(IsClient && (!requestedModels.TryGetValue(id,out float until) || Time.unscaledTime>=until))
            {requestedModels[id]=Time.unscaledTime+185f;RequestModelRpc(id);}
        }
        [Rpc(SendTo.Server,RequireOwnership=false)]
        void RequestModelRpc(string id,RpcParams rpc=default)
        {
            if((id!=DeveloperModel.Value.ToString() && id!=WeaponModel.Value.ToString()) || !RuntimeModels.Exists(id) ||
                !NetworkManager.ConnectedClients.ContainsKey(rpc.Receive.SenderClientId))return;
            ulong client=rpc.Receive.SenderClientId;
            if(modelRequests.TryGetValue(client+id,out float until) && Time.unscaledTime<until)return;
            modelRequests[client+id]=Time.unscaledTime+180f;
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
        sealed class ModelDownload { public byte[] data; public int received; public float deadline; }
        readonly System.Collections.Generic.Dictionary<string,ModelDownload> downloads=new System.Collections.Generic.Dictionary<string,ModelDownload>();
        [ClientRpc]
        void ModelBeginClientRpc(string id,int size,ClientRpcParams delivery=default)
        {
            if(!RuntimeModels.IsId(id) || size<20 || size>RuntimeModels.MaxBytes)return;
            var expired=new System.Collections.Generic.List<string>();
            foreach(var entry in downloads)if(Time.unscaledTime>=entry.Value.deadline)expired.Add(entry.Key);
            foreach(string key in expired)downloads.Remove(key);
            if(downloads.Count>=2 && !downloads.ContainsKey(id))return;
            downloads[id]=new ModelDownload{data=new byte[size],deadline=Time.unscaledTime+180f};
        }
        [ClientRpc]
        void ModelChunkClientRpc(string id,int offset,byte[] chunk,ClientRpcParams delivery=default)
        {
            if(!downloads.TryGetValue(id,out var transfer) || chunk==null || chunk.Length==0 || chunk.Length>8192 ||
                offset!=transfer.received || offset>transfer.data.Length-chunk.Length)return;
            Buffer.BlockCopy(chunk,0,transfer.data,offset,chunk.Length);transfer.received+=chunk.Length;
            if(transfer.received<transfer.data.Length)return;
            downloads.Remove(id);requestedModels.Remove(id);
            try{if(RuntimeModels.Store(transfer.data)!=id)throw new InvalidOperationException();}
            catch(Exception){DeveloperDiagnostics.AccessFailed("模型校验失败");}
        }
        GameObject WeaponPrefab(WeaponSpec spec)
        {
            string id=WeaponModel.Value.ToString();
            if(id.Length==0)return Resources.Load<GameObject>("Models/Loadout/"+spec.Model);
            RequestCustomModel(id);
            var prefab=RuntimeModels.IsId(id)?RuntimeModels.Prefab(id):Resources.Load<GameObject>(id);
            return prefab!=null?prefab:Resources.Load<GameObject>("Models/Loadout/"+spec.Model);
        }
        void FitCustomWeapon(GameObject model)
        {
            if(WeaponModel.Value.IsEmpty)return;
            model.SetActive(true);
            var renderers=model.GetComponentsInChildren<Renderer>();
            if(renderers.Length==0)return;
            var bounds=renderers[0].bounds;
            foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
            float size=Mathf.Max(bounds.size.x,Mathf.Max(bounds.size.y,bounds.size.z));
            if(size>.001f)model.transform.localScale*=.75f/size;
            foreach(var collider in model.GetComponentsInChildren<Collider>())Destroy(collider);
        }
    }
}
