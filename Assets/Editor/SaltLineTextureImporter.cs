#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
public sealed class SaltLineTextureImporter : AssetPostprocessor
{
    void OnPreprocessTexture()
    {
        if(!assetPath.Contains("/Resources/Textures/"))return;
        var ti=(TextureImporter)assetImporter;
        bool normal=assetPath.EndsWith("-normal.png",StringComparison.OrdinalIgnoreCase);
        bool albedo=assetPath.EndsWith("-base.png",StringComparison.OrdinalIgnoreCase);
        ti.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
        ti.sRGBTexture=albedo;
        ti.maxTextureSize=4096; // Retain actual original 2K/1.5K files, never scale down to 1K.
        ti.mipmapEnabled=true;
        ti.anisoLevel=16;
        ti.filterMode=FilterMode.Trilinear;
        ti.textureCompression=TextureImporterCompression.Uncompressed;
        var android=ti.GetPlatformTextureSettings("Android");
        android.name="Android";
        android.overridden=true;
        android.maxTextureSize=4096;
        android.format=TextureImporterFormat.ASTC_4x4; // Higher quality than v0.1 ASTC 6x6.
        ti.SetPlatformTextureSettings(android);
    }
}
#endif
