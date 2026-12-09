Shader "CardboardXR/SkunkJamPixelOcclusion"
{
    Properties
    {
        _HumanStencil ("People stencil", 2D) = "black" {}
        _MetricDepth ("Metric depth", 2D) = "black" {}
    }
    SubShader
    {
        Tags {"RenderPipeline"="UniversalPipeline" "Queue"="Geometry-10" "RenderType"="Opaque"}
        Pass
        {
            Name "PixelDepth"
            Tags {"LightMode"="UniversalForward"}
            Cull Off
            ColorMask 0
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_HumanStencil);
            TEXTURE2D(_MetricDepth);
            SAMPLER(sampler_linear_clamp);
            SAMPLER(sampler_point_clamp);
            CBUFFER_START(UnityPerMaterial)
                float4x4 _CameraUv;
                float4 _CaptureOrigin;
                float4 _CaptureForward;
                float _UseStencil;
            CBUFFER_END
            struct Attributes { float3 positionOS:POSITION; float2 uv:TEXCOORD0; };
            struct Varyings { float4 positionCS:SV_POSITION; float2 uv:TEXCOORD0; float3 positionWS:TEXCOORD1; };
            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS=TransformObjectToWorld(input.positionOS);
                o.positionCS=TransformWorldToHClip(o.positionWS);
                o.uv=input.uv;
                return o;
            }
            float Frag(Varyings i):SV_Depth
            {
                // Exact same widened display transform as the camera color blit.
                float2 uv=mul(float3(i.uv,1.0), (float3x3)_CameraUv).xy;
                clip(min(min(uv.x,uv.y),min(1-uv.x,1-uv.y)));
                if(_UseStencil>0.5)
                {
                    float stencil=SAMPLE_TEXTURE2D(_HumanStencil,sampler_linear_clamp,uv).r;
                    clip(stencil-0.65);
                }
                // Never interpolate depth across foreground/background discontinuities.
                float d=SAMPLE_TEXTURE2D(_MetricDepth,sampler_point_clamp,uv).r;
                if(!(d>=0.12 && d<=8.0)) discard;
                float3 ray=i.positionWS-_CaptureOrigin.xyz;
                float z=dot(ray,_CaptureForward.xyz);
                if(z<=0.001)discard;
                float3 world=_CaptureOrigin.xyz+ray*(d/z);
                float4 p=TransformWorldToHClip(world);
                if(p.w<=0.001)discard;
                float depth=p.z/p.w;
                #if defined(SHADER_API_GLCORE) || defined(SHADER_API_GLES3)
                    depth=depth*0.5+0.5;
                #endif
                if(!(depth>=0 && depth<=1))discard;
                return depth;
            }
            ENDHLSL
        }
    }
}
