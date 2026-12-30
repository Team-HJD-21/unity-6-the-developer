using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System;

/// <summary>원 안에서만 지도 배율을 조작합니다. 월드 좌표와 플레이어 시야는 그대로입니다.</summary>
public sealed class LocalMinimapGraphic : RawImage, IPointerEnterHandler, IPointerExitHandler,
    IScrollHandler, IPointerDownHandler, IPointerClickHandler
{
    private float _defaultRadius = 42f;
    private float _targetRadius = 42f;
    private Texture2D _pointerTexture;
    private bool _ownsCursor;
    private Action _openMap;
    private Action<Vector2> _sharePoint;
    private Func<bool> _canSharePoint;
    private bool _pingClick;
    private float _resetAt = float.PositiveInfinity;
    public float Radius { get; private set; } = 42f;
    public float Zoom => _defaultRadius / Radius;
    public bool IsHovered { get; private set; }
    public float Focus { get; private set; }

    public void Configure(float radius, Texture2D pointerTexture, Action openMap = null,
        Action<Vector2> sharePoint = null, Func<bool> canSharePoint = null)
    {
        _defaultRadius = Mathf.Max(1f, radius);
        Radius = _targetRadius = _defaultRadius;
        _pointerTexture = pointerTexture;
        _openMap = openMap;
        _sharePoint = sharePoint;
        _canSharePoint = canSharePoint;
    }

    public void OnPointerEnter(PointerEventData data)
    {
        if (!Raycast(data.position, data.enterEventCamera)) return;
        IsHovered = true;
        if (_pointerTexture == null) return;
        Cursor.SetCursor(_pointerTexture, new Vector2(11, 11), CursorMode.Auto);
        _ownsCursor = true;
    }

    public void OnPointerExit(PointerEventData data) => ReleasePointer();

    public void OnScroll(PointerEventData data)
    {
        if (!isActiveAndEnabled || !Raycast(data.position, data.enterEventCamera) ||
            Mathf.Approximately(data.scrollDelta.y, 0)) return;
        _targetRadius = Mathf.Clamp(_targetRadius / Mathf.Pow(1.23f, Mathf.Sign(data.scrollDelta.y)),
            _defaultRadius * .40f, _defaultRadius * 2.05f);
        data.Use();
    }

    public void OnPointerDown(PointerEventData data)
    {
        // 동료가 없을 때는 Alt를 누르고 있어도 배율 초기화와 더블클릭을 그대로 사용한다.
        _pingClick = data.button == PointerEventData.InputButton.Left && GameInput.TeamPingModifierPressed &&
            _sharePoint != null && _canSharePoint?.Invoke() == true;
    }

    public void OnPointerClick(PointerEventData data)
    {
        if (!isActiveAndEnabled || data.button != PointerEventData.InputButton.Left ||
            !TryGetNormalizedOffset(data.position, data.pressEventCamera, out var offset)) return;
        if (_pingClick)
        {
            _pingClick = false;
            _resetAt = float.PositiveInfinity;
            _sharePoint?.Invoke(offset * (2 * Radius));
            // 핑 클릭은 뒤따르는 일반 클릭과 묶여 지도 열기로 이어지지 않습니다.
            data.clickCount = 0;
            data.Use();
            return;
        }
        if (data.clickCount == 2)
        {
            _resetAt = float.PositiveInfinity;
            _openMap?.Invoke();
        }
        else if (data.clickCount == 1)
            _resetAt = Time.unscaledTime + .32f;
        data.Use();
    }

    public void Tick(float unscaledDelta)
    {
        if (Time.unscaledTime >= _resetAt)
        {
            _resetAt = float.PositiveInfinity;
            _targetRadius = _defaultRadius;
        }
        Radius = Mathf.Lerp(Radius, _targetRadius, 1 - Mathf.Exp(-18f * unscaledDelta));
        if (Mathf.Abs(Radius - _targetRadius) < .002f) Radius = _targetRadius;
        Focus = Mathf.MoveTowards(Focus, IsHovered ? 1 : 0, unscaledDelta * 8f);
    }

    public override bool Raycast(Vector2 screen, Camera eventCamera) =>
        TryGetNormalizedOffset(screen, eventCamera, out _);

    private bool TryGetNormalizedOffset(Vector2 screen, Camera eventCamera, out Vector2 offset)
    {
        offset = default;
        if (!base.Raycast(screen, eventCamera) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, eventCamera, out var local))
            return false;

        Rect rect = rectTransform.rect;
        if (rect.width <= 0f || rect.height <= 0f) return false;
        Vector2 fromCenter = local - rect.center;
        // 핑 좌표와 입력 판정은 미니맵 셰이더의 같은 원을 사용합니다.
        offset = new Vector2(fromCenter.x / rect.width, fromCenter.y / rect.height);
        return offset.sqrMagnitude <= .25f;
    }

    protected override void OnDisable()
    {
        ReleasePointer();
        _pingClick = false;
        _resetAt = float.PositiveInfinity;
        Focus = 0;
        base.OnDisable();
    }

    private void OnApplicationFocus(bool active)
    {
        if (!active) ReleasePointer();
    }

    private void ReleasePointer()
    {
        IsHovered = false;
        if (!_ownsCursor) return;
        Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
        _ownsCursor = false;
    }

    protected override void OnDestroy()
    {
        ReleasePointer();
        base.OnDestroy();
    }
}
