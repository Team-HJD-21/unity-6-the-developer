Shader "UI/ResearchPathFlow"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]
        Pass
        {
            CGPROGRAM
            #pragma editor_sync_compilation
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"
            float4 _ClipRect;
            float _Travel;
            struct Varyings
            {
                float4 vertex : SV_POSITION;
                float4 local : TEXCOORD0;
                half4 color : COLOR;
                float travel : TEXCOORD1;
            };
            Varyings vert(appdata_full v)
            {
                Varyings o;
                o.local = v.vertex;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.travel = v.texcoord.x;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float trail = _Travel - i.travel;
                float phase = frac((trail + 22) / 690) * 690 - 22;
                half light = step(-22, trail) * smoothstep(-22, 0, phase) * (1 - smoothstep(0, 175, phase));
                half4 c = i.color;
                c.rgb = lerp(c.rgb * half3(.87, .65, .38), saturate(c.rgb + half3(.15, .32, .16)), light);
                c.a = saturate(c.a * (.57 + 1.3 * light));
                #ifdef UNITY_UI_CLIP_RECT
                c.a *= UnityGet2DClipping(i.local.xy, _ClipRect);
                #endif
                return c;
            }
            ENDCG
        }
    }
}
