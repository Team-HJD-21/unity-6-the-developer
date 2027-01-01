using System.Collections.Generic;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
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
    [SerializeField] private Sprite extinguishedSprite;
    private Animator totemAnimator;
    private SpriteRenderer totemRenderer;
    private bool extinguished;

    private sealed class TotemGroup
    {
        public RegionSceneBinding Binding;
        public RegionGridSnapshot Snapshot;
        public FireTotemLight[] Lights;

        public void Refresh(RegionGridSnapshot next)
        {
            if (next == null || ReferenceEquals(Snapshot, next)) return;
            var policy = new RegionSpawnPolicy(next);
            foreach (var light in Lights)
            {
                if (!light) continue;
                int blocked = 0;
                foreach (var point in light.points)
                {
                    if (!point) continue;
                    var pos = point.Position;
                    var reason = policy.GetExclusionReason(new BattlefieldPoint(pos.x, pos.y), point.SpawnRadius);
                    if (reason is "CapturedRegion" or "CapturedBoundary") blocked++;
                }

                light.target = light.points.Count == 0 ? 1f : 1f - (float)blocked / light.points.Count;
                if (Snapshot == null)
                {
                    light.strength = light.target; // 저장 복원 시 소등 연출은 생략한다.
                    light.SetExtinguished(light.target <= 0f);
                }
                else if (light.target > 0f) light.SetExtinguished(false);
            }
            Snapshot = next;
        }
    }

    private readonly List<SpawnPoint> points = new();
    private TotemGroup group;
    private float target = 1f;
    private float strength = 1f;
    private Sprite smokePixel;
    private SpriteRenderer[] smoke;
    private float smokeAge;
    private Transform Totem => transform.parent ? transform.parent : transform;

    private void Start()
    {
        if (group != null) return;
        var roots = gameObject.scene.GetRootGameObjects();
        var lights = new List<FireTotemLight>();
        var spawns = new List<SpawnPoint>();
        RegionSceneBinding binding = null;
        foreach (var root in roots)
        {
            lights.AddRange(root.GetComponentsInChildren<FireTotemLight>());
            spawns.AddRange(root.GetComponentsInChildren<SpawnPoint>());
            if (!binding) binding = root.GetComponentInChildren<RegionSceneBinding>();
        }

        if (!binding || lights.Count == 0) return;
        var shared = new TotemGroup { Binding = binding, Lights = lights.ToArray() };
        foreach (var light in lights)
        {
            light.group = shared;
            light.points.Clear();
        }

        // 고정 배치이므로 씬 시작 때 한 번만 XY 거리로 배정한다.
        foreach (var point in spawns)
        {
            var nearest = lights[0];
            float best = float.PositiveInfinity;
            foreach (var light in lights)
            {
                float distance = ((Vector2)(light.Totem.position - point.Position)).sqrMagnitude;
                if (distance >= best) continue;
                nearest = light;
                best = distance;
            }
            nearest.points.Add(point);
        }
    }

    private void SetExtinguished(bool value)
    {
        if (extinguished == value) return;
        extinguished = value;
        if (value)
        {
            if (totemAnimator) totemAnimator.enabled = false;
            if (totemRenderer && extinguishedSprite) totemRenderer.sprite = extinguishedSprite;
            return;
        }

        if (!totemAnimator) return;
        totemAnimator.enabled = true;
        if (!totemAnimator.isActiveAndEnabled) return; // 씬 종료 중인 부모에서는 Animator를 평가하지 않습니다.
        totemAnimator.Rebind();
        totemAnimator.Update(0f);
    }

    private void Puff()
    {
        if (smoke == null)
        {
            var body = Totem.GetComponent<SpriteRenderer>();
            if (!body) return;
            var white = Texture2D.whiteTexture;
            smokePixel = Sprite.Create(white, new Rect(0, 0, white.width, white.height),
                Vector2.one * .5f, white.width, 0, SpriteMeshType.FullRect);
            smoke = new SpriteRenderer[8];
            for (int i = 0; i < smoke.Length; i++)
            {
                var puff = new GameObject("Ember Smoke").AddComponent<SpriteRenderer>();
                puff.transform.SetParent(transform, false);
                puff.sprite = smokePixel;
                puff.sortingLayerID = body.sortingLayerID;
                puff.sortingOrder = body.sortingOrder + 1;
                smoke[i] = puff;
            }
        }
        smokeAge = 0;
    }

    private void AnimateSmoke()
    {
        if (smoke == null || smokeAge >= 1.5f) return;
        smokeAge += Time.deltaTime;
        for (int i = 0; i < smoke.Length; i++)
        {
            float t = smokeAge - i * .06f;
            var puff = smoke[i];
            puff.enabled = target == 0 && t >= 0 && t < 1;
            if (!puff.enabled) continue;
            puff.transform.localPosition = new Vector3(.22f * Mathf.Sin(i * 4f + t * 3f) + t * .25f, t * 1.35f, 0);
            puff.transform.localScale = Vector3.one * (.13f + t * .24f);
            puff.color = new Color(.32f, .31f, .34f, .6f * (1f - t));
        }
    }

    private void OnDestroy()
    {
        if (smokePixel) Destroy(smokePixel);
    }

    private void OnEnable()
    {
        flameLight = GetComponent<Light2D>();
        baseColor = flameLight.color;
        baseIntensity = flameLight.intensity;
        baseRadius = flameLight.pointLightOuterRadius;
        var totem = Totem;
        totemAnimator = totem.GetComponent<Animator>();
        totemRenderer = totem.GetComponent<SpriteRenderer>();
        SetExtinguished(strength <= 0f && target <= 0f); // 같은 점유 상태에서 다시 활성화해도 꺼진 불은 유지합니다.
        Vector2 origin = totem.position;
        phase = Mathf.Repeat(Vector2.Dot(origin, new Vector2(17.31f, 11.73f)), 100f);
    }

    private void LateUpdate()
    {
        if (!flameLight) return;
        if (group != null && group.Binding) group.Refresh(group.Binding.Source?.Snapshot);
        float previous = strength;
        strength = Mathf.MoveTowards(strength, target, Time.deltaTime * 1.6f);
        if (previous > 0 && strength == 0)
        {
            SetExtinguished(true);
            Puff();
        }
        AnimateSmoke();
        float sway = Mathf.PerlinNoise(phase, Time.time * 2.7f);
        float flutter = Mathf.PerlinNoise(phase + 23f, Time.time * 9f);
        float burn = .72f * sway + .28f * flutter;
        flameLight.intensity = strength * baseIntensity * Mathf.Lerp(.65f, 1.35f, burn);
        flameLight.pointLightOuterRadius = Mathf.Max(flameLight.pointLightInnerRadius,
            baseRadius * Mathf.Lerp(4.2f / 4.85f, 5.5f / 4.85f, sway));
        flameLight.color = new Color(baseColor.r, baseColor.g * Mathf.Lerp(.24f / .43f, .62f / .43f, burn),
            baseColor.b * Mathf.Lerp(.07f / .135f, .20f / .135f, burn), baseColor.a);
    }

    private void OnDisable()
    {
        if (extinguished) SetExtinguished(false);
        if (!flameLight) return;
        if (smoke != null) foreach (var puff in smoke) if (puff) puff.enabled = false;
        flameLight.intensity = baseIntensity;
        flameLight.pointLightOuterRadius = baseRadius;
        flameLight.color = baseColor;
    }
}
