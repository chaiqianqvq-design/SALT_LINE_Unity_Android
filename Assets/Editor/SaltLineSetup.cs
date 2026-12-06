#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using SaltLine;

public static class SaltLineSetup
{
    const string ScenePath="Assets/Scenes/SaltLine.unity";
    const string PlayerPrefabPath="Assets/Resources/Prefabs/NetworkPlayer.prefab";
    const string UrpPath="Assets/Settings/SaltLineURP.asset";
    const string QualityFolder="Assets/Resources/Quality";
    const string V7MediumUrpPath=QualityFolder+"/Preset2.asset";
    const string VolumePath="Assets/Settings/SaltLineHighFidelityVolume.asset";
    [MenuItem("SALT LINE/1. Generate URP and scene")]
    public static void Generate()
    {
        Directory.CreateDirectory("Assets/Scenes");
        Directory.CreateDirectory("Assets/Settings");
        Directory.CreateDirectory("Assets/Resources/Prefabs");
        AssetDatabase.Refresh();
        SetupPipeline();
        SetupTextureImporters();
        BuildRuntimeMaterials();
        SaltLineDetailedMaps.Prepare();
        ReimportModelsForUrp();
        GameObject player=AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
        if(player==null)
        {
            var go=new GameObject("NetworkFpsActor");
            go.AddComponent<NetworkObject>();
            go.AddComponent<NetworkFpsActor>();
            player=PrefabUtility.SaveAsPrefabAsset(go,PlayerPrefabPath);
            UnityEngine.Object.DestroyImmediate(go);
        }
        var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
        var camera=new GameObject("MenuCamera");
        camera.tag="MainCamera";
        Camera c=camera.AddComponent<Camera>();
        c.clearFlags=CameraClearFlags.Skybox;
        c.transform.position=new Vector3(-13f,14f,-20f);
        c.transform.LookAt(Vector3.zero);
        ConfigureCamera(c);
        CreateGlobalVolume(VolumePath,"Medium_ColorGrading",10,false);
        CreateGlobalVolume("Assets/Settings/SaltLineHighContrastVolume.asset","High_ColorGrading",20,true);
        // Runtime maps use exponential-squared fog; retain that variant in the player.
        RenderSettings.fog=true;
        RenderSettings.fogMode=FogMode.ExponentialSquared;
        RenderSettings.fogDensity=.0065f;
        var sun=new GameObject("Sun");
        Light light=sun.AddComponent<Light>();
        light.type=LightType.Directional;
        RenderSettings.sun=light;
        light.intensity=1.7f;
        light.color=new Color(1f,.91f,.78f);
        light.shadows=LightShadows.Soft;
        light.shadowStrength=.92f;
        light.shadowBias=.045f;
        light.shadowNormalBias=.3f;
        sun.transform.rotation=Quaternion.Euler(52f,-34f,0);
        var world=new GameObject("Environment");world.AddComponent<WorldFactory>();
        var playerInput=new GameObject("MobileInput");playerInput.AddComponent<MobileInput>();
        var session=new GameObject("NetworkRound");session.AddComponent<NetworkObject>();session.AddComponent<NetworkRound>();
        var managerGo=new GameObject("NetworkManager");
        var transport=managerGo.AddComponent<UnityTransport>();
        var manager=managerGo.AddComponent<NetworkManager>();
        manager.NetworkConfig.NetworkTransport=transport;
        // The build and lobby share the gameplay message schema version.
        manager.NetworkConfig.ProtocolVersion=19;
        manager.NetworkConfig.PlayerPrefab=player;
        manager.NetworkConfig.TickRate=Rulebook.TickRate;
        manager.NetworkConfig.EnableSceneManagement=true;
        var app=new GameObject("GameLauncher");app.AddComponent<GameLauncher>();
        EditorSceneManager.MarkSceneDirty(scene);
        if(!EditorSceneManager.SaveScene(scene,ScenePath))throw new Exception("Scene save failed");
        EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(ScenePath,true)};
        PlayerSettings.companyName="SaltLine";
        PlayerSettings.productName="SALT LINE";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,"com.saltline.fps");
        PlayerSettings.defaultInterfaceOrientation=UIOrientation.LandscapeLeft;
        PlayerSettings.colorSpace=ColorSpace.Linear;
        QualitySettings.anisotropicFiltering=AnisotropicFiltering.ForceEnable;
        QualitySettings.globalTextureMipmapLimit=0; // Native resolution, no quality downgrade.
        PlayerSettings.MTRendering=true;
        PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
        PlayerSettings.Android.optimizedFramePacing=true;
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.forceInternetPermission=true;
        PlayerSettings.insecureHttpOption=InsecureHttpOption.AlwaysAllowed; // dev HTTP only; production should use HTTPS
        EditorUserBuildSettings.buildAppBundle=false;
        AssetDatabase.SaveAssets();
        Debug.Log("SALT LINE project scene/URP configured. Open Assets/Scenes/SaltLine.unity.");
    }
    static void SetupPipeline()
    {
        var renderer=LoadOrCreateRenderer("SaltLineRenderer");
        var urp=ConfigurePipelineAsset(UrpPath,renderer,high:false);
        Directory.CreateDirectory(QualityFolder);
        AssetDatabase.Refresh();
        // Use the same generated asset for the previous highest tier and the V7 medium preset.
        var highUrp=ConfigurePipelineAsset(V7MediumUrpPath,renderer,high:true);
        ConfigureAmbientOcclusion(renderer,true,"Low","Low","Depth",1.10f,.04f);
        SetupQualityPresets(highUrp);
        GraphicsSettings.defaultRenderPipeline=urp;
        int activeQuality=QualitySettings.GetQualityLevel();
        int highest=QualitySettings.names.Length-1;
        if(highest<1)throw new InvalidOperationException("SALT LINE requires two Unity quality levels");
        for(int i=0;i<=highest;i++)
        {
            QualitySettings.SetQualityLevel(i,false);
            QualitySettings.renderPipeline=i==highest?highUrp:urp;
            QualitySettings.anisotropicFiltering=AnisotropicFiltering.ForceEnable;
            QualitySettings.globalTextureMipmapLimit=0;
            QualitySettings.lodBias=i==highest?2.5f:2f;
            QualitySettings.vSyncCount=0;
        }
        QualitySettings.SetQualityLevel(activeQuality,false);
    }
    static UniversalRendererData LoadOrCreateRenderer(string name)
    {
        string path="Assets/Settings/"+name+".asset";
        var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
        if(renderer!=null)return renderer;
        renderer=ScriptableObject.CreateInstance<UniversalRendererData>();
        AssetDatabase.CreateAsset(renderer,path);
        return renderer;
    }

    static void SetupQualityPresets(UniversalRenderPipelineAsset medium)
    {
        var lowRenderer=LoadOrCreateRenderer("SaltLineLightweightRenderer");
        ConfigureAmbientOcclusion(lowRenderer,true,"Low","Low","Depth",1.2f,.035f);
        ConfigureQualityPreset(1,lowRenderer,1024,32f,2,2,4);

        var highRenderer=LoadOrCreateRenderer("SaltLineHighRenderer");
        ConfigureAmbientOcclusion(highRenderer,true,"Medium","Low","Depth",1.38f,.062f);
        ConfigureEnhancedPipeline(3,medium,highRenderer,2048,45f,2);

        var ultraRenderer=LoadOrCreateRenderer("SaltLineUltraRenderer");
        ConfigureAmbientOcclusion(ultraRenderer,true,"Medium","Medium","Depth",1.62f,.077f);
        ConfigureEnhancedPipeline(4,medium,ultraRenderer,2048,46f,2);
        ConfigureEnhancedPipeline(5,medium,ultraRenderer,2048,50f,2);
        ConfigureEnhancedPipeline(6,medium,ultraRenderer,4096,62f,4);
    }

    static void ConfigureEnhancedPipeline(int index,UniversalRenderPipelineAsset medium,
        UniversalRendererData renderer,int shadowResolution,float shadowDistance,int cascades)
    {
        string path=QualityFolder+"/Preset"+index+".asset";
        var preset=ConfigurePipelineAsset(path,renderer,high:true);
        EditorUtility.CopySerialized(medium,preset);
        preset.name="Preset"+index;
        var serialized=new SerializedObject(preset);
        serialized.FindProperty("m_RendererDataList").GetArrayElementAtIndex(0).objectReferenceValue=renderer;
        var blend=serialized.FindProperty("m_ReflectionProbeBlending");
        if(blend==null)throw new InvalidOperationException("URP reflection probe blending setting is missing");
        blend.boolValue=true;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        preset.mainLightShadowmapResolution=shadowResolution;
        preset.additionalLightsShadowmapResolution=index>=5?1024:512;
        preset.msaaSampleCount=2;
        preset.shadowDistance=shadowDistance;
        preset.shadowCascadeCount=cascades;
        EditorUtility.SetDirty(preset);
    }

    static void ConfigureAmbientOcclusion(UniversalRendererData renderer,bool downsample,
        string samples,string blur,string source,float intensity,float radius)
    {
        var feature=SetupSsaoFeature(renderer);
        if(feature==null)throw new InvalidOperationException("URP ambient occlusion feature is missing");
        var settings=new SerializedObject(feature);
        settings.FindProperty("m_Settings.Downsample").boolValue=downsample;
        settings.FindProperty("m_Settings.Intensity").floatValue=intensity;
        settings.FindProperty("m_Settings.Radius").floatValue=radius;
        SetOcclusionOption(settings,"Samples",samples);
        SetOcclusionOption(settings,"BlurQuality",blur);
        SetOcclusionOption(settings,"Source",source);
        settings.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(feature);
        feature.Create();
    }

    static void SetOcclusionOption(SerializedObject feature,string field,string option)
    {
        var property=feature.FindProperty("m_Settings."+field);
        int index=property==null?-1:Array.IndexOf(property.enumNames,option);
        if(index<0)throw new InvalidOperationException("Unsupported URP ambient occlusion setting: "+field+"="+option);
        property.enumValueIndex=index;
    }

    static void ConfigureQualityPreset(int index,UniversalRendererData renderer,
        int shadowResolution,float shadowDistance,int cascades,int msaa,int additionalLights)
    {
        var preset=ConfigurePipelineAsset(QualityFolder+"/Preset"+index+".asset",renderer,high:false);
        preset.mainLightShadowmapResolution=shadowResolution;
        preset.shadowDistance=shadowDistance;
        preset.shadowCascadeCount=cascades;
        preset.msaaSampleCount=msaa;
        preset.maxAdditionalLightsCount=additionalLights;
        EditorUtility.SetDirty(preset);
    }

    static UniversalRenderPipelineAsset ConfigurePipelineAsset(string path,UniversalRendererData renderer,bool high)
    {
        var urp=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(path);
        if(urp==null)
        {
            urp=UniversalRenderPipelineAsset.Create(renderer);
            AssetDatabase.CreateAsset(urp,path);
        }
        var serialized=new SerializedObject(urp);
        var list=serialized.FindProperty("m_RendererDataList");
        if(list==null)throw new Exception("Unity URP serialized layout changed: m_RendererDataList missing");
        list.arraySize=1;
        list.GetArrayElementAtIndex(0).objectReferenceValue=renderer;
        serialized.FindProperty("m_DefaultRendererIndex").intValue=0;
        var localShadows=serialized.FindProperty("m_AdditionalLightShadowsSupported");
        if(localShadows!=null)localShadows.boolValue=high;
        var boxReflections=serialized.FindProperty("m_ReflectionProbeBoxProjection");
        if(boxReflections!=null)boxReflections.boolValue=high;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        // Shared mobile defaults; the presets override their own shadow budgets.
        urp.renderScale=1.0f;
        urp.msaaSampleCount=4;
        urp.mainLightShadowmapResolution=2048;
        urp.additionalLightsShadowmapResolution=1024;
        urp.shadowCascadeCount=4;
        urp.shadowDistance=58f;
        urp.maxAdditionalLightsCount=8;
        urp.supportsHDR=true;
        urp.supportsCameraDepthTexture=true;
        urp.supportsCameraOpaqueTexture=false;
        urp.useSRPBatcher=true;
        if(high)
        {
            urp.mainLightShadowmapResolution=2048;
            urp.msaaSampleCount=2;
            urp.additionalLightsShadowmapResolution=512;
            urp.shadowCascadeCount=2;
            urp.shadowDistance=40f;
        }
        EditorUtility.SetDirty(urp);
        return urp;
    }
    // Runtime Shader.Find calls are invisible to the build's dependency collector.
    // Persist the actual materials/keywords in Resources so Android keeps their variants.
    static void BuildRuntimeMaterials()
    {
        const string folder="Assets/Resources/RuntimeMaterials";
        Directory.CreateDirectory(folder);
        AssetDatabase.Refresh();
        Shader lit=Shader.Find("Universal Render Pipeline/Lit");
        if(lit==null)throw new Exception("Required URP Lit shader is missing");
        foreach(string guid in AssetDatabase.FindAssets("t:Texture2D",new[]{"Assets/Resources/Textures"}))
        {
            string source=AssetDatabase.GUIDToAssetPath(guid);
            if(!source.EndsWith("-base.png",StringComparison.OrdinalIgnoreCase))continue;
            string style=Path.GetFileNameWithoutExtension(source).Replace("-base","");
            string path=folder+"/"+style+".mat";
            Material mat=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(mat==null){mat=new Material(lit);AssetDatabase.CreateAsset(mat,path);}
            mat.shader=lit;
            mat.shaderKeywords=Array.Empty<string>();
            mat.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>(source));
            mat.SetColor("_BaseColor",Color.white);
            string[] maps={"normal","metallic","ao","height"};
            string[] slots={"_BumpMap","_MetallicGlossMap","_OcclusionMap","_ParallaxMap"};
            string[] keys={"_NORMALMAP","_METALLICSPECGLOSSMAP","_OCCLUSIONMAP","_PARALLAXMAP"};
            for(int i=0;i<maps.Length;i++)
            {
                string mapStyle=style=="rust" && (i==0 || i==2)?"steel":style;
                var texture=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Textures/"+mapStyle+"-"+maps[i]+".png");
                // Warning markings are coated paint, even when the substrate is steel.
                if(style=="hazard" && i==1)texture=null;
                mat.SetTexture(slots[i],texture);
                if(texture!=null)mat.EnableKeyword(keys[i]);
            }
            mat.SetFloat("_BumpScale",style=="fabric"?.62f:style=="sand"?.80f:1f);
            mat.SetFloat("_OcclusionStrength",1f);
            mat.SetFloat("_Parallax",style=="brick"?.014f:style=="sand"?.006f:.009f);
            mat.SetFloat("_Metallic",style=="steel"?.95f:0f);
            float smoothness=style switch
            {
                "steel"=>.62f,"painted"=>.45f,"deck"=>.4f,"hazard"=>.4f,
                "concrete"=>.24f,"brick"=>.18f,"limestone"=>.27f,"plaster"=>.22f,
                "rust"=>.2f,"fabric"=>.12f,"sand"=>.15f,_=>.35f
            };
            // Packed maps carry per-texel smoothness in alpha; avoid multiplying roughness in twice.
            mat.SetFloat("_Smoothness",mat.GetTexture("_MetallicGlossMap")!=null?.94f:smoothness);
            mat.enableInstancing=true;
            EditorUtility.SetDirty(mat);
        }
        string[] shaders={"Universal Render Pipeline/Unlit","Universal Render Pipeline/Particles/Unlit"};
        string[] names={"Tracer","ImpactSparks"};
        for(int i=0;i<shaders.Length;i++)
        {
            var shader=Shader.Find(shaders[i]);
            if(shader==null)throw new Exception("Required VFX shader is missing: "+shaders[i]);
            string path=folder+"/"+names[i]+".mat";
            var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(material==null){material=new Material(shader);AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;
            EditorUtility.SetDirty(material);
        }
        string lensPath=folder+"/FixtureLens.mat";
        var lens=AssetDatabase.LoadAssetAtPath<Material>(lensPath);
        if(lens==null){lens=new Material(lit);AssetDatabase.CreateAsset(lens,lensPath);}
        lens.shader=lit;
        lens.SetColor("_BaseColor",new Color(.64f,.38f,.17f));
        lens.SetColor("_EmissionColor",new Color(2.7f,1.35f,.52f));
        lens.SetFloat("_Metallic",0f);
        lens.SetFloat("_Smoothness",.42f);
        lens.EnableKeyword("_EMISSION");
        EditorUtility.SetDirty(lens);
        BuildTidalWetFloor(lit,folder);
        AssetDatabase.SaveAssets();
        Debug.Log("SALT LINE: runtime PBR and particle shader dependencies saved for Android.");
    }
    static void BuildTidalWetFloor(Shader lit,string folder)
    {
        const int size=128;
        string maskPath=folder+"/WetFloorMask.asset";
        var mask=AssetDatabase.LoadAssetAtPath<Texture2D>(maskPath);
        if(mask==null)
        {
            mask=new Texture2D(size,size,TextureFormat.RGBA32,true,false);
            mask.wrapMode=TextureWrapMode.Clamp;
            mask.filterMode=FilterMode.Trilinear;
            var pixels=new Color32[size*size];
            for(int y=0;y<size;y++)
                for(int x=0;x<size;x++)
                {
                    var uv=new Vector2((x+.5f)/size,(y+.5f)/size);
                    float coarse=Mathf.PerlinNoise(3.8f*uv.x+4.3f,4.2f*uv.y+2f)-.5f;
                    float fine=Mathf.PerlinNoise(13f*uv.x+1.7f,15f*uv.y+4.6f)-.5f;
                    float edge=(uv-Vector2.one*.5f).magnitude+coarse*.22f+fine*.055f;
                    float coverage=(1f-Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.29f,.47f,edge)))*.78f;
                    pixels[y*size+x]=new Color32(37,43,44,(byte)Mathf.RoundToInt(255f*coverage));
                }
            mask.SetPixels32(pixels);
            mask.Apply(true,false);
            AssetDatabase.CreateAsset(mask,maskPath);
        }
        string path=folder+"/WetFloor.mat";
        var water=AssetDatabase.LoadAssetAtPath<Material>(path);
        if(water==null){water=new Material(lit);AssetDatabase.CreateAsset(water,path);}
        water.shader=lit;
        water.shaderKeywords=Array.Empty<string>();
        water.SetTexture("_BaseMap",mask);
        water.SetColor("_BaseColor",Color.white);
        water.SetFloat("_Metallic",0f);
        water.SetFloat("_Smoothness",.93f);
        const string puddleNormalPath="Assets/Resources/Textures/puddle-normal.png";
        if(AssetImporter.GetAtPath(puddleNormalPath) is TextureImporter puddleImporter &&
            puddleImporter.textureType!=TextureImporterType.NormalMap)
        {
            puddleImporter.textureType=TextureImporterType.NormalMap;
            puddleImporter.SaveAndReimport();
        }
        water.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(puddleNormalPath));
        water.SetFloat("_BumpScale",.6f);
        water.EnableKeyword("_NORMALMAP");
        water.SetFloat("_Surface",1f);
        water.SetFloat("_Blend",0f);
        water.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);
        water.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);
        water.SetFloat("_SrcBlendAlpha",(float)BlendMode.One);
        water.SetFloat("_DstBlendAlpha",(float)BlendMode.OneMinusSrcAlpha);
        water.SetFloat("_ZWrite",0f);
        water.SetOverrideTag("RenderType","Transparent");
        water.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        water.SetShaderPassEnabled("ShadowCaster",false);
        water.renderQueue=(int)RenderQueue.Transparent;
        EditorUtility.SetDirty(water);
    }

    static void ReimportModelsForUrp()
    {
        // glTFast caches its first pipeline selection. The initial cloud import ran
        // before this project's URP asset existed, so clear that Editor-only cache.
        var flags=System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic;
        foreach(Type type in new[]{typeof(GLTFast.RenderPipelineUtils),typeof(GLTFast.Materials.MaterialGenerator)})
        {
            var reset=type.GetMethod("ResetStaticsOnLoad",flags);
            if(reset==null)throw new Exception("glTFast cache reset entry changed: "+type.FullName);
            reset.Invoke(null,null);
        }
        AssetDatabase.SaveAssets();
        foreach(string path in Directory.GetFiles("Assets/Resources/Models","*.glb",SearchOption.AllDirectories))
        {
            string normalized=path.Replace('\\','/');
            string modelName=Path.GetFileNameWithoutExtension(normalized);
            bool originalActor=modelName=="operative";
            bool loadoutActor=modelName=="ct-sas"||modelName=="t-phoenix";
            bool animate=originalActor||loadoutActor||modelName=="butterfly";
            if(animate)
            {
                var importer=AssetImporter.GetAtPath(normalized);
                var settings=new SerializedObject(importer);
                var animation=settings.FindProperty("importSettings.animationMethod");
                if(animation==null)throw new InvalidOperationException("glTFast animation import setting is missing");
                animation.intValue=(int)GLTFast.AnimationMethod.Legacy;
                settings.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.WriteImportSettingsIfDirty(normalized);
            }
            AssetDatabase.ImportAsset(normalized,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
            if(AssetDatabase.LoadAssetAtPath<GameObject>(normalized)==null)
                throw new Exception("glTF model import failed: "+normalized);
            if(animate)
            {
                var actor=AssetDatabase.LoadAssetAtPath<GameObject>(normalized);
                var motion=actor.GetComponentInChildren<Animation>();
                string[] required=originalActor?new[]{"Idle","Run","Crouch","Fire"}:loadoutActor?
                    new[]{"rifle_idle","rifle_run_n","rifle_reload","pistol_shoot","knife_shoot"}:
                    new[]{"butterfly_idle","butterfly_draw","butterfly_shoot"};
                foreach(string clip in required)
                    if(motion==null||motion.GetClip(clip)==null)
                        throw new InvalidOperationException("Missing "+clip+" in "+normalized);
            }
            int count=0;
            foreach(var asset in AssetDatabase.LoadAllAssetsAtPath(normalized))
            {
                if(!(asset is Material material))continue;
                count++;
                if(material.shader==null || !material.shader.name.StartsWith("Shader Graphs/glTF",StringComparison.Ordinal))
                    throw new Exception("Model material is incompatible with URP: "+normalized+" / "+material.name);
            }
            if(count==0)throw new Exception("No materials imported for model: "+normalized);
            Debug.Log("SALT LINE URP model validated: "+normalized+" ("+count+" materials)");
        }
    }
    static void SetupTextureImporters()
    {
        // AssetPostprocessor is also active on first import. Force reimport after changing v0.1 settings.
        foreach(string guid in AssetDatabase.FindAssets("t:Texture2D",new[]{"Assets/Resources/Textures"}))
        {
            string path=AssetDatabase.GUIDToAssetPath(guid);
            var ti=AssetImporter.GetAtPath(path) as TextureImporter;
            if(ti==null)continue;
            bool normal=path.EndsWith("-normal.png",StringComparison.OrdinalIgnoreCase);
            ti.textureType=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            ti.sRGBTexture=path.EndsWith("-base.png",StringComparison.OrdinalIgnoreCase);
            ti.maxTextureSize=4096;
            ti.mipmapEnabled=true;
            ti.anisoLevel=16;
            ti.filterMode=FilterMode.Trilinear;
            ti.textureCompression=TextureImporterCompression.Uncompressed;
            var android=ti.GetPlatformTextureSettings("Android");
            android.name="Android";android.overridden=true;
            android.maxTextureSize=4096;android.format=TextureImporterFormat.ASTC_4x4;
            ti.SetPlatformTextureSettings(android);
            ti.SaveAndReimport();
        }
    }
    static void ConfigureCamera(Camera c)
    {
        if(c.GetComponent<SaltLine.AtmosphericScattering>()==null)c.gameObject.AddComponent<SaltLine.AtmosphericScattering>();
        c.allowHDR=true;
        c.allowMSAA=true;
        var d=c.GetComponent<UniversalAdditionalCameraData>();
        if(d==null)d=c.gameObject.AddComponent<UniversalAdditionalCameraData>();
        d.renderPostProcessing=true;
    }
    static void CreateGlobalVolume(string path,string sceneObject,int priority,bool high)
    {
        VolumeProfile profile=AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if(profile==null)
        {
            profile=ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile,path);
        }
        if(!profile.TryGet<Tonemapping>(out var tone))tone=profile.Add<Tonemapping>(true);
        tone.mode.Override(TonemappingMode.ACES);
        if(!profile.TryGet<Bloom>(out var bloom))bloom=profile.Add<Bloom>(true);
        bloom.intensity.Override(high?.16f:.10f);
        bloom.threshold.Override(high?1.28f:1.55f);
        bloom.scatter.Override(.52f);
        if(!profile.TryGet<ColorAdjustments>(out var cc))cc=profile.Add<ColorAdjustments>(true);
        cc.postExposure.Override(high?.10f:.08f);
        cc.contrast.Override(high?3f:1f);
        cc.saturation.Override(high?1f:0f);
        if(!profile.TryGet<DepthOfField>(out var dof))dof=profile.Add<DepthOfField>(true);
        dof.mode.Override(DepthOfFieldMode.Gaussian);
        dof.gaussianStart.Override(12f);
        dof.gaussianEnd.Override(40f);
        dof.gaussianMaxRadius.Override(.7f);
        dof.active=false;
        if(!profile.TryGet<Vignette>(out var vignette))vignette=profile.Add<Vignette>(true);
        vignette.intensity.Override(high?.06f:.03f);
        vignette.smoothness.Override(.25f);
        EditorUtility.SetDirty(profile);
        var obj=new GameObject(sceneObject);
        var volume=obj.AddComponent<Volume>();
        volume.isGlobal=true;volume.priority=priority;volume.weight=high?0f:1f;
        volume.sharedProfile=profile;
    }
    static ScriptableRendererFeature SetupSsaoFeature(UniversalRendererData renderer)
    {
        // Unity exposes the feature as a ScriptableRendererFeature; reflectively resolve URP's
        // concrete type because its namespace/assembly visibility varies by URP patch version.
        Type t=typeof(UniversalRendererData).Assembly.GetType("UnityEngine.Rendering.Universal.ScreenSpaceAmbientOcclusion");
        if(t==null){Debug.LogWarning("SSAO feature type unavailable; add Screen Space Ambient Occlusion in Renderer inspector.");return null;}
        foreach(var feature in renderer.rendererFeatures)
            if(feature!=null && feature.GetType()==t)return feature;
        var added=ScriptableObject.CreateInstance(t) as ScriptableRendererFeature;
        if(added==null){Debug.LogWarning("Could not create URP SSAO feature");return null;}
        added.name="HighFidelity_SSAO";
        AssetDatabase.AddObjectToAsset(added,renderer);
        renderer.rendererFeatures.Add(added);
        var sr=new SerializedObject(renderer);
        var featureMap=sr.FindProperty("m_RendererFeatureMap");
        if(featureMap!=null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(added,out string guid,out long localId))
        {
            int i=featureMap.arraySize;
            featureMap.arraySize=i+1;
            featureMap.GetArrayElementAtIndex(i).longValue=localId;
            sr.ApplyModifiedPropertiesWithoutUndo();
        }
        EditorUtility.SetDirty(renderer);
        added.Create();
        return added;
    }
    [MenuItem("SALT LINE/2. Build Android APK")]
    public static void BuildApk() { BuildApk(regenerateScene:false); }

    static void BuildApk(bool regenerateScene)
    {
        if(EditorUserBuildSettings.activeBuildTarget!=BuildTarget.Android)
        {
            if(Application.isBatchMode)
                throw new InvalidOperationException("Start Unity with -buildTarget Android before running SaltLineSetup.CiBuild.");
            if(!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android,BuildTarget.Android))
                throw new InvalidOperationException("Could not activate Android. Check that Android Build Support is installed, then select Android in Build Profiles.");
        }

        SaltLineDetailedMaps.Prepare();
        if(regenerateScene || !File.Exists(ScenePath))Generate();
        Directory.CreateDirectory("Build");
        EditorUserBuildSettings.buildAppBundle=false;
        var options=new BuildPlayerOptions
        {
            scenes=new[]{ScenePath},
            locationPathName="Build/SaltLine-debug.apk",
            target=BuildTarget.Android,
            options=BuildOptions.Development | BuildOptions.AllowDebugging
        };
        var report=BuildPipeline.BuildPlayer(options);
        if(report.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new Exception("Android APK build failed: "+report.summary.result);
        Debug.Log("SALT LINE APK: "+options.locationPathName);
    }
    // In CI, select Android on the command line before Unity imports the project.
    public static void CiBuild() { BuildApk(regenerateScene:true); }
}
#endif
