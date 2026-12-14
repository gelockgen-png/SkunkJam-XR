Shader "SkunkJam/VirtualScopeView" {
 Properties { _MainTex("Scene",2D)="black"{} }
 SubShader {
  Tags {"Queue"="Overlay" "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline"}
  Pass {
   Cull Off ZWrite Off ZTest Always
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
   struct Attributes {float4 positionOS:POSITION;float2 uv:TEXCOORD0;};
   struct Varyings {float4 positionCS:SV_POSITION;float2 uv:TEXCOORD0;};
   Varyings vert(Attributes v){Varyings o;o.positionCS=TransformObjectToHClip(v.positionOS.xyz);o.uv=v.uv;return o;}
   half4 frag(Varyings i):SV_Target {
     float2 p=i.uv-.5;float r=length(p);clip(.5-r);
     if(r>.455)return half4(.027,.034,.044,1);
     half3 col=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv).rgb;
     col*=1-smoothstep(.38,.455,r)*.30;
     float cross=min(abs(p.x),abs(p.y));float line=(1-smoothstep(.001,.003,cross))*smoothstep(.023,.031,r);
     float dot=1-smoothstep(.004,.009,r);
     col=lerp(col,half3(.015,.02,.025),line*.78);
     col=lerp(col,half3(.5,1,.35),dot);
     return half4(col,1);
   }
   ENDHLSL
  }
 }
}