Shader "UI/The Developer/Field Map"
{
    Properties
    {
        [PerRendererData] _MainTex ("Visibility", 2D) = "black" {}
        _TerrainTex ("Authored terrain", 2D) = "black" {}
        [HideInInspector] _DrawBounds ("Display world XY", Vector) = (0,0,1,1)
        [HideInInspector] _VisionBounds ("Fog world XY", Vector) = (0,0,1,1)
        [HideInInspector] _TerrainBounds ("Terrain world XY", Vector) = (0,0,1,1)
        [HideInInspector] _RevealAll ("Runtime debug visibility", Float) = 0
        [HideInInspector] _TerrainDetail ("Show terrain detail", Float) = 1
        [HideInInspector] _Surface ("Surface presentation mode", Float) = 0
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
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct AppData { float4 position : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float2 local : TEXCOORD1; fixed4 color : COLOR; };

            sampler2D _MainTex, _TerrainTex;
            float4 _DrawBounds, _VisionBounds, _TerrainBounds, _ClipRect;
            float _RevealAll, _Surface, _TerrainDetail;

            Varyings Vert(AppData input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.uv = input.uv;
                output.local = input.position.xy;
                output.color = input.color;
                return output;
            }

            bool Inside(float2 uv) { return all(uv >= 0) && all(uv < 1); }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float2 world = _DrawBounds.xy + input.uv * _DrawBounds.zw;
                float2 visionUV = (world - _VisionBounds.xy) / _VisionBounds.zw;
                float2 terrainUV = (world - _TerrainBounds.xy) / _TerrainBounds.zw;
                float state = Inside(visionUV) ? tex2D(_MainTex, visionUV).r : 0;
                if (_RevealAll > .5) state = 1;

                fixed4 color = fixed4(0, 0, 0, 1);
                if (_Surface < .5 && (state > .75 || !Inside(visionUV))) color.a = 0;
                else if (state > .25 && Inside(terrainUV))
                {
                    fixed3 terrain = tex2D(_TerrainTex, terrainUV).rgb;
                    if (_Surface > .5)
                    {
                        // 실제 지형의 경계와 통로를 유지하며 미세한 픽셀 명암 차이를 줄입니다.
                        float shades = lerp(8, 14, _TerrainDetail);
                        terrain = floor(terrain * shades + .5) / shades;
                        terrain = lerp(terrain, dot(terrain, fixed3(.299, .587, .114)).xxx, lerp(.43, .16, _TerrainDetail));
                    }
                    color.rgb = terrain * (state > .75 ? 1 : .32);
                }
                else if (_Surface > 1.5 && !Inside(visionUV)) color.rgb = fixed3(.05, .065, .06);

                if (_Surface > 1.5)
                {
                    float radius = length((input.uv - .5) * 2);
                    float edge = max(.002, fwidth(radius));
                    color.rgb = lerp(color.rgb, fixed3(.42, .46, .40), smoothstep(.955, .976, radius));
                    color.a *= 1 - smoothstep(1 - edge, 1, radius);
                }
                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(input.local, _ClipRect);
                #endif
                return color * input.color;
            }
            ENDCG
        }
    }
}
