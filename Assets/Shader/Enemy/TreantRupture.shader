Shader "TheDeveloper/Enemy/TreantRupture"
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
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                float2 world : TEXCOORD1;
                half4 edges : COLOR;
            };

            // 일반 파열의 균열에만 사용합니다. 대침식은 같은 시트의 사각 테두리를 유지합니다.
            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                SetUpSpriteInstanceProperties();
                Varyings output = (Varyings)0;
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                float3 world = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(world);
                output.world = world.xy;
                output.uv = input.uv;
                output.edges = input.color * unity_SpriteColor;
                return output;
            }

            // 땅에 고정한 흙 알갱이로 경계를 끊습니다. 애니메이션 프레임이 바뀌어도 흔들리지 않습니다.
            float Grain(float2 cell)
            {
                float3 p = frac(float3(cell.xyx) * float3(.1031, .1030, .0973));
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 soil = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                // 원본의 한 칸은 96픽셀입니다. 앞뒤로 이어지는 칸은 맞닿은 단면을 흐리지 않습니다.
                float2 local = frac(input.uv * _MainTex_TexelSize.zw / 96.0) * 2.0 - 1.0;
                float2 axis = input.edges.b > .5 ? local.yx : local.xy;
                float tip = max(-axis.x * input.edges.r, axis.x * input.edges.g);
                float edge = max(abs(axis.y), tip);
                float grain = Grain(floor(input.world * 10.0));
                float clump = Grain(floor(input.world * 3.5));
                float rough = .65 * clump + .35 * grain;
                float rim = smoothstep(.69, .94, edge + (rough - .5) * .22);
                // 따뜻한 색의 직선 테두리를 걷어 내고 원본의 불투명한 갈라짐만 선명하게 남깁니다.
                float crack = smoothstep(.57, .83, soil.a) * (1.0 - smoothstep(.79, .87, abs(axis.y)));
                float dust = lerp(.4, .81, rough) * (1.0 - .74 * rim);
                float flecks = step(.70, rough) * smoothstep(.6, .9, edge);
                half3 ground = soil.rgb * half3(.78, .62, .46);
                ground = lerp(ground, half3(.79, .31, .09), flecks);
                soil.rgb = lerp(ground, soil.rgb * half3(1.0, .94, .84), crack);
                soil.a = lerp(min(soil.a, .48) * dust + .39 * flecks, soil.a, crack)
                    * (1.0 - smoothstep(.84, 1.0, tip)) * input.edges.a;
                return soil;
            }
            ENDHLSL
        }
    }
}
