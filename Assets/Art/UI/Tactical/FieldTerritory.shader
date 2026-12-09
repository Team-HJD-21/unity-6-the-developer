// 바닥의 접근 표시와 점유 확보 연출을 기존 Territory 정렬 층에 그립니다.
// 실제 월드 객체의 Sorting Layer 아래에서 동작하며 조명·피격 색은 변경하지 않습니다.
Shader "The Developer/World/FieldTerritory"
{
    Properties
    {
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
            struct Attributes { float3 positionOS:POSITION; float4 uv:TEXCOORD0; };
            struct Varyings { float4 positionCS:SV_POSITION; float4 uv:TEXCOORD0; float2 world:TEXCOORD1; };
            TEXTURE2D(_ExpansionField); SAMPLER(sampler_ExpansionField);
            CBUFFER_START(UnityPerMaterial)
                float4 _InsideColor, _OutsideColor, _ExpansionColor, _ExpansionPixelSize, _ExpansionField_TexelSize;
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

            // 이 표시는 각각 자기 셀 쪽에 그려져, 같은 변의 해금과 잠금이 겹치지 않습니다.
            half4 AccessLine(float4 uv, float proximity)
            {
                const float3 graphite = float3(.055,.071,.065);
                if (uv.z > 2.5)
                {
                    float across = uv.x;
                    float along = abs(frac(uv.y / 3.8 + .5) - .5);
                    float stem = Stroke(across, .44, .045) * (1 - smoothstep(.27,.31,along));
                    float openEnds = Stroke(along, .28, .027) * step(.44, across) * step(across, .7);
                    float base = Stroke(across, .47, .15) * (1 - smoothstep(.30,.34,along));
                    float mark = max(stem, openEnds);
                    return half4(lerp(graphite, _AvailableTint.rgb, mark), max(base * .52, mark * .88) * proximity * _ShowAccess);
                }

                float phase = abs(frac((uv.y + uv.x * .6) / 3.2 + .5) - .5);
                float plate = (1 - smoothstep(.28,.32,phase)) * Stroke(uv.x, .38, .18);
                float stripe = (1 - smoothstep(.19,.23,phase)) * Stroke(uv.x, .36, .062);
                // 잠금 표시는 월드 변의 중점에 고정합니다. 지도도 같은 변의 중점을 씁니다.
                float2 lockUV = float2(uv.w * 2.7, (uv.x - .66) * 5.6);
                float plaque = Box(lockUV, float2(1.12,.94)) * step(abs(lockUV.x) + abs(lockUV.y), 1.82);
                float body = Box(lockUV + float2(0,.23), float2(.52,.35));
                float cutout = Box(lockUV + float2(0,.26), float2(.075,.14));
                float handle = Box(lockUV - float2(0,.30), float2(.35,.36))
                    * (1 - Box(lockUV - float2(0,.28), float2(.17,.25)));
                float glyph = max(body * (1 - cutout), handle);
                return half4(lerp(graphite, _LockTint.rgb, max(stripe * (1 - plaque), glyph)),
                    max(max(plate * .74, stripe * .7), plaque * .92) * proximity * _ShowAccess);
            }

            half4 CapturedRail(float signedWidth, float flow)
            {
                half4 tone = lerp(_OutsideColor, _InsideColor, step(0, signedWidth));
                float fade = pow(saturate(1 - abs(signedWidth)), _Falloff);
                float bed = Stroke(signedWidth, 0, .079);
                float rail = Stroke(signedWidth, 0, .028);
                float guide = Stroke(signedWidth, .125, .028);
                float3 pigment = lerp(tone.rgb, float3(.049,.079,.069), bed * (1 - rail));
                pigment = lerp(pigment, lerp(_InsideColor.rgb, _AvailableTint.rgb, .48), saturate(rail + guide * flow));
                float alpha = max(max(tone.a * fade, bed * .64), rail * _LineOpacity);
                return half4(pigment, saturate(alpha + guide * (.08 + flow * _FlowIntensity)));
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
            half4 Frag(Varyings input):SV_Target
            {
                float proximity = Proximity(input.world);
                if (input.uv.z > 1.5) return AccessLine(input.uv, proximity);
                if (input.uv.z > .5) return Expansion(input.uv.xy, input.world, proximity);
                float flow = pow(saturate(.5+.5*cos(6.2831853*(input.uv.y-_Time.y*_FlowSpeed))),10) * _Motion;
                half4 color = CapturedRail(input.uv.x, flow);
                return half4(color.rgb, color.a * _BoundaryBlend * proximity);
            }
            ENDHLSL
        }
    }
}
