Shader "The Developer/UI/CombatPrecisionScope"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _ScopeRadius ("Radius", Float) = 80
        _GradientWidth ("Gradient Width", Float) = 240
        _OpeningFront ("Opening Front", Float) = 0
        _OpeningProgress ("Opening Progress", Float) = 1
        _ShotPulse ("Shot Pulse", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            struct Attributes
            {
                float4 position : POSITION;
                float4 color : COLOR;
                float2 offset : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 offset : TEXCOORD0;
                float opacity : TEXCOORD1;
            };

            float _ScopeRadius;
            float _GradientWidth;
            float _OpeningFront;
            float _OpeningProgress;
            float _ShotPulse;

            float Band(float value, float start, float end, float aa)
            {
                return smoothstep(start - aa, start + aa, value) *
                    (1.0 - smoothstep(end - aa, end + aa, value));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.position);
                output.offset = input.offset;
                output.opacity = input.color.a;
                return output;
            }

            float4 Frag(Varyings input) : SV_Target
            {
                float edge = length(input.offset) - _ScopeRadius;
                float t = saturate(edge / _GradientWidth);
                float nearRemaining = 1.0 - saturate(t * 3.2);
                float nearShade = 1.0 - nearRemaining * nearRemaining * nearRemaining;
                float farShade = smoothstep(0.0, 1.0, t);
                float shade = lerp(farShade, nearShade, .68);
                shade *= smoothstep(0.0, max(1.0, fwidth(edge) * 2.0), edge);
                // A sub-step of pixel noise softens 8-bit color banding within the falloff.
                float noise = frac(52.9829189 * frac(dot(floor(input.position.xy), float2(.06711056, .00583715))));
                shade = saturate(shade + (noise - .5) * (4.0 * t * (1.0 - t) / 255.0));
                float opening = smoothstep(_OpeningFront, _OpeningFront + _GradientWidth * .4, edge);
                float shadeAlpha = shade * opening * input.opacity;

                float rimAA = max(.35, fwidth(edge) * .5);
                float feather = clamp(_ScopeRadius * .05, 2.0, 7.0);
                float stroke = clamp(_ScopeRadius * .014, 1.0, 2.0);
                float rimDistance = abs(edge - (feather * .55 + stroke * .5));
                float rim = 1.0 - smoothstep(stroke * .5 - rimAA, stroke * .5 + rimAA, rimDistance);

                float aa = max(.45, fwidth(edge) * .55);
                float unit = clamp(_ScopeRadius / 95.0, .75, 1.4);
                float2 axes = abs(input.offset);
                float along = max(axes.x, axes.y);
                float across = min(axes.x, axes.y);
                float radius = _ScopeRadius;

                float notch = Band(along, radius - 7.0 * unit, radius + 13.0 * unit, aa) *
                    (1.0 - smoothstep(1.15 * unit - aa, 1.15 * unit + aa, across));
                float indicator = Band(along, radius + 11.0 * unit, radius + 16.0 * unit, aa) *
                    Band(across, 3.4 * unit, 6.6 * unit, aa);
                float gauge = (1.0 - smoothstep(3.2 * unit - aa, 3.2 * unit + aa, across)) *
                    (Band(along, radius * .70, radius * .70 + unit, aa) +
                     Band(along, radius * .80, radius * .80 + unit, aa));

                float crosshair = Band(along, 4.0 * unit, (13.0 + 3.0 * _ShotPulse) * unit, aa) *
                    (1.0 - smoothstep(.68 * unit - aa, .68 * unit + aa, across));
                float centerPoint = 1.0 - smoothstep(.75 * unit, 1.65 * unit + aa, axes.x + axes.y);

                float visibility = saturate(input.opacity / .84) * smoothstep(.64, 1.0, _OpeningProgress);
                float4 art = float4(.045, .067, .069, 0.0);
                art = lerp(art, float4(.37, .60, .56, 1.0), gauge * .65);
                float3 signal = lerp(float3(.70, .89, .74), float3(1.0, .73, .25), _ShotPulse);
                art = lerp(art, float4(signal, 1.0), max(notch, max(crosshair, centerPoint)));
                art = lerp(art, float4(1.0, .76, .30, 1.0), indicator);
                float markAlpha = art.a * visibility;
                float rimAlpha = rim * .48 * visibility * (1.0 - markAlpha);
                float artAlpha = markAlpha + rimAlpha;
                float3 rgb = art.rgb * markAlpha + float3(.49, .74, .75) * rimAlpha;
                return float4(rgb, artAlpha + shadeAlpha * (1.0 - artAlpha));
            }
            ENDCG
        }
    }
}
