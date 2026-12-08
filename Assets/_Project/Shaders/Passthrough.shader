Shader "CardboardXR/Passthrough"
{
    Properties
    {
        [MainTexture] _BaseMap ("Camera Image", 2D) = "black" {}
        _RealDepth ("Real depth (meters)", 2D) = "black" {}
        _HumanStencil ("Human stencil", 2D) = "black" {}
        _DepthMode ("Depth mode", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Background" }
        Pass
        {
            Name "Passthrough"
            Tags { "LightMode"="UniversalForward" }
            Cull Off
            ZWrite On
            ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.5
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_RealDepth); SAMPLER(sampler_RealDepth);
            TEXTURE2D(_HumanStencil); SAMPLER(sampler_HumanStencil);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _DepthU, _DepthV, _CameraOrigin, _CameraForward;
                float _DepthMode;
            CBUFFER_END
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; };
            struct Output { half4 color : SV_Target; float depth : SV_Depth; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.world=TransformObjectToWorld(v.positionOS);
                o.positionCS=TransformWorldToHClip(o.world);
                o.uv=v.uv;
                return o;
            }
            Output Frag(Varyings i)
            {
                Output o;
                o.color=half4(SAMPLE_TEXTURE2D(_BaseMap,sampler_BaseMap,i.uv).rgb,1);
                #if UNITY_REVERSED_Z
                o.depth=0;
                #else
                o.depth=1;
                #endif
                // No inferred hand mesh. Reproject the real distance along the camera ray.
                // Invalid/missing depth leaves the background at the far plane.
                if(_DepthMode>0.5)
                {
                    float3 uv1=float3(i.uv,1);
                    float2 uv=float2(dot(uv1,_DepthU.xyz),dot(uv1,_DepthV.xyz));
                    if(all(uv>=0) && all(uv<=1))
                    {
                        float meters=SAMPLE_TEXTURE2D(_RealDepth,sampler_RealDepth,uv).r;
                        bool valid=meters>0.08 && meters<15;
                        if(_DepthMode>1.5)valid=valid && SAMPLE_TEXTURE2D(_HumanStencil,sampler_HumanStencil,uv).r>0.5;
                        float3 ray=i.world-_CameraOrigin.xyz;
                        float cameraZ=dot(ray,_CameraForward.xyz);
                        if(valid && cameraZ>0.0001)
                        {
                            float3 point=_CameraOrigin.xyz+ray*(meters/cameraZ);
                            float4 clip=TransformWorldToHClip(point);
                            if(clip.w>0.0001)o.depth=saturate(clip.z/clip.w);
                        }
                    }
                }
                return o;
            }
            ENDHLSL
        }
    }
}
