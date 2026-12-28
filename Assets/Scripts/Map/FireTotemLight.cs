using UnityEngine;
using UnityEngine.Rendering.Universal;

[DisallowMultipleComponent]
[RequireComponent(typeof(Light2D))]
public sealed class FireTotemLight : MonoBehaviour
{
    private Light2D flameLight;
    private Color baseColor;
    private float baseIntensity;
    private float baseRadius;
    private float phase;

    private void OnEnable()
    {
        flameLight = GetComponent<Light2D>();
        baseColor = flameLight.color;
        baseIntensity = flameLight.intensity;
        baseRadius = flameLight.pointLightOuterRadius;
        var totem = transform.parent;
        Vector2 origin = totem ? totem.position : transform.position;
        phase = Mathf.Repeat(Vector2.Dot(origin, new Vector2(17.31f, 11.73f)), 100f);
    }

    private void LateUpdate()
    {
        if (!flameLight) return;
        float sway = Mathf.PerlinNoise(phase, Time.time * 2.7f);
        float flutter = Mathf.PerlinNoise(phase + 23f, Time.time * 9f);
        float burn = .72f * sway + .28f * flutter;
        flameLight.intensity = baseIntensity * Mathf.Lerp(.65f, 1.35f, burn);
        flameLight.pointLightOuterRadius = Mathf.Max(flameLight.pointLightInnerRadius,
            baseRadius * Mathf.Lerp(4.2f / 4.85f, 5.5f / 4.85f, sway));
        flameLight.color = new Color(baseColor.r, baseColor.g * Mathf.Lerp(.24f / .43f, .62f / .43f, burn),
            baseColor.b * Mathf.Lerp(.07f / .135f, .20f / .135f, burn), baseColor.a);
    }

    private void OnDisable()
    {
        if (!flameLight) return;
        flameLight.intensity = baseIntensity;
        flameLight.pointLightOuterRadius = baseRadius;
        flameLight.color = baseColor;
    }
}
