Shader "TheDeveloper/Enemy/HitFlash"
{
    Properties
    {
        _MainTex("Diffuse", 2D) = "white" {}
        [HideInInspector] _BlightAtlas("Blight Atlas", 2D) = "black" {}
        [PerRendererData] [HideInInspector] _BlightRegion("Blight Region", Vector) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _BlightTile("Blight Tile", Vector) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _UseCryoArmMask("Use Cryo Arm Mask", Float) = 0
        [PerRendererData] [HideInInspector] _CryoArmMask("Cryo Arm Mask", 2D) = "black" {}
        _MaskTex("Mask", 2D) = "white" {}
        _NormalMap("Normal Map", 2D) = "bump" {}
        [MaterialToggle] _ZWrite("ZWrite", Float) = 0
        _HitFlash("Hit Flash", Range(0, 1)) = 0
        [HideInInspector] _Enrage("Enrage", Range(0, 1)) = 0
        [HideInInspector] _CryoHit("Cryo Hit", Range(0, 1)) = 0
        [PerRendererData] [HideInInspector] _CryoShadowTint("Cryo Shadow Tint", Color) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _CryoHighlightTint("Cryo Highlight Tint", Color) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _CryoTintStrength("Cryo Tint Strength", Float) = 0
        [PerRendererData] [HideInInspector] _CryoFrostProgress("Cryo Frost Progress", Float) = 1
        [PerRendererData] [HideInInspector] _CryoFrostUvTransform("Cryo Frost UV Transform", Vector) = (0, 0, 0, 0)
        [HideInInspector] _HitRecoilOffset("Hit Recoil Offset", Float) = 0
        [HideInInspector] _HitSquash("Hit Squash", Vector) = (0, 0, 0, 0)
        [HideInInspector] _HitLean("Hit Lean", Float) = 0
        [PerRendererData] [HideInInspector] _UseRendererSpaceHitDeformation("Use Renderer Space Hit Deformation", Float) = 0

        // Legacy properties. They're here so that materials using this shader can gracefully fallback to the legacy sprite shader.
        [HideInInspector] _Color("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor("RendererColor", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha("Enable External Alpha", Float) = 0
    }

    SubShader
    {
        Tags {"Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite [_ZWrite]

        HLSLINCLUDE
#include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
#include "EnemyHitColor.hlsl"

        TEXTURE2D(_CryoArmMask);
        SAMPLER(sampler_CryoArmMask);

#if defined(_BLIGHT_CORE)
        TEXTURE2D(_BlightAtlas);
        SAMPLER(sampler_BlightAtlas);
        float4 _BlightAtlas_TexelSize;

        // 본체 UV를 사용하므로 피격 변형과 반전 시에도 심장과 발광이 같은 픽셀에 남습니다.
        // 왼쪽에는 원본과 달라진 몸통 픽셀만 저장합니다. 오른쪽은 같은 자세에서 드러난 부분의 빛입니다.
        half4 SampleBlight(float2 uv, float4 region, float4 tile, inout half4 body)
        {
            float2 pixel = floor(uv * region.xy) - region.zw;
            if (any(pixel < 0) || any(pixel >= tile.w)) return 0;
            float2 atlasUV = (tile.xy + pixel + 0.5) * _BlightAtlas_TexelSize.xy;
            half4 chest = SAMPLE_TEXTURE2D_LOD(_BlightAtlas, sampler_BlightAtlas, atlasUV, 0);
            if (chest.a > 0) body.rgb = chest.rgb;
            return SAMPLE_TEXTURE2D_LOD(_BlightAtlas, sampler_BlightAtlas, atlasUV + float2(0.5, 0), 0);
        }

        // 감염핵을 쓰는 보스는 완전히 냉각돼도 원래 박동의 32%를 유지합니다. 흰 점멸이 강할 때는 빛을 가립니다.
        half3 ApplyBlightGlow(half3 color, half4 glow, half pulse, half flash, half cryo)
        {
            half strength = pulse * (1.0h - saturate(flash)) * lerp(1.0h, 0.32h, saturate(cryo));
            return lerp(color, glow.rgb, glow.a * strength);
        }
#endif

        // 기존 발끝의 진하기를 유지하고, 이웃한 높이 사이의 발목 경계만 부드럽게 연결합니다.
        half3 ApplyBossFootFrost(half3 color, float2 uv, half cryo, float4 uvTransform)
        {
            float2 bodyUv = saturate((uv - uvTransform.xy) * uvTransform.zw);
            float column = clamp(bodyUv.x * 12.0 - 0.5, 0.0, 11.0);
            float2 levels = step(0.5, frac((floor(column) + float2(0.0, 1.0)) * 0.618));
            float height = lerp(0.14, 0.22, lerp(levels.x, levels.y, smoothstep(0.12, 0.88, frac(column))));
            half rim = 1.0h - smoothstep(height - 0.06, height, bodyUv.y);
            return lerp(color, ENEMY_FROST_COLOR, rim * ENEMY_FROST_RIM_STRENGTH * cryo);
        }

        half3 ApplyHitColor(
            half3 color,
            half flash,
            half enrage,
            half cryo,
            half3 cryoShadowTint,
            half3 cryoHighlightTint,
            half cryoTintStrength,
            float2 uv,
            half useArmMask,
            float sweepProgress,
            float4 frostUvTransform)
        {
            // Preserve the dark pixel outline and let impacts and frost take precedence.
            half light = max(color.r, max(color.g, color.b));
            half3 heated = lerp(color, light * half3(1.5h, 0.09h, 0.02h), enrage);
            half3 flashedColor = lerp(heated, half3(1, 1, 1), saturate(flash));
            if (cryo <= 0.0h) return flashedColor;

            half3 tinted = ApplyEnemyCryoTint(flashedColor, cryo, cryoShadowTint, cryoHighlightTint, cryoTintStrength);
            if (useArmMask > 0.5h && frostUvTransform.w != 0.0)
            {
                // 팔에는 발 서리를 그리지 않고, 원화에서 밝았던 팔뚝의 반사광만 냉각 강도에 따라 낮춥니다.
                if (SAMPLE_TEXTURE2D_LOD(_CryoArmMask, sampler_CryoArmMask, uv, 0).r > 0.5h)
                {
                    half luminance = dot(color, half3(0.2126h, 0.7152h, 0.0722h));
                    half highlight = smoothstep(0.68h, 0.94h, luminance);
                    return tinted * (1.0h - 0.09h * highlight * cryo * (1.0h - saturate(flash)));
                }
                return ApplyBossFootFrost(tinted, uv, cryo, frostUvTransform);
            }
            return ApplyEnemyCryoFrost(tinted, uv, cryo, sweepProgress, frostUvTransform);
        }

        float2 ApplyHitDeformation(float2 position, float4 squash, float lean)
        {
            float2 fromBase = position - squash.zw;
            float2 deformation = fromBase * squash.xy;
            deformation.x += fromBase.y * lean;
            return position + deformation;
        }

        float3 ApplyHitDeformationToVertex(
            float3 positionOS,
            float4 squash,
            float lean,
            float useRendererSpace,
            float4x4 rendererLocalToWorld,
            float4x4 rendererWorldToLocal)
        {
            if (useRendererSpace < 0.5)
            {
                positionOS.xy = ApplyHitDeformation(positionOS.xy, squash, lean);
                return positionOS;
            }

            // The squash pivot is measured in the SpriteRenderer's local space.
            float3 positionWS = TransformObjectToWorld(positionOS);
            float3 positionRS = mul(rendererWorldToLocal, float4(positionWS, 1.0)).xyz;
            positionRS.xy = ApplyHitDeformation(positionRS.xy, squash, lean);
            return TransformWorldToObject(mul(rendererLocalToWorld, float4(positionRS, 1.0)).xyz);
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode" = "Universal2D" }

            HLSLPROGRAM
            #pragma vertex LitVertex
            #pragma fragment LitFragment
            #pragma shader_feature_local_fragment _BLIGHT_CORE

            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/ShapeLightShared.hlsl"

            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY
            #pragma multi_compile _ SKINNED_SPRITE

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color        : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_LIT_OUTPUTS
                half4 color        : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Lit2DCommon.hlsl"

            // NOTE: Do not ifdef the properties here as SRP batcher can not handle different layouts.
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _HitFlash;
                half _Enrage;
                half _CryoHit;
                half4 _CryoShadowTint;
                half4 _CryoHighlightTint;
                half _CryoTintStrength;
                half _UseCryoArmMask;
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
                float4 _BlightRegion;
                float4 _BlightTile;
            CBUFFER_END

            Varyings LitVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                input.positionOS = ApplyHitDeformationToVertex(input.positionOS, _HitSquash, _HitLean,
                    _UseRendererSpaceHitDeformation, _HitRendererLocalToWorld, _HitRendererWorldToLocal);
                input.positionOS.y += _HitRecoilOffset;

                Varyings o = CommonLitVertex(input);
                o.color = input.color * _Color * unity_SpriteColor;

                return o;
            }

            half4 LitFragment(Varyings input) : SV_Target
            {
#if defined(_BLIGHT_CORE) && !defined(DEBUG_DISPLAY)
                // 원본과 같은 2D 조명을 몸통과 발광에 적용하고, 감염색은 몸통에만 입힙니다.
                half4 body = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half4 glow = SampleBlight(input.uv, _BlightRegion, _BlightTile, body);
                body *= input.color;
                half4 mask = SAMPLE_TEXTURE2D(_MaskTex, sampler_MaskTex, input.uv);
                half3 normalTS = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv));
                SurfaceData2D surfaceData;
                InputData2D inputData;
                InitializeSurfaceData(body.rgb, body.a, mask, normalTS, surfaceData);
                InitializeInputData(input.uv, input.lightingUV, inputData);
                half4 color = CombinedShapeLightShared(surfaceData, inputData);
                if (glow.a > 0)
                {
                    surfaceData.albedo = glow.rgb;
                    glow.rgb = CombinedShapeLightShared(surfaceData, inputData).rgb;
                }
#else
                half4 color = CommonLitFragment(input, input.color);
#endif
                color.rgb = ApplyHitColor(color.rgb, _HitFlash, _Enrage, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength,
                    input.uv, _UseCryoArmMask, _CryoFrostProgress, _CryoFrostUvTransform);
#if defined(_BLIGHT_CORE) && !defined(DEBUG_DISPLAY)
                color.rgb = ApplyBlightGlow(color.rgb, glow, _BlightTile.z, _HitFlash, _CryoHit);
#endif
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode" = "NormalsRendering"}

            HLSLPROGRAM
            #pragma vertex NormalsRenderingVertex
            #pragma fragment NormalsRenderingFragment

            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma multi_compile _ SKINNED_SPRITE

            struct Attributes
            {
                COMMON_2D_NORMALS_INPUTS
                float4 color        : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_NORMALS_OUTPUTS
                half4   color           : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Normals2DCommon.hlsl"

            // NOTE: Do not ifdef the properties here as SRP batcher can not handle different layouts.
            CBUFFER_START( UnityPerMaterial )
                half4 _Color;
                half _HitFlash;
                half _Enrage;
                half _CryoHit;
                half4 _CryoShadowTint;
                half4 _CryoHighlightTint;
                half _CryoTintStrength;
                half _UseCryoArmMask;
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
                float4 _BlightRegion;
                float4 _BlightTile;
            CBUFFER_END

            Varyings NormalsRenderingVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                input.positionOS = ApplyHitDeformationToVertex(input.positionOS, _HitSquash, _HitLean,
                    _UseRendererSpaceHitDeformation, _HitRendererLocalToWorld, _HitRendererWorldToLocal);
                input.positionOS.y += _HitRecoilOffset;

                Varyings o = CommonNormalsVertex(input);
                o.color = input.color * _Color * unity_SpriteColor;

                return o;
            }

            half4 NormalsRenderingFragment(Varyings input) : SV_Target
            {
                return CommonNormalsFragment(input, input.color);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode" = "UniversalForward" "Queue"="Transparent" "RenderType"="Transparent"}

            HLSLPROGRAM
            #pragma vertex UnlitVertex
            #pragma fragment UnlitFragment
            #pragma shader_feature_local_fragment _BLIGHT_CORE

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            // GPU Instancing
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY SKINNED_SPRITE

            // NOTE: Do not ifdef the properties here as SRP batcher can not handle different layouts.
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _HitFlash;
                half _Enrage;
                half _CryoHit;
                half4 _CryoShadowTint;
                half4 _CryoHighlightTint;
                half _CryoTintStrength;
                half _UseCryoArmMask;
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
                float4 _BlightRegion;
                float4 _BlightTile;
            CBUFFER_END

            Varyings UnlitVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                input.positionOS = ApplyHitDeformationToVertex(input.positionOS, _HitSquash, _HitLean,
                    _UseRendererSpaceHitDeformation, _HitRendererLocalToWorld, _HitRendererWorldToLocal);
                input.positionOS.y += _HitRecoilOffset;

                Varyings o = CommonUnlitVertex(input);
                o.color = input.color *_Color * unity_SpriteColor;
                return o;
            }

            half4 UnlitFragment(Varyings input) : SV_Target
            {
#if defined(_BLIGHT_CORE) && !defined(DEBUG_DISPLAY)
                half4 color = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half4 glow = SampleBlight(input.uv, _BlightRegion, _BlightTile, color);
                color *= input.color;
#else
                half4 color = CommonUnlitFragment(input, input.color);
#endif
                color.rgb = ApplyHitColor(color.rgb, _HitFlash, _Enrage, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength,
                    input.uv, _UseCryoArmMask, _CryoFrostProgress, _CryoFrostUvTransform);
#if defined(_BLIGHT_CORE) && !defined(DEBUG_DISPLAY)
                color.rgb = ApplyBlightGlow(color.rgb, glow, _BlightTile.z, _HitFlash, _CryoHit);
#endif
                return color;
            }
            ENDHLSL
        }
    }
}
