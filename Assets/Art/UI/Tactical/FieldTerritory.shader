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
                float4 _GroundCapturedColor, _GroundAvailableColor, _GroundLockedColor, _GroundStroke, _GroundVisibility;
                float4 _GroundSweep, _GroundCapturedSweep, _GroundAccessSweepDirections;
                float _GroundOverride;
                float4 _BoundaryViewer, _BattlefieldCells, _LockTint, _AvailableTint, _SignalColor;
                float _InnerWidth, _OuterWidth, _Falloff, _LineOpacity, _FlowIntensity, _FlowSpeed;
                float _BoundaryNear, _BoundaryFar, _LockWidth, _AvailableWidth, _ShowAccess, _Motion;
                float _BoundaryBlend, _ExpansionTravel, _ExpansionLoss, _ExpansionGlow, _ExpansionCarryFade, _WaveWidth;
                float _PreviousOutline, _BoundaryConfirm;
            CBUFFER_END
            Varyings Vert(Attributes input)
            {
                Varyings output;
                float3 world = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(world);
                output.uv = input.uv;
                output.shoreBlend = input.shoreBlend.rgb;
                output.world = world.xy;
                return output;
            }
            float4 ReadField(float2 uv) { return SAMPLE_TEXTURE2D(_ExpansionField,sampler_ExpansionField,uv); }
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

            float WorldSweep(float2 world, float2 direction, float speed)
            {
                float phase = dot(world, direction) - _Time.y * speed;
                return pow(saturate(.5 + .5 * cos(phase)), 9) * _Motion;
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
                float2 accessDirection = available ? _GroundAccessSweepDirections.xy : _GroundAccessSweepDirections.zw;
                float2 sweepDirection = coast ? _OutlineSweep.xy : (customGround ? accessDirection : float2(.39,.31));
                float sweepSpeed = coast ? _OutlineSweep.z : (customGround ? _GroundSweep.x : 1.6);
                float sweep = WorldSweep(world, sweepDirection, sweepSpeed);
                float x = coast ? abs(uv.x) : abs(uv.x - (customGround ? _GroundStroke.z : .48));
                float coreStroke = Stroke(x, 0, coast ? _OutlineStroke.x : (customGround ? _GroundStroke.y : .065));
                float glow = saturate(1 - x * (coast ? 1 : 2.6));
                float ends = coast ? 1 : 1 - smoothstep(customGround ? _GroundStroke.w : .83, 1, abs(uv.y));
                float coreOpacity = coast ? _OutlineStroke.y : .78;
                float glowStrength = coast ? _OutlineStroke.z : .23;
                float glowFalloff = coast ? _OutlineStroke.w : 2;
                float sweepStrength = coast ? _OutlineSweep.w : (customGround ? _GroundSweep.y : .44);
                float opacity = coreStroke * (coreOpacity + .18 * sweep * sweepStrength / .44)
                                + pow(glow, glowFalloff) * glowStrength;
                float alpha = coast ? outline.a : customGround
                    ? groundColor.a * (available ? _GroundVisibility.y : _GroundVisibility.z) : 1;
                float visibility = blendedShore ? lerp(_ShowAccess, _BoundaryBlend, shoreBlend.r)
                    : capture ? _BoundaryBlend : _ShowAccess;
                return half4(lerp(tint, float3(.9,1,1), sweep*sweepStrength),
                    saturate(opacity) * alpha * ends * proximity * visibility);
            }

            half4 CapturedRail(float signedWidth, float flow)
            {
                half4 tone = lerp(_OutsideColor, _InsideColor, step(0, signedWidth));
                bool customGround = _GroundOverride > .5;
                float rail = Stroke(signedWidth, 0, customGround ? _GroundStroke.x : .039);
                float halo = pow(saturate(1 - abs(signedWidth)*2.4), 3);
                float3 mint = lerp(customGround ? _GroundCapturedColor.rgb : float3(.32,.94,.69), float3(.87,1,.93), flow*.72);
                float alpha = tone.a * pow(saturate(1 - abs(signedWidth)), _Falloff);
                return half4(lerp(tone.rgb, mint, saturate(rail+halo)),
                    saturate(alpha + halo*.21 + rail*(_LineOpacity + flow*_FlowIntensity)) * (customGround ? _GroundCapturedColor.a : 1));
            }

            void Layer(inout float4 result, float3 color, float alpha)
            {
                alpha = saturate(alpha);
                result.rgb = lerp(result.rgb, color, alpha);
                result.a = alpha + result.a * (1 - alpha);
            }

            float CellBrackets(float2 world)
            {
                float2 cell = frac((world - _BattlefieldCells.xy) / _BattlefieldCells.zw);
                float2 corner = min(cell, 1 - cell);
                float2 shortLeg = 1 - smoothstep(.124, .157, corner);
                return max(Stroke(corner.x, .072, .007) * shortLeg.y,
                           Stroke(corner.y, .072, .007) * shortLeg.x)
                    * step(.065, min(corner.x, corner.y));
            }

            float ScanSparks(float2 world, float trail)
            {
                // 월드 위치가 같은 픽셀 불씨를 파동 뒤에서 한 번 들어 올립니다.
                float2 lattice = world * .78;
                float2 id = floor(lattice);
                float seed = frac(sin(dot(id, float2(127.1, 311.7))) * 43758.5453);
                float2 p = frac(lattice) - float2(.24 + seed * .48, .26 + seed * .25 + trail * .27);
                float spark = max(Box(p, float2(.045, .10)), Box(p, float2(.095, .038)));
                return spark * step(.72, seed) * smoothstep(0,.25,trail) * (1 - smoothstep(.45,1,trail));
            }

            half4 Expansion(float2 uv, float2 world, float proximity)
            {
                float4 field=ReadField(uv);
                float display = DisplayDistance(field);
                // 효과와 멀리 떨어진 픽셀은 거리 기울기를 샘플링할 필요가 없습니다.
                float edgeLimit = max(_ExpansionPixelSize.z, _ExpansionPixelSize.w) * 2;
                if (abs(display) > edgeLimit && abs(field.r) > edgeLimit && abs(field.a) < .001)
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
                Layer(paint, rail.rgb, rail.a * (1 - _BoundaryBlend) * proximity);
                if (_ExpansionLoss > .5) return half4(paint.rgb / max(.001, paint.a), paint.a);

                // 확보 직후에는 근접 페이드 밖의 이전 바닥선도 짧게 보여 줍니다.
                float previousRail = Stroke(field.r, 0, .095) * _PreviousOutline;
                float previousBed = Stroke(field.r, 0, .22) * _PreviousOutline;
                Layer(paint, float3(.09,.14,.11), previousBed * .53);
                Layer(paint, _SignalColor.rgb, previousRail * .61);

                float land = step(0, field.g);
                float fresh = saturate(field.a) * land;
                if (fresh > .001)
                {
                    float travel = (_ExpansionTravel - field.b) / _WaveWidth;
                    float reveal = smoothstep(-.10,.38,travel);
                    float dieOut = _ExpansionGlow;
                    float trail = saturate(travel / 1.8);
                    float head = Stroke(travel, .08, .11);
                    float rim = Stroke(travel, .05, .41);
                    float secondPass = Stroke(travel, .56, .12);
                    float hatch = .7 + .3 * step(.27, frac((world.x + world.y) * 2));
                    Layer(paint, _ExpansionColor.rgb, _ExpansionColor.a * reveal * fresh * dieOut * hatch);
                    Layer(paint, _AvailableTint.rgb, (rim * .31 + secondPass * .28) * fresh * dieOut * hatch);
                    Layer(paint, _SignalColor.rgb, (head * .84 + ScanSparks(world, trail) * .72) * fresh * dieOut);
                    float corners = CellBrackets(world) * reveal * fresh * dieOut;
                    Layer(paint, _AvailableTint.rgb, corners * (.18 + _BoundaryConfirm * .36));
                }

                float afterglow = saturate(-field.a) * land * _ExpansionCarryFade;
                Layer(paint, _ExpansionColor.rgb, afterglow * _ExpansionColor.a);
                // 마지막 점등은 이번에 이동한 외곽에만 남기고 기존 경계의 깜박임을 피합니다.
                float seal = Stroke(field.g, 0, .18) * (1 - smoothstep(-.48,-.16,field.r)) * _BoundaryConfirm;
                Layer(paint, _AvailableTint.rgb, seal * .83);
                return half4(paint.rgb / max(.001, paint.a), paint.a);
            }
            half4 UnderFacilities(half4 boundaryColor, float2 world)
            {
                if (_FacilityBounds.z <= 0) return boundaryColor;
                float2 uv = (world - _FacilityBounds.xy) / _FacilityBounds.zw;
                if (any(uv <= 0) || any(uv >= 1)) return boundaryColor;
                float4 field = SAMPLE_TEXTURE2D(_FacilityJunctions, sampler_FacilityJunctions, uv);
                float amount = saturate(field.r + field.g + field.b);
                float3 tint = (_OutlineCapturedColor.rgb * field.r + _OutlineAvailableColor.rgb * field.g
                    + _OutlineLockedColor.rgb * field.b) / max(.001, amount);
                boundaryColor.rgb = lerp(boundaryColor.rgb, tint, amount);
                boundaryColor.a *= (1 - field.a) * (1 - .65 * amount);
                return boundaryColor;
            }

            half4 Frag(Varyings input):SV_Target
            {
                float proximity = Proximity(input.world);
                if (_LandBounds.z > 0)
                {
                    float2 land = (input.world - _LandBounds.xy) / _LandBounds.zw;
                    if (any(land < 0) || any(land >= 1)) discard;
                    clip(SAMPLE_TEXTURE2D(_LandMask,sampler_LandMask,land).r - .5);
                    if (input.uv.z < .5 || (input.uv.z > 1.5 && input.uv.z < 3.5))
                        proximity *= smoothstep(.30, 1, SAMPLE_TEXTURE2D(_ShoreDistance,sampler_ShoreDistance,land).r);
                }
                if (input.uv.z > 3.5) return AccessLine(input.uv, input.world, proximity, input.shoreBlend);
                if (input.uv.z > 1.5) return UnderFacilities(AccessLine(input.uv, input.world, proximity, input.shoreBlend), input.world);
                if (_GroundOverride > .5 && _GroundVisibility.x < .5) return 0;
                if (input.uv.z > .5) return UnderFacilities(Expansion(input.uv.xy, input.world, proximity), input.world);
                // Keep the captured rail's existing cycle and intensity at the default profile values.
                bool customGround = _GroundOverride > .5;
                float capturedMode = customGround ? _GroundCapturedSweep.z : 0;
                float2 flowScale = customGround ? _GroundSweep.xy / float2(1.6,.44) : float2(1,1);
                float travelSign = capturedMode == 1 ? -1 : 1;
                float phase = input.uv.y - _Time.y * _FlowSpeed * flowScale.x * travelSign;
                float flow = capturedMode == 2
                    ? WorldSweep(input.world, _GroundCapturedSweep.xy, _GroundSweep.x)
                    : pow(saturate(.5+.5*cos(6.2831853*phase)),10) * _Motion;
                flow *= flowScale.y;
                half4 color = CapturedRail(input.uv.x, flow);
                return UnderFacilities(half4(color.rgb, color.a * _BoundaryBlend * proximity), input.world);
            }
            ENDHLSL
        }
    }
}
