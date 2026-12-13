using UnityEngine;
using UnityEngine.UI;

/// <summary>HUD 안내 중 실제 패널을 확대하고 움직이는 화살표로 가리킵니다.</summary>
[DefaultExecutionOrder(1000)]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class PlayerFieldTutorialHudFocus : MaskableGraphic
{
    private const float ZoomFactor = 1.28f;
    private const float ZoomSeconds = .24f;
    private const float ArrowCycleSeconds = .72f;
    private const float ArrowNearestGap = 8f;
    private const float ArrowTravel = 12f;
    private readonly Vector3[] _corners = new Vector3[4];
    private RectTransform _target;
    private RectTransform _frame;
    private RectTransform _additionalFrame;
    private Vector3 _normalScale;
    private Vector3 _appliedScale;
    private Vector2 _direction;
    private Rect _bounds;
    private float _startedAt;
    private float _arrowGap;

    internal static PlayerFieldTutorialHudFocus Create(RectTransform canvas)
    {
        var indicator = new GameObject("HUD Focus Arrow", typeof(RectTransform)).AddComponent<PlayerFieldTutorialHudFocus>();
        indicator.rectTransform.SetParent(canvas, false);
        indicator.rectTransform.anchorMin = Vector2.zero;
        indicator.rectTransform.anchorMax = Vector2.one;
        indicator.rectTransform.offsetMin = indicator.rectTransform.offsetMax = Vector2.zero;
        indicator.color = new Color(1f, .87f, .54f, 1f);
        indicator.raycastTarget = false;
        indicator.enabled = false;
        return indicator;
    }

    internal void PointAt(RectTransform target, RectTransform frame, Vector2 direction, RectTransform additionalFrame = null)
    {
        if (_target == target) return;
        Clear();
        _target = target;
        _frame = frame;
        _additionalFrame = additionalFrame;
        _direction = direction;
        _normalScale = _appliedScale = target.localScale;
        _startedAt = Time.unscaledTime;
        enabled = true;
    }

    internal void Clear() => enabled = false;

    protected override void OnDisable()
    {
        // 표시 크기 설정이 중간에 바뀌면 HUD가 적용한 최신 배율을 보존합니다.
        if (_target != null && _target.localScale == _appliedScale) _target.localScale = _normalScale;
        _target = null;
        _bounds = default;
        base.OnDisable();
    }

    private void LateUpdate()
    {
        if (_target == null || !_target.gameObject.activeInHierarchy)
        {
            Clear();
            return;
        }
        if (_target.localScale != _appliedScale) _normalScale = _target.localScale;
        float elapsed = Time.unscaledTime - _startedAt;
        float progress = Mathf.Clamp01(elapsed / ZoomSeconds);
        _appliedScale = _normalScale * Mathf.SmoothStep(1f, ZoomFactor, progress);
        _target.localScale = _appliedScale;

        Vector2 min = Vector2.positiveInfinity;
        Vector2 max = Vector2.negativeInfinity;
        Include(_frame, ref min, ref max);
        if (_additionalFrame != null) Include(_additionalFrame, ref min, ref max);
        Rect view = rectTransform.rect;
        min = Vector2.Max(view.min + Vector2.one * 3, min - Vector2.one * 6);
        max = Vector2.Min(view.max - Vector2.one * 3, max + Vector2.one * 6);
        _bounds = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        float phase = Mathf.Repeat(elapsed, ArrowCycleSeconds) / ArrowCycleSeconds;
        _arrowGap = ArrowNearestGap + ArrowTravel * (.5f + .5f * Mathf.Cos(phase * 2f * Mathf.PI));
        SetVerticesDirty();
    }

    private void Include(RectTransform frame, ref Vector2 min, ref Vector2 max)
    {
        frame.GetWorldCorners(_corners);
        foreach (Vector3 corner in _corners)
        {
            var point = (Vector2)rectTransform.InverseTransformPoint(corner);
            min = Vector2.Min(min, point);
            max = Vector2.Max(max, point);
        }
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        if (_bounds.width <= 0 || _bounds.height <= 0) return;

        Vector2 min = _bounds.min;
        Vector2 max = _bounds.max;
        Vector2 topLeft = new(min.x, max.y);
        Vector2 bottomRight = new(max.x, min.y);
        var border = new Color(color.r, color.g, color.b, .6f);
        Line(mesh, min, topLeft, 2, border);
        Line(mesh, topLeft, max, 2, border);
        Line(mesh, max, bottomRight, 2, border);
        Line(mesh, bottomRight, min, 2, border);

        float radius = Mathf.Abs(_direction.x) * _bounds.width * .5f + Mathf.Abs(_direction.y) * _bounds.height * .5f;
        Vector2 tip = _bounds.center - _direction * (radius + _arrowGap);
        Vector2 back = -_direction * 14f;
        Vector2 side = Vector2.Perpendicular(_direction) * 11f;
        Line(mesh, tip, tip - _direction * 47f, 5, color);
        Line(mesh, tip, tip + back + side, 5, color);
        Line(mesh, tip, tip + back - side, 5, color);
    }

    private static void Line(VertexHelper mesh, Vector2 start, Vector2 end, float width, Color tone)
    {
        Vector2 normal = Vector2.Perpendicular((end - start).normalized) * (width * .5f);
        int index = mesh.currentVertCount;
        mesh.AddVert(start - normal, tone, Vector2.zero);
        mesh.AddVert(start + normal, tone, Vector2.zero);
        mesh.AddVert(end + normal, tone, Vector2.zero);
        mesh.AddVert(end - normal, tone, Vector2.zero);
        mesh.AddTriangle(index, index + 1, index + 2);
        mesh.AddTriangle(index, index + 2, index + 3);
    }
}
