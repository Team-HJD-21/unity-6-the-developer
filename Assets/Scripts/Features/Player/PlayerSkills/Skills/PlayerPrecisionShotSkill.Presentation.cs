// PixelFX 스프라이트 시트로 정밀 저격의 총구와 조준점 효과를 재생합니다.
using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Tilemaps;

public sealed partial class PlayerPrecisionShotSkill
{
    private const string EffectResourcePath = "PrecisionShotFx/";
    private const float MuzzleFlashSeconds = .10f;
    private const float ImpactSeconds = .36f;

    private readonly ImpactBurst[] _impactBursts = new ImpactBurst[ShotLimit];
    private Sprite[] _muzzleFrames, _impactFrames, _finisherFrames;
    private SpriteRenderer _muzzleFlash;
    private Material _impactMaterial;
    private Vector3 _flashOrigin;
    private Quaternion _flashRotation;
    private Tilemap _ground;
    private double _lastShotAt;
    private int _nextImpact;
    private int? _shotScene;

    private sealed class ImpactBurst
    {
        public SpriteRenderer Renderer;
        public Sprite[] Frames;
        public Vector3 Position;
        public Quaternion Rotation;
        public double StartedAt;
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

        _muzzleFrames ??= LoadEffectFrames("Muzzle");
        if (_muzzleFrames.Length == 0 && _muzzleFlashSprite == null) return;

        if (_muzzleFlash == null) _muzzleFlash = CreateEffectSprite("Precision muzzle flash", 108);
        _flashOrigin = new Vector3(origin.x, origin.y, transform.position.z);
        _flashRotation = ShotRotation(direction);
        float scale = finalRound ? 1.24f : 1f;
        _muzzleFlash.transform.localScale = new Vector3(scale, scale, 1f);
        UpdateMuzzle(0f);
    }

    private void UpdateMuzzle(float elapsed)
    {
        _muzzleFlash.enabled = elapsed < MuzzleFlashSeconds;
        if (!_muzzleFlash.enabled) return;

        _muzzleFlash.transform.SetPositionAndRotation(_flashOrigin, _flashRotation);
        _muzzleFlash.sprite = _muzzleFrames.Length > 0
            ? GetEffectFrame(_muzzleFrames, elapsed, MuzzleFlashSeconds)
            : _muzzleFlashSprite;
    }

    private void ShowImpactBurst(Vector2 point, Vector2 direction, bool finalRound)
    {
        Sprite[] frames = finalRound ? (_finisherFrames ??= LoadEffectFrames("Finisher"))
            : (_impactFrames ??= LoadEffectFrames("Ground"));
        if (frames.Length == 0) return;

        int slot = _nextImpact;
        _nextImpact = (slot + 1) % _impactBursts.Length;
        var burst = _impactBursts[slot] ??= new ImpactBurst
        {
            Renderer = CreateEffectSprite("Precision hit spark", 103)
        };
        burst.Frames = frames;
        burst.Position = new Vector3(point.x, point.y, transform.position.z);
        burst.StartedAt = _lastShotAt;
        burst.Rotation = ShotRotation(direction);
        UpdateImpactBurst(burst, 0f);
    }

    private static Quaternion ShotRotation(Vector2 direction) =>
        Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);

    private static void UpdateImpactBurst(ImpactBurst burst, float elapsed)
    {
        burst.Renderer.enabled = elapsed < ImpactSeconds;
        if (!burst.Renderer.enabled) return;

        // 발사한 순간의 조준점에 고정해 적이나 플레이어의 이동을 따라가지 않습니다.
        burst.Renderer.transform.SetPositionAndRotation(burst.Position, burst.Rotation);
        burst.Renderer.sprite = GetEffectFrame(burst.Frames, elapsed, ImpactSeconds);
    }

    private static Sprite[] LoadEffectFrames(string name)
    {
        var frames = Resources.LoadAll<Sprite>(EffectResourcePath + name);
        Array.Sort(frames, (first, second) => string.CompareOrdinal(first.name, second.name));
        return frames;
    }

    private static Sprite GetEffectFrame(Sprite[] frames, float elapsed, float duration)
    {
        int index = Mathf.Clamp((int)(elapsed / duration * frames.Length), 0, frames.Length - 1);
        return frames[index];
    }

    private SpriteRenderer CreateEffectSprite(string name, int order)
    {
        var visual = new GameObject(name);
        visual.transform.SetParent(transform, false);
        var sorting = visual.AddComponent<SortingGroup>();
        sorting.sortAtRoot = true;
        sorting.sortingLayerName = "Entities";
        sorting.sortingOrder = order;
        var renderer = visual.AddComponent<SpriteRenderer>();
        if (_impactMaterial == null && Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") is Shader shader)
            _impactMaterial = new Material(shader);
        if (_impactMaterial != null) renderer.sharedMaterial = _impactMaterial;
        return renderer;
    }

    private void UpdateShotEffects()
    {
        if (!_shotScene.HasValue) return;
        double now = Now;
        if (_shotScene != gameObject.scene.handle || now - _lastShotAt >= ImpactSeconds)
        {
            HideShotEffects();
            return;
        }
        if (_muzzleFlash != null) UpdateMuzzle((float)(now - _lastShotAt));
        foreach (var burst in _impactBursts)
            if (burst != null && burst.Renderer.enabled) UpdateImpactBurst(burst, (float)(now - burst.StartedAt));
    }

    private void HideShotEffects()
    {
        _shotScene = null;
        if (_muzzleFlash != null) _muzzleFlash.enabled = false;
        foreach (var burst in _impactBursts)
            if (burst != null) burst.Renderer.enabled = false;
    }

    private void OnDestroy()
    {
        if (_impactMaterial != null) Destroy(_impactMaterial);
    }
}
