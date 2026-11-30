using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 플레이어 근처의 나무가 밑동을 중심으로 흔들리도록 원본 타일맵 렌더러에 셀 정보와 회전각을 전달합니다.
/// </summary>
/// <remarks>
/// 셰이더가 원본 나무 타일을 그릴 때 정점만 회전시킵니다. 셀 위치와 충돌 판정은 원본 타일맵을 따릅니다.
/// </remarks>
internal sealed class TreeTileSway
{
    private const int Capacity = 32;
    private static readonly int SwayCount = Shader.PropertyToID("_TreeSwayCount");
    private static readonly int SwayData = Shader.PropertyToID("_TreeSwayData");
    private static readonly Dictionary<TilemapRenderer, TreeTileSway> Renderers = new();

    private readonly TilemapRenderer _renderer;
    private readonly Material _original;
    private readonly Material _material;
    private readonly Vector4[] _data = new Vector4[Capacity * 4];
    private readonly bool[] _occupied = new bool[Capacity];
    private int _count;

    private TreeTileSway(TilemapRenderer renderer, Shader shader)
    {
        _renderer = renderer;
        _original = renderer.sharedMaterial;
        _material = new Material(_original)
        {
            shader = shader,
            hideFlags = HideFlags.HideAndDontSave,
        };
        renderer.sharedMaterial = _material;
    }

    public static bool TryStart(TilemapRenderer renderer, Sprite sprite, Matrix4x4 pose, out TreeTileSway visual, out int slot)
    {
        slot = -1;
        if (!Renderers.TryGetValue(renderer, out visual))
        {
            Material material = renderer.sharedMaterial;
            if (material == null || material.shader.name != "Universal Render Pipeline/2D/Sprite-Lit-Default")
                return false;
            Shader shader = Resources.Load<Shader>("TreeTileSway");
            if (shader == null || !shader.isSupported)
                return false;
            visual = new TreeTileSway(renderer, shader);
            Renderers.Add(renderer, visual);
        }

        slot = System.Array.IndexOf(visual._occupied, false);
        if (slot >= 0 && visual.Register(slot, sprite, pose))
            return true;

        if (visual._count == 0)
            visual.Dispose();
        return false;
    }

    private bool Register(int slot, Sprite sprite, Matrix4x4 pose)
    {
        // 같은 스프라이트를 쓰는 나무는 UV가 같으므로 월드 위치도 비교해 흔들릴 셀을 구분합니다.
        Vector2[] uv = sprite.uv;
        Vector2[] vertices = sprite.vertices;
        ushort[] triangles = sprite.triangles;
        if (triangles.Length < 3) return false;
        int a = triangles[0], b = triangles[1], c = triangles[2];
        Vector2 u = uv[b] - uv[a], v = uv[c] - uv[a];
        float determinant = u.x * v.y - u.y * v.x;
        if (Mathf.Abs(determinant) < 1e-10f) return false;
        Vector2 right = pose.MultiplyVector(vertices[b] - vertices[a]);
        Vector2 up = pose.MultiplyVector(vertices[c] - vertices[a]);
        Vector2 uvToX = (right * v.y - up * u.y) / determinant;
        Vector2 uvToY = (up * u.x - right * v.x) / determinant;

        Vector2 min = uv[0], max = uv[0];
        foreach (Vector2 point in uv)
        {
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }

        Vector2 origin = (Vector2)pose.MultiplyPoint3x4(vertices[a]) + uvToX * (min.x - uv[a].x) + uvToY * (min.y - uv[a].y);
        Vector2 pivot = pose.MultiplyPoint3x4(new Vector3(0f, sprite.bounds.min.y));
        int index = slot * 4;
        _data[index] = new Vector4(min.x, min.y, max.x, max.y);
        _data[index + 1] = new Vector4(uvToX.x, uvToX.y, uvToY.x, uvToY.y);
        _data[index + 2] = new Vector4(origin.x, origin.y, pivot.x, pivot.y);
        _data[index + 3] = new Vector4(0f, 1f, 1f, 0f);
        _occupied[slot] = true;
        _count++;
        Upload();
        return true;
    }

    public void SetAngle(int slot, float degrees)
    {
        int index = slot * 4 + 3;
        float radians = degrees * Mathf.Deg2Rad;
        _data[index].x = Mathf.Sin(radians);
        _data[index].y = Mathf.Cos(radians);
        _material.SetVectorArray(SwayData, _data);
    }

    public void Stop(int slot)
    {
        _occupied[slot] = false;
        _data[slot * 4 + 3] = Vector4.zero;
        if (--_count == 0)
            Dispose();
        else
            Upload();
    }

    private void Upload()
    {
        _material.SetInt(SwayCount, System.Array.LastIndexOf(_occupied, true) + 1);
        _material.SetVectorArray(SwayData, _data);
    }

    private void Dispose()
    {
        Renderers.Remove(_renderer);
        if (_renderer != null && _renderer.sharedMaterial == _material)
            _renderer.sharedMaterial = _original;
        if (Application.isPlaying)
            Object.Destroy(_material);
        else
            Object.DestroyImmediate(_material);
    }
}
