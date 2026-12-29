Shader "TheDeveloper/Enemy/HitFlash"
{
    Properties
    {
        _MainTex("Diffuse", 2D) = "white" {}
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

        half3 ApplyHitColor(
            half3 color,
            half flash,
            half enrage,
            half cryo,
            half3 cryoShadowTint,
            half3 cryoHighlightTint,
            half cryoTintStrength)
        {
            // Preserve the dark pixel outline and let impacts and frost take precedence.
            half light = max(color.r, max(color.g, color.b));
            half3 heated = lerp(color, light * half3(1.5h, 0.09h, 0.02h), enrage);
            half3 flashedColor = lerp(heated, half3(1, 1, 1), saturate(flash));
            return ApplyEnemyCryoTint(flashedColor, cryo, cryoShadowTint, cryoHighlightTint, cryoTintStrength);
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
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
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
                half4 color = CommonLitFragment(input, input.color);
                color.rgb = ApplyHitColor(color.rgb, _HitFlash, _Enrage, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength);
                color.rgb = ApplyEnemyCryoFrost(color.rgb, input.uv, _CryoHit, _CryoFrostProgress, _CryoFrostUvTransform);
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
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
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
                float _CryoFrostProgress;
                float4 _CryoFrostUvTransform;
                float _HitRecoilOffset;
                float4 _HitSquash;
                float _HitLean;
                float _UseRendererSpaceHitDeformation;
                float4x4 _HitRendererLocalToWorld;
                float4x4 _HitRendererWorldToLocal;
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
                half4 color = CommonUnlitFragment(input, input.color);
                color.rgb = ApplyHitColor(color.rgb, _HitFlash, _Enrage, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength);
                color.rgb = ApplyEnemyCryoFrost(color.rgb, input.uv, _CryoHit, _CryoFrostProgress, _CryoFrostUvTransform);
                return color;
            }
            ENDHLSL
        }
    }
}
