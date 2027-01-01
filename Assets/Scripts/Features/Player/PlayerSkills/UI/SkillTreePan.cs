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
    private readonly System.Collections.Generic.List<RectTransform> _wires = new();

    internal void ConfigureResearch(RectTransform graph)
    {
        _initialScale = .675f;
        foreach (RectTransform child in graph)
            if (child.rect.width == 2 || child.rect.height == 2) _wires.Add(child);
        ResetZoom();
    }

    private void ApplyScale(float scale)
    {
        _scroll.content.localScale = Vector3.one * scale;
        float thickness = Mathf.Max(1, .55f / scale);
        foreach (var wire in _wires)
            wire.localScale = wire.rect.width == 2 ? new Vector3(thickness, 1, 1) : new Vector3(1, thickness, 1);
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
        if (oldScale == _target) return;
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
