Shader "SkunkJam/VertexSkin" {
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
 Pass {
 HLSLPROGRAM
 #pragma vertex Vert
 #pragma fragment Frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; };
 struct V { float4 positionCS:SV_POSITION; half4 color:COLOR; };
 V Vert(A a) { V o; o.positionCS=TransformObjectToHClip(a.positionOS.xyz); float3 n=TransformObjectToWorldNormal(a.normalOS); o.color=half4(a.color.rgb*(.70+.30*saturate(dot(n,normalize(float3(.3,.8,.5))))),a.color.a);return o; }
 half4 Frag(V v):SV_Target {return v.color;}
 ENDHLSL
 }
 }
}
