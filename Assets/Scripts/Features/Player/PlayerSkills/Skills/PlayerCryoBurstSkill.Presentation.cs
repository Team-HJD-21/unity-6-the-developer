using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>충전 동안 바닥을 얼리고, 방출 때 얼어붙은 구역에서 결정이 솟도록 표시합니다.</summary>
public sealed partial class PlayerCryoBurstSkill
{
    private const float BurstVisualSeconds = .94f;
    private const float GatherCycleSeconds = .7f;
    // CryoGroundSpread 시트의 각 프레임은 192px이며 88px가 최대 결빙 반경입니다.
    private const float GroundRadiusRatio = 88f / 96f;
    private static readonly Color IceColor = new(.31f, .85f, 1f, .9f);
    private static readonly Vector2[] CrystalOffsets =
    {
        new(-.45f, .17f), new(.28f, .48f), new(.68f, .04f), new(.44f, -.55f), new(-.37f, -.63f)
    };
    private static Sprite[] _frames, _gatherFrames, _groundFrames;
    private readonly SpriteRenderer[] _outerCrystals = new SpriteRenderer[CrystalOffsets.Length];
    private Material _lineMaterial, _groundMaterial;
    private LineRenderer _stream, _streamCore;
    private SpriteRenderer _burst, _gather, _groundIce;
    private Vector3 _burstCenter;
    private float _burstRadius;
    private double _burstAt;
    private bool _burstVisible;
    private int _outerCrystalCount;

    internal static Sprite Icon => BurstFrames.Length > 5 ? BurstFrames[5] : null;
    private static Sprite[] BurstFrames => _frames ??= ReadFrames("CryoBurst");

    private static Sprite[] ReadFrames(string path)
    {
        var frames = Resources.LoadAll<Sprite>(path);
        Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
        return frames;
    }

    private void LateUpdate()
    {
        if (IsCharging) DrawCharge();
        if (!_burstVisible) return;
        float t = (float)(Now - _burstAt) / BurstVisualSeconds;
        if (t >= 1f || _castScene != gameObject.scene.handle) { HideBurstVisual(); return; }

        DrawGroundIce(_burstCenter, _burstRadius, Mathf.Lerp(1f, .83f, Mathf.Clamp01(t / .16f)) *
            (1f - Mathf.SmoothStep(0f, 1f, (t - .34f) / .66f)));
        if (BurstFrames.Length == 0) return;
        DrawCrystal(_burst, _burstCenter, t / .86f);
        for (int i = 0; i < _outerCrystalCount; i++)
        {
            var crystal = _outerCrystals[i];
            if (crystal == null) continue;
            float start = .055f + .036f * i;
            DrawCrystal(crystal, _burstCenter + (Vector3)CrystalOffsets[i] * _burstRadius, (t - start) / .69f);
        }
    }

    private void StartBurstVisual(Vector2 center, float radius)
    {
        _burstCenter = WorldPoint(center);
        _burstRadius = radius;
        _burstAt = Now;
        _burstVisible = true;
        DrawGroundIce(_burstCenter, radius, 1f);
        if (BurstFrames.Length == 0) return;

        _burst ??= MakeSprite("Cryo Burst Shards", 8);
        _burst.transform.localScale = Vector3.one * Mathf.Clamp(radius * .17f, .30f, 1.7f);
        DrawCrystal(_burst, _burstCenter, 0f);
        // 작은 범위에는 중심 결정만, 충분히 얼어붙은 범위에는 바깥 결정도 차례로 보여 줍니다.
        _outerCrystalCount = Mathf.Clamp(Mathf.FloorToInt((radius - 5.2f) / 1.24f) + 1, 0, _outerCrystals.Length);
        for (int i = 0; i < _outerCrystalCount; i++)
        {
            var crystal = _outerCrystals[i] ??= MakeSprite($"Cryo Ice Crystal {i + 1}", 7);
            float size = Mathf.Clamp(radius * (i % 2 == 0 ? .057f : .069f), .23f, .86f);
            crystal.transform.localScale = Vector3.one * size;
            crystal.flipX = i % 2 == 0;
            crystal.enabled = false;
        }
    }

    private void DrawCharge()
    {
        Vector3 center = WorldPoint(Center);
        float charge = Charge;
        float elapsed = (float)(Now - _startedAt);
        DrawGroundIce(center, Radius(charge), .88f);

        Vector3 focus = center + new Vector3(.2f, -.12f);
        var gatherFrames = _gatherFrames ??= ReadFrames("CryoGather");
        if (gatherFrames.Length > 0)
        {
            _gather ??= MakeSprite("Cryo Ground Vortex", 6);
            _gather.transform.position = focus;
            _gather.transform.localScale = Vector3.one * Mathf.Lerp(.56f, 1.3f, charge);
            _gather.sprite = FrameAt(gatherFrames, Mathf.Repeat(elapsed / GatherCycleSeconds, 1f));
            _gather.enabled = true;
        }

        if (_weaponVisual != null && _weaponVisual.TryGetMuzzlePosition(out var muzzle))
        {
            _stream ??= MakeLine("Cryo Ground Spray", .26f, 7);
            _streamCore ??= MakeLine("Cryo Ground Spray Core", .085f, 8);
            _stream.enabled = _streamCore.enabled = true;
            _stream.widthMultiplier = .55f + charge * .43f + .2f * (1f + Mathf.Sin(elapsed * 43f));
            _streamCore.startColor = Color.white;
            _streamCore.endColor = IceColor;
            PlayerFieldLineFactory.SetLine(_stream, muzzle, focus);
            PlayerFieldLineFactory.SetLine(_streamCore, muzzle, focus);
        }
        else
        {
            if (_stream != null) _stream.enabled = false;
            if (_streamCore != null) _streamCore.enabled = false;
        }
    }

    private void DrawGroundIce(Vector3 center, float radius, float opacity)
    {
        var frames = _groundFrames ??= ReadFrames("CryoGroundSpread");
        if (frames.Length < 2) return;
        if (_groundIce == null || _groundIce.gameObject.scene != gameObject.scene)
        {
            if (_groundIce != null) Destroy(_groundIce.gameObject);
            // 플레이어의 SortingGroup 밖에서 지면과 전투 유닛 사이에 그립니다.
            var ground = new GameObject("Cryo Ground Ice");
            FieldSimulationTime.BindSpawned(ground, this);
            _groundIce = ground.AddComponent<SpriteRenderer>();
            _groundIce.sortingLayerName = "Territory";
            _groundIce.sortingOrder = 20;
            // Territory 조명 적용 여부와 관계없이 얼음의 파란색을 표시합니다.
            if (_groundMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
                if (shader != null) _groundMaterial = new Material(shader);
            }
            if (_groundMaterial != null) _groundIce.sharedMaterial = _groundMaterial;
        }
        // 프레임마다 같은 세계 좌표의 얼음판을 그려 크기만 늘린 한 장의 그림처럼 보이지 않게 합니다.
        float referenceRadius = Mathf.Max(MinimumRadius, _maximumRadius);
        int frame = Mathf.Clamp(Mathf.CeilToInt(radius / referenceRadius * (frames.Length - 1)), 1, frames.Length - 1);
        _groundIce.sprite = frames[frame];
        _groundIce.transform.position = center;
        float diameter = 2f * referenceRadius / GroundRadiusRatio;
        Vector3 spriteSize = _groundIce.sprite.bounds.size;
        _groundIce.transform.localScale = new Vector3(diameter / spriteSize.x, diameter / spriteSize.y, 1f);
        _groundIce.color = new Color(1f, 1f, 1f, opacity);
        _groundIce.enabled = opacity > .01f;
    }

    private static void DrawCrystal(SpriteRenderer crystal, Vector3 center, float progress)
    {
        crystal.enabled = progress >= 0f && progress < 1f;
        if (!crystal.enabled) return;
        crystal.transform.position = center;
        crystal.sprite = FrameAt(BurstFrames, progress);
    }

    private static Sprite FrameAt(Sprite[] frames, float fraction) =>
        frames[Mathf.Clamp((int)(fraction * frames.Length), 0, frames.Length - 1)];

    private Vector3 WorldPoint(Vector2 point) => new(point.x, point.y, transform.position.z);

    private LineRenderer MakeLine(string effectName, float width, int order)
    {
        if (_lineMaterial == null && Shader.Find("Sprites/Default") is Shader shader)
            _lineMaterial = new Material(shader);
        var line = PlayerFieldLineFactory.Line(effectName, _lineMaterial, width, IceColor, transform);
        line.alignment = LineAlignment.TransformZ;
        line.sortingLayerName = "Entities";
        line.sortingOrder = order;
        return line;
    }

    private SpriteRenderer MakeSprite(string effectName, int order)
    {
        var effect = new GameObject(effectName);
        effect.transform.SetParent(transform, false);
        var renderer = effect.AddComponent<SpriteRenderer>();
        renderer.sortingLayerName = "Entities";
        renderer.sortingOrder = order;
        return renderer;
    }

    private void HideChargeVisual()
    {
        if (_groundIce != null) _groundIce.enabled = false;
        if (_stream != null) _stream.enabled = false;
        if (_streamCore != null) _streamCore.enabled = false;
        if (_gather != null) _gather.enabled = false;
    }

    private void HideBurstVisual()
    {
        _burstVisible = false;
        if (_groundIce != null && !IsCharging) _groundIce.enabled = false;
        if (_burst != null) _burst.enabled = false;
        foreach (var crystal in _outerCrystals)
            if (crystal != null) crystal.enabled = false;
    }

    private void OnDestroy()
    {
        if (_groundIce != null) Destroy(_groundIce.gameObject);
        if (_lineMaterial != null) Destroy(_lineMaterial);
        if (_groundMaterial != null) Destroy(_groundMaterial);
    }
}
