Shader "UI/The Developer/Field Map"
{
    Properties
    {
        [PerRendererData] _MainTex ("Visibility", 2D) = "black" {}
        _TerrainTex ("Field terrain", 2D) = "black" {}
        [HideInInspector] _GroundTex ("Ground and water", 2D) = "black" {}
        [HideInInspector] _DetailTex ("Close terrain", 2D) = "black" {}
        [HideInInspector] _DetailBounds ("Close world XY", Vector) = (0,0,1,1)
        [HideInInspector] _DetailWeight ("Close weight", Range(0,1)) = 0
        [HideInInspector] _DrawBounds ("Display world XY", Vector) = (0,0,1,1)
        [HideInInspector] _VisionBounds ("Fog world XY", Vector) = (0,0,1,1)
        [HideInInspector] _TerrainBounds ("Terrain world XY", Vector) = (0,0,1,1)
        [HideInInspector] _RevealAll ("Runtime debug visibility", Float) = 0
        [HideInInspector] _TerrainDetail ("Show terrain detail", Float) = 1
        [HideInInspector] _TerrainBlur ("Zoom blur", Range(0,1)) = 0
        [HideInInspector] _SightCircle ("Observer world XY and radius", Vector) = (0,0,0,0)
        [HideInInspector] _SightFadeWidth ("Sight edge width in world units", Float) = 2.2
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
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct AppData { float4 position : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; };
            struct Varyings { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float2 local : TEXCOORD1; fixed4 color : COLOR; };

            sampler2D _MainTex, _TerrainTex, _GroundTex, _DetailTex;
            float4 _DetailBounds;
            float _DetailWeight;
            float4 _DrawBounds, _VisionBounds, _TerrainBounds, _ClipRect, _SightCircle, _MainTex_TexelSize;
            float _RevealAll, _Surface, _TerrainDetail, _MapFocus, _TerrainBlur, _SightFadeWidth;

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

            // 두 시야가 모두 얕게 걸칠 때는 각 경계로의 최단점이 다른 시야 안에 있을 수 있다.
            // 이때만 두 접선의 교점까지 거리를 사용한다. 시야 밖 틈은 보간으로 메우지 않는다.
            float UnionDepth(float2 world, float player, float fixedSight, float width)
            {
                float depth = max(player, fixedSight);
                float other = min(player, fixedSight);
                // 모든 분기가 같은 초기값을 반환해 D3D11에서도 비중첩 경로가 정의된다.
                UNITY_BRANCH
                if (depth > 0 && depth < width && other > -width)
                {
                    float2 uv = (world - _VisionBounds.xy) / _VisionBounds.zw;
                    float2 delta = _MainTex_TexelSize.xy;
                    float2 x = float2(delta.x, 0), y = float2(0, delta.y);
                    float2 normal = float2(
                        tex2Dlod(_MainTex, float4(uv + x,0,0)).b - tex2Dlod(_MainTex, float4(uv - x,0,0)).b,
                        tex2Dlod(_MainTex, float4(uv + y,0,0)).b - tex2Dlod(_MainTex, float4(uv - y,0,0)).b);
                    normal /= delta * _VisionBounds.zw;
                    float2 observer = _SightCircle.xy - world;
                    float scale = rsqrt(max(1e-6, dot(normal, normal) * dot(observer, observer)));
                    float cosine = clamp(dot(normal, observer) * scale, -1, 1);
                    float along = max(0, other - depth * cosine);
                    // 거의 평행한 접선에서 무한히 먼 교점을 만들지 않도록 최소 각도를 둔다.
                    depth = sqrt(depth * depth + along * along / max(.04, 1 - cosine * cosine));
                }
                return depth;
            }

            // 밉에서 먼저 잔무늬를 낮추고 화면 픽셀 단위의 커널로 묶는다. 시야와 표식에는 적용하지 않는다.
            float3 FilterGround(float2 uv, float2 pixel, float distance)
            {
                float2 stepUV = pixel * lerp(.65, 1.65, distance);
                float2 x = float2(stepUV.x, 0), y = float2(0, stepUV.y);
                float bias = lerp(.6, 1.65, distance);
                float3 center = tex2Dbias(_GroundTex, float4(uv, 0, bias)).rgb;
                float3 cross = tex2Dbias(_GroundTex, float4(uv + x, 0, bias)).rgb
                             + tex2Dbias(_GroundTex, float4(uv - x, 0, bias)).rgb
                             + tex2Dbias(_GroundTex, float4(uv + y, 0, bias)).rgb
                             + tex2Dbias(_GroundTex, float4(uv - y, 0, bias)).rgb;
                return center * .36 + cross * .16;
            }

            float3 MapTerrain(float2 world, float2 uv)
            {
                float distant = saturate(_TerrainBlur);
                float simplify = 1 - _TerrainDetail * (1 - smoothstep(.08, .93, distant));
                float2 pixel = fwidth(uv);
                float3 terrain = 0;
                if (simplify < 1)
                {
                    float bias = distant * 2.1;
                    terrain = tex2Dbias(_TerrainTex, float4(uv, 0, bias)).rgb;
                    if (_DetailWeight > 0)
                    {
                        float2 closeUV = (world - _DetailBounds.xy) / _DetailBounds.zw;
                        if (Inside(closeUV))
                            terrain = lerp(terrain, tex2Dbias(_DetailTex, float4(closeUV, 0, bias)).rgb, _DetailWeight);
                    }
                }
                if (simplify > 0)
                    terrain = lerp(terrain, FilterGround(uv, pixel, distant), simplify);
                float lightness = dot(terrain, float3(.26, .58, .16));
                float3 normal = lerp(terrain, lightness.xxx, .06 + .32 * distant) * (.98 - .15 * distant);
                float3 quiet = lerp(terrain, lightness.xxx, .52) * float3(.66, .73, .71);
                return lerp(quiet, normal, _TerrainDetail);
            }

            fixed4 Frag(Varyings input) : SV_Target
            {
                float2 world = _DrawBounds.xy + input.uv * _DrawBounds.zw;
                float2 visionUV = (world - _VisionBounds.xy) / _VisionBounds.zw;
                float2 terrainUV = (world - _TerrainBounds.xy) / _TerrainBounds.zw;
                bool onMap = Inside(visionUV);
                float4 sight = onMap ? tex2D(_MainTex, visionUV) : 0;
                float seen = sight.r;
                // 점유 및 지도 표시 자격은 원래 표본에서 읽습니다. B만 부드러운 표시용 경계입니다.
                float2 sampleUV = (floor(visionUV * _MainTex_TexelSize.zw) + .5) * _MainTex_TexelSize.xy;
                float4 cellSight = onMap ? tex2D(_MainTex, sampleUV) : 0;
                bool captured = onMap && cellSight.a > .5;
                float observerDistance = _SightCircle.z - distance(world, _SightCircle.xy);
                float fadeWidth = max(.001, _SightFadeWidth);
                float externalDistance = (sight.b - .5) * (2 * fadeWidth);
                // 플레이어, 터렛, 확보된 땅의 합집합에 한 번만 같은 경계 감쇠를 적용합니다.
                float2 toEdge = min(visionUV, 1 - visionUV) * _VisionBounds.zw;
                externalDistance = min(externalDistance, min(toEdge.x, toEdge.y));
                float insideSight = UnionDepth(world, observerDistance, externalDistance, fadeWidth);
                float visibility = smoothstep(0, fadeWidth, insideSight);
                bool current = _RevealAll > .5 || (onMap && (captured || cellSight.g > .5 || observerDistance >= 0));

                if (_Surface < .5)
                {
                    // 화면의 실제 지형 위에는 시야 알파만 얹습니다. 축소된 지도 원본은 지도에서만 읽습니다.
                    // 마스크 밖에서 알파를 0으로 만들면 직사각형으로 필드가 드러난다.
                    float alpha = _RevealAll > .5 ? 0 : 1 - visibility;
                    #ifdef UNITY_UI_CLIP_RECT
                    alpha *= UnityGet2DClipping(input.local, _ClipRect);
                    #endif
                    return fixed4(.014, .019, .022, alpha) * input.color;
                }

                fixed4 color = fixed4(.014, .019, .022, 1);
                if (Inside(terrainUV) && onMap)
                {
                    float3 terrain = MapTerrain(world, terrainUV);
                    // 탐사한 부분만 지형을 기억합니다. 미탐사 영역에는 해안 등 정적 정보도 드러나지 않습니다.
                    // 현재 시야의 색을 보간하면 G 채널 한 칸마다 원형 경계가 계단처럼 끊기지 않는다.
                    float3 memory = terrain * float3(.48, .57, .59) * seen;
                    color.rgb = _RevealAll > .5 ? terrain : lerp(memory, terrain, visibility);
                }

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
