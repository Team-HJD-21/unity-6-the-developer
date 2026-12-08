using System;
using TeamHJD.Game.Domain;
using UnityEngine;

public enum FieldVisibilityState { Unseen, Remembered, Current }

/// <summary>Field와 두 지도가 사용하는 월드 XY 시야 표본입니다. 전투와 점유 원본은 수정하지 않습니다.</summary>
public sealed class FieldVisibility : IDisposable
{
    public sealed class Exploration
    {
        internal Rect Bounds;
        internal byte[] Seen;
    }

    private readonly int _width, _height;
    private readonly Exploration _exploration;
    private readonly Color32[] _pixels;
    private readonly bool[] _captured;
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

    public void Observe(Vector2 fieldActor, float radius, RegionGridSnapshot region)
    {
        MoveObserver(fieldActor, radius);
        float sampleWidth = Bounds.width / _width, sampleHeight = Bounds.height / _height;
        float sampleStep = Mathf.Min(sampleWidth, sampleHeight) * .75f;
        bool regionChanged = !_sampled || !ReferenceEquals(region, _region);
        // 정기 표본에서 충분히 움직였거나 점유가 바뀔 때만 기억 텍스처를 올립니다.
        if (!regionChanged && _radius == _bakedRadius && (_center - _bakedCenter).sqrMagnitude < sampleStep * sampleStep)
            return;
        if (regionChanged) RebuildCaptured(region);
        _sampled = true;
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
                if (dx * dx + dy * dy <= radiusSquared || _captured[i]) _exploration.Seen[i] = 1;
                _pixels[i] = new Color32(_exploration.Seen[i] != 0 ? (byte)255 : (byte)0,
                    _captured[i] ? (byte)255 : (byte)0, 0, 255);
            }
        }
        Mask.SetPixels32(_pixels);
        Mask.Apply(false, false);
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
        return _exploration.Seen[texel] != 0 ? FieldVisibilityState.Remembered : FieldVisibilityState.Unseen;
    }

    private void RebuildCaptured(RegionGridSnapshot region)
    {
        Array.Clear(_captured, 0, _captured.Length);
        if (region == null) return;
        float cellWidth = Bounds.width / _width, cellHeight = Bounds.height / _height;
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            var point = new BattlefieldPoint(Bounds.xMin + (x + .5f) * cellWidth, Bounds.yMin + (y + .5f) * cellHeight);
            _captured[y * _width + x] = region.TryIsCapturedAt(point, out bool captured) && captured;
        }
    }

    public void Dispose()
    {
        if (Mask == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(Mask);
        else UnityEngine.Object.DestroyImmediate(Mask);
    }
}
