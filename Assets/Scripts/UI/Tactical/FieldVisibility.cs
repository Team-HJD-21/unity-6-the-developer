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
    private readonly bool[] _externalSight;
    private readonly byte[] _exteriorDistance;
    private readonly float[] _facilityDepth;
    private List<(Vector2 position, float radius)> _facilitySight = new();
    private List<(Vector2 position, float radius)> _nextFacilitySight = new();
    internal const float FadeWidth = 2.2f;
    private const float FacilitySightMultiplier = 1.2f;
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
        _externalSight = new bool[_pixels.Length];
        _exteriorDistance = new byte[_pixels.Length];
        _facilityDepth = new float[_pixels.Length];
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
        IReadOnlyList<TurretPresentationSnapshot> turrets = null, Vector2? controlUnitPosition = null)
    {
        MoveObserver(fieldActor, radius);
        float sampleWidth = Bounds.width / _width, sampleHeight = Bounds.height / _height;
        float sampleStep = Mathf.Min(sampleWidth, sampleHeight) * .75f;
        bool regionChanged = !_sampled || !ReferenceEquals(region, _region);
        _region = region;
        _sampled = true;
        bool facilitySightChanged = SampleFacilitySight(turrets, controlUnitPosition);
        if (turrets != null)
            foreach (var turret in turrets)
                if (At(turret.Position) == FieldVisibilityState.Current ||
                    _exploration.ActivatedTurrets.Contains(turret.EntityId)) _exploration.KnownTurrets.Add(turret.EntityId);
        // 정기 표본에서 충분히 움직였거나 점유가 바뀔 때만 기억 텍스처를 올립니다.
        if (!regionChanged && !facilitySightChanged && _radius == _bakedRadius && (_center - _bakedCenter).sqrMagnitude < sampleStep * sampleStep)
            return;
        bool landChanged = regionChanged && RebuildCaptured(region);
        if (landChanged || facilitySightChanged) RebuildExterior();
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
                bool terrainVisible = _externalSight[i];
                float squared = dx * dx + dy * dy;
                // 0만 미탐사다. 가장자리에서 관측된 깊이를 기억하면 전술지도에 한 칸씩 튀는 밝은 띠가 남지 않는다.
                if (_exploration.Seen[i] != 255 && (squared <= radiusSquared || terrainVisible))
                {
                    float playerDepth = _radius - Mathf.Sqrt(squared);
                    float facilityDepth = (_exteriorDistance[i] / 255f - .5f) * (2 * FadeWidth);
                    float t = Mathf.Max(playerDepth, facilityDepth) / FadeWidth;
                    int strength = Mathf.Max(1, Mathf.RoundToInt(Mathf.SmoothStep(0, 255, t)));
                    _exploration.Seen[i] = (byte)Mathf.Max(_exploration.Seen[i], strength);
                }
                // R은 탐사 기억, G는 외부 현재 시야, A는 실제 점유입니다.
                _pixels[i] = new Color32(_exploration.Seen[i],
                    terrainVisible ? (byte)255 : (byte)0, _exteriorDistance[i], _captured[i] ? (byte)255 : (byte)0);
            }
        }
        Mask.SetPixels32(_pixels);
        Mask.Apply(false, false);
    }

    public bool KnowsTurret(EntityId id) => _exploration.KnownTurrets.Contains(id);

    private FieldVisibilityState At(BattlefieldPoint point) => At(new Vector2((float)point.X, (float)point.Y));

    private bool SampleFacilitySight(IReadOnlyList<TurretPresentationSnapshot> turrets, Vector2? controlUnitPosition)
    {
        _nextFacilitySight.Clear();
        float facilityRadius = Mathf.Min(_radius * FacilitySightMultiplier, Bounds.size.magnitude);
        // 정상 CU는 전력 사용과 관계없이 처음부터 고정 터렛과 동일한 반경을 제공합니다.
        if (facilityRadius > 0 && controlUnitPosition.HasValue)
            _nextFacilitySight.Add((controlUnitPosition.Value, facilityRadius));
        if (turrets != null)
        {
            foreach (var turret in turrets)
            {
                if (turret.IsDestroyed) { _exploration.ActivatedTurrets.Remove(turret.EntityId); continue; }
                if (turret.IsActivated) _exploration.ActivatedTurrets.Add(turret.EntityId);
                if (facilityRadius <= 0 || !_exploration.ActivatedTurrets.Contains(turret.EntityId)) continue;
                _nextFacilitySight.Add((new Vector2((float)turret.Position.X, (float)turret.Position.Y), facilityRadius));
            }
        }
        if (_facilitySight.SequenceEqual(_nextFacilitySight)) return false;
        (_facilitySight, _nextFacilitySight) = (_nextFacilitySight, _facilitySight);
        return true;
    }

    // 먼저 시설 원과 점유지를 합친다. 각각의 경계를 흐리면 조금 겹친 두 시야 사이에 어두운 띠가 남는다.
    // 플레이어 이동은 이 계산을 유발하지 않는다. 움직이는 원은 셰이더에서 같은 외곽과 합친다.
    private void RebuildExterior()
    {
        Array.Copy(_captured, _externalSight, _captured.Length);
        Array.Fill(_facilityDepth, -FadeWidth);
        float stepX = Bounds.width / _width, stepY = Bounds.height / _height;
        foreach (var circle in _facilitySight)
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
                int index = y * _width + x;
                float depth = circle.radius - (sample - center).magnitude;
                _facilityDepth[index] = Mathf.Max(_facilityDepth[index], depth);
                if (depth >= 0) _externalSight[index] = true;
            }
        }
        var distances = TerritoryExpansionState.SignedDistance(_externalSight, _width, _height, stepX, stepY);
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            int i = y * _width + x;
            float d = distances[i];
            // 표시용 거리만 완화한다. 셀 모서리를 다듬어도 시야 밖의 틈과 실제 점유 판정은 유지한다.
            if (Mathf.Abs(d) < FadeWidth && x > 0 && y > 0 && x + 1 < _width && y + 1 < _height)
            {
                float smooth = (4 * d + distances[i - 1] + distances[i + 1] +
                    distances[i - _width] + distances[i + _width]) * .125f;
                d = _externalSight[i] ? Mathf.Max(0, smooth) : Mathf.Min(0, smooth);
            }
            // 시설 원의 외곽은 셀 중심 간격으로 양자화하지 않는다. 겹침 안쪽은 합집합 거리를 유지한다.
            float circleDepth = _facilityDepth[i];
            if (!_captured[i] && circleDepth > -FadeWidth && Mathf.Abs(d - circleDepth) < Mathf.Max(stepX, stepY))
                d = circleDepth;
            _exteriorDistance[i] = EncodeSightDistance(d);
        }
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
        foreach (var facility in _facilitySight)
            if ((facility.position - world).sqrMagnitude <= facility.radius * facility.radius) return FieldVisibilityState.Current;
        return _exploration.Seen[texel] != 0 ? FieldVisibilityState.Remembered : FieldVisibilityState.Unseen;
    }

    private bool RebuildCaptured(RegionGridSnapshot region)
    {
        bool changed = false;
        float cellWidth = Bounds.width / _width, cellHeight = Bounds.height / _height;
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            int index = y * _width + x;
            var point = new BattlefieldPoint(Bounds.xMin + (x + .5f) * cellWidth, Bounds.yMin + (y + .5f) * cellHeight);
            bool owned = region != null && region.TryIsCapturedAt(point, out bool captured) && captured;
            changed |= _captured[index] != owned;
            _captured[index] = owned;
        }

        return changed;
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
