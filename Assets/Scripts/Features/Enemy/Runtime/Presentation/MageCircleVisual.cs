using System.Collections.Generic;
using UnityEngine;
using MageCirclePatternState = GoblinMageBossAbility.MageCirclePatternState;

/// <summary>공유하는 지면 메시로 예고 시간을 표시하고 각 원의 폭발 시각에 맞춰 룬 시트를 재생한다.</summary>
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
internal sealed class MageCircleVisual : MonoBehaviour
{
    // 상수와 공통 식별자
    private const int Segments = 48;
    private const int ImpactFrame = 21;
    private const int FramesPerSecond = 50;
    private static readonly Vector2[] Directions = BuildDirections();
    private static readonly Color Lilac = new Color32(223, 147, 255, 255);
    private static readonly Color Light = new Color32(255, 240, 255, 255);

    // 실행 중 참조와 상태
    private readonly List<Vector3> _vertices = new(Segments * 8 * MageCirclePatternState.MaxCount);
    private readonly List<Color32> _colors = new(Segments * 8 * MageCirclePatternState.MaxCount);
    private readonly List<int> _indices = new(Segments * 12 * MageCirclePatternState.MaxCount);
    private SpriteRenderer[] _runes;
    private Sprite[] _frames;
    private int _visibleCount;
    private Mesh _mesh;
    private MeshRenderer _renderer;

    // 초기화와 정리
    /// <summary>마법진 프레임과 룬 렌더러를 연결하고 시전자별 예고 메시를 준비한다.</summary>
    internal void Initialize(Sprite[] frames)
    {
        _renderer = GetComponent<MeshRenderer>();
        _runes = GetComponentsInChildren<SpriteRenderer>(true);
        _frames = frames;
        // 각 시전자의 예고 시각이 다르므로 타이머 메시만 개별 소유한다.
        _mesh = new Mesh { name = "Mage Circle Timers" };
        _mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = _mesh;
    }

    /// <summary>이 시전자가 생성한 예고 메시를 해제한다.</summary>
    private void OnDestroy()
    {
        if (_mesh == null) return;
        if (Application.isPlaying) Destroy(_mesh);
        else DestroyImmediate(_mesh);
    }

    /// <summary>현재 표시 중인 마법진과 예고를 숨긴다.</summary>
    internal void Hide()
    {
        if (_visibleCount == 0) return;
        _visibleCount = 0;
        _renderer.enabled = false;
        foreach (var rune in _runes)
            rune.enabled = false;
    }

    // 마법진 표시
    /// <summary>예고가 시작된 원마다 고정된 위치에서 폭발 시간을 표시하고 룬을 재생한다.</summary>
    internal void Draw(MageCirclePatternState cast, double now)
    {
        for (int i = cast.Announced; i < _visibleCount; i++)
            _runes[i].enabled = false;
        _visibleCount = cast.Announced;

        // 시전자가 이동해도 예고 위치와 반경은 월드 좌표에 고정한다.
        Vector2 origin = cast.Position(0);
        transform.position = origin;
        Vector3 scale = transform.parent.lossyScale;
        transform.localScale = new Vector3(1f / scale.x, 1f / scale.y, 1f);
        _vertices.Clear();
        _colors.Clear();
        _indices.Clear();
        for (int i = 0; i < cast.Announced; i++)
        {
            Vector2 center = cast.Position(i) - origin;
            double elapsed = now - cast.BlastAt(i);
            double warning = cast.WarningDuration(i);
            float radius = cast.BlastRadius(i);
            var rune = _runes[i];
            rune.transform.localPosition = center;
            rune.transform.localScale = Vector3.one * (radius / MageCirclePatternState.Radius);
            rune.enabled = elapsed < MageCirclePatternState.Afterglow && _frames is { Length: > 0 };
            if (rune.enabled)
            {
                // 짧은 후속 예고에도 충전 프레임 전체를 보여 주고 폭발 속도는 유지한다.
                double frameRate = elapsed < 0d ? System.Math.Max(FramesPerSecond, ImpactFrame / warning) : FramesPerSecond;
                int frame = ImpactFrame + Mathf.FloorToInt((float)(elapsed * frameRate));
                rune.sprite = _frames[Mathf.Clamp(frame, 0, _frames.Length - 1)];
            }
            if (elapsed < 0d)
                DrawWarning(center, Mathf.Clamp01((float)(-elapsed / warning)), radius);
        }
        _renderer.enabled = _indices.Count > 0;
        if (!_renderer.enabled) return;
        _mesh.Clear();
        _mesh.SetVertices(_vertices);
        _mesh.SetColors(_colors);
        _mesh.SetTriangles(_indices, 0);
    }

    // 예고 메시 생성
    /// <summary>실제 피해 범위를 채우고 폭발까지 남은 시간에 따라 안쪽 고리를 줄인다.</summary>
    private void DrawWarning(Vector2 center, float remaining, float radius)
    {
        Color rim = Color.Lerp(Light, Lilac, Mathf.Clamp01(remaining * 3f));
        Band(center, 0f, radius, new Color(.23f, .025f, .42f, .48f - remaining * .22f));
        float focus = radius * (.12f + .61f * remaining);
        Band(center, focus - .065f, focus, rim);
    }

    /// <summary>안쪽과 바깥쪽 반경 사이를 원둘레 순서로 채운다.</summary>
    private void Band(Vector2 center, float inner, float outer, Color color)
    {
        if (outer <= inner) return;
        for (int i = 0; i < Segments; i++)
        {
            Vector2 a = Directions[i], b = Directions[(i + 1) % Segments];
            Quad(center + a * inner, center + a * outer, center + b * outer, center + b * inner, color);
        }
    }

    /// <summary>예고 메시의 한 구간에 정점과 색상, 삼각형 인덱스를 추가한다.</summary>
    private void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color32 color)
    {
        int start = _vertices.Count;
        _vertices.Add(a); _vertices.Add(b); _vertices.Add(c); _vertices.Add(d);
        for (int i = 0; i < 4; i++) _colors.Add(color);
        _indices.Add(start); _indices.Add(start + 2); _indices.Add(start + 1);
        _indices.Add(start); _indices.Add(start + 3); _indices.Add(start + 2);
    }

    /// <summary>모든 마법진에서 재사용할 원둘레 방향을 구한다.</summary>
    private static Vector2[] BuildDirections()
    {
        var points = new Vector2[Segments];
        for (int i = 0; i < Segments; i++)
        {
            float angle = i * 2f * Mathf.PI / Segments;
            points[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return points;
    }
}
