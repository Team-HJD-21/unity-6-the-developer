using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

/// <summary>전술 화면의 UI 입력을 처리합니다. 전체도 드래그는 처음 잡은 위치를 유지합니다.</summary>
public sealed class TacticalMapPointer : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler, IPointerEnterHandler, IPointerExitHandler
{
    public bool IsOverview;
    public TacticalHudView View;
    private bool _dragged, _pingClick;
    private Vector2 _start;
    public void OnPointerEnter(PointerEventData e) { if(!IsOverview)View.Owner?.SetMapPointerInside(true); }
    public void OnPointerExit(PointerEventData e) { if(!IsOverview)View.Owner?.SetMapPointerInside(false); }
    public void OnPointerDown(PointerEventData e)
    {
        _start = e.position;
        _dragged = false;
        bool primary = e.button == PointerEventData.InputButton.Left;
        _pingClick = primary && GameInput.TeamPingModifierPressed && View.Owner?.TeamPings?.CanPlace == true;
        if (primary) GameInput.TryConsumePrimaryPointerPress();
        if (_pingClick) View.Owner.BeginMapPing(e.position, IsOverview);
    }
    public void OnPointerClick(PointerEventData e)
    {
        if (_dragged || View.Owner == null) return;
        if (e.button == PointerEventData.InputButton.Middle) return;
        if (e.button == PointerEventData.InputButton.Left && _pingClick)
        {
            e.clickCount = 0;
            e.Use();
            return;
        }
        View.Owner.PointerClick(e.position, IsOverview, e.button == PointerEventData.InputButton.Right);
    }
    public void OnBeginDrag(PointerEventData e)
    {
        _dragged = true;
        if (!_pingClick) View.Owner?.BeginPointerDrag(_start, IsOverview);
    }
    public void OnDrag(PointerEventData e)
    {
        if (!_pingClick)
            View.Owner?.PointerDrag(_start, e.position, e.delta, IsOverview, e.button == PointerEventData.InputButton.Left);
    }
    public void OnEndDrag(PointerEventData e)
    {
        if (!_pingClick) View.Owner?.EndPointerDrag(_start, e.position, IsOverview);
    }
    public void OnScroll(PointerEventData e)
    {
        // UI 모듈이 한 눈금에 적용한 배율을 되돌려 고해상도 휠의 부분 입력도 보존한다.
        float tick = e.currentInputModule is InputSystemUIInputModule module ? Mathf.Abs(module.scrollDeltaPerTick) : 1f;
        if (tick > 0) View.Owner?.ZoomAt(e.scrollDelta.y / tick, e.position, IsOverview);
    }
}
