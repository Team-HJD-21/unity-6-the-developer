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
    private Rect _field;
    private bool _sampled;

    public Rect Bounds { get; }
    public Texture2D Mask { get; }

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
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
    }

    public void Observe(Rect normalField, RegionGridSnapshot region)
    {
        // 움직이는 카메라 픽셀이 아닌 월드 표본 범위가 바뀔 때만 텍스처를 갱신합니다.
        var raster = Rect.MinMaxRect(
            Mathf.Floor((normalField.xMin - Bounds.xMin) / Bounds.width * _width),
            Mathf.Floor((normalField.yMin - Bounds.yMin) / Bounds.height * _height),
            Mathf.Ceil((normalField.xMax - Bounds.xMin) / Bounds.width * _width),
            Mathf.Ceil((normalField.yMax - Bounds.yMin) / Bounds.height * _height));
        bool regionChanged = !_sampled || !ReferenceEquals(region, _region);
        if (!regionChanged && raster == _field) return;
        if (regionChanged) RebuildCaptured(region);
        _sampled = true;
        _field = raster;
        _region = region;
        for (int y = 0; y < _height; y++)
        for (int x = 0; x < _width; x++)
        {
            int i = y * _width + x;
            bool nearby = x >= raster.xMin && x < raster.xMax && y >= raster.yMin && y < raster.yMax;
            bool visible = nearby || _captured[i];
            if (visible) _exploration.Seen[i] = 1;
            byte tone = visible ? (byte)255 : _exploration.Seen[i] != 0 ? (byte)128 : (byte)0;
            _pixels[i] = new Color32(tone, 0, 0, 255);
        }
        Mask.SetPixels32(_pixels);
        Mask.Apply(false, false);
    }

    public FieldVisibilityState At(Vector2 world)
    {
        if (!_sampled || !Bounds.Contains(world)) return FieldVisibilityState.Unseen;
        int x = Mathf.Clamp(Mathf.FloorToInt((world.x - Bounds.xMin) / Bounds.width * _width), 0, _width - 1);
        int y = Mathf.Clamp(Mathf.FloorToInt((world.y - Bounds.yMin) / Bounds.height * _height), 0, _height - 1);
        return _pixels[y * _width + x].r switch
        {
            255 => FieldVisibilityState.Current,
            128 => FieldVisibilityState.Remembered,
            _ => FieldVisibilityState.Unseen
        };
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
