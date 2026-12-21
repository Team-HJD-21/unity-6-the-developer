using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

public enum FieldVisibilityState { Unseen, Remembered, Current }

/// <summary>Field와 두 지도가 사용하는 월드 XY 시야 표본입니다. 전투와 점유 원본은 수정하지 않습니다.</summary>
public sealed class FieldVisibility : IDisposable
{
    public sealed class Exploration
    {
        internal Rect Bounds;
        internal byte[] Seen;
        internal readonly HashSet<EntityId> KnownTurrets = new();
        internal readonly HashSet<EntityId> ActivatedTurrets = new();
    }

    private readonly int _width, _height;
    private readonly Exploration _exploration;
    private readonly Color32[] _pixels;
    private readonly bool[] _captured;
    private readonly byte[] _turretCoverage;
    private readonly byte[] _capturedCoverage;
    private List<(Vector2 position, float radius)> _turretSight = new();
    private List<(Vector2 position, float radius)> _nextTurretSight = new();
    internal const float FadeWidth = 2.2f;
    private const float TurretSightMultiplier = 1.2f;
    private RegionGridSnapshot _region;
    private Vector2 _center, _bakedCenter;
    private float _radius, _bakedRadius;
    private bool _sampled;

    public Rect Bounds { get; }
    public Texture2D Mask { get; }
    public Vector4 ObserverCircle => new(_center.x, _center.y, _radius, 0);

    public FieldVisibility(Rect bounds, Exploration exploration)
    {
        if (bounds.width <= 0 || bounds.height <= 0) throw new ArgumentException("Provide positive field bounds.", nameof(bounds));
        Bounds = bounds;
        _width = Mathf.Clamp(Mathf.CeilToInt(bounds.width), 1, 512);
        _height = Mathf.Clamp(Mathf.CeilToInt(bounds.height), 1, 512);
        _pixels = new Color32[_width * _height];
        _captured = new bool[_pixels.Length];
        _turretCoverage = new byte[_pixels.Length];
        _capturedCoverage = new byte[_pixels.Length];
        _exploration = exploration ?? throw new ArgumentNullException(nameof(exploration));
        if (_exploration.Bounds != bounds || _exploration.Seen?.Length != _pixels.Length)
        {
            _exploration.Bounds = bounds;
            _exploration.Seen = new byte[_pixels.Length];
        }
        Mask = new Texture2D(_width, _height, TextureFormat.RGBA32, false, true)
        {
            name = "Field sight mask",
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
    }

    public void MoveObserver(Vector2 fieldActor, float radius)
    {
        _center = fieldActor;
        _radius = Mathf.Max(0f, radius);
    }

    public void Observe(Vector2 fieldActor, float radius, RegionGridSnapshot region,
        IReadOnlyList<TurretPresentationSnapshot> turrets = null)
    {
        MoveObserver(fieldActor, radius);
        float sampleWidth = Bounds.width / _width, sampleHeight = Bounds.height / _height;
        float sampleStep = Mathf.Min(sampleWidth, sampleHeight) * .75f;
        bool regionChanged = !_sampled || !ReferenceEquals(region, _region);
        _region = region;
        _sampled = true;
        bool turretSightChanged = SampleTurretSight(turrets);
        if (turrets != null)
            foreach (var turret in turrets)
                if (At(turret.Position) == FieldVisibilityState.Current ||
                    _exploration.ActivatedTurrets.Contains(turret.EntityId)) _exploration.KnownTurrets.Add(turret.EntityId);
        // 정기 표본에서 충분히 움직였거나 점유가 바뀔 때만 기억 텍스처를 올립니다.
        if (!regionChanged && !turretSightChanged && _radius == _bakedRadius && (_center - _bakedCenter).sqrMagnitude < sampleStep * sampleStep)
            return;
        if (regionChanged) RebuildCaptured(region);
        _bakedCenter = _center;
        _bakedRadius = _radius;
        _region = region;
        float radiusSquared = _radius * _radius;
        for (int y = 0; y < _height; y++)
        {
            float dy = Bounds.yMin + (y + .5f) * sampleHeight - _center.y;
            for (int x = 0; x < _width; x++)
            {
                int i = y * _width + x;
                float dx = Bounds.xMin + (x + .5f) * sampleWidth - _center.x;
                bool terrainVisible = _captured[i] || _turretCoverage[i] >= 128;
                if (dx * dx + dy * dy <= radiusSquared || terrainVisible) _exploration.Seen[i] = 1;
                // R은 탐사 기억, G는 외부 현재 시야, A는 실제 점유입니다.
                // B에는 터렛과 확보된 땅의 표시용 거리장을 합쳐 연속적인 시야 경계를 만듭니다.
                byte externalCoverage = Math.Max(_turretCoverage[i], _capturedCoverage[i]);
                _pixels[i] = new Color32(_exploration.Seen[i] != 0 ? (byte)255 : (byte)0,
                    terrainVisible ? (byte)255 : (byte)0, externalCoverage, _captured[i] ? (byte)255 : (byte)0);
            }
        }
        Mask.SetPixels32(_pixels);
        Mask.Apply(false, false);
    }

    public bool KnowsTurret(EntityId id) => _exploration.KnownTurrets.Contains(id);

    private FieldVisibilityState At(BattlefieldPoint point) => At(new Vector2((float)point.X, (float)point.Y));

    private bool SampleTurretSight(IReadOnlyList<TurretPresentationSnapshot> turrets)
    {
        _nextTurretSight.Clear();
        float turretRadius = Mathf.Min(_radius * TurretSightMultiplier, Bounds.size.magnitude);
        if (turrets != null)
        {
            foreach (var turret in turrets)
            {
                if (turret.IsDestroyed) { _exploration.ActivatedTurrets.Remove(turret.EntityId); continue; }
                if (turret.IsActivated) _exploration.ActivatedTurrets.Add(turret.EntityId);
                if (turretRadius <= 0 || !_exploration.ActivatedTurrets.Contains(turret.EntityId)) continue;
                _nextTurretSight.Add((new Vector2((float)turret.Position.X, (float)turret.Position.Y), turretRadius));
            }
        }
        if (_turretSight.SequenceEqual(_nextTurretSight)) return false;
        (_turretSight, _nextTurretSight) = (_nextTurretSight, _turretSight);
        Array.Clear(_turretCoverage, 0, _turretCoverage.Length);
        float stepX = Bounds.width / _width, stepY = Bounds.height / _height;
        foreach (var circle in _turretSight)
        {
            float extent = circle.radius + FadeWidth;
            Vector2 center = circle.position - Bounds.min;
            int left = Mathf.Clamp(Mathf.FloorToInt((center.x - extent) / stepX), 0, _width - 1);
            int right = Mathf.Clamp(Mathf.CeilToInt((center.x + extent) / stepX), 0, _width - 1);
            int bottom = Mathf.Clamp(Mathf.FloorToInt((center.y - extent) / stepY), 0, _height - 1);
            int top = Mathf.Clamp(Mathf.CeilToInt((center.y + extent) / stepY), 0, _height - 1);
            for (int y = bottom; y <= top; y++)
            for (int x = left; x <= right; x++)
            {
                var sample = new Vector2((x + .5f) * stepX, (y + .5f) * stepY);
                float distance = circle.radius - Vector2.Distance(sample, center);
                byte coverage = EncodeSightDistance(distance);
                int i = y * _width + x;
                if (coverage > _turretCoverage[i]) _turretCoverage[i] = coverage;
            }
        }
        return true;
    }

    public FieldVisibilityState At(Vector2 world)
    {
        if (!_sampled || !Bounds.Contains(world)) return FieldVisibilityState.Unseen;
        int x = Mathf.Clamp(Mathf.FloorToInt((world.x - Bounds.xMin) / Bounds.width * _width), 0, _width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt((world.y - Bounds.yMin) / Bounds.height * _height), 0, _height - 1);
        int texel = y * _width + x;
        var point = new BattlefieldPoint(world.x, world.y);
        if ((_center - world).sqrMagnitude <= _radius * _radius ||
            (_region != null && _region.TryIsCapturedAt(point, out bool captured) && captured))
            return FieldVisibilityState.Current;
        foreach (var turret in _turretSight)
            if ((turret.position - world).sqrMagnitude <= turret.radius * turret.radius) return FieldVisibilityState.Current;
        return _exploration.Seen[texel] != 0 ? FieldVisibilityState.Remembered : FieldVisibilityState.Unseen;
    }

    private void RebuildCaptured(RegionGridSnapshot region)
    {
        if (region == null || region.CapturedCellCount == 0)
        {
            Array.Clear(_captured, 0, _captured.Length);
            Array.Clear(_capturedCoverage, 0, _capturedCoverage.Length);
            return;
        }

        bool changed = false;
        float cellWidth = Bounds.width / _width, cellHeight = Bounds.height / _height;
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            int index = y * _width + x;
            var point = new BattlefieldPoint(Bounds.xMin + (x + .5f) * cellWidth, Bounds.yMin + (y + .5f) * cellHeight);
            bool owned = region.TryIsCapturedAt(point, out bool captured) && captured;
            changed |= _captured[index] != owned;
            _captured[index] = owned;
        }

        // 해금 등의 메타데이터 변화나 플레이어 이동은 점유 거리장을 다시 계산하지 않습니다.
        if (!changed) return;
        var distances = TerritoryExpansionState.SignedDistance(_captured, _width, _height, cellWidth, cellHeight);
        for (int index = 0; index < distances.Length; index++)
            _capturedCoverage[index] = EncodeSightDistance(distances[index]);
    }

    private static byte EncodeSightDistance(float distance) =>
        (byte)Mathf.RoundToInt(Mathf.Clamp01(.5f + distance / (2 * FadeWidth)) * 255);

    public void Dispose()
    {
        if (Mask == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(Mask);
        else UnityEngine.Object.DestroyImmediate(Mask);
    }
}
