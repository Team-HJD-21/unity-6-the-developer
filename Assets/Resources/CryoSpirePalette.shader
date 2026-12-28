Shader "Player/CryoSpire"
{
    Properties
    {
        [PerRendererData] _MainTex("Sprite", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex SpireVertex
            #pragma fragment SpireFragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            struct Attributes { COMMON_2D_INPUTS half4 color : COLOR; };
            struct Varyings { COMMON_2D_OUTPUTS half4 color : COLOR; };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            Varyings SpireVertex(Attributes input)
            {
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                Varyings output = CommonUnlitVertex(input);
                output.color = input.color * unity_SpriteColor;
                return output;
            }

            half4 SpireFragment(Varyings input) : SV_Target
            {
                half4 ice = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                // 축소하면서 섞인 가장자리 픽셀을 정리하고 바닥 균열과 같은 청회색 명암으로 맞춥니다.
                clip(ice.a - .34h);
                half3 face = half3(20, 46, 70);
                if (ice.g > .24h) face = half3(35, 70, 95);
                if (ice.g > .34h) face = half3(65, 107, 124);
                if (ice.g > .42h) face = half3(100, 148, 165);
                if (ice.g > .53h) face = half3(154, 191, 200);
                if (ice.g > .68h) face = half3(197, 221, 224);
                return half4(face / 255.0h, input.color.a);
            }
            ENDHLSL
        }
    }
}
