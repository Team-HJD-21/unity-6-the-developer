Shader "The Developer/UI/CombatPrecisionScope"
{
    Properties
    {
        [PerRendererData] _MainTex ("Texture", 2D) = "white" {}
        _ScopeRadius ("Radius", Float) = 80
        _GradientWidth ("Gradient Width", Float) = 240
        _OpeningFront ("Opening Front", Float) = 0
        _OpeningProgress ("Opening Progress", Float) = 1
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

                float aa = max(.35, fwidth(edge) * .5);
                float feather = clamp(_ScopeRadius * .05, 2.0, 7.0);
                float stroke = clamp(_ScopeRadius * .014, 1.0, 2.0);
                float rimDistance = abs(edge - (feather * .55 + stroke * .5));
                float rim = 1.0 - smoothstep(stroke * .5 - aa, stroke * .5 + aa, rimDistance);

                float2 axes = abs(input.offset);
                float along = max(axes.x, axes.y);
                float across = min(axes.x, axes.y);
                float markEnd = _ScopeRadius + feather + stroke;
                float markLength = clamp(_ScopeRadius * .12, 5.0, 13.0);
                float markStart = markEnd - markLength;
                float markWidth = stroke * lerp(.45, 1.0, saturate((along - markStart) / markLength));
                float marks = (1.0 - smoothstep(markWidth - aa, markWidth + aa, across)) *
                    smoothstep(markStart - aa, markStart + aa, along) *
                    (1.0 - smoothstep(markEnd - aa, markEnd + aa, along));

                float visibility = saturate(input.opacity / .84) * smoothstep(.64, 1.0, _OpeningProgress);
                float markAlpha = marks * .82 * visibility;
                float rimAlpha = rim * .48 * visibility * (1.0 - markAlpha);
                float artAlpha = markAlpha + rimAlpha;
                float3 rgb = float3(.65, .86, .86) * markAlpha + float3(.49, .74, .75) * rimAlpha;
                return float4(rgb, artAlpha + shadeAlpha * (1.0 - artAlpha));
            }
            ENDCG
        }
    }
}
