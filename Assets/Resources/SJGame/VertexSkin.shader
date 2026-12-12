Shader "SkunkJam/VertexSkin" {
 Properties { _HeadClip("Head clearance",Float)=0 _PartVisible("Part visible",Float)=1 _EyePosition("Eye world position",Vector)=(0,0,0,1) }
 SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
 Pass {
 HLSLPROGRAM
 #pragma vertex Vert
 #pragma fragment Frag
 #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
 CBUFFER_START(UnityPerMaterial)
 float _HeadClip; float _PartVisible; float4 _EyePosition;
 CBUFFER_END
 struct A { float4 positionOS:POSITION; float3 normalOS:NORMAL; half4 color:COLOR; };
 struct V { float4 positionCS:SV_POSITION; half4 color:COLOR; float3 world:TEXCOORD0; };
 V Vert(A a) { V o; o.positionCS=TransformObjectToHClip(a.positionOS.xyz); o.world=TransformObjectToWorld(a.positionOS.xyz); float3 n=TransformObjectToWorldNormal(a.normalOS); o.color=half4(a.color.rgb*(.70+.30*saturate(dot(n,normalize(float3(.3,.8,.5))))),a.color.a);return o; }
 half4 Frag(V v):SV_Target {clip(_PartVisible-.5);if(_HeadClip>0)clip(distance(v.world,_EyePosition.xyz)-_HeadClip);return v.color;}
 ENDHLSL
 }
 }
}
