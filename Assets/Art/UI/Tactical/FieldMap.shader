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
        [HideInInspector] _TerrainBlur ("Zoom blur", Range(0,1)) = 0
        [HideInInspector] _SightCircle ("Observer world XY and radius", Vector) = (0,0,0,0)
        [HideInInspector] _MapFocus ("Map pointer focus", Float) = 0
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
            float4 _DrawBounds, _VisionBounds, _TerrainBounds, _ClipRect, _SightCircle, _TerrainTex_TexelSize, _MainTex_TexelSize;
            float _RevealAll, _Surface, _TerrainDetail, _MapFocus, _TerrainBlur;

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
                bool onMap = Inside(visionUV);
                float4 sight = onMap ? tex2D(_MainTex, visionUV) : 0;
                float seen = sight.r;
                // 탐사 자국만 보간합니다. 확보 셀 샘플이 인접 셀로 퍼지지 않게 표본 중심에서 읽습니다.
                float2 sampleUV = (floor(visionUV * _MainTex_TexelSize.zw) + .5) * _MainTex_TexelSize.xy;
                bool captured = onMap && tex2D(_MainTex, sampleUV).a > .5;
                float insideSight = _SightCircle.z - distance(world, _SightCircle.xy);
                // 개별 반투명 마스크를 겹치지 않고 시야의 합집합을 한 번 어둡게 합니다.
                insideSight = max(insideSight, (sight.b - .5) * 4.4);
                bool current = _RevealAll > .5 || (onMap && (captured || insideSight >= 0));

                if (_Surface < .5)
                {
                    // 화면의 실제 지형 위에는 시야 알파만 얹습니다. 축소된 지도 원본은 지도에서만 읽습니다.
                    float alpha = (_RevealAll > .5 || !onMap || captured) ? 0 : 1 - smoothstep(0, 2.2, insideSight);
                    #ifdef UNITY_UI_CLIP_RECT
                    alpha *= UnityGet2DClipping(input.local, _ClipRect);
                    #endif
                    return fixed4(.014, .019, .022, alpha) * input.color;
                }

                fixed4 color = fixed4(.014, .019, .022, 1);
                if (Inside(terrainUV) && onMap)
                {
                    float3 terrain = tex2D(_TerrainTex, terrainUV).rgb;
                    // 먼 배율에서만 지형을 낮추고, 가까운 현시야는 Stage 타일의 색과 픽셀 디테일을 살립니다.
                    if (_TerrainBlur > .01)
                    {
                        float2 texel = _TerrainTex_TexelSize.xy * lerp(.75, 2.5, _TerrainBlur);
                        float2 dx = float2(texel.x, 0), dy = float2(0, texel.y);
                        float3 neighboring = (tex2D(_TerrainTex, terrainUV + dx).rgb + tex2D(_TerrainTex, terrainUV - dx).rgb +
                            tex2D(_TerrainTex, terrainUV + dy).rgb + tex2D(_TerrainTex, terrainUV - dy).rgb) * .25;
                        terrain = lerp(terrain, neighboring, .48 * _TerrainBlur);
                    }
                    float lightness = dot(terrain, float3(.26, .58, .16));
                    float fidelity = _TerrainDetail * (1 - _TerrainBlur);
                    terrain = lerp(terrain, lightness.xxx, lerp(.54, .08, fidelity)) * lerp(.82, .96, fidelity);
                    // 탐사한 부분만 지형을 기억합니다. 미탐사 영역에는 해안 등 정적 정보도 드러나지 않습니다.
                    color.rgb = current ? terrain : terrain * float3(.48, .57, .59) * seen;
                }

                if (onMap && current && !captured && _RevealAll < .5)
                    color.rgb *= lerp(.80, 1, smoothstep(0, 2, insideSight));

                if (_Surface > .5 && current && captured)
                    color.rgb = lerp(color.rgb, float3(.31, .43, .34), .16);
                if (_Surface > 1.5 && !onMap) color.rgb = fixed3(.035, .049, .055);

                if (_Surface > 1.5)
                {
                    if (captured)
                    {
                        float2 texel = _MainTex_TexelSize.xy;
                        float horizontal = min(tex2D(_MainTex, sampleUV - float2(texel.x, 0)).a,
                            tex2D(_MainTex, sampleUV + float2(texel.x, 0)).a);
                        float vertical = min(tex2D(_MainTex, sampleUV - float2(0, texel.y)).a,
                            tex2D(_MainTex, sampleUV + float2(0, texel.y)).a);
                        color.rgb = lerp(color.rgb, float3(.52, .76, .54), .54 * (1 - min(horizontal, vertical)));
                    }
                    float radius = length((input.uv - .5) * 2);
                    float edge = max(.002, fwidth(radius));
                    color.rgb *= 1 - smoothstep(.79, .95, radius) * .32;
                    color.rgb = lerp(color.rgb, fixed3(.042, .055, .058), smoothstep(.937, .948, radius));
                    float3 rim = lerp(float3(.28, .34, .34), float3(.79, .69, .47), _MapFocus);
                    color.rgb = lerp(color.rgb, rim, smoothstep(.958, .971, radius) * (1 - smoothstep(.981, .996, radius)));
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
