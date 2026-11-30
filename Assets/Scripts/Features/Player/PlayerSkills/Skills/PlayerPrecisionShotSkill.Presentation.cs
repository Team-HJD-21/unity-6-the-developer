// 정밀 저격의 총구 섬광과 명중 파편을 만들고 재사용합니다.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;

public sealed partial class PlayerPrecisionShotSkill
{
    private const float MuzzleFlashSeconds = .10f;
    private const float MuzzleSparkSeconds = .17f;
    private const float ImpactSeconds = .36f;
    private const float FinalImpactSeconds = .46f;
    private const int ImpactCapacity = 12;
    private const int ShardCount = 12;
    private static readonly Color CyanSpark = new(.34f, .87f, 1f);
    private static readonly Color AmberSpark = new(1f, .66f, .18f);
    private static readonly Color DebrisSpark = new(1f, .80f, .49f);

    private readonly ImpactBurst[] _impactBursts = new ImpactBurst[ImpactCapacity];
    private readonly SpriteRenderer[] _muzzleSparks = new SpriteRenderer[5];
    private SpriteRenderer _muzzleFlash, _muzzleCore;
    private Sprite _sparkSprite, _streakSprite;
    private Texture2D _sparkTexture, _streakTexture;
    private Material _impactMaterial;
    private Vector3 _flashOrigin;
    private Quaternion _flashRotation;
    private float _muzzleLength;
    private Tilemap _ground;
    private double _lastShotAt;
    private int _nextImpact;
    private int? _shotScene;

    private sealed class ImpactBurst
    {
        public SpriteRenderer Core;
        public readonly SpriteRenderer[] Shards = new SpriteRenderer[ShardCount];
        public Transform Anchor;
        public Vector3 Position, LocalPoint;
        public double StartedAt;
        public float Heading;
        public Color Tint;
        public bool FinalRound;
        public bool Active;
    }

    private bool HasGroundAt(Vector2 point)
    {
        var scene = gameObject.scene;
        if (_ground == null || !_ground.isActiveAndEnabled || _ground.gameObject.scene != scene)
            _ground = PlayerTurretPlacementRules.FindGround(scene);
        if (_ground == null) return false;
        return _ground.HasTile(_ground.WorldToCell(new Vector3(point.x, point.y, _ground.transform.position.z)));
    }

    private void BeginShotEffects(Vector2 origin, Vector2 direction, bool finalRound)
    {
        int scene = gameObject.scene.handle;
        if (_shotScene.HasValue && _shotScene != scene) HideShotEffects();
        _shotScene = scene;
        _lastShotAt = Now;
        if (_muzzleFlashSprite == null) return;

        EnsureSparkArt();
        if (_muzzleFlash == null)
        {
            _muzzleFlash = CreateEffectSprite("Precision muzzle flash", _muzzleFlashSprite, 108);
            _muzzleCore = CreateEffectSprite("Precision muzzle core", _sparkSprite, 109);
            for (int i = 0; i < _muzzleSparks.Length; i++)
                _muzzleSparks[i] = CreateEffectSprite("Precision muzzle spark", _streakSprite, 107);
        }
        _flashOrigin = new Vector3(origin.x, origin.y, transform.position.z);
        _flashRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
        _muzzleLength = finalRound ? 1.26f : 1f;
        UpdateMuzzle(0f);
    }

    private void UpdateMuzzle(float elapsed)
    {
        float flash = Mathf.Clamp01(elapsed / MuzzleFlashSeconds);
        Vector3 forward = _flashRotation * Vector3.right;
        _muzzleFlash.enabled = flash < 1f;
        _muzzleCore.enabled = flash < 1f;
        if (_muzzleFlash.enabled)
        {
            float length = _muzzleLength * Mathf.Lerp(1f, 1.32f, flash);
            _muzzleFlash.transform.SetPositionAndRotation(_flashOrigin, _flashRotation);
            _muzzleFlash.transform.localScale = new Vector3(4.3f * length, 3.15f * (1f - .55f * flash), 1f);
            _muzzleFlash.color = WithAlpha(Color.Lerp(new Color(1f, .82f, .43f), AmberSpark, flash), 1f - flash * flash);
            _muzzleCore.transform.SetPositionAndRotation(_flashOrigin + forward * (.53f * length), _flashRotation);
            _muzzleCore.transform.localScale = new Vector3(2.25f * length, 1.18f * (1f - .6f * flash), 1f);
            _muzzleCore.color = WithAlpha(new Color(1f, .95f, .7f), 1f - flash);
        }

        float sparkAge = Mathf.Clamp01(elapsed / MuzzleSparkSeconds);
        for (int i = 0; i < _muzzleSparks.Length; i++)
        {
            var spark = _muzzleSparks[i];
            spark.enabled = sparkAge < 1f;
            if (!spark.enabled) continue;
            Quaternion rotation = _flashRotation * Quaternion.Euler(0f, 0f, (i - 2) * 17f);
            float distance = (.55f + sparkAge * (1.18f - .12f * Mathf.Abs(i - 2))) * _muzzleLength;
            spark.transform.SetPositionAndRotation(_flashOrigin + rotation * Vector3.right * distance, rotation);
            spark.transform.localScale = new Vector3(.62f * (1f - .68f * sparkAge), .26f, 1f);
            spark.color = WithAlpha(Color.Lerp(new Color(1f, .90f, .49f), AmberSpark, sparkAge), 1f - sparkAge);
        }
    }

    private void ShowImpactBurst(Vector2 point, Vector2 direction, Transform anchor, bool finalRound, bool terrain = false)
    {
        int slot = _nextImpact;
        _nextImpact = (slot + 1) % _impactBursts.Length;
        EnsureSparkArt();
        var burst = _impactBursts[slot] ??= new ImpactBurst
        {
            Core = CreateEffectSprite("Precision hit spark", _sparkSprite, 103)
        };
        if (burst.Active) HideImpactBurst(burst);
        burst.Anchor = anchor;
        burst.Position = new Vector3(point.x, point.y, transform.position.z);
        burst.LocalPoint = anchor != null ? anchor.InverseTransformPoint(burst.Position) : default;
        burst.StartedAt = _lastShotAt;
        burst.Heading = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + slot * 17f;
        burst.Tint = finalRound ? AmberSpark : terrain ? DebrisSpark : CyanSpark;
        burst.FinalRound = finalRound;
        burst.Active = true;
        UpdateImpactBurst(burst, 0f);
    }

    private void UpdateImpactBurst(ImpactBurst burst, float elapsed)
    {
        float duration = burst.FinalRound ? FinalImpactSeconds : ImpactSeconds;
        if (elapsed >= duration)
        {
            HideImpactBurst(burst);
            return;
        }
        if (burst.Anchor != null && burst.Anchor.gameObject.activeInHierarchy && burst.Anchor.gameObject.scene == gameObject.scene)
            burst.Position = burst.Anchor.TransformPoint(burst.LocalPoint);

        float progress = Mathf.Clamp01(elapsed / duration);
        float travel = 1f - (1f - progress) * (1f - progress);
        float flash = Mathf.Clamp01(elapsed / .145f);
        burst.Core.enabled = flash < 1f;
        if (burst.Core.enabled)
        {
            burst.Core.transform.SetPositionAndRotation(burst.Position, Quaternion.Euler(0f, 0f, burst.Heading + 20f));
            float coreSize = Mathf.Lerp(burst.FinalRound ? 3.3f : 2.5f, .8f, flash);
            burst.Core.transform.localScale = new Vector3(coreSize, coreSize, 1f);
            burst.Core.color = WithAlpha(Color.Lerp(Color.white, burst.Tint, flash * .7f), 1f - flash * flash);
        }

        int count = burst.FinalRound ? ShardCount : 8;
        for (int i = 0; i < count; i++)
        {
            var shard = burst.Shards[i] ??= CreateEffectSprite("Precision hit shard", _streakSprite, 102);
            float variation = (i % 3) / 2f;
            float angle = burst.Heading + i * (360f / count) + (variation - .5f) * 17f;
            Quaternion rotation = Quaternion.Euler(0f, 0f, angle);
            float reach = (burst.FinalRound ? 3.15f : 2.1f) * Mathf.Lerp(.62f, 1f, variation);
            Vector3 position = burst.Position + rotation * Vector3.right * (.48f + travel * reach);
            position.y -= progress * progress * .42f;
            shard.transform.SetPositionAndRotation(position, rotation);
            float length = (burst.FinalRound ? 1.55f : 1.16f) * Mathf.Lerp(.64f, 1f, variation) *
                (1f - .75f * progress);
            shard.transform.localScale = new Vector3(length, burst.FinalRound ? .38f : .30f, 1f);
            float alpha = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.26f, 1f, progress));
            shard.color = WithAlpha(Color.Lerp(Color.white, burst.Tint, .3f + .7f * progress), alpha);
            shard.enabled = true;
        }
    }

    private void EnsureSparkArt()
    {
        if (_sparkSprite != null) return;
        _sparkSprite = CreateSparkSprite(out _sparkTexture, streak: false);
        _streakSprite = CreateSparkSprite(out _streakTexture, streak: true);
    }

    private static Sprite CreateSparkSprite(out Texture2D texture, bool streak)
    {
        const int size = 21;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var point = new Vector2(2f * (x + .5f) / size - 1f, 2f * (y + .5f) / size - 1f);
            float ax = Mathf.Abs(point.x), ay = Mathf.Abs(point.y);
            float opacity = streak
                ? Mathf.Clamp01(1.9f - Mathf.Abs(point.x - .34f) * 1.30f - ay * (2f + ax * 1.6f))
                : Mathf.Clamp01(1.7f - Mathf.Min(ax + ay * 3f, ay + ax * 3f) * 1.7f);
            pixels[y * size + x] = new Color(1f, 1f, 1f, opacity);
        }
        texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, size, 0, SpriteMeshType.FullRect);
    }

    private SpriteRenderer CreateEffectSprite(string name, Sprite sprite, int order)
    {
        var visual = new GameObject(name);
        visual.transform.SetParent(transform, false);
        var sorting = visual.AddComponent<SortingGroup>();
        sorting.sortAtRoot = true;
        sorting.sortingLayerName = "Entities";
        sorting.sortingOrder = order;
        var renderer = visual.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        if (_impactMaterial == null && Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") is Shader shader)
            _impactMaterial = new Material(shader);
        if (_impactMaterial != null) renderer.sharedMaterial = _impactMaterial;
        return renderer;
    }

    private static Color WithAlpha(Color color, float alpha)
    {
        color.a = alpha;
        return color;
    }

    private void UpdateShotEffects()
    {
        if (!_shotScene.HasValue) return;
        double now = Now;
        if (_shotScene != gameObject.scene.handle || now - _lastShotAt >= FinalImpactSeconds)
        {
            HideShotEffects();
            return;
        }
        if (_muzzleFlash != null) UpdateMuzzle((float)(now - _lastShotAt));
        foreach (var burst in _impactBursts)
            if (burst != null && burst.Active) UpdateImpactBurst(burst, (float)(now - burst.StartedAt));
    }

    private static void HideImpactBurst(ImpactBurst burst)
    {
        burst.Active = false;
        burst.Anchor = null;
        if (burst.Core != null) burst.Core.enabled = false;
        foreach (var shard in burst.Shards)
            if (shard != null) shard.enabled = false;
    }

    private void HideShotEffects()
    {
        _shotScene = null;
        if (_muzzleFlash != null) _muzzleFlash.enabled = false;
        if (_muzzleCore != null) _muzzleCore.enabled = false;
        foreach (var spark in _muzzleSparks)
            if (spark != null) spark.enabled = false;
        foreach (var burst in _impactBursts)
            if (burst != null && burst.Active) HideImpactBurst(burst);
    }

    private void OnDestroy()
    {
        if (_sparkSprite != null) Destroy(_sparkSprite);
        if (_sparkTexture != null) Destroy(_sparkTexture);
        if (_streakSprite != null) Destroy(_streakSprite);
        if (_streakTexture != null) Destroy(_streakTexture);
        if (_impactMaterial != null) Destroy(_impactMaterial);
    }
}
