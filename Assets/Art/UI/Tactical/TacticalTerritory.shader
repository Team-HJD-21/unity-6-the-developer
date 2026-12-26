Shader "The Developer/UI/TacticalTerritory"
{
 Properties
 {
  [HideInInspector] _LandMask("Land", 2D) = "white" {}
  [HideInInspector] _ShoreDistance("Shore distance", 2D) = "white" {}
        [HideInInspector] _LandBounds("Land XY", Vector) = (0,0,0,0)
  [HideInInspector] _EdgeMotion("Edge motion",Float)=0
  [HideInInspector] _EdgeMode("Edge mode",Float)=0
  [PerRendererData] _MainTex("Region masks",2D)="black" {}
  _Captured("Captured",Color)=(.31,.64,.45,.27)
  _Available("Available",Color)=(.52,.67,.63,.11)
  _Capturing("Capturing",Color)=(.87,.68,.35,.28)
  _Unoccupied("Unoccupied",Color)=(.09,.10,.13,.18)
  [HideInInspector] _FieldSight ("Field sight", 2D) = "black" {}
  [HideInInspector] _RegionBounds ("Region world XY", Vector) = (0,0,1,1)
  [HideInInspector] _VisionBounds ("Fog world XY", Vector) = (0,0,1,1)
  [HideInInspector] _SightCircle ("Player XY and sight radius", Vector) = (0,0,0,0)
  [HideInInspector] _ApplyFieldSight ("Apply field sight", Float) = 0
  _StencilComp("Stencil Comparison",Float)=8
  _Stencil("Stencil ID",Float)=0
  _StencilOp("Stencil Operation",Float)=0
  _StencilWriteMask("Stencil Write Mask",Float)=255
  _StencilReadMask("Stencil Read Mask",Float)=255
  _ColorMask("Color Mask",Float)=15
 }
 SubShader
 {
  Tags {"Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True"}
  Stencil { Ref [_Stencil] Comp [_StencilComp] Pass [_StencilOp] ReadMask [_StencilReadMask] WriteMask [_StencilWriteMask] }
  Cull Off Lighting Off ZWrite Off ZTest [unity_GUIZTestMode]
  Blend SrcAlpha OneMinusSrcAlpha ColorMask [_ColorMask]
  Pass
  {
   CGPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
   #include "UnityCG.cginc"
   #include "UnityUI.cginc"
   struct a2v {float4 vertex:POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;};
   struct v2f {float4 vertex:SV_POSITION;float4 color:COLOR;float2 uv:TEXCOORD0;float4 world:TEXCOORD1;};
   sampler2D _LandMask, _ShoreDistance;
   float4 _LandBounds;
   float _EdgeMode, _EdgeMotion;
   sampler2D _MainTex, _FieldSight;
   float4 _MainTex_TexelSize,_ClipRect,_Captured,_Available,_Capturing,_Unoccupied;
   float4 _RegionBounds, _VisionBounds, _SightCircle;
   float _ApplyFieldSight;
   v2f vert(a2v i){v2f o;o.world=i.vertex;o.vertex=UnityObjectToClipPos(i.vertex);o.uv=i.uv;o.color=i.color;return o;}
   fixed4 frag(v2f i):SV_Target
   {
    if (_EdgeMode > .5)
    {
     fixed4 edge = i.color;
     if (i.uv.x > .5)
     {
      bool ground = i.uv.x > 4.5;
      float2 land = i.uv - float2(ground ? 6 : 2, 0);
      if (any(land < 0) || any(land >= 1)) discard;
      clip(tex2D(_LandMask,land).r - .5);
      if (ground) edge.a *= smoothstep(.30, 1, tex2D(_ShoreDistance,land).r);
      float2 xy = land * _LandBounds.zw + _LandBounds.xy;
      float sweep = pow(saturate(.5 + .5*cos(dot(xy,float2(.39,.31)) - _Time.y*1.6)),9);
      if (i.color.a > .7) edge.rgb = lerp(edge.rgb, float3(.92,1,1), sweep*.48*_EdgeMotion);
     }
     #ifdef UNITY_UI_CLIP_RECT
     edge.a *= UnityGet2DClipping(i.world.xy,_ClipRect);
     #endif
     return edge;
    }
    if (_LandBounds.z > 0)
    {
     float2 land = (_RegionBounds.xy + i.uv * _RegionBounds.zw - _LandBounds.xy) / _LandBounds.zw;
     if (any(land < 0) || any(land >= 1)) discard;
     clip(tex2D(_LandMask,land).r - .5);
    }
    if (_ApplyFieldSight > .5)
    {
     float2 worldXY = _RegionBounds.xy + i.uv * _RegionBounds.zw;
     float2 sightUV = (worldXY - _VisionBounds.xy) / _VisionBounds.zw;
     float2 delta = worldXY - _SightCircle.xy;
     bool inSight = _SightCircle.z > 0 && dot(delta, delta) <= _SightCircle.z * _SightCircle.z;
     bool inMask = all(sightUV >= 0) && all(sightUV < 1);
     bool inCapturedLand = inMask && tex2D(_FieldSight, sightUV).g > .75;
     if (!inSight && !inCapturedLand) return fixed4(0,0,0,0);
    }
    float2 d=_MainTex_TexelSize.xy*.8;
    float4 m=tex2D(_MainTex,i.uv)*4;
    m+=tex2D(_MainTex,i.uv+float2(d.x,0))*2+tex2D(_MainTex,i.uv-float2(d.x,0))*2;
    m+=tex2D(_MainTex,i.uv+float2(0,d.y))*2+tex2D(_MainTex,i.uv-float2(0,d.y))*2;
    m+=tex2D(_MainTex,i.uv+d)+tex2D(_MainTex,i.uv-d)+tex2D(_MainTex,i.uv+float2(d.x,-d.y))+tex2D(_MainTex,i.uv+float2(-d.x,d.y));m/=16;
    float4 tone=_Captured*m.r+_Available*m.g+_Capturing*m.b+_Unoccupied*m.a;
    // 내부 셀 선 없이 연결된 면을 표시합니다. 정확한 점유 외곽선은 별도 동일 월드 선분입니다.
    fixed4 c=float4(tone.rgb,tone.a);c*=i.color;
    #ifdef UNITY_UI_CLIP_RECT
    c.a*=UnityGet2DClipping(i.world.xy,_ClipRect);
    #endif
    return c;
   }
   ENDCG
  }
 }
}
