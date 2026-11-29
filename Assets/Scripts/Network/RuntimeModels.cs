using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using GLTFast;

namespace SaltLine
{
    public static class RuntimeModels
    {
        public const int MaxBytes=16*1024*1024;
        public static string Folder=>Path.Combine(Application.persistentDataPath,"modulus");
        static readonly Dictionary<string,GameObject> prefabs=new Dictionary<string,GameObject>();
        static readonly Dictionary<string,GltfImport> imports=new Dictionary<string,GltfImport>();
        static readonly HashSet<string> loading=new HashSet<string>();
        static string Cache=>Path.Combine(Application.persistentDataPath,"model-cache");
        [Serializable] class Document { public Link[] buffers,images; }
        [Serializable] class Link { public string uri; }
        public static bool IsId(string id)
        {
            if(id==null || id.Length!=68 || !id.StartsWith("mod:"))return false;
            for(int i=4;i<id.Length;i++)if(!((id[i]>='0' && id[i]<='9') || (id[i]>='a' && id[i]<='f')))return false;
            return true;
        }
        static string FilePath(string id)=>Path.Combine(Cache,id.Substring(4)+".glb");
        public static bool Exists(string id)=>IsId(id) && File.Exists(FilePath(id));
        public static GameObject Prefab(string id)=>prefabs.TryGetValue(id,out var prefab)?prefab:null;
        public static byte[] Read(string id)=>Exists(id)?File.ReadAllBytes(FilePath(id)):null;
        public static string[] Files(){Directory.CreateDirectory(Folder);return Directory.GetFiles(Folder,"*.glb");}
        public static string ImportFile(string name)
        {
            if(string.IsNullOrEmpty(name) || Path.GetFileName(name)!=name)throw new IOException();
            string path=Path.Combine(Folder,name);
            var info=new FileInfo(path);
            if(info.Length>MaxBytes)throw new IOException();
            return Store(File.ReadAllBytes(path));
        }
        public static string Store(byte[] data)
        {
            if(data==null || data.Length<20 || data.Length>MaxBytes || BitConverter.ToUInt32(data,0)!=0x46546c67 ||
                BitConverter.ToUInt32(data,4)!=2 || BitConverter.ToUInt32(data,8)!=data.Length)throw new IOException();
            int size=BitConverter.ToInt32(data,12);
            if(size<2 || size>data.Length-20 || BitConverter.ToUInt32(data,16)!=0x4e4f534a)throw new IOException();
            var doc=JsonUtility.FromJson<Document>(Encoding.UTF8.GetString(data,20,size));
            foreach(var links in new[]{doc.buffers,doc.images})
                if(links!=null)foreach(var link in links)
                    if(!string.IsNullOrEmpty(link.uri) && !link.uri.StartsWith("data:",StringComparison.Ordinal))throw new IOException();
            string hash;
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
            string id="mod:"+hash;Directory.CreateDirectory(Cache);
            if(!File.Exists(FilePath(id)))
            {
                long total=0;foreach(var file in new DirectoryInfo(Cache).GetFiles("*.glb"))total+=file.Length;
                if(total+data.Length>128L*1024*1024)throw new IOException();
                File.WriteAllBytes(FilePath(id),data);
            }
            Prepare(id);return id;
        }
        public static async void Prepare(string id)
        {
            if(!Exists(id) || prefabs.ContainsKey(id) || loading.Contains(id) || prefabs.Count>=8)return;
            loading.Add(id);GltfImport importer=null;GameObject root=null;
            try
            {
                importer=new GltfImport();
                if(!await importer.LoadGltfBinary(Read(id)))throw new IOException();
                root=new GameObject("Custom model");root.SetActive(false);UnityEngine.Object.DontDestroyOnLoad(root);
                if(!await importer.InstantiateMainSceneAsync(root.transform))throw new IOException();
                var renderers=root.GetComponentsInChildren<Renderer>(true);
                if(renderers.Length==0 || renderers.Length>128)throw new IOException();
                Bounds bounds=renderers[0].bounds;
                foreach(var renderer in renderers)bounds.Encapsulate(renderer.bounds);
                if(bounds.size.y<.01f || bounds.size.y>10000)throw new IOException();
                var pivot=new GameObject("Normalized model");pivot.SetActive(false);UnityEngine.Object.DontDestroyOnLoad(pivot);
                root.transform.SetParent(pivot.transform,false);root.transform.localScale=Vector3.one*(1.8f/bounds.size.y);
                root.transform.localPosition=new Vector3(-bounds.center.x,-bounds.min.y,-bounds.center.z)*(1.8f/bounds.size.y);
                root.SetActive(true);prefabs[id]=pivot;imports[id]=importer;root=null;importer=null;
                foreach(var actor in NetworkFpsActor.All)actor.CustomModelReady(id);
            }
            catch(Exception){DeveloperDiagnostics.AccessFailed("模型加载失败");}
            finally{if(root!=null)UnityEngine.Object.Destroy(root);importer?.Dispose();loading.Remove(id);}
        }
    }
}
