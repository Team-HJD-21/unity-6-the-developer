using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class SkillTreePan : MonoBehaviour, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler
{
    private ScrollRect _scroll;
    private RectTransform _view;
    private Vector2 _origin, _press;
    private int? _pointer;
    private float _target = 1, _velocity;
    private Vector2 _cursor;

    private const float Padding = 190;
    private float _initialScale = .86f;
    private const float MinWirePixels = 2f, MinFramePixels = 1f;
    private readonly System.Collections.Generic.List<RectTransform> _wires = new();
    private readonly System.Collections.Generic.List<RectTransform> _frameFills = new();
    private float _lastPixelScale;

    internal void ConfigureResearch(RectTransform graph)
    {
        _initialScale = .675f;
        foreach (RectTransform child in graph)
        {
            if (child.rect.width == 2 || child.rect.height == 2) _wires.Add(child);
            if (child.Find("Inset") is not RectTransform inset) continue;
            _frameFills.Add(inset);
            if (child.Find("Unavailable") is RectTransform shade) _frameFills.Add(shade); // 잠금 표시도 테두리 안쪽에 맞춘다.
        }
        ResetZoom();
    }

    private void ApplyScale(float scale)
    {
        _scroll.content.localScale = Vector3.one * scale;
        UpdateResearchStrokes();
    }

    private void UpdateResearchStrokes()
    {
        if (_wires.Count == 0) return;
        float pixels = _scroll.content.lossyScale.x; // 화면 캔버스, 창 맞춤, 연구 줌이 모두 적용된 배율이다.
        if (pixels <= 0 || Mathf.Approximately(pixels, _lastPixelScale)) return;
        _lastPixelScale = pixels;

        float thickness = Mathf.Max(1f, MinWirePixels / (2f * pixels));
        foreach (var wire in _wires)
            wire.localScale = wire.rect.width == 2 ? new Vector3(thickness, 1, 1) : new Vector3(1, thickness, 1);

        float shrink = 2f * Mathf.Max(0f, MinFramePixels / pixels - 2f); // 바깥 프레임과 클릭 범위는 고정하고 양쪽 안쪽 면만 줄인다.
        foreach (var fill in _frameFills)
        {
            var size = fill.rect.size;
            fill.localScale = new Vector3(Mathf.Max(0, 1f - shrink / size.x), Mathf.Max(0, 1f - shrink / size.y), 1f);
        }
    }

    internal void ResetZoom()
    {
        _target = _initialScale;
        _velocity = 0;
        ApplyScale(_target);
        _scroll.content.anchoredPosition = ClampPosition(new Vector2(
            (_scroll.content.rect.width * .5f - Padding) * _target, -_scroll.content.rect.height * _target * .5f));
    }

    internal void Bind(ScrollRect scroll)
    {
        _scroll = scroll;
        _view = scroll.viewport;
        scroll.scrollSensitivity = 0;
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        _view.GetComponent<Image>().raycastTarget = true;
        ResetZoom();
    }

    public void OnBeginDrag(PointerEventData data)
    {
        if (data.button == PointerEventData.InputButton.Left)
        {
            _scroll.OnBeginDrag(data);
            return;
        }
        if (data.button != PointerEventData.InputButton.Right ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(_view, data.pressPosition, data.pressEventCamera, out _press)) return;
        _scroll.StopMovement();
        _origin = _scroll.content.anchoredPosition;
        _pointer = data.pointerId;
    }

    public void OnDrag(PointerEventData data)
    {
        if (data.button == PointerEventData.InputButton.Left)
        {
            _scroll.OnDrag(data);
            return;
        }
        if (_pointer != data.pointerId || data.button != PointerEventData.InputButton.Right ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(_view, data.position, data.pressEventCamera, out var point)) return;
        var content = _scroll.content;
        var offset = _origin + point - _press;
        content.anchoredPosition = ClampPosition(offset);
    }

    public void OnScroll(PointerEventData data)
    {
        if (data.scrollDelta.y == 0 ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(_view, data.position, data.enterEventCamera, out var cursor)) return;

        _scroll.StopMovement();
        _cursor = cursor - new Vector2(_view.rect.xMin, _view.rect.yMax); // 확대 중에도 커서 아래의 연구 노드 위치를 유지
        float minimum = Mathf.Min(.5f, Mathf.Min(_view.rect.width / _scroll.content.rect.width,
            .92f * _view.rect.height / _scroll.content.rect.height));
        float factor = Mathf.Pow(1.14f, Mathf.Clamp(data.scrollDelta.y, -3, 3));
        _target = Mathf.Clamp(_target * factor, minimum, 2.5f);
        data.Use();
    }

    private void LateUpdate()
    {
        var content = _scroll.content;
        float oldScale = content.localScale.x;
        if (oldScale == _target)
        {
            UpdateResearchStrokes(); // 줌이 그대로여도 해상도나 창 크기가 바뀔 수 있다.
            return;
        }
        float scale = Mathf.SmoothDamp(oldScale, _target, ref _velocity, .105f,
            Mathf.Infinity, Mathf.Min(Time.unscaledDeltaTime, .05f));
        if (Mathf.Abs(scale - _target) < .0001f)
        {
            scale = _target;
            _velocity = 0;
        }
        var before = content.anchoredPosition;
        var anchor = _cursor + (before - _cursor) * (scale / oldScale);
        ApplyScale(scale);
        content.anchoredPosition = ClampPosition(anchor);
        if (_pointer.HasValue) _origin += content.anchoredPosition - before;
    }

    private Vector2 ClampPosition(Vector2 offset)
    {
        var content = _scroll.content;
        float scale = content.localScale.x;
        Vector2 center = new Vector2(_view.rect.width, -_view.rect.height) * .5f;
        float dx = Mathf.Max(0, (content.rect.width - Padding * 2) * scale - _view.rect.width) * .5f;
        float dy = Mathf.Max(0, content.rect.height * scale - _view.rect.height) * .5f;
        offset.x = Mathf.Clamp(offset.x, center.x - dx, center.x + dx);
        offset.y = Mathf.Clamp(offset.y, center.y - dy, center.y + dy);
        return offset;
    }

    public void OnEndDrag(PointerEventData data)
    {
        if (data.button == PointerEventData.InputButton.Left) _scroll.OnEndDrag(data);
        if (_pointer == data.pointerId) _pointer = null;
    }

    private void OnDisable()
    {
        _pointer = null;
        _velocity = 0;
        if (_scroll != null && _scroll.content != null) _target = _scroll.content.localScale.x;
    }
}
