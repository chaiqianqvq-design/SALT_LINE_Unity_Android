using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace SaltLine
{
    /// <summary>
    /// Quality is a floor, not a device auto-downshift. Report hardware limitations instead
    /// of silently reducing shadows, texture resolution, AA or screen resolution.
    /// </summary>
    public static class HighFidelityDeviceGuard
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Verify()
        {
            QualitySettings.globalTextureMipmapLimit=0;
            if(Application.platform==RuntimePlatform.Android)
            {
                if(!SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_4x4))
                    Debug.LogError("SALT LINE: device does not advertise ASTC 4x4 support. " +
                                   "No low-fidelity texture fallback is enabled; this Android GPU needs qualification.");
                if(SystemInfo.graphicsMemorySize>0 && SystemInfo.graphicsMemorySize<4096)
                    Debug.LogWarning("SALT LINE: GPU reports less than 4 GB graphics memory. " +
                                     "High fidelity is retained; run GPU profiler and qualify the device before release.");
            }
            var urp=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if(urp==null)
            {
                Debug.LogError("SALT LINE: high-fidelity URP asset is missing.");
                return;
            }
            if(urp.renderScale<1f || urp.mainLightShadowmapResolution<2048 || urp.msaaSampleCount<4)
                Debug.LogError("SALT LINE: default render pipeline does not match the mobile quality baseline.");
        }
    }
}
