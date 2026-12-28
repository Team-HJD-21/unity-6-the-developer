using UnityEngine;
using UnityEngine.UI;

/// <summary>HUD 안내 중 실제 패널을 확대하고 움직이는 화살표로 가리킵니다.</summary>
// 전술 HUD의 LateUpdate(1100)에서 미니맵 배치까지 확정한 뒤 강조합니다.
[DefaultExecutionOrder(1200)]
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
    private RectTransform _secondFrame;
    private RectTransform _keepAbove;
    private Vector2? _fixedCorner;
    private Vector2 _normalPosition, _appliedPosition;
    private Vector3 _normalScale;
    private Vector3 _appliedScale;
    private Vector2 _direction;
    private float _arrowOffset;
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

    internal void PointAt(RectTransform target, RectTransform frame, Vector2 direction, Vector2? fixedCorner = null,
        float arrowOffset = 0, RectTransform keepAbove = null, RectTransform secondFrame = null)
    {
        if (_target == target)
        {
            _frame = frame;
            _secondFrame = secondFrame;
            _direction = direction;
            _fixedCorner = fixedCorner;
            _arrowOffset = arrowOffset;
            _keepAbove = keepAbove;
            return;
        }
        Clear();
        _target = target;
        _frame = frame;
        _secondFrame = secondFrame;
        _fixedCorner = fixedCorner;
        _keepAbove = keepAbove;
        _normalPosition = _appliedPosition = target.anchoredPosition;
        _direction = direction;
        _arrowOffset = arrowOffset;
        _normalScale = _appliedScale = target.localScale;
        _startedAt = Time.unscaledTime;
        enabled = true;
    }

    internal void Clear() => enabled = false;

    protected override void OnDisable()
    {
        // 표시 크기 설정이 중간에 바뀌면 HUD가 적용한 최신 배율을 보존합니다.
        if (_target != null && _target.localScale == _appliedScale) _target.localScale = _normalScale;
        if (_target != null)
        {
            ReadLayoutPosition();
            _target.anchoredPosition = _normalPosition;
        }
        _target = null;
        _frame = null;
        _secondFrame = null;
        base.OnDisable();
    }

    // 무기판 접힘은 매 프레임 Y만 갱신하므로 두 축을 따로 확인해야 확대 보정이 X에 누적되지 않습니다.
    private void ReadLayoutPosition()
    {
        var position = _target.anchoredPosition;
        if (Mathf.Abs(position.x - _appliedPosition.x) > .01f) _normalPosition.x = position.x;
        if (Mathf.Abs(position.y - _appliedPosition.y) > .01f) _normalPosition.y = position.y;
    }

    private void LateUpdate()
    {
        if (_target == null || _frame == null || !_target.gameObject.activeInHierarchy)
        {
            Clear();
            return;
        }
        if (_target.localScale != _appliedScale) _normalScale = _target.localScale;
        ReadLayoutPosition();
        float elapsed = Time.unscaledTime - _startedAt;
        float progress = Mathf.Clamp01(elapsed / ZoomSeconds);
        // 다른 캔버스에 있는 패널과 화살표를 안내 캔버스의 동일한 좌표계에서 맞춥니다.
        Rect view = rectTransform.rect;
        const float arrowSpace = ArrowNearestGap + ArrowTravel + 47f;
        Vector2 lower = view.min + Vector2.one * 14 + Vector2.Max(_direction, Vector2.zero) * arrowSpace;
        Vector2 upper = view.max - Vector2.one * 14 + Vector2.Min(_direction, Vector2.zero) * arrowSpace;
        if (_keepAbove != null)
        {
            _keepAbove.GetWorldCorners(_corners);
            lower.y = rectTransform.InverseTransformPoint(_corners[1]).y + 10f;
        }
        if (upper.x <= lower.x || upper.y <= lower.y) return;
        float zoom = Mathf.SmoothStep(1f, ZoomFactor, progress);
        _target.localScale = _normalScale * zoom;
        Rect panel = Measure();
        float fit = Mathf.Min(1f, Mathf.Min((upper.x - lower.x) / panel.width, (upper.y - lower.y) / panel.height));
        if (fit < 1f)
        {
            zoom *= fit;
            _target.localScale = _normalScale * zoom;
            panel = Measure();
        }
        _appliedScale = _target.localScale;

        // 제어장치 계기판은 오른쪽 끝, 무기판은 체력바 바로 아래의 윗변을 유지합니다.
        Vector2 pivot = rectTransform.InverseTransformPoint(_target.position);
        Vector2 offset = rectTransform.InverseTransformVector(_target.parent.TransformVector(_normalPosition - _target.anchoredPosition));
        if (_fixedCorner.HasValue)
            offset += (Rect.NormalizedToPoint(panel, _fixedCorner.Value) - pivot) * (1f / zoom - 1f);
        offset.x = Mathf.Clamp(offset.x, lower.x - panel.xMin, upper.x - panel.xMax);
        offset.y = Mathf.Clamp(offset.y, lower.y - panel.yMin, upper.y - panel.yMax);
        _appliedPosition = _target.anchoredPosition +
            (Vector2)_target.parent.InverseTransformVector(rectTransform.TransformVector(offset));
        _target.anchoredPosition = _appliedPosition;
        float phase = Mathf.Repeat(elapsed, ArrowCycleSeconds) / ArrowCycleSeconds;
        _arrowGap = ArrowNearestGap + ArrowTravel * (.5f + .5f * Mathf.Cos(phase * 2f * Mathf.PI));
        SetVerticesDirty();
    }

    private Rect Measure()
    {
        Vector2 min = Vector2.positiveInfinity;
        Vector2 max = Vector2.negativeInfinity;
        ExpandBounds(_frame, ref min, ref max);
        if (_secondFrame != null) ExpandBounds(_secondFrame, ref min, ref max);
        return new Rect(min, max - min);
    }

    private void ExpandBounds(RectTransform frame, ref Vector2 min, ref Vector2 max)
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
        if (_frame == null || !_frame.gameObject.activeInHierarchy) return;

        // Canvas 레이아웃이 끝난 실제 카드 모서리를 다시 읽어 테두리와 화살표를 맞춥니다.
        Rect panel = Measure();
        if (panel.width <= 0 || panel.height <= 0) return;
        Rect bounds = new(panel.min - Vector2.one * 6, panel.size + Vector2.one * 12);

        Vector2 min = bounds.min;
        Vector2 max = bounds.max;
        Vector2 topLeft = new(min.x, max.y);
        Vector2 bottomRight = new(max.x, min.y);
        var border = new Color(color.r, color.g, color.b, .6f);
        Line(mesh, min, topLeft, 2, border);
        Line(mesh, topLeft, max, 2, border);
        Line(mesh, max, bottomRight, 2, border);
        Line(mesh, bottomRight, min, 2, border);

        float radius = Mathf.Abs(_direction.x) * bounds.width * .5f + Mathf.Abs(_direction.y) * bounds.height * .5f;
        Vector2 tip = bounds.center - _direction * (radius + _arrowGap);
        tip.x += bounds.width * _arrowOffset;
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
