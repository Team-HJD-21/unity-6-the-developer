#ifndef THEDEVELOPER_ENEMY_HIT_COLOR_INCLUDED
#define THEDEVELOPER_ENEMY_HIT_COLOR_INCLUDED

// 발끝의 색과 최대 혼합량은 공통 서리와 보스의 발목 경계에서 함께 사용합니다.
#define ENEMY_FROST_COLOR half3(0.58h, 0.88h, 1.0h)
#define ENEMY_FROST_RIM_STRENGTH 0.35h

half3 ApplyEnemyCryoTint(
    half3 color,
    half amount,
    half3 shadowTint,
    half3 highlightTint,
    half tintStrength)
{
    half luminance = dot(color, half3(0.2126h, 0.7152h, 0.0722h));
    half3 tint = lerp(shadowTint, highlightTint, smoothstep(0.0h, 0.75h, luminance));
    return lerp(color, tint, saturate(amount) * saturate(tintStrength));
}

half3 ApplyEnemyCryoFrost(half3 color, float2 uv, half cryoAmount, float sweepProgress, float4 uvTransform)
{
    if (cryoAmount <= 0.0h || uvTransform.w == 0.0)
        return color;

    float2 spriteUv = saturate((uv - uvTransform.xy) * uvTransform.zw);
    // Offset the rim in small steps to match the pixel art.
    float column = min(floor(spriteUv.x * 12.0), 11.0);
    float rimHeight = 0.14 + 0.08 * step(0.5, frac(column * 0.618));
    half rim = 1.0h - smoothstep(rimHeight - 0.05, rimHeight, spriteUv.y);
    float front = lerp(-0.20, 1.20, sweepProgress) + (spriteUv.x - 0.5) * 0.10;
    float distanceToFront = abs(spriteUv.y - front);
    half sweep = 1.0h - smoothstep(0.035, 0.13, distanceToFront);
    half glint = step(0.72, frac(column * 0.618)) *
        (1.0h - smoothstep(0.012, 0.045, distanceToFront));
    half strength = saturate(rim * ENEMY_FROST_RIM_STRENGTH + sweep * 0.46h + glint * 0.26h);
    return lerp(color, ENEMY_FROST_COLOR, strength * cryoAmount);
}

#endif
