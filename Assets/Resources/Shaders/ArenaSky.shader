Shader "SaltLine/ArenaSky"
{
    Properties
    {
        _Clouds("Cloud density", 2D)="gray" {}
        _Cover("Coverage",Range(0,1))=.52
        _Horizon("Horizon",Color)=(.70,.76,.80,1)
        _Zenith("Zenith",Color)=(.24,.46,.73,1)
        _SolarDirection("Sun",Vector)=(0,1,0,0)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Clouds); SAMPLER(sampler_Clouds);
            float4 _Horizon,_Zenith,_SolarDirection;
            float _Cover;
            struct Varyings { float4 pos:SV_POSITION;float3 dir:TEXCOORD0; };
            Varyings vert(float4 vertex:POSITION)
            {
                Varyings o;o.pos=TransformObjectToHClip(vertex.xyz);o.dir=vertex.xyz;return o;
            }
            half4 frag(Varyings i):SV_Target
            {
                float3 d=normalize(i.dir),sun=normalize(_SolarDirection.xyz);
                float elevation=saturate(d.y);
                float3 sky=lerp(_Horizon.rgb,_Zenith.rgb,sqrt(elevation));
                float2 uv=d.xz/(.18+elevation)*.28;
                float density=SAMPLE_TEXTURE2D(_Clouds,sampler_Clouds,uv).r;
                float litEdge=SAMPLE_TEXTURE2D(_Clouds,sampler_Clouds,uv+sun.xz*.012).r;
                float cover=smoothstep(_Cover-.08,_Cover+.15,density)*smoothstep(0,.13,elevation);
                float light=saturate(.66+(density-litEdge)*2.4);
                float cosSun=saturate(dot(d,sun));
                sky+=float3(1,.78,.50)*pow(cosSun,45)*.42;
                sky=lerp(sky,lerp(_Horizon.rgb*.73,float3(1,.97,.91),light),cover);
                float disc=smoothstep(.99994,.99999,cosSun);
                return half4(sky+disc*(1-cover)*float3(5,4.2,3.0),1);
            }
            ENDHLSL
        }
    }
}
