// 바닥의 접근 표시와 점유 확보 연출을 기존 Territory 정렬 층에 그립니다.
// 실제 월드 객체의 Sorting Layer 아래에서 동작하며 조명·피격 색은 변경하지 않습니다.
Shader "The Developer/World/FieldTerritory"
{
    Properties
    {
        [HideInInspector] _LandMask("Land", 2D) = "white" {}
        [HideInInspector] _ShoreDistance("Shore distance", 2D) = "white" {}
        [HideInInspector] _FacilityJunctions("Facility junctions", 2D) = "black" {}
        [HideInInspector] _FacilityBounds("Facility XY", Vector) = (0,0,0,0)
        [HideInInspector] _LandBounds("Land XY", Vector) = (0,0,0,0)
        _InsideColor("Captured side", Color) = (.29,.74,.51,.18)
        _OutsideColor("Uncaptured side", Color) = (.69,.35,.31,.09)
        _InnerWidth("Inside width (world)", Float) = 2.4
        _OuterWidth("Outside width (world)", Float) = 1.7
        _Falloff("Opacity falloff", Range(.5,4)) = 1.6
        _LineOpacity("Thin boundary opacity", Range(0,1)) = .78
        _FlowIntensity("Flow intensity", Range(0,1)) = .20
        _FlowSpeed("Flow cycles per second", Range(0,1)) = .12
        _BoundaryNear("Boundary full opacity distance", Float) = 7
        _BoundaryFar("Boundary fade-out distance", Float) = 17
        _LockWidth("Locked-side markings width (world)", Float) = 1.02
        _LockTint("Locked boundary", Color) = (.84,.71,.39,1)
        _OutlineCapturedColor("Captured outline", Color) = (.32,.94,.69,1)
        _OutlineAvailableColor("Available outline", Color) = (.35,.78,1,1)
        _OutlineLockedColor("Locked outline", Color) = (1,.68,.28,1)
        _OutlineStroke("Outline stroke", Vector) = (.34,.78,.23,2)
        _OutlineSweep("Outline sweep", Vector) = (.39,.31,1.6,.44)
        [HideInInspector] _GroundOverride("Ground profile enabled", Float) = 0
        [HideInInspector] _GroundCapturedColor("Ground captured", Color) = (.32,.94,.69,1)
        [HideInInspector] _GroundAvailableColor("Ground available", Color) = (.35,.78,1,1)
        [HideInInspector] _GroundLockedColor("Ground locked", Color) = (1,.68,.28,1)
        [HideInInspector] _AvailableLight("AvailableLight", Vector) = (1.6,.44,1,2)
        [HideInInspector] _AvailableShape("AvailableShape", Vector) = (.065,0,.17,1)
        [HideInInspector] _AvailableOpacity("AvailableOpacity", Vector) = (.78,.23,0,0)
        [HideInInspector] _LockedLight("LockedLight", Vector) = (1.6,.44,1,2)
        [HideInInspector] _LockedShape("LockedShape", Vector) = (.065,0,.17,1)
        [HideInInspector] _LockedOpacity("LockedOpacity", Vector) = (.78,.23,0,0)
        [HideInInspector] _CapturedGlow("Captured glow strength and range", Vector) = (.38,.75,0,0)
        [HideInInspector] _GroundStroke("Ground stroke settings", Vector) = (.039,.065,.48,.83)
        [HideInInspector] _GroundSweep("Ground sweep speed and strength", Vector) = (1.6,.44,0,0)
        [HideInInspector] _GroundCapturedSweep("Ground captured sweep direction and mode", Vector) = (.39,.31,0,0)
        [HideInInspector] _GroundAccessSweepDirections("Ground available and locked sweep directions", Vector) = (.39,.31,.39,.31)
        [HideInInspector] _GroundVisibility("Ground visibility", Vector) = (1,1,1,0)
        _AvailableWidth("Available-side markings width (world)", Float) = 1.23
        _AvailableTint("Available boundary", Color) = (.64,.79,.77,1)
        _SignalColor("Capture scan light", Color) = (.96,.88,.61,1)
        [HideInInspector] _BoundaryViewer("Local observer XY and fade distances",Vector)=(0,0,0,0)
        [HideInInspector] _ShowAccess("Show access boundaries",Float)=0
        [HideInInspector] _Motion("Idle boundary motion",Float)=1
        [HideInInspector] _ExpansionField("Old/confirmed distance and arrival",2D)="black" {}
        [HideInInspector] _BoundaryBlend("Settled boundary",Range(0,1))=1
        [HideInInspector] _ExpansionTravel("Wave distance",Float)=0
        [HideInInspector] _ExpansionLoss("Loss transition",Float)=0
        [HideInInspector] _ExpansionGlow("New ground glow",Float)=0
        [HideInInspector] _ExpansionCarryFade("Previous ground afterglow",Float)=0
        [HideInInspector] _WaveWidth("Soft wave width",Float)=1
        [HideInInspector] _PreviousOutline("Previous outline pulse",Float)=0
        [HideInInspector] _BoundaryConfirm("New outline pulse",Float)=0
        [HideInInspector] _ExpansionPixelSize("Pixel size and widths",Vector)=(1,1,2.4,1.7)
        [HideInInspector] _BattlefieldCells("Grid origin and cell dimensions",Vector)=(0,0,1,1)
        _ExpansionColor("New ground accent",Color)=(.38,.8,.64,.21)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            Tags { "LightMode"="Universal2D" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct Attributes { float3 positionOS:POSITION; float4 uv:TEXCOORD0; float4 shoreBlend:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float4 uv:TEXCOORD0; float2 world:TEXCOORD1; float3 shoreBlend:TEXCOORD2; };
            TEXTURE2D(_LandMask); SAMPLER(sampler_LandMask);
            TEXTURE2D(_ShoreDistance); SAMPLER(sampler_ShoreDistance);
            float4 _LandBounds, _FacilityBounds;
            TEXTURE2D(_FacilityJunctions); SAMPLER(sampler_FacilityJunctions);
            TEXTURE2D(_ExpansionField); SAMPLER(sampler_ExpansionField);
            CBUFFER_START(UnityPerMaterial)
                float4 _InsideColor, _OutsideColor, _ExpansionColor, _ExpansionPixelSize, _ExpansionField_TexelSize;
                float4 _OutlineCapturedColor, _OutlineAvailableColor, _OutlineLockedColor, _OutlineStroke, _OutlineSweep;
                float4 _CapturedGlow;
                float4 _GroundCapturedColor, _GroundAvailableColor, _GroundLockedColor, _GroundStroke, _GroundVisibility;
                float4 _GroundSweep, _GroundCapturedSweep, _GroundAccessSweepDirections;
                float4 _AvailableShape, _LockedShape, _AvailableLight, _LockedLight, _AvailableOpacity, _LockedOpacity;
                float _GroundOverride;
                float4 _BoundaryViewer, _BattlefieldCells, _LockTint, _AvailableTint, _SignalColor;
                float _InnerWidth, _OuterWidth, _Falloff, _LineOpacity, _FlowIntensity, _FlowSpeed;
                float _BoundaryNear, _BoundaryFar, _LockWidth, _AvailableWidth, _ShowAccess, _Motion;
                float _BoundaryBlend, _ExpansionTravel, _ExpansionLoss, _ExpansionGlow, _ExpansionCarryFade, _WaveWidth;
                float _PreviousOutline, _BoundaryConfirm, _AccessSweepProgress, _KeepCaptureRail;
                float4 _CuCaptureWave;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 world = TransformObjectToWorld(input.positionOS);
                if ((input.uv.z < .5 || (input.uv.z > 1.5 && input.uv.z < 3.5)) && (abs(input.uv.w - 1) < .1 || input.uv.w > 3.5))
                    world.xy += input.shoreBlend.rg * (1 - smoothstep(0, 1, _AccessSweepProgress));
                output.positionCS = TransformWorldToHClip(world);
                output.uv = input.uv;
                output.shoreBlend = input.shoreBlend.rgb;
                output.world = world.xy;
                return output;
            }
            float4 ReadField(float2 uv)
            {
                // 인접 샘플을 섞으면 직각으로 만나는 경계가 대각선으로 잘립니다.
                float2 size = _ExpansionField_TexelSize.zw;
                float2 center = (min(floor(saturate(uv) * size), size - 1) + .5) / size;
                return SAMPLE_TEXTURE2D(_ExpansionField, sampler_ExpansionField, center);
            }
            float DisplayDistance(float4 field)
            {
                return _ExpansionLoss>.5 ? lerp(field.r,field.g,_BoundaryBlend) :
                    max(field.r,min(field.g,_ExpansionTravel-field.b));
            }
            float Stroke(float value, float center, float halfWidth)
            {
                float aa = clamp(fwidth(value) * .7, .001, halfWidth);
                return 1 - smoothstep(halfWidth - aa, halfWidth + aa, abs(value - center));
            }
            float Proximity(float2 world)
            {
                float radius = distance(world, _BoundaryViewer.xy);
                float farRadius = max(_BoundaryViewer.z + .001, _BoundaryViewer.w);
                return (1 - smoothstep(_BoundaryViewer.z, farRadius, radius)) * step(.001, _BoundaryViewer.w);
            }
            float Box(float2 p, float2 halfExtent)
            {
                return step(abs(p.x), halfExtent.x) * step(abs(p.y), halfExtent.y);
            }

            float WorldSweep(float2 world, float2 direction, float speed, float sweepLength)
            {
                float phase = dot(world, direction) - _Time.y * speed;
                return pow(saturate(.5 + .5 * cos(phase)), 9 / max(.1, sweepLength)) * _Motion;
            }

            float GroundLight(float d, float width, float opacity, float radius, float strength, float falloff)
            {
                float core = d / max(.001, width);
                float spread = d / max(.001, radius);
                float light = radius > 0 ? strength * exp2(-spread * spread * max(.1, falloff)) : 0;
                return 1 - exp2(-2 * (exp2(-core * core) * opacity + light));
            }

            half4 AccessLine(float4 uv, float2 world, float proximity, float3 shoreBlend)
            {
                bool coast = uv.z > 3.5;
                bool blendedShore = uv.z > 6.5;
                bool capture = coast && uv.z < 4.5;
                bool available = coast ? uv.z < 5.5 : uv.z > 2.5;
                float4 outline = capture ? _OutlineCapturedColor :
                    available ? _OutlineAvailableColor : _OutlineLockedColor;
                if (blendedShore)
                    outline = _OutlineCapturedColor * shoreBlend.r + _OutlineAvailableColor * shoreBlend.g + _OutlineLockedColor * shoreBlend.b;
                float3 tint = coast ? outline.rgb :
                    available ? float3(.35,.78,1) : lerp(_LockTint.rgb,float3(1,.68,.28),.72);
                bool customGround = !coast && _GroundOverride > .5;
                half4 groundColor = available ? _GroundAvailableColor : _GroundLockedColor;
                if (customGround) tint = groundColor.rgb;
                float4 shape = available ? _AvailableShape : _LockedShape;
                float4 lighting = available ? _AvailableLight : _LockedLight;
                float2 intensity = available ? _AvailableOpacity.xy : _LockedOpacity.xy;
                float2 accessDirection = available ? _GroundAccessSweepDirections.xy : _GroundAccessSweepDirections.zw;
                float2 sweepDirection = coast ? _OutlineSweep.xy : (customGround ? accessDirection : float2(.39,.31));
                float sweepSpeed = coast ? _OutlineSweep.z : (customGround ? lighting.x : 1.6);
                float sweep = WorldSweep(world, sweepDirection, sweepSpeed, customGround ? lighting.z : 1);
                float x = coast ? abs(uv.x) : abs(uv.x - .5);
                float coreStroke = Stroke(x, 0, coast ? _OutlineStroke.x : (customGround ? shape.x : .065));
                float glow = saturate(1 - x * (coast ? 1 : 2.6));
                float fadeLength = customGround ? shape.z : .17;
                float ends = coast || fadeLength <= 0 ? 1 : 1 - smoothstep(1 - max(.0001, fadeLength), 1, abs(uv.y));
                if (customGround) ends = pow(saturate(ends), max(.1, shape.w));
                float coreOpacity = coast ? _OutlineStroke.y : customGround ? intensity.x : .78;
                float glowStrength = coast ? _OutlineStroke.z : customGround ? intensity.y : .23;
                float glowFalloff = coast ? _OutlineStroke.w : customGround ? lighting.w : 2;
                float sweepStrength = coast ? _OutlineSweep.w : (customGround ? lighting.y : .44);
                float opacity;
                if (coast)
                {
                    // 해안과 시설 윤곽은 중심에서 양쪽 끝까지 그리드와 같은 방식으로 감쇠한다.
                    opacity = GroundLight(x, _OutlineStroke.x, coreOpacity, .55, glowStrength, glowFalloff)
                              * (1 - smoothstep(.8, 1, x));
                }
                else if (customGround)
                    opacity = GroundLight(x, shape.x, coreOpacity, .18, glowStrength, glowFalloff) * (1 - smoothstep(.4, .5, x));
                else
                    opacity = coreStroke * (coreOpacity + .18 * sweep * sweepStrength / .44)
                              + pow(glow, glowFalloff) * glowStrength;
                float alpha = coast ? outline.a : customGround
                    ? groundColor.a * (available ? _GroundVisibility.y : _GroundVisibility.z) : 1;
                float visibility = blendedShore ? lerp(_ShowAccess, _BoundaryBlend, shoreBlend.r)
                    : capture ? 1 : _ShowAccess;
                float scanner = 0;
                if (uv.z > 1.5 && uv.z < 3.5 && uv.w > .5)
                {
                    float t = _AccessSweepProgress;
                    scanner = sin(PI * t) * coreStroke;
                    if (uv.w > 2.5 && uv.w < 3.5) visibility *= 1 - smoothstep(0, .65, t);
                    else if (uv.w > 1.5 && uv.w < 2.5) visibility *= smoothstep(.2, 1, t);
                }
                return half4(lerp(tint, float3(.9,1,1), saturate(sweep*sweepStrength + scanner * .6)),
                    saturate(opacity) * alpha * ends * proximity * visibility);
            }

            half4 CapturedRail(float signedWidth, float flow)
            {
                half4 tone = lerp(_OutsideColor, _InsideColor, step(0, signedWidth));
                bool customGround = _GroundOverride > .5;
                float rail = Stroke(signedWidth, 0, .039);
                if (customGround)
                {
                    // 중심선과 발광을 부드러운 두 분포로 합쳐 굵기 경계가 드러나지 않게 합니다.
                    float d = abs(signedWidth);
                    float fill = tone.a * pow(saturate(1 - d), _GroundStroke.z);
                    float opacity = GroundLight(d, _GroundStroke.x, _LineOpacity, _CapturedGlow.y, _CapturedGlow.x, _GroundStroke.y) * (1 - smoothstep(.8, 1, d));
                    float3 tint = lerp(_GroundCapturedColor.rgb, float3(.87,1,.93), saturate(flow * .44));
                    return half4(tint, (opacity + (1 - opacity) * fill) * _GroundCapturedColor.a);
                }
                float glow = .21 * pow(saturate(1 - abs(signedWidth) * 2.4), 3);
                float3 mint = lerp(float3(.32,.94,.69), float3(.87,1,.93), flow*.72);
                float alpha = tone.a * pow(saturate(1 - abs(signedWidth)), _Falloff);
                return half4(lerp(tone.rgb, mint, saturate(rail + glow / .21)),
                    saturate(alpha + glow + rail*(_LineOpacity + flow*_FlowIntensity)));
            }

            void Layer(inout float4 result, float3 color, float alpha)
            {
                alpha = saturate(alpha);
                result.rgb = lerp(result.rgb, color, alpha);
                result.a = alpha + result.a * (1 - alpha);
            }

            float CaptureCellFalloff(float2 uv, float2 world, float signedDistance, float maskSign)
            {
                float2 rim = _ExpansionField_TexelSize.xy * max(1, .85 / max(_ExpansionPixelSize.xy, .001));
                float2 cellSize = max(_BattlefieldCells.zw, .001);
                float2 inCell = frac((world - _BattlefieldCells.xy) / cellSize) * cellSize;
                float4 distanceToSide = float4(inCell, cellSize - inCell);
                float4 adjacent = saturate(maskSign * float4(
                    ReadField(uv - float2(rim.x, 0)).a, ReadField(uv - float2(0, rim.y)).a,
                    ReadField(uv + float2(rim.x, 0)).a, ReadField(uv + float2(0, rim.y)).a));
                float4 fades = max(adjacent, smoothstep(0, .85, distanceToSide));
                return min(min(fades.x, fades.y), min(fades.z, fades.w)) * smoothstep(0, .8, signedDistance);
            }

            half4 Expansion(float2 uv, float2 world, float proximity)
            {
                float4 field=ReadField(uv);
                float display = DisplayDistance(field);
                // 효과와 멀리 떨어진 픽셀은 거리 기울기를 샘플링할 필요가 없습니다.
                float edgeLimit = max(_ExpansionPixelSize.z, _ExpansionPixelSize.w) * 2;
                float radius = length(world - _CuCaptureWave.xy);
                float pulseWidth = max(1.75, _CuCaptureWave.z * .075);
                float pulseAge = (_CuCaptureWave.w * (_CuCaptureWave.z + pulseWidth) - radius) / pulseWidth;
                float cuPulse = _CuCaptureWave.z > 0 && _ExpansionLoss < .5 && field.g > 0
                    ? smoothstep(0, .22, pulseAge) * (1 - smoothstep(.4, 1, pulseAge)) : 0;
                if (abs(display) > edgeLimit && abs(field.r) > edgeLimit && abs(field.a) < .001 && cuPulse <= .001)
                    return 0;
                float2 stepUV=_ExpansionField_TexelSize.xy;
                float2 gradient=float2(
                    DisplayDistance(ReadField(uv+float2(stepUV.x,0)))-DisplayDistance(ReadField(uv-float2(stepUV.x,0))),
                    DisplayDistance(ReadField(uv+float2(0,stepUV.y)))-DisplayDistance(ReadField(uv-float2(0,stepUV.y))));
                gradient/=max(_ExpansionPixelSize.xy*2,.00001);
                float signedDistance = display / max(length(gradient),.25);
                float width = max(.001, lerp(_ExpansionPixelSize.w, _ExpansionPixelSize.z, step(0, signedDistance)));
                half4 rail = CapturedRail(signedDistance / width, 0);
                float4 paint = 0;
                Layer(paint, rail.rgb, rail.a * (1 - _BoundaryBlend) * (1 - _KeepCaptureRail) * proximity);
                if (_ExpansionLoss > .5) return half4(paint.rgb / max(.001, paint.a), paint.a);

                // 확보 직후에는 근접 페이드 밖의 이전 바닥선도 짧게 보여 줍니다.
                float previousRail = Stroke(field.r, 0, .095) * _PreviousOutline * (1 - _KeepCaptureRail);
                float previousBed = Stroke(field.r, 0, .22) * _PreviousOutline * (1 - _KeepCaptureRail);
                Layer(paint, float3(.09,.14,.11), previousBed * .53);
                Layer(paint, _SignalColor.rgb, previousRail * .61);

                float land = step(0, field.g);
                float fresh = saturate(field.a) * land;
                if (fresh > .001 || cuPulse > .001)
                {
                    float travel = _CuCaptureWave.z > 0 ? pulseAge * 2.4 : (_ExpansionTravel - field.b) / max(.001, _WaveWidth);
                    // 밝기가 다른 작은 사각형이 점유 전선을 따라 차례로 켜졌다가 가라앉습니다.
                    float2 lattice = world * 1.6;
                    float2 tile = floor(lattice);
                    float seed = frac(sin(dot(tile, float2(127.1, 311.7))) * 43758.5453);
                    float age = travel - seed * .42;
                    float reveal = smoothstep(0, .22, age);
                    float flare = reveal * (1 - smoothstep(.24, .95, age));
                    float2 inset = .5 - abs(frac(lattice) - .5);
                    float gap = smoothstep(.035, .105, min(inset.x, inset.y));
                    float detail = 1 - smoothstep(.14, .34, max(fwidth(lattice.x), fwidth(lattice.y)));
                    float tileLight = lerp(.63, gap * lerp(.52, 1, seed), detail);
                    float wash = fresh * _ExpansionGlow * CaptureCellFalloff(uv, world, field.g, 1);
                    float outward = saturate(radius / max(1, _CuCaptureWave.z));
                    float wave = cuPulse * smoothstep(0, .85, field.g) * _ExpansionGlow;
                    float waveLight = wave * lerp(.13, .40, outward);
                    Layer(paint, _ExpansionColor.rgb, waveLight * (.25 + tileLight * .75));

                    float washFade = reveal * (1 - smoothstep(.45, 1.45, age));
                    Layer(paint, _ExpansionColor.rgb, _ExpansionColor.a * washFade * wash * .5);
                    Layer(paint, lerp(_ExpansionColor.rgb, _SignalColor.rgb, seed),
                        flare * tileLight * wash * .58);
                }

                float afterglow = saturate(-field.a) * land * _ExpansionCarryFade;
                if (afterglow > .001)
                    Layer(paint, _ExpansionColor.rgb, afterglow * CaptureCellFalloff(uv, world, field.g, -1) * _ExpansionColor.a * .5);
                // 마지막 점등은 이번에 이동한 외곽에만 남기고 기존 경계의 깜박임을 피합니다.
                float seal = Stroke(field.g, 0, .18) * (1 - smoothstep(-.48,-.16,field.r)) * _BoundaryConfirm;
                Layer(paint, _AvailableTint.rgb, seal * .83);
                return half4(paint.rgb / max(.001, paint.a), paint.a);
            }
            half4 UnderFacilities(half4 boundaryColor, float2 world, bool gridLine)
            {
                if (_FacilityBounds.z <= 0) return boundaryColor;
                float2 uv = (world - _FacilityBounds.xy) / _FacilityBounds.zw;
                if (any(uv <= 0) || any(uv >= 1)) return boundaryColor;
                float4 field = SAMPLE_TEXTURE2D(_FacilityJunctions, sampler_FacilityJunctions, uv);
                float amount = saturate(field.r + field.g + field.b);
                float3 tint = (_OutlineCapturedColor.rgb * field.r + _OutlineAvailableColor.rgb * field.g
                    + _OutlineLockedColor.rgb * field.b) / max(.001, amount);
                boundaryColor.rgb = lerp(boundaryColor.rgb, tint, amount);
                float fade = 1 - amount;
                boundaryColor.a *= (1 - field.a) * (gridLine ? fade * fade : 1 - .65 * amount);
                return boundaryColor;
            }

            half4 Frag(Varyings input):SV_Target
            {
                float proximity = Proximity(input.world);
                UNITY_BRANCH if (proximity <= 0 && (input.uv.z <= .5 || input.uv.z > 1.5))
                    return 0; // 점유 파동은 관찰 거리 밖에서도 표시될 수 있다.
                if (_LandBounds.z > 0)
                {
                    float2 land = (input.world - _LandBounds.xy) / _LandBounds.zw;
                    if (any(land < 0) || any(land >= 1)) discard;
                    clip(SAMPLE_TEXTURE2D(_LandMask,sampler_LandMask,land).r - .5);
                    if (input.uv.z < .5 || (input.uv.z > 1.5 && input.uv.z < 3.5))
                    {
                        float shoreFade = smoothstep(.40, 1, SAMPLE_TEXTURE2D(_ShoreDistance,sampler_ShoreDistance,land).r);
                        proximity *= shoreFade * shoreFade;
                    }
                }
                if (input.uv.z > 3.5) return AccessLine(input.uv, input.world, proximity, input.shoreBlend);
                if (input.uv.z > 1.5) return UnderFacilities(AccessLine(input.uv, input.world, proximity, input.shoreBlend), input.world, true);
                if (_GroundOverride > .5 && _GroundVisibility.x < .5) return 0;
                if (input.uv.z > .5) return UnderFacilities(Expansion(input.uv.xy, input.world, proximity), input.world, false);
                // Keep the captured rail's existing cycle and intensity at the default profile values.
                bool customGround = _GroundOverride > .5;
                float capturedMode = customGround ? _GroundCapturedSweep.z : 0;
                float2 flowScale = customGround ? _GroundSweep.xy / float2(1.6,.44) : float2(1,1);
                float travelSign = capturedMode == 1 ? -1 : 1;
                float phase = input.uv.y - _Time.y * _FlowSpeed * flowScale.x * travelSign;
                float flow = capturedMode == 2
                    ? WorldSweep(input.world, _GroundCapturedSweep.xy, _GroundSweep.x, _GroundSweep.z)
                    : pow(saturate(.5+.5*cos(6.2831853*phase)),customGround ? 10 / max(.1, _GroundSweep.z) : 10) * _Motion;
                flow *= flowScale.y;
                half4 color = CapturedRail(input.uv.x, flow);
                float visibility = max(_BoundaryBlend, _KeepCaptureRail);
                if (input.uv.w > 2.5 && input.uv.w < 3.5)
                    visibility *= 1 - smoothstep(0, .65, _AccessSweepProgress);
                else if (input.uv.w > 1.5 && input.uv.w < 2.5)
                    visibility *= smoothstep(.2, 1, _AccessSweepProgress);
                return UnderFacilities(half4(color.rgb, color.a * visibility * proximity), input.world, true);
            }
            ENDHLSL
        }
    }
}
