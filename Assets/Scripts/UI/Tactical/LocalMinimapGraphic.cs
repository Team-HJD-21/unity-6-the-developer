using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using System;

/// <summary>원 안에서만 지도 배율을 조작합니다. 월드 좌표와 플레이어 시야는 그대로입니다.</summary>
public sealed class LocalMinimapGraphic : RawImage, IPointerEnterHandler, IPointerExitHandler,
    IScrollHandler, IPointerClickHandler
{
    private float _defaultRadius = 42f;
    private float _targetRadius = 42f;
    private Texture2D _pointerTexture;
    private bool _ownsCursor;
    private Action _openMap;
    private float _resetAt = float.PositiveInfinity;
    public float Radius { get; private set; } = 42f;
    public float Zoom => _defaultRadius / Radius;
    public bool IsHovered { get; private set; }
    public float Focus { get; private set; }

    public void Configure(float radius, Texture2D pointerTexture, Action openMap = null)
    {
        _defaultRadius = Mathf.Max(1f, radius);
        Radius = _targetRadius = _defaultRadius;
        _pointerTexture = pointerTexture;
        _openMap = openMap;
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

    public void OnPointerClick(PointerEventData data)
    {
        if (!isActiveAndEnabled || !Raycast(data.position, data.pressEventCamera) ||
            data.button != PointerEventData.InputButton.Left) return;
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

    public override bool Raycast(Vector2 screen, Camera eventCamera)
    {
        if (!base.Raycast(screen, eventCamera) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, screen, eventCamera, out var local))
            return false;

        Rect rect = rectTransform.rect;
        if (rect.width <= 0f || rect.height <= 0f) return false;
        Vector2 offset = local - rect.center;
        // 셰이더의 원형 표시와 동일하게 UV 중심에서 반지름을 잽니다.
        var uvOffset = new Vector2(offset.x / rect.width, offset.y / rect.height);
        return uvOffset.sqrMagnitude <= .25f;
    }

    protected override void OnDisable()
    {
        ReleasePointer();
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
