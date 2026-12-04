#ifndef FIELD_TURRET_HEAT_SPREAD_INCLUDED
#define FIELD_TURRET_HEAT_SPREAD_INCLUDED

half HeatSourceAlpha(float2 uv, float4 rect, float2 texel)
{
    float2 inside = step(rect.xy, uv) * step(uv, rect.zw);
    float2 inset = texel * 0.5;
    return SAMPLE_HEAT_SPRITE(clamp(uv, rect.xy + inset, rect.zw - inset)).a * inside.x * inside.y;
}

half HeatEdgeCoverage(float2 uv, float4 rect, float2 texel, float pixels)
{
    float2 x = float2(texel.x * pixels, 0.0);
    float2 y = float2(0.0, texel.y * pixels);
    half horizontal = min(HeatSourceAlpha(uv - x, rect, texel), HeatSourceAlpha(uv + x, rect, texel));
    half vertical = min(HeatSourceAlpha(uv - y, rect, texel), HeatSourceAlpha(uv + y, rect, texel));
    return 1.0 - min(horizontal, vertical);
}

half HeatSpreadOpacity(float2 uv, float4 rect, float2 texel, half heat)
{
    half coverage = HeatEdgeCoverage(uv, rect, texel, 1.0) * smoothstep(0.0, 0.24, heat);
    if (heat > 0.12)
        coverage = max(coverage, HeatEdgeCoverage(uv, rect, texel, 3.0) * (0.90 * smoothstep(0.12, 0.54, heat)));
    if (heat > 0.35)
        coverage = max(coverage, HeatEdgeCoverage(uv, rect, texel, 6.0) * (0.80 * smoothstep(0.35, 0.82, heat)));
    coverage = max(coverage, 0.64 * smoothstep(0.64, 1.0, heat));
    return coverage * lerp(0.54, 0.90, heat);
}

half3 HeatSpreadColor(half3 sprite, half heat)
{
    half detail = lerp(0.64, 1.0, dot(sprite, half3(0.299, 0.587, 0.114)));
    return detail * lerp(half3(0.62, 0.025, 0.018), half3(1.0, 0.22, 0.064), smoothstep(0.08, 1.0, heat));
}

#endif
