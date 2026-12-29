// StealthEnemyVisual이 매 프레임 전달하는 이동량과 접근 거리에 따라 지면을 굴절시키고 그림자를 그립니다.
// 달리는 자세에 맞춰 앞발과 어깨에 그림자를 모으고, 추적 대상에 처음 근접하면 원화의 눈을 호박색으로 밝힙니다.
// 공격 준비 중에는 그림자를 앞쪽에 모으고 눈빛을 붉게 바꿉니다. 타격 시에는 그늘을 걷어내고 본체를 드러냅니다.
// 타격 후에는 꼬리부터 머리까지 현재 탐지 상태로 되돌리며 눈빛은 마지막에 끕니다.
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
        _StealthAlpha ("Stealth Alpha", Range(0, 1)) = 0
        _DistortionStrength ("Distortion Fraction of Half Width", Range(0, 0.6)) = 0.46
        _DistortionRadiusPixels ("Maximum Distortion (Pixels)", Range(0, 24)) = 4
        [PerRendererData] _GroundRefraction ("Ground Refraction", Float) = 0
        [PerRendererData] [HideInInspector] _StalkVisual ("Stalk Visual", Vector) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _HuntVisual ("Hunt Visual", Vector) = (0,0,0,0)
        [PerRendererData] [HideInInspector] _AttackVisual ("Attack Visual", Vector) = (0,0,0,0)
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
            float4 _MainTex_TexelSize;
            half4 _StalkVisual;
            half4 _HuntVisual;
            half4 _AttackVisual;
            float _DistortionStrength;
            float _DistortionRadiusPixels;
            float _GroundRefraction;
            float4 _WarpMotion;
            float4 _WarpSpriteRect;
            float4 _ProtectedRect;
            float4 _HitSquash;
            half _HitFlash;
            half _CryoHit;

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
                // 도약 전에는 발 피벗 위쪽만 낮춥니다. 피격이나 빙결 중에는 반응 동작이 우선합니다.
                position.y -= max(position.y, 0.0) * _AttackVisual.z * (1.0h - saturate(_HitFlash + _CryoHit));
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
            half4 _CryoShadowTint;
            half4 _CryoHighlightTint;
            half _CryoTintStrength;
            float _CryoFrostProgress;
            float4 _CryoFrostUvTransform;
            fixed _StealthAlpha;

            bool IsProtected(float2 position, float2 padding)
            {
                return _ProtectedRect.x <= _ProtectedRect.z &&
                    all(position >= _ProtectedRect.xy - padding) &&
                    all(position <= _ProtectedRect.zw + padding);
            }

            // 주변 알파 차이로 현재 프레임에서 지면과 맞닿은 부분을 찾습니다.
            // 화면 축의 UV 변화량을 사용하므로 스프라이트의 좌우 반전도 그대로 반영됩니다.
            float2 SilhouetteNormal(float2 uv, float width)
            {
                float2 dx = ddx(uv) * width;
                float2 dy = ddy(uv) * width;
                return float2(
                    SampleSpriteTexture(uv - dx).a - SampleSpriteTexture(uv + dx).a,
                    SampleSpriteTexture(uv - dy).a - SampleSpriteTexture(uv + dy).a);
            }

            fixed4 RefractGround(assassin_v2f input, fixed4 sprite, half strength)
            {
                half coverage = sprite.a * input.color.a;
                float2 pixelX = ddx(input.worldPosition);
                float2 pixelY = ddy(input.worldPosition);
                float2 local = (input.worldPosition - _WarpSpriteRect.xy) / max(_WarpSpriteRect.zw, 0.001);
                float pixelsPerUnit = rcp(max(length(pixelX), 0.00001));
                float width = clamp(_WarpSpriteRect.z * pixelsPerUnit * 0.02, 1.0, 3.0);
                // 화면 미분을 먼저 구한 뒤 투명한 여백은 지면을 읽지 않고 건너뜁니다.
                float2 normal = SilhouetteNormal(input.texcoord, width);
                clip(coverage * strength - 0.001);
                // 윤곽을 따라 고정된 선이 생기지 않도록 가장자리에서 원래 지면으로 부드럽게 섞습니다.
                float edge = saturate(dot(normal, normal));
                float speed = _WarpMotion.z;
                // 감속 중에도 지면의 흐름이 읽히도록 낮은 속도에서 먼저 굴절을 되살립니다.
                float motion = speed * (2.0 - speed);

                // 나란히 달릴 때도 먹빛이 흩어지는 위치가 다르게 보이도록 개체별 위상을 더합니다.
                float drift = dot(_WarpSpriteRect.xy, float2(0.13, 0.31));
                float phase = _Time.y * 1.7 + sin(drift) * 0.55 + _HuntVisual.y * 6.283185;
                float2 wave = sin(local.yx * float2(17.0, 13.0) + float2(phase, -phase * 0.81)
                    + sin(local * 9.0 + phase * 0.63));
                float2 heading = float2(dot(_WarpMotion.xy, pixelX), dot(_WarpMotion.xy, pixelY)) * pixelsPerUnit;
                // 진행 방향의 앞쪽은 더 많이 밀고 뒤쪽은 풀어서 보폭에 따라 배경이 휘게 합니다.
                float along = dot(local, _WarpMotion.xy);
                float pressure = smoothstep(-0.55, 0.45, along);
                float2 bend = wave * 0.56 - heading * (speed * lerp(0.12, 0.62, pressure));

                // 정지 직후에는 지형 경계가 한 픽셀씩 튀지 않도록 변위를 줄이고 안쪽 명암만 남깁니다.
                // 이동 중에는 도트 경계를 보존하도록 정수 픽셀로 옮기고 시설 보호 폭을 넘지 않습니다.
                float reach = min(_DistortionRadiusPixels, _WarpSpriteRect.z * pixelsPerUnit * _DistortionStrength);
                float2 offset = round(bend / max(1.0, length(bend)) * reach * motion * strength);
                float2 screenUv = input.vertex.xy / _ScreenParams.xy;
                float2 sampleUv = saturate(screenUv + offset / _ScreenParams.xy);
                offset = (sampleUv - screenUv) * _ScreenParams.xy;
                float2 source = input.worldPosition + pixelX * offset.x + pixelY * offset.y;
                float2 padding = abs(pixelX) + abs(pixelY);
                if (IsProtected(input.worldPosition, padding) || IsProtected(source, padding)) return 0;

                // 원래 지면과 굴절된 지면을 비교합니다. 흙길처럼 경계가 뚜렷한 곳에서는 이중선을 막기 위해
                // 아래에서 굴절 비율을 줄이고, 잔디처럼 대비가 낮은 곳에서만 밝기 차이를 강조합니다.
                half3 ground = tex2D(_CameraSortingLayerTexture, sampleUv).rgb;
                half3 original = tex2D(_CameraSortingLayerTexture, screenUv).rgb;
                half3 weights = half3(0.2126h, 0.7152h, 0.0722h);
                half3 delta = ground - original;
                half contrast = smoothstep(0.025h, 0.14h, dot(abs(delta), weights));
                // 원화의 검은 외곽선은 제외하고 어깨와 다리의 명암을 그림자 속에 남깁니다.
                half fur = dot(sprite.rgb, weights);
                half interior = smoothstep(0.015h, 0.09h, fur);
                half highlight = smoothstep(0.095h, 0.235h, fur);
                half mask = coverage * strength * lerp(1.0h, 0.16h, edge);

                // 실제 진행 방향과 원화의 자세가 다를 수 있어 어깨와 앞발은 원화의 방향을 기준으로 찾습니다.
                // 착지할 때는 앞발 쪽에 먹빛이 모이고, 몸을 띄울 때는 뒤로 짧게 흩어집니다.
                half contact = _StalkVisual.z;
                float forward = dot(local, _StalkVisual.xy);
                float across = dot(local, float2(-_StalkVisual.y, _StalkVisual.x));
                float center = lerp(-0.09, 0.20, contact);
                float streak = sin(across * 42.0 + forward * 4.0 + wave.y * 1.6 + phase);
                half shoulder = 1.0h - smoothstep(0.04, 0.32, abs(forward - center + streak * 0.08));
                half paws = smoothstep(0.03, 0.24, -local.y) * smoothstep(-0.22, 0.06, forward);
                half stride = max(shoulder * (0.73h + 0.27h * streak), paws * contact);
                half approach = smoothstep(0.0h, 1.0h, _WarpMotion.w);
                half concealed = smoothstep(0.35h, 1.0h, strength);
                half movingShade = motion * lerp(0.22h, 0.44h, approach)
                    * lerp(0.66h, 1.0h, contact) * lerp(0.08h, 1.0h, stride);

                // 공격 직전에는 꼬리 쪽을 걷어내고 머리와 어깨를 드러냅니다.
                // 눈이 없는 뒷모습이나 제자리 공격에서도 덮칠 방향을 알 수 있게 합니다.
                half pounce = _AttackVisual.x * lerp(0.08h, 0.58h, smoothstep(-0.30, 0.20, forward));
                half shadow = mask * interior * lerp(1.0h, 0.68h, highlight) * (0.008h + max(movingShade, pounce));

                // 그늘이 지나간 반대편에서 지면 무늬가 먼저 움직이도록 굴절 영역을 따로 계산합니다.
                // 밝기 차이의 부호를 유지해 특정 색을 덧입히지 않고, 변위가 없으면 굴절도 끕니다.
                half ripple = 1.0h - smoothstep(0.08, 0.50, abs(along + center * 0.75 - wave.y * 0.12));
                half rippleVisibility = lerp(lerp(0.10h, 0.42h, approach), 1.0h, ripple);
                half detail = clamp(dot(delta, weights) * lerp(1.2h, 2.3h, approach), -0.05h, 0.05h);
                ground = saturate(ground + detail * (1.0h - contrast) * concealed);
                half refraction = mask * motion * rippleVisibility * lerp(0.86h, 0.20h, contrast);
                // 그림자가 차지한 만큼 굴절 비율을 줄여 사전 곱셈 알파의 합이 1을 넘지 않도록 합니다.
                refraction *= step(0.5, dot(offset, offset)) * (1.0h - shadow);
                return fixed4(ground * refraction, refraction + shadow);
            }

            // BlackWolf 원화에서 황색인 눈을 찾아 흰색 공격 이펙트와 회색 털을 제외합니다.
            // 공격 시트의 블록 압축을 켜면 옆모습에서 눈과 흰 타격 효과의 색이 섞여 눈빛이 중간에 끊깁니다.
            half EyeMask(half3 color)
            {
                return smoothstep(0.24h, 0.5h, color.r - color.b);
            }

            // 기본 배율에서도 접근과 공격, 재은신의 눈빛이 보이도록 주변 한 칸까지 비춥니다.
            half EyeFlash(float2 uv, half3 color)
            {
                float2 dx = float2(_MainTex_TexelSize.x, 0);
                float2 dy = float2(0, _MainTex_TexelSize.y);
                half adjacent = max(max(EyeMask(SampleSpriteTexture(uv + dx).rgb), EyeMask(SampleSpriteTexture(uv - dx).rgb)),
                    max(EyeMask(SampleSpriteTexture(uv + dy).rgb), EyeMask(SampleSpriteTexture(uv - dy).rgb)));
                half diagonal = max(max(EyeMask(SampleSpriteTexture(uv + dx + dy).rgb), EyeMask(SampleSpriteTexture(uv - dx + dy).rgb)),
                    max(EyeMask(SampleSpriteTexture(uv + dx - dy).rgb), EyeMask(SampleSpriteTexture(uv - dx - dy).rgb)));
                return max(EyeMask(color), max(adjacent * 0.78h, diagonal * 0.42h));
            }

            // 타격 직후에는 본체와 지면에서 같은 위치에 은신을 복구합니다.
            // 자세 방향으로 진행하면서 원화에 고정된 작은 조각으로 나눠 직선 경계나 시간에 따른 떨림을 줄입니다.
            half AttackReveal(float2 worldPosition)
            {
                float recovery = _AttackVisual.w;
                if (recovery <= 0.0 || dot(_StalkVisual.xy, _StalkVisual.xy) < 0.5)
                    return _AttackVisual.y;

                float2 local = (worldPosition - _WarpSpriteRect.xy) / max(_WarpSpriteRect.zw, 0.001);
                float forward = dot(local, _StalkVisual.xy);
                float across = dot(local, float2(-_StalkVisual.y, _StalkVisual.x));
                // 정면 원화에서는 앞발이 코보다 아래로 나옵니다. 양옆의 발을 먼저 지워 얼굴만 남깁니다.
                if (_StalkVisual.y < -0.5)
                    forward = min(forward, 0.12) - abs(across) * 1.4;

                float2 cell = floor(local * 48.0);
                float noise = frac(52.982 * frac(dot(cell, float2(0.06711, 0.00584)) + _HuntVisual.y));
                float streak = sin(across * 24.0 + forward * 5.0 + _HuntVisual.y * 6.283185);
                forward += (noise - 0.5) * 0.11 + streak * 0.07;
                // 넓게 번지며 사라지도록 머리까지 조금씩 옅어지게 하고 마지막에는 눈빛만 남깁니다.
                float extent = lerp(1.06, 0.76, abs(_StalkVisual.y));
                float edge = lerp(-extent, extent, saturate(recovery / 0.84));
                float opacity = (1.0 - smoothstep(0.10, 0.84, recovery) * 0.64) * (1.0 - smoothstep(0.68, 0.84, recovery));
                return smoothstep(edge - 0.36, edge + 0.36, forward) * opacity;
            }

            fixed4 AssassinStealthFrag(assassin_v2f IN) : SV_Target
            {
                fixed4 sprite = SampleSpriteTexture(IN.texcoord);
                fixed4 spriteColor = sprite * IN.color;

                // 피격 효과는 남은 시간 비율의 제곱을 보내므로 제곱근으로 진행률을 복원합니다.
                half progress = 1.0h - sqrt(saturate(_HitFlash));
                half reveal = max(_CryoHit, 1.0h - smoothstep(0.30h, 1.0h, progress));
                // BlackWolf의 은신 강도가 0.95이면 지면 연출만 남기고 탐지값 0.7에서는 본체를 약 68% 표시합니다.
                half stealth = smoothstep(0.55h, 0.95h, _StealthAmount) * (1.0h - 0.90h * reveal) * (1.0h - AttackReveal(IN.worldPosition));
                if (_GroundRefraction > 0.5) return RefractGround(IN, sprite, stealth);

                half glint = 1.0h - smoothstep(0.10h, 0.32h, progress);
                half luminance = dot(spriteColor.rgb, half3(0.2126h, 0.7152h, 0.0722h));
                half highlights = smoothstep(0.02h, 0.15h, luminance);
                spriteColor.rgb = lerp(spriteColor.rgb, half3(1.0h, 0.76h, 0.63h), 0.65h * glint * highlights);
                spriteColor.rgb = ApplyEnemyCryoTint(spriteColor.rgb, _CryoHit,
                    _CryoShadowTint.rgb, _CryoHighlightTint.rgb, _CryoTintStrength);
                spriteColor.rgb = ApplyEnemyCryoFrost(spriteColor.rgb, IN.texcoord, _CryoHit, _CryoFrostProgress, _CryoFrostUvTransform);

                half eye = 0;
                // 포착 순간만 선명하게 밝히고 반복되는 착지에는 희미한 반사광만 남깁니다.
                // 재은신 중에는 머리가 사라지는 만큼 눈빛을 남겼다가 공격 동작이 끝나기 전에 끕니다.
                half lingering = smoothstep(0.24h, 0.56h, _AttackVisual.w) * (1.0h - smoothstep(0.79h, 1.0h, _AttackVisual.w));
                half amberStrength = max(max(_StalkVisual.w * 0.12h, _HuntVisual.x), lingering * 0.76h);
                UNITY_BRANCH
                if ((_AttackVisual.x > 0.0h || amberStrength > 0.0h) && sprite.a > 0.0h)
                {
                    // 피격이나 빙결로 본체가 드러날 때는 해당 효과를 가리지 않도록 호박색 눈빛을 줄입니다.
                    // 이동 시트 압축으로 옅어진 눈만 보정하고 공격 시트의 붉은 눈은 기존 밝기를 유지합니다.
                    half eyeMask = EyeFlash(IN.texcoord, sprite.rgb);
                    // 개체별 차이는 호박색에만 적용해 붉은 공격 예고는 같은 시점과 밝기로 유지합니다.
                    half amber = saturate(eyeMask * 1.65h) * amberStrength * stealth * lerp(0.84h, 1.0h, _HuntVisual.y);
                    eye = max(amber, eyeMask * _AttackVisual.x);
                    half3 eyeColor = _AttackVisual.x > 0.0h ? half3(1.0h, 0.025h, 0.008h) : half3(1.0h, 0.56h, 0.10h);
                    spriteColor.rgb = lerp(spriteColor.rgb, eyeColor, saturate(eye * 1.6h));
                }
                spriteColor.a *= max(eye, lerp(1.0h, _StealthAlpha, stealth));
                spriteColor.rgb *= spriteColor.a;
                return spriteColor;
            }
            ENDCG
        }
    }
}
