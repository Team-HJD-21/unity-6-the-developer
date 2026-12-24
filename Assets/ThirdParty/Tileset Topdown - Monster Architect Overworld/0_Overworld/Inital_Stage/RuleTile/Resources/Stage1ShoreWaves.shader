Shader "Field/Stage1ShoreWaves"
{
    Properties
    {
        [PerRendererData] _MainTex ("Distance", 2D) = "white" {}
        _Speed ("Cells per second", Float) = 1.5
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off ZWrite Off
        Blend DstColor OneMinusSrcAlpha
        ColorMask RGB
        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            float4 _MainTex_TexelSize;
            float _Speed;
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(float3 positionOS : POSITION, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(positionOS);
                o.uv = uv;
                return o;
            }
            float hashLake(float2 p)
            {
                float3 h = frac(p.xyx * float3(.1031,.1030,.0973));
                h += dot(h, h.yzx + 33.33);
                return frac((h.x + h.y) * h.z);
            }

            half4 lake(float2 p, float d, float edge, float footprint)
            {
                float time = floor(_Time.y * 12) / 12;
                float2 patchId = floor(p / 2);
                float seed = hashLake(patchId);
                float phase = time * (1.2 + seed) + seed * 43;
                float2 local = p - patchId * 2 - .5 - float2(seed, hashLake(patchId + 31));
                local.x += .11 * sin(phase);
                float2 delta = abs(local);
                float glint = (1 - step(.07, min(delta.x,delta.y))) * (1 - step(.19,max(delta.x,delta.y)));
                float flash = (1 - smoothstep(.01,.055,abs(frac(time * .083 + seed) - .5))) * glint;
                float ripple = (1 - step(.07,delta.y)) * (1 - step(.29,delta.x)) * (.5 + .5 * sin(phase));

                float2 zone = floor(p / 8);
                float cycle = time / 10 + hashLake(zone + 7);
                float2 key = zone + floor(cycle) * float2(17,53);
                float2 center = zone * 8 + 1 + 6 * float2(hashLake(key), hashLake(key + 19));
                float age = saturate(frac(cycle) * 5);
                float radius = length(p - center);
                float ring = (1 - step(.075, abs(radius - .12 - age * .78)))
                           * smoothstep(0,.15,age) * (1 - smoothstep(.45,1,age));
                float fade = edge * smoothstep(.48,1.25,d) * (1 - smoothstep(.12,.42,footprint));
                float light = (.105 * ripple + .52 * flash + .24 * ring) * fade;
                return half4(half3(1.1,1,.85) * light, .09 * smoothstep(1,8,d) * edge);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 size = _MainTex_TexelSize.zw;
                float2 cell = i.uv * size;
                float footprint = max(fwidth(cell.x), fwidth(cell.y));
                float2 p = (floor(cell * 8) + 0.5) / 8;
                float4 cellData = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (floor(p)+0.5)/size);
                clip(cellData.b - 0.5);
                float3 field = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p/size).rgb;
                float d = dot(field.rg, float2(256,1)) * (255.0/64.0);
                if (cellData.a < .75) return lake(p, d, smoothstep(.56, 1.0, field.b), footprint);
                float variation = sin(dot(p,float2(.43,.27))) + sin(dot(p,float2(-.29,.51)));
                float travel = floor(_Time.y * _Speed * 8) / 8;
                float crest = frac((d + travel + variation * .24) / 5.8);
                float offset = abs(crest - .5) * 5.8;
                float band = 1 - step(.125, offset);
                float foam = variation + .55*sin(dot(p,float2(1.7,-1.1)));
                foam = .45 * step(-.45, foam) + .55 * step(.24, foam);
                // 축소 시 한 화면 픽셀보다 작은 물결의 깜빡임을 줄인다.
                float width = max(.125, footprint);
                float filtered = (1 - smoothstep(0, width * 1.5, offset)) * (.125 / width);
                band = lerp(band, filtered, smoothstep(.08,.18,footprint));
                // 물가 장식 타일 앞에서 파도가 한 줄로 끊기지 않도록 위치마다 소멸 거리를 달리한다.
                float breakup = .18 * sin(dot(p, float2(4.1, 2.7))) + .12 * sin(dot(p, float2(-2.5, 5.3)));
                float shore = smoothstep(1.25, 2.75, d + breakup);
                float edge = smoothstep(.56, 1.0, field.b);
                float strength = lerp(.32,.09,smoothstep(1,18,d)) * shore * edge;
                float depth = smoothstep(2.0, 36.0, d) * edge;
                half3 highlight = half3(1.1,1,.8) * (band * foam * strength);
                return half4(highlight + half3(0,.04,.10) * depth, .38 * depth);
            }
            ENDHLSL
        }
    }
}
