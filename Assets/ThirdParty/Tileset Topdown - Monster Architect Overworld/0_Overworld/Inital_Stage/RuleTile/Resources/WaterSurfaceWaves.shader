Shader "Field/WaterSurfaceWaves"
{
    Properties
    {
        [PerRendererData] _MainTex ("Distance", 2D) = "white" {}
        _Speed ("Cells per second", Float) = 1.5
        _ProfileEnabled ("Water flow profile enabled", Float) = 0
        _River ("River mode", Float) = 0
        _RiverDirection ("River direction", Vector) = (0,-1,0,0)
        _ShoreStrength ("Shore wave strength", Float) = 1
        _ShoreSpacing ("Shore wave spacing", Float) = 5.8
        _LakeStrength ("Lake ripple strength", Float) = 1
        _RiverStrength ("River ripple strength", Float) = 1
        _RiverBankWaveStrength ("River bank wave strength", Float) = 0
        _RiverBankWaveRange ("River bank wave range (cells)", Float) = 4
        _FoamStrength ("Foam strength", Float) = 1
        _DepthStrength ("Depth strength", Float) = 1
        _DepthDistance ("Depth distance", Float) = 36
        _WaveTint ("Wave tint", Color) = (1,1,1,1)
        _DepthTint ("Depth tint", Color) = (1,1,1,1)
        _Downstream ("Downstream mode", Float) = 0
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
            float _ProfileEnabled;
            float _River;
            float4 _RiverDirection;
            float _ShoreStrength, _ShoreSpacing, _LakeStrength, _RiverStrength, _FoamStrength;
            float _DepthStrength, _DepthDistance;
            float _RiverBankWaveStrength, _RiverBankWaveRange;
            half4 _WaveTint, _DepthTint;
            float _Downstream;
            float4 _PlungeZones[8];
            int _PlungeCount;

            float3 waterfallProfile(float2 cell, float fallTime)
            {
                float3 profile = 0;
                [unroll] for (int i = 0; i < 8; i++)
                {
                    float activeZone = i < _PlungeCount ? 1 : 0;
                    float4 zone = _PlungeZones[i];
                    float2 delta = cell - zone.xy;
                    float crossFall = abs(delta.x) / max(zone.z, .001);
                    float span = 1 - smoothstep(.58, 1.1, crossFall);
                    float alongFall = delta.y / max(zone.w, .001);
                    float cascade = span * smoothstep(-.12, .13, alongFall)
                                         * (1 - smoothstep(.58, 1.15, alongFall));
                    float landing = span * (1 - smoothstep(-.7, .5, delta.y))
                                         * smoothstep(-7.5, -.65, delta.y);
                    float spread = length(float2(delta.x * .72, delta.y));
                    float ripple = .5 + .5 * sin(spread * 7.4 - fallTime);
                    profile = max(profile, float3(cascade, landing, landing * ripple) * activeZone);
                }
                return profile;
            }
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
                float speedScale = _ProfileEnabled > .5 ? _Speed / 1.5 : 1;
                float time = floor(_Time.y * speedScale * 12) / 12;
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
                return half4(half3(1.1,1,.85) * light * _LakeStrength * _WaveTint.rgb,
                             saturate(.09 * smoothstep(1,8,d) * edge * _DepthStrength));
            }

            float riverRipples(float2 p, float footprint)
            {
                float2 direction = _RiverDirection.xy;
                float2 crossFlow = float2(-direction.y, direction.x);
                float time = floor(_Time.y * 14) / 14;
                float2 samplePoint = float2(dot(p, crossFlow), dot(p, direction) - time * _Speed);
                float2 spacing = float2(2.7, 4.4);
                float2 patch = floor(samplePoint / spacing);
                float seed = hashLake(patch + 43);
                float2 center = spacing * (.32 + .36 * float2(seed, hashLake(patch + 71)));
                float2 local = samplePoint - patch * spacing - center;
                float sway = .21 * sin(local.y * 2.1 + seed * 6.28);
                float shape = length(float2((local.x + sway) / (.09 + seed * .12),
                                            local.y / (.30 + seed * .71)));
                return (1 - smoothstep(.55, 1, shape)) * smoothstep(.17, .57, seed)
                       * (1 - smoothstep(.10, .45, footprint));
            }

            float shoreWave(float2 p, float d, float footprint)
            {
                float variation = sin(dot(p,float2(.43,.27))) + sin(dot(p,float2(-.29,.51)));
                float travel = floor(_Time.y * _Speed * 8) / 8;
                float crest = frac((d + travel + variation * .24) / _ShoreSpacing);
                float offset = abs(crest - .5) * _ShoreSpacing;
                float band = 1 - step(.125, offset);
                float foam = variation + .55*sin(dot(p,float2(1.7,-1.1)));
                foam = .45 * step(-.45, foam) + .55 * step(.24, foam);
                // 축소 시 한 화면 픽셀보다 작은 물결의 깜빡임을 줄인다.
                float width = max(.125, footprint);
                float filtered = (1 - smoothstep(0, width * 1.5, offset)) * (.125 / width);
                band = lerp(band, filtered, smoothstep(.08,.18,footprint));
                return band * foam;
            }

            half3 blendRiverBankWaves(half3 currentLight, float2 p, float bankDistance, float coverage, float footprint)
            {
                if (_RiverBankWaveStrength <= 0) return currentLight;

                float range = max(.5, _RiverBankWaveRange);
                float bankBlend = (1 - smoothstep(range * .55, range, bankDistance))
                                  * smoothstep(.02, min(.6, range * .5), bankDistance);
                float shore = shoreWave(p, bankDistance, footprint) * bankBlend * coverage;
                half3 bankLight = half3(1.1,1,.8) * (.32 * shore * _RiverBankWaveStrength)
                                  * _FoamStrength * _WaveTint.rgb;
                return currentLight * (1 - bankBlend * saturate(_RiverBankWaveStrength)) + bankLight;
            }

            float downstreamRipples(float2 pixel, float footprint)
            {
                float2 direction = _RiverDirection.xy;
                float2 crossFlow = float2(-direction.y, direction.x);
                float time = floor(_Time.y * 14) / 14;
                float2 samplePoint = float2(dot(pixel, crossFlow), -dot(pixel, direction) + time * _Speed * .84);
                float2 spacing = float2(2.7, 4.4);
                float2 patch = floor(samplePoint / spacing);
                float seed = hashLake(patch + 43);
                float2 center = spacing * (.32 + .36 * float2(seed, hashLake(patch + 71)));
                float2 local = samplePoint - patch * spacing - center;
                float sway = .21 * sin(local.y * 2.1 + seed * 6.28) + local.y * (seed - .5) * .34;
                float shape = length(float2((local.x + sway) / (.09 + seed * .12),
                                            local.y / (.30 + seed * .71)));
                float rippleShape = 1 - smoothstep(.55, 1, shape);
                float pulse = .68 + .32 * sin(time * .73 + seed * 30);
                return rippleShape * pulse * smoothstep(.17, .57, seed) *
                       (1 - smoothstep(.10, .45, footprint));
            }

            half4 downstreamFrag(Varyings i) : SV_Target
            {
                float2 size = _MainTex_TexelSize.zw;
                float2 cell = i.uv * size;
                float footprint = max(fwidth(cell.x), fwidth(cell.y));
                float2 p = (floor(cell * 8) + 0.5) / 8;
                float4 cellData = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (floor(p)+0.5)/size);
                clip(cellData.b - 0.5);
                float4 field = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p/size);
                bool river = _Downstream > .5;
                float4 smoothField = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float d = river ? smoothField.r * 48 : dot(field.rg, float2(256,1)) * (255.0/64.0);
                float edge = smoothstep(.56, 1.0, field.b);
                float flow = river ? smoothField.a : step(.75, cellData.a);
                if (!river && flow <= 0) return lake(p, d, edge, footprint);
                float variation = sin(dot(p,float2(.43,.27))) + sin(dot(p,float2(-.29,.51)));
                float travel = floor(_Time.y * _Speed * 8) / 8;
                float bankDistance = river ? smoothField.g * 8 : d;
                float phasePosition = d;
                float crest = frac((phasePosition + travel + variation * .24) / 5.8);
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
                float shore = river ? smoothstep(.55, 1.65, bankDistance + breakup)
                                    : smoothstep(1.25, 2.75, d + breakup);
                float strength = lerp(.32,.09,smoothstep(1,18,bankDistance)) * shore * edge;
                float depth = smoothstep(2.0, 36.0, d) * edge;
                half3 highlight = half3(1.1,1,.8) * (band * foam * strength);
                if (!river)
                    return half4(highlight + half3(0,.04,.10) * depth, .38 * depth);

                // Keep one continuous color field under both kinds of ripples.
                float coverage = smoothstep(.5, .94, smoothField.b);
                float shallow = (1 - smoothstep(.35, 2.6, bankDistance)) * coverage;
                float deep = smoothstep(1.5, 30, d) * coverage;
                float shoreNoise = sin(dot(cell, float2(1.31, .87)))
                                 + .55 * sin(dot(cell, float2(-.77, 1.63)));
                float foamDistance = bankDistance - (.62 + .11 * shoreNoise);
                float foamWidth = max(.07, min(.22, footprint * .55));
                float foamBand = 1 - smoothstep(.035, .035 + foamWidth, abs(foamDistance));
                float foamBreaks = smoothstep(.16, 1.05, shoreNoise + .22 * sin(_Time.y * 1.15 + cell.y * .67));
                float bankFoam = foamBand * foamBreaks * coverage * (1 - smoothstep(.15, .58, footprint));

                half3 stillLight = lake(p, bankDistance, edge, footprint).rgb;
                float fallTime = _Time.y * (_Speed * 3.8);
                float3 fall = waterfallProfile(cell, fallTime);
                float plunge = fall.y;
                half3 currentLight = half3(.74, 1, 1.08) * downstreamRipples(p, footprint)
                                   * strength * .81;
                currentLight = blendRiverBankWaves(currentLight, p, bankDistance, coverage, footprint);
                half3 light = lerp(stillLight, currentLight, smoothstep(0, 1, flow)) * (1 - .66 * plunge);

                float landingLight = coverage * (.012 * plunge + .066 * foamBreaks * fall.z);
                light += half3(.62,.90,1.08) * landingLight;
                half3 waterColor = half3(.055,.10,.091) * shallow
                                 + half3(0,.025,.068) * deep
                                 + half3(.76,.96,1.02) * (.064 * bankFoam * (1 - .7 * plunge));
                float depthOpacity = .26 * deep + .065 * plunge * coverage;
                return half4(light + waterColor, depthOpacity);
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Downstream > .5) return downstreamFrag(i);
                float2 size = _MainTex_TexelSize.zw;
                float2 cell = i.uv * size;
                float footprint = max(fwidth(cell.x), fwidth(cell.y));
                float2 p = (floor(cell * 8) + 0.5) / 8;
                float4 cellData = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (floor(p)+0.5)/size);
                clip(cellData.b - 0.5);
                float3 field = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, p/size).rgb;
                float d = dot(field.rg, float2(256,1)) * (255.0/64.0);
                float distanceLimit = max(2.01, _DepthDistance);
                if (_River > .5)
                {
                    float4 riverField = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                    float bankDistance = dot(riverField.rg, float2(256,1)) * (255.0/64.0);
                    float coverage = smoothstep(.5, .94, riverField.b);
                    float flowWeight = smoothstep(0, 1, riverField.a);
                    float shallow = (1 - smoothstep(.35, 2.6, bankDistance)) * coverage;
                    float depth = smoothstep(2.0, distanceLimit, bankDistance) * coverage;
                    half3 stillLight = lake(p, bankDistance, coverage, footprint).rgb;
                    half3 riverLight = half3(.74,1,1.08) * .18 * riverRipples(p, footprint)
                                       * smoothstep(.55,1.65,bankDistance) * coverage
                                       * _RiverStrength * _WaveTint.rgb;
                    float bankNoise = sin(dot(cell, float2(1.31,.87))) + .55 * sin(dot(cell, float2(-.77,1.63)));
                    float foam = (1 - smoothstep(.035,.13,abs(bankDistance - (.62 + .11 * bankNoise))))
                                 * smoothstep(.16,1.05,bankNoise) * coverage;
                    riverLight = blendRiverBankWaves(riverLight, p, bankDistance, coverage, footprint);

                    half3 color = lerp(stillLight, riverLight, flowWeight)
                                  + half3(.76,.96,1.02) * (.064 * foam * _FoamStrength) * _WaveTint.rgb
                                  + (half3(.055,.10,.091) * shallow + half3(0,.025,.068) * depth)
                                    * _DepthTint.rgb * _DepthStrength;
                    return half4(color, saturate(.26 * depth * _DepthStrength));
                }

                if (cellData.a < .75) return lake(p, d, smoothstep(.56, 1.0, field.b), footprint);
                // 물가 장식 타일 앞에서 파도가 한 줄로 끊기지 않도록 위치마다 소멸 거리를 달리한다.
                float breakup = .18 * sin(dot(p, float2(4.1, 2.7))) + .12 * sin(dot(p, float2(-2.5, 5.3)));
                float shore = smoothstep(1.25, 2.75, d + breakup);
                float edge = smoothstep(.56, 1.0, field.b);
                float strength = lerp(.32,.09,smoothstep(1,18,d)) * shore * edge;
                float depth = smoothstep(2.0, distanceLimit, d) * edge;
                half3 highlight = half3(1.1,1,.8) * (shoreWave(p, d, footprint) * strength * _ShoreStrength * _FoamStrength)
                                  * _WaveTint.rgb;
                return half4(highlight + half3(0,.04,.10) * depth * _DepthTint.rgb * _DepthStrength,
                             saturate(.38 * depth * _DepthStrength));
            }
            ENDHLSL
        }
    }
}
