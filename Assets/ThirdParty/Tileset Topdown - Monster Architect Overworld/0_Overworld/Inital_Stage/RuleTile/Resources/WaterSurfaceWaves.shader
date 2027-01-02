Shader "Field/WaterSurfaceWaves"
{
    Properties
    {
        [PerRendererData] _MainTex ("Distance", 2D) = "white" {}
        [HideInInspector][NonModifiableTextureData] _SkyNoise ("Sky noise", 2D) = "gray" {}
        [HideInInspector] _Canopy ("Shore canopy", 2D) = "black" {}
        [HideInInspector] _FieldSky ("Field sky", Vector) = (0,0,0,0)
        _Speed ("Cells per second", Float) = 1.5
        _PondFish ("Pond fish shadows", Float) = 0
        _PondFishSizeRange ("Pond fish size range", Vector) = (.7,1.35,0,0)
        _PondFishFrequency ("Pond fish frequency", Range(0,1)) = 1
        _PondFishSpeed ("Pond fish speed", Range(.1,3)) = 1
        _PondFishShadowStrength ("Pond fish shadow strength", Range(0,.75)) = .38
        _ShelteredInlet ("Sheltered inlet bounds", Vector) = (0,0,0,0)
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
            #pragma multi_compile_local _ _STAGE_ONE_REFLECTIONS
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

            float4 _ShelteredInlet;
            float _PondFish;
            float4 _PondFishSizeRange;
            float _PondFishFrequency, _PondFishSpeed, _PondFishShadowStrength;

            float pondFishShadow(float2 p, float time)
            {
                const float patchSize = 7;
                float2 patch = floor(p / patchSize);
                float cycle = time / 9 + hashLake(patch + 101);
                float age = frac(cycle);
                float2 passKey = patch + floor(cycle) * float2(13, 37);
                if (age >= .9 || hashLake(passKey + 79) >= _PondFishFrequency) return 0;

                float travel = age / .9;
                float side = hashLake(passKey + 11) < .5 ? -1 : 1;
                float bend = travel * 6.283185 + hashLake(passKey + 43) * 6.283185;
                float2 center = float2(3.5 + side * (travel - .5) * 4.5,
                    2.15 + 2.7 * hashLake(passKey + 61) + .48 * sin(bend));
                float2 facing = normalize(float2(side * 4.5, 3.016 * cos(bend)));
                float2 delta = p - patch * patchSize - center;
                float2 bodyPoint = float2(dot(delta, facing), dot(delta, float2(-facing.y, facing.x)));
                float size = lerp(_PondFishSizeRange.x, _PondFishSizeRange.y, hashLake(passKey + 137));
                bodyPoint /= size;
                float2 body = (bodyPoint - float2(.05, 0)) / float2(.57, .23);
                float bodyMask = 1 - smoothstep(.75, 1.15, dot(body, body));

                float tailDistance = -bodyPoint.x - .30;
                float tailCenter = sin(time * 9 + hashLake(passKey + 47) * 6.283185) * tailDistance * .52;
                float tailMask = step(0, tailDistance) * (1 - step(.38, tailDistance))
                    * (1 - smoothstep(.82, 1.1, abs(bodyPoint.y - tailCenter) / (.045 + .44 * max(0, tailDistance))));
                float visibility = smoothstep(.06, .23, travel) * (1 - smoothstep(.76, .97, travel));
                return max(bodyMask, .8 * tailMask) * visibility;
            }

            float pondFishOpacity(float2 p, float depth, float coverage, float footprint)
            {
                if (_PondFish <= .5 || _PondFishFrequency <= 0 || _PondFishShadowStrength <= 0) return 0;
                float time = floor(_Time.y * _PondFishSpeed * 12) / 12;
                return _PondFishShadowStrength * pondFishShadow(p, time) * coverage
                    * smoothstep(.68, 1.6, depth) * (1 - smoothstep(.12, .42, footprint));
            }

            half4 lake(float2 p, float d, float edge, float footprint, float sheltered)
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
                float flash = (1 - smoothstep(.01, lerp(.055,.14,sheltered), abs(frac(time * lerp(.083,.19,sheltered) + seed) - .5))) * glint;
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
                float light = (.105 * ripple + lerp(.52,.95,sheltered) * flash + .24 * ring * (1 - sheltered)) * fade;
                float shadow = pondFishOpacity(p, d, edge, footprint);
                return half4(half3(1.1,1,.85) * light * _LakeStrength * _WaveTint.rgb,
                             saturate(.09 * smoothstep(1,8,d) * edge * _DepthStrength + shadow));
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
                float4 smoothField = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv);
                float d = smoothField.r * 48; // 하류 텍스처는 수심과 강둑 거리를 각 채널에 저장합니다.
                float bankDistance = smoothField.g * 8;
                float edge = smoothstep(.56, 1.0, field.b);
                float flow = smoothField.a;
                float breakup = .18 * sin(dot(p, float2(4.1, 2.7))) + .12 * sin(dot(p, float2(-2.5, 5.3)));
                float shore = smoothstep(.55, 1.65, bankDistance + breakup);
                float strength = lerp(.32,.09,smoothstep(1,18,bankDistance)) * shore * edge;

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

                half3 stillLight = lake(p, bankDistance, edge, footprint, 0).rgb;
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

            #if defined(_STAGE_ONE_REFLECTIONS)
            TEXTURE2D(_SkyNoise);
            SAMPLER(sampler_SkyNoise);
            TEXTURE2D(_Canopy);
            SAMPLER(sampler_Canopy);
            float4 _FieldSky; // 새벽, 노을, 달빛, 흐린 날씨

            float skyNoise(float2 p)
            {
                float2 t = smoothstep(0, 1, frac(p));
                return SAMPLE_TEXTURE2D_LOD(_SkyNoise, sampler_SkyNoise, (floor(p) + t + .5) / 512, 0).r; // 격자점 사이의 보간은 필터에 맡긴다.
            }

            float cloudCover(float2 p, float time)
            {
                float2 sky = (p - time * float2(.36, .08)) * float2(.066, .13);
                float cloud = skyNoise(sky) * .72 + skyNoise(sky * 2.46 + 17) * .28;
                return .42 * smoothstep(.42, .69, cloud) + .58 * smoothstep(.58, .65, cloud);
            }

            half4 groundLighting(float2 p)
            {
                float shade = cloudCover(p, _Time.y);
                float sun = (1 - _FieldSky.w) * (1 - _FieldSky.z);
                float flecks = smoothstep(.56, .86, skyNoise(p * float2(.84, 1.16)));
                float glow = (1 - shade) * (.76 + .24 * flecks);
                half3 light = half3(.09,.078,.03) * glow;
                light += half3(.18,.033,.056) * _FieldSky.x;
                light += half3(.56,.105,.016) * _FieldSky.y * (.58 + .42 * glow);
                light *= sun;
                light += half3(.015,.125,.47) * _FieldSky.z * (.9 - .38 * shade);
                float shadow = (.145 * shade + .07 * _FieldSky.x + .24 * _FieldSky.y) * sun;
                shadow += .12 * _FieldSky.z + .04 * _FieldSky.w;
                return half4(light, shadow);
            }

            half3 coastalFoam(float2 p, float d, float footprint, float drift, float time)
            {
                float rain = _FieldSky.w;
                float width = max(.11, footprint);
                float visibility = min(1, .125 / width);
                float ripples = smoothstep(.77, .95, drift) * step(.91, hashLake(floor(p * float2(1.5, 8))));
                float strength = .11 * ripples * smoothstep(1.2, 2.6, d);
                UNITY_BRANCH if (d > .64 && d < 15) // 포말이 완전히 사라지는 구간에도 잔물결은 남긴다.
                {
                    float nearBank = 1 - smoothstep(.85, 3.8, d);
                    float spacing = max(1.5, _ShoreSpacing);
                    float travel = time * _Speed;
                    float bend = .26 * sin(dot(p, float2(.59, .41))) + .36 * (drift - .5);
                    float phase = frac((d + travel + bend) / spacing);
                    float offset = (phase - .5) * spacing; // 양수 쪽이 해안으로 밀려가는 파도 뒤편이다.
                    float crest = 1 - smoothstep(.04, width * 1.55, abs(offset));
                    float patches = skyNoise(p * float2(.74, .93) + float2(.16, -.09) * time);
                    float gaps = smoothstep(.38 + .10 * nearBank, .69, patches + .09 * rain);
                    float spray = 0;
                    if (nearBank > 0)
                    {
                        float grain = hashLake(floor(p * 8));
                        float wake = smoothstep(.02, .18, offset) * (1 - smoothstep(.22, .68, offset));
                        spray = step(.81 - .18 * nearBank, grain) * wake * nearBank;
                    }
                    float echo = 0;
                    if (rain > 0)
                    {
                        echo = 1 - smoothstep(.04, width * 1.35, abs(offset + spacing * .5));
                        echo += 1 - smoothstep(.04, width * 1.35, abs(offset - spacing * .5));
                    }
                    float foam = (crest + rain * .55 * echo) * gaps + .65 * spray * smoothstep(.27, .6, patches);
                    float fade = smoothstep(.64, 1.06, d) * (1 - smoothstep(5, 15, d));
                    strength += foam * fade * (.29 + .3 * nearBank);
                }
                half3 tint = lerp(half3(1.48, 1.15, .94), half3(1.95, .93, .51),
                                  saturate(.55 * _FieldSky.x + _FieldSky.y) * (1 - rain));
                tint = lerp(tint, half3(.46, .61, .79), _FieldSky.z);
                return tint * strength * visibility * (1 + .22 * rain) * _ShoreStrength * _FoamStrength * _WaveTint.rgb;
            }

            half4 waterReflections(float2 p, float2 size, float d, float footprint, float ocean)
            {
                float time = floor(_Time.y * 12) / 12;
                float drift = skyNoise(p * float2(.32, .87) - time * .21);
                float swell = sin(p.y * 4.2 + p.x * .76 - time * 1.8 + 4 * drift);
                float ripple = sin(p.y * 12.1 - p.x * 1.53 + time * 2.6 + 6 * drift);
                float2 warp = float2(.18 * swell + .12 * ripple, .11 * ripple + .05 * swell);
                float haze = cloudCover(p + 2.6 * warp, time);
                float light = smoothstep(.84, .99, .56 * swell + .44 * ripple)
                              * smoothstep(.48, .76, drift);
                light *= (1 - _FieldSky.w) * (1 - smoothstep(.08, .23, footprint)) * (1 - .75 * haze);

                // 지형은 해안 거리장을 따라 비추고 수관은 같은 물결로 흔든다.
                float shore = max(0, d - .5 + warp.y * .75);
                float bank = 1 - smoothstep(.04, 1.02, shore);
                float leaves = 0;
                UNITY_BRANCH if (shore < 4.5)
                {
                    half tree = SAMPLE_TEXTURE2D_LOD(_Canopy, sampler_Canopy, (p + warp) / size, 0).r;
                    leaves = saturate(tree * 6.1) * (1 - smoothstep(1.2, 4.5, shore));
                }
                float openWater = (1 - .51 * bank) * (1 - leaves);
                half3 skyLight = half3(.016,.037,.055) + half3(.44,.225,.145) * haze;
                float dawn = _FieldSky.x * (1 - _FieldSky.w);
                float dusk = _FieldSky.y * (1 - _FieldSky.w);
                float moon = _FieldSky.z;
                skyLight *= 1 - .55 * _FieldSky.w;
                skyLight += half3(.53,.048,.085) * dawn * (.56 + haze);
                float afterglow = saturate(haze + .07 * ripple);
                half3 sunset = lerp(half3(.38,.055,.22), half3(1,.22,.235), afterglow);
                skyLight = lerp(skyLight, sunset, dusk);
                skyLight = lerp(skyLight, half3(.035,.09,.24) + half3(.18,.14,.22) * haze, moon);
                half3 sparkle = lerp(half3(1.5,1.18,.69), half3(1,.54,.18), dusk + .6 * dawn);
                sparkle = lerp(sparkle, half3(.78,.92,1), moon);
                half3 reflected = skyLight * openWater;
                reflected += half3(.063,.041,.019) * bank + half3(.018,.097,.061) * leaves;
                float shallows = bank * (1 - .7 * moon) * (1 - .55 * dusk);
                reflected += half3(.003, .027, .019) * shallows * ocean;
                const float reflectionStrength = .55; // 해안과 연못 모두 바탕 물색이 남도록 반사광과 그림자를 함께 낮춘다.
                reflected = reflected * reflectionStrength + sparkle * light * openWater * .65;
                UNITY_BRANCH if (ocean > 0) reflected += ocean * coastalFoam(p, d, footprint, drift, time);
                float twilight = (.39 + .055 * afterglow) * dusk + .13 * moon + .082 * dawn;
                float shadow = .126 * bank + .31 * leaves + twilight * lerp(.45, 1, openWater);
                return half4(reflected, shadow * reflectionStrength);
            }
            #endif

            half4 frag(Varyings i) : SV_Target
            {
                if (_Downstream > .5) return downstreamFrag(i);
                float2 size = _MainTex_TexelSize.zw;
                float2 cell = i.uv * size;
                float footprint = max(fwidth(cell.x), fwidth(cell.y));
                float2 p = (floor(cell * 8) + 0.5) / 8;
                #if defined(_STAGE_ONE_REFLECTIONS)
                float2 shoreRG = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rg;
                float shoreDistance = dot(shoreRG, float2(256, 1)) * (255.0 / 64.0);
                float waterWeight = smoothstep(.14, .96, shoreDistance); // 해안 타일 양쪽에 같은 연속 가중치를 쓴다.
                UNITY_BRANCH if (waterWeight <= 0) return groundLighting(p);
                #endif
                float4 cellData = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, (floor(p)+0.5)/size);
                #if defined(_STAGE_ONE_REFLECTIONS)
                bool reflectionOnly = cellData.a < .25 || cellData.r + cellData.g < .001;
                clip(reflectionOnly ? 1.0 : cellData.b - .5);
                #else
                clip(cellData.b - 0.5);
                #endif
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
                    half3 stillLight = lake(p, bankDistance, coverage, footprint, 0).rgb;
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
                    float shadow = pondFishOpacity(p, bankDistance, coverage, footprint) * (1 - flowWeight);
                    return half4(color, saturate(.26 * depth * _DepthStrength + shadow));
                }

                float2 inletEdge = min(p - _ShelteredInlet.xy, _ShelteredInlet.zw - p);
                float sheltered = smoothstep(0, 3, min(inletEdge.x, inletEdge.y));
                float edge = smoothstep(.56, 1.0, field.b);
                half4 reflection = 0;
                #if defined(_STAGE_ONE_REFLECTIONS)
                reflection = waterReflections(p, size, shoreDistance, footprint, step(.75, cellData.a) * edge * (1 - sheltered));
                UNITY_BRANCH if (waterWeight < 1)
                    reflection = lerp(groundLighting(p), reflection, waterWeight);
                if (reflectionOnly) return reflection;
                #endif
                if (cellData.a < .75 || sheltered >= 1)
                    return reflection + lake(p, d, edge, footprint, sheltered);
                #if defined(_STAGE_ONE_REFLECTIONS)
                float depth = smoothstep(1.8, min(18.0, distanceLimit), shoreDistance) * edge * .68;
                half4 coast = half4(half3(0,.035,.12) * depth * _DepthTint.rgb * _DepthStrength,
                                    saturate(.38 * depth * _DepthStrength));
                #else
                // 물가 장식 타일 앞에서 파도가 한 줄로 끊기지 않도록 위치마다 소멸 거리를 달리한다.
                float breakup = .18 * sin(dot(p, float2(4.1, 2.7))) + .12 * sin(dot(p, float2(-2.5, 5.3)));
                float shore = smoothstep(1.25, 2.75, d + breakup);
                float strength = lerp(.32,.09,smoothstep(1,18,d)) * shore * edge;
                float depth = smoothstep(2.0, distanceLimit, d) * edge;
                half3 highlight = half3(1.1,1,.8) * (shoreWave(p, d, footprint) * strength * _ShoreStrength * _FoamStrength)
                                  * _WaveTint.rgb;
                half4 coast = half4(highlight + half3(0,.04,.10) * depth * _DepthTint.rgb * _DepthStrength,
                             saturate(.38 * depth * _DepthStrength));
                #endif
                if (sheltered > 0)
                    return reflection + lerp(coast, lake(p, d, edge, footprint, 1), sheltered);
                return reflection + coast;
            }
            ENDHLSL
        }
    }
}
