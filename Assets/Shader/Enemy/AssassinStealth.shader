Shader "TheDeveloper/Enemy/AssassinStealth"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        [MaterialToggle] PixelSnap ("Pixel Snap", Float) = 0
        _StealthAmount ("Stealth Amount", Range(0, 1)) = 0
        [PerRendererData] _HitFlash ("Hit Flash", Range(0, 1)) = 0
        [PerRendererData] [HideInInspector] _CryoHit ("Cryo Hit", Range(0, 1)) = 0
        [PerRendererData] [HideInInspector] _CryoShadowTint ("Cryo Shadow Tint", Color) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _CryoHighlightTint ("Cryo Highlight Tint", Color) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _CryoTintStrength ("Cryo Tint Strength", Float) = 0
        [PerRendererData] [HideInInspector] _CryoFrostProgress ("Cryo Frost Progress", Float) = 1
        [PerRendererData] [HideInInspector] _CryoFrostUvTransform ("Cryo Frost UV Transform", Vector) = (0, 0, 0, 0)
        [PerRendererData] [HideInInspector] _HitSquash ("Hit Squash", Vector) = (0, 0, 0, 0)
        _StealthAlpha ("Stealth Alpha", Range(0, 1)) = 0.04
        _StealthTint ("Stealth Tint", Color) = (0.75, 0.85, 1, 1)
        _DistortionStrength ("Distortion Fraction of Half Width", Range(0, 0.6)) = 0.46
        _DistortionRadiusPixels ("Maximum Distortion (Pixels)", Range(0, 24)) = 18
        [PerRendererData] _GroundRefraction ("Ground Refraction", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "CanUseSpriteAtlas" = "True"
            "PreviewType" = "Plane"
        }


        Cull Off
        ZWrite Off
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex AssassinVert
            #pragma fragment AssassinStealthFrag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #pragma multi_compile _ PIXELSNAP_ON
            #include "UnitySprites.cginc"
            #include "EnemyHitColor.hlsl"

            sampler2D _CameraSortingLayerTexture;
            float _DistortionStrength;
            float _DistortionRadiusPixels;
            float _GroundRefraction;
            float4 _WarpMotion;
            float4 _WarpSpriteRect;
            float4 _ProtectedRect;
            float4 _HitSquash;

            struct assassin_v2f
            {
                float4 vertex : SV_POSITION;
                fixed4 color : COLOR;
                float2 texcoord : TEXCOORD0;
                float2 worldPosition : TEXCOORD1;
            };

            assassin_v2f AssassinVert(appdata_t IN)
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                float4 position = UnityFlipSprite(IN.vertex, _Flip);
                position.y += (position.y - _HitSquash.w) * _HitSquash.y;

                assassin_v2f OUT;
                OUT.vertex = UnityObjectToClipPos(position);
                #ifdef PIXELSNAP_ON
                OUT.vertex = UnityPixelSnap(OUT.vertex);
                #endif
                OUT.color = IN.color * _Color * _RendererColor;
                OUT.texcoord = IN.texcoord;
                OUT.worldPosition = mul(unity_ObjectToWorld, position).xy;

                return OUT;
            }

            fixed _StealthAmount;
            half _HitFlash;
            half _CryoHit;
            half4 _CryoShadowTint;
            half4 _CryoHighlightTint;
            half _CryoTintStrength;
            float _CryoFrostProgress;
            float4 _CryoFrostUvTransform;
            fixed _StealthAlpha;
            fixed4 _StealthTint;

            bool IsProtected(float2 position, float2 padding)
            {
                return _ProtectedRect.x <= _ProtectedRect.z &&
                    all(position >= _ProtectedRect.xy - padding) &&
                    all(position <= _ProtectedRect.zw + padding);
            }

            fixed4 RefractGround(assassin_v2f input, half coverage, half strength)
            {
                float2 local = (input.worldPosition - _WarpSpriteRect.xy) / max(_WarpSpriteRect.zw, 0.001);
                float lens = saturate(1.0 - dot(local, local));
                float reach = _WarpSpriteRect.z * clamp(_DistortionStrength, 0.0, 0.6);
                float2 worldOffset = -_WarpMotion.xy * (reach * lens * _WarpMotion.z * strength);

                float2 pixelX = ddx(input.worldPosition);
                float2 pixelY = ddy(input.worldPosition);
                float determinant = pixelX.x * pixelY.y - pixelX.y * pixelY.x;
                if (abs(determinant) < 1e-10) return 0;

                float2 offset = float2(worldOffset.x * pixelY.y - worldOffset.y * pixelY.x,
                    pixelX.x * worldOffset.y - pixelX.y * worldOffset.x) / determinant;
                offset *= min(1.0, _DistortionRadiusPixels / max(length(offset), 0.001));
                float2 screenUv = input.vertex.xy / _ScreenParams.xy;
                float2 sampleUv = saturate(screenUv + offset / _ScreenParams.xy);
                offset = (sampleUv - screenUv) * _ScreenParams.xy;
                float2 source = input.worldPosition + pixelX * offset.x + pixelY * offset.y;
                float2 padding = abs(pixelX) + abs(pixelY);
                if (IsProtected(input.worldPosition, padding) || IsProtected(source, padding)) return 0;

                half alpha = coverage * smoothstep(0.0, 0.18, lens) * strength;
                return fixed4(tex2D(_CameraSortingLayerTexture, sampleUv).rgb * alpha, alpha);
            }

            fixed4 AssassinStealthFrag(assassin_v2f IN) : SV_Target
            {
                fixed4 sprite = SampleSpriteTexture(IN.texcoord);
                fixed4 spriteColor = sprite * IN.color;

                // The hit visual sends the remaining time fraction squared.
                half progress = 1.0h - sqrt(saturate(_HitFlash));
                half reveal = max(_CryoHit, 1.0h - smoothstep(0.30h, 1.0h, progress));
                half stealth = smoothstep(0.0h, 1.0h, _StealthAmount) * (1.0h - 0.90h * reveal);
                if (_GroundRefraction > 0.5) return RefractGround(IN, spriteColor.a, stealth);

                half glint = 1.0h - smoothstep(0.10h, 0.32h, progress);
                half luminance = dot(spriteColor.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                half highlights = smoothstep(0.02h, 0.15h, luminance);
                spriteColor.rgb = lerp(spriteColor.rgb, half3(0.65h, 0.88h, 1.0h), 0.65h * glint * highlights);
                spriteColor.rgb = ApplyEnemyCryoTint(spriteColor.rgb, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength);
                spriteColor.rgb = ApplyEnemyCryoFrost(spriteColor.rgb, IN.texcoord, _CryoHit, _CryoFrostProgress, _CryoFrostUvTransform);

                half edge = saturate(fwidth(sprite.a)) * stealth;
                half opacity = lerp(1.0h, _StealthAlpha, stealth);
                spriteColor.rgb = lerp(spriteColor.rgb, _StealthTint.rgb, edge * 0.35h);
                spriteColor.a *= max(opacity, edge * 0.13h);
                spriteColor.rgb *= spriteColor.a;
                return spriteColor;
            }
            ENDCG
        }
    }
}
