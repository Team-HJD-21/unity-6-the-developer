using System.Collections.Generic;
using UnityEngine;

// 시설별 스프라이트의 알파를 합쳐 외부와 연결된 테두리만 추출한다.
internal sealed class FacilityOutline
{
    internal readonly Vector2 Center;
    internal readonly List<RegionBoundarySegment> Edges = new();
    internal TacticalPresentationRules.CellState State;
    private const int Density = 6;
    private const int JunctionPadding = Density * 2;
    private readonly SpriteRenderer[] _parts;
    private readonly (Sprite Sprite, Matrix4x4 Transform, bool FlipX, bool FlipY)[] _poses;
    private readonly byte[] _mask;
    private readonly byte[] _distance;
    private readonly int _width;
    private readonly Vector2 _origin;

    internal Rect RasterBounds { get; }

    internal bool Matches(Transform root, SpriteRenderer[] parts)
    {
        if (Center != (Vector2)root.position || parts.Length != _parts.Length) return false;
        for (int i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part != _parts[i] || _poses[i] != ReadPose(part)) return false;
        }
        return true;
    }

    private static (Sprite, Matrix4x4, bool, bool) ReadPose(SpriteRenderer part) =>
        (part.sprite, part.transform.localToWorldMatrix, part.flipX, part.flipY);

    private int PixelAt(Vector2 world)
    {
        Vector2 point = (world - _origin) * Density;
        int x = Mathf.FloorToInt(point.x), y = Mathf.FloorToInt(point.y);
        return (uint)x < (uint)_width && (uint)y < (uint)(_mask.Length / _width) ? y * _width + x : -1;
    }

    internal bool Covers(Vector2 world)
    {
        int i = PixelAt(world);
        return i >= 0 && _mask[i] != 2;
    }

    internal float JunctionInfluence(Vector2 world)
    {
        int i = PixelAt(world);
        if (i < 0 || _mask[i] != 2) return 0;
        return 1 - Mathf.SmoothStep(0, 1, _distance[i] / (Density * 13f));
    }

    internal FacilityOutline(Transform root, SpriteRenderer[] parts, Dictionary<Sprite, Color32[]> samples)
    {
        Center = root.position;
        _parts = parts;
        _poses = new (Sprite, Matrix4x4, bool, bool)[parts.Length];
        for (int i = 0; i < parts.Length; i++) _poses[i] = ReadPose(parts[i]);
        var box = parts[0].bounds;
        foreach (var part in parts) box.Encapsulate(part.bounds);
        int w = Mathf.CeilToInt(box.size.x * Density) + JunctionPadding * 2;
        int h = Mathf.CeilToInt(box.size.y * Density) + JunctionPadding * 2;
        Vector2 origin = (Vector2)box.min - Vector2.one * (JunctionPadding / (float)Density);
        var mask = new byte[w * h];
        _mask = mask;
        _origin = origin;
        _width = w;
        RasterBounds = new Rect(origin, new Vector2(w, h) / Density);
        foreach (var part in parts)
        {
            var sprite = part.sprite;
            if (!sprite) continue;
            if (!samples.TryGetValue(sprite, out var pixels))
                samples[sprite] = pixels = Sample(sprite);
            Vector2 min = ((Vector2)part.bounds.min - origin) * Density;
            Vector2 max = ((Vector2)part.bounds.max - origin) * Density;
            var matrix = part.transform.worldToLocalMatrix;
            var bounds = sprite.bounds;
            for (int y = Mathf.FloorToInt(min.y); y < max.y; y++)
            for (int x = Mathf.FloorToInt(min.x); x < max.x; x++)
            {
                Vector2 world = origin + new Vector2(x + .5f, y + .5f) / Density;
                Vector3 local = matrix.MultiplyPoint3x4(new Vector3(world.x, world.y, part.transform.position.z));
                if (part.flipX) local.x = -local.x;
                if (part.flipY) local.y = -local.y;
                int u = Mathf.FloorToInt((local.x - bounds.min.x) / bounds.size.x * SampleSize);
                int v = Mathf.FloorToInt((local.y - bounds.min.y) / bounds.size.y * SampleSize);
                if ((uint)u >= SampleSize || (uint)v >= SampleSize || pixels[v * SampleSize + u].a < 96) continue;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    mask[(y + dy) * w + x + dx] = 1;
            }
        }

        var queue = new Queue<int>();
        Visit(0);
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            if (i % w > 0) Visit(i - 1);
            if (i % w < w - 1) Visit(i + 1);
            if (i >= w) Visit(i - w);
            if (i < mask.Length - w) Visit(i + w);
        }

        for (int y = 1; y < h; y++) Scan(y * w, 1, w, w, new Vector2(0,y), Vector2.right);
        for (int x = 1; x < w; x++) Scan(x, w, 1, h, new Vector2(x,0), Vector2.up);
        _distance = new byte[mask.Length];
        for (int i = 0; i < mask.Length; i++) _distance[i] = mask[i] == 2 ? byte.MaxValue : (byte)0;
        // 바깥쪽 픽셀에서 실루엣까지의 거리를 두 방향으로 전파합니다.
        for (int y = 1; y < h - 1; y++)
        for (int x = 1; x < w - 1; x++) Propagate(y * w + x, -1, -w);
        for (int y = h - 2; y > 0; y--)
        for (int x = w - 2; x > 0; x--) Propagate(y * w + x, 1, w);

        void Propagate(int i, int side, int row)
        {
            int axial = Mathf.Min(_distance[i + side], _distance[i + row]) + 10;
            int diagonal = Mathf.Min(_distance[i + row - 1], _distance[i + row + 1]) + 14;
            _distance[i] = (byte)Mathf.Min(_distance[i], Mathf.Min(axial, diagonal));
        }

        void Visit(int i)
        {
            if (mask[i] != 0) return;
            mask[i] = 2;
            queue.Enqueue(i);
        }

        void Scan(int first, int stride, int across, int count, Vector2 start, Vector2 dir)
        {
            int begin = -1;
            for (int k = 0; k < count; k++)
            {
                int i = first + k * stride;
                if ((mask[i] == 2) != (mask[i - across] == 2))
                {
                    if (begin < 0) begin = k;
                }
                else if (begin >= 0)
                {
                    Edges.Add(new RegionBoundarySegment(origin + (start + dir * begin) / Density,
                        origin + (start + dir * k) / Density));
                    begin = -1;
                }
            }
        }
    }

    private const int SampleSize = 96;
    private static Color32[] Sample(Sprite sprite)
    {
        var rt = RenderTexture.GetTemporary(SampleSize, SampleSize, 0, RenderTextureFormat.ARGB32);
        var old = RenderTexture.active;
        var copy = new Texture2D(SampleSize, SampleSize, TextureFormat.RGBA32, false);
        try
        {
            var texture = sprite.texture;
            Vector2 size = new Vector2(texture.width, texture.height);
            Graphics.Blit(texture, rt, sprite.rect.size / size, sprite.rect.min / size);
            RenderTexture.active = rt;
            copy.ReadPixels(new Rect(0, 0, SampleSize, SampleSize), 0, 0, false);
            return copy.GetPixels32();
        }
        finally
        {
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);
            Object.Destroy(copy);
        }
    }
}
