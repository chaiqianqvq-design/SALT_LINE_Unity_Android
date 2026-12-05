#if UNITY_EDITOR
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using UnityEditor;
using UnityEngine;

public static class SaltLineDetailedMaps
{
    public const string SourceFolder="Assets/Art/HighDetailMaps/";
    const string ModelFolder="Assets/Resources/Models/Environment/";
    [Serializable] sealed class Manifest {public int version;public Model[] maps;}
    [Serializable] sealed class Model {public string map,source,sha256;public long bytes;}
    static bool scheduled,preparing;

    [InitializeOnLoadMethod]
    public static void Schedule()
    {
        if(scheduled || preparing || AssetDatabase.IsAssetImportWorkerProcess())return;
        scheduled=true;
        EditorApplication.delayCall+=()=>{
            scheduled=false;
            if(EditorApplication.isCompiling || EditorApplication.isUpdating){Schedule();return;}
            try{Prepare();}catch(Exception error){Debug.LogError("SALT LINE detailed models: "+error.Message);}
        };
    }
    [MenuItem("SALT LINE/4. Import high-detail map models")]
    public static void Prepare()
    {
        if(preparing || AssetDatabase.IsAssetImportWorkerProcess())return;
        preparing=true;
        try
        {
            var manifest=JsonUtility.FromJson<Manifest>(File.ReadAllText(SourceFolder+"manifest.json"));
            if(manifest==null || manifest.version!=1 || manifest.maps==null || manifest.maps.Length!=SaltLine.Arenas.Count)
                throw new InvalidDataException("Detailed environment manifest is incomplete");
            Directory.CreateDirectory(ModelFolder);
            bool changed=false;
            foreach(var model in manifest.maps)
            {
                if(SaltLine.Arenas.IndexOf(model.map)<0 || model.source!=SourceFolder+model.map+"-hd.glb.gz")
                    throw new InvalidDataException("Unknown detailed map source");
                string target=ModelFolder+model.map+"-hd.glb";
                if(File.Exists(target) && Hash(target)==model.sha256)continue;
                string temporary=target+".tmp";
                try
                {
                    using(var input=File.OpenRead(model.source))
                    using(var packed=new GZipStream(input,CompressionMode.Decompress))
                    using(var output=File.Create(temporary))packed.CopyTo(output);
                    if(new FileInfo(temporary).Length!=model.bytes || Hash(temporary)!=model.sha256)
                        throw new InvalidDataException("Detailed model checksum mismatch: "+model.map);
                    if(File.Exists(target))File.Replace(temporary,target,null);else File.Move(temporary,target);
                    changed=true;
                }
                finally{if(File.Exists(temporary))File.Delete(temporary);}
            }
            if(changed)AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }
        finally{preparing=false;}
    }
    static string Hash(string path)
    {
        using(var stream=File.OpenRead(path))
        using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
    }
}
sealed class SaltLineDetailedMapPostprocessor:AssetPostprocessor
{
    static void OnPostprocessAllAssets(string[] imported,string[] deleted,string[] moved,string[] movedFrom)
    {
        foreach(string path in imported)
            if(path.StartsWith(SaltLineDetailedMaps.SourceFolder,StringComparison.Ordinal))
            {SaltLineDetailedMaps.Schedule();return;}
    }
}
#endif
