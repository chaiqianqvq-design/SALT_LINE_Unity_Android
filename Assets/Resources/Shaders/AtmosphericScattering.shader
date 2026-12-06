Shader "SaltLine/AtmosphericScattering"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+90" }
        Pass
        {
            ZWrite Off ZTest Always Cull Off
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float _Density;
            int _Steps;
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionCS=float4(input.positionOS.xy,0,1);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float2 uv=GetNormalizedScreenSpaceUV(i.positionCS);
                float depth=SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                depth=lerp(UNITY_NEAR_CLIP_VALUE,1,depth);
                #endif
                float3 endpoint=ComputeWorldSpacePosition(uv,depth,UNITY_MATRIX_I_VP);
                float3 ray=endpoint-_WorldSpaceCameraPos;
                float distanceToScene=min(length(ray),40.0);
                float3 direction=normalize(ray);
                float stepLength=distanceToScene/max(_Steps,1);
                // Stable spatial jitter avoids a new temporal noise pattern every frame.
                float jitter=frac(sin(dot(i.positionCS.xy,float2(12.9898,78.233)))*43758.5453);
                Light sun=GetMainLight();
                float phase=.65+pow(saturate(dot(direction,sun.direction)),8)*1.6;
                float transmission=1;
                float3 scattered=0;
                [loop] for(int n=0;n<_Steps;n++)
                {
                    float3 point=_WorldSpaceCameraPos+direction*((n+jitter)*stepLength);
                    float4 shadow=TransformWorldToShadowCoord(point);
                    float visibility=MainLightRealtimeShadow(shadow);
                    float heightDensity=.28+.72*exp2(-max(point.y,0)*.34);
                    float absorbed=1-exp(-_Density*heightDensity*stepLength);
                    scattered+=transmission*absorbed*(float3(.11,.14,.17)+sun.color*(phase*visibility));
                    transmission*=1-absorbed;
                }
                return half4(scattered,1-transmission);
            }
            ENDHLSL
        }
    }
}
