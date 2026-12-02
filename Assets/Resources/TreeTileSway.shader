Shader "TheDeveloper/2D/TreeTileSway"
{
    Properties
    {
        _MainTex("Diffuse", 2D) = "white" {}
        _MaskTex("Mask", 2D) = "white" {}
        _NormalMap("Normal Map", 2D) = "bump" {}
        [MaterialToggle] _ZWrite("ZWrite", Float) = 0
        [HideInInspector] _Color("Tint", Color) = (1,1,1,1)
        [HideInInspector] _RendererColor("Renderer Color", Color) = (1,1,1,1)
        [HideInInspector] _AlphaTex("External Alpha", 2D) = "white" {}
        [HideInInspector] _EnableExternalAlpha("Enable External Alpha", Float) = 0
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite [_ZWrite]

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

        CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            int _TreeSwayCount;
            float4 _TreeSwayData[128];
        CBUFFER_END

        float3 SwayTreeVertex(float3 positionOS, float2 uv)
        {
            float3 world = TransformObjectToWorld(positionOS);
            for (int slot = 0; slot < _TreeSwayCount; slot++)
            {
                int index = slot * 4;
                float4 motion = _TreeSwayData[index + 3];
                float4 uvRect = _TreeSwayData[index];
                if (motion.z == 0 || any(uv < uvRect.xy - .000001) || any(uv > uvRect.zw + .000001))
                    continue;

                float4 basis = _TreeSwayData[index + 1];
                float4 origins = _TreeSwayData[index + 2];
                float2 offset = uv - uvRect.xy;
                float2 expected = origins.xy + offset.x * basis.xy + offset.y * basis.zw;
                if (any(abs(world.xy - expected) > .0125))
                    continue;

                float2 arm = world.xy - origins.zw;
                world.xy = origins.zw + motion.y * arm + motion.x * float2(-arm.y, arm.x);
                return TransformWorldToObject(world);
            }
            return positionOS;
        }
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex TreeLitVertex
            #pragma fragment TreeLitFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/ShapeLightShared.hlsl"

            struct Attributes { COMMON_2D_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_LIT_OUTPUTS half4 color : COLOR; };
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Lit2DCommon.hlsl"

            Varyings TreeLitVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = SwayTreeVertex(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy), input.uv);
                Varyings output = CommonLitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 TreeLitFragment(Varyings input) : SV_Target
            {
                return CommonLitFragment(input, input.color);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="NormalsRendering" }
            HLSLPROGRAM
            #pragma vertex TreeNormalsVertex
            #pragma fragment TreeNormalsFragment
            #pragma multi_compile_instancing

            struct Attributes { COMMON_2D_NORMALS_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_NORMALS_OUTPUTS half4 color : COLOR; };
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Normals2DCommon.hlsl"

            Varyings TreeNormalsVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = SwayTreeVertex(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy), input.uv);
                Varyings output = CommonNormalsVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 TreeNormalsFragment(Varyings input) : SV_Target
            {
                return CommonNormalsFragment(input, input.color);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex TreeForwardVertex
            #pragma fragment TreeForwardFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ DEBUG_DISPLAY

            struct Attributes { COMMON_2D_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_OUTPUTS half4 color : COLOR; };
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            Varyings TreeForwardVertex(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = SwayTreeVertex(UnityFlipSprite(input.positionOS, unity_SpriteProps.xy), input.uv);
                Varyings output = CommonUnlitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                return output;
            }

            half4 TreeForwardFragment(Varyings input) : SV_Target
            {
                return CommonUnlitFragment(input, input.color);
            }
            ENDHLSL
        }
    }
}
