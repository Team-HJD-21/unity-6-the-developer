using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

/// <summary>전술 화면의 UI 입력을 처리합니다. 전체도 드래그는 처음 잡은 위치를 유지합니다.</summary>
public sealed class TacticalMapPointer : MonoBehaviour, IPointerDownHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IScrollHandler, IPointerEnterHandler, IPointerExitHandler
{
    public bool IsOverview;
    public TacticalHudView View;
    // 포인터 위치와 드래그는 UI 모듈이 버튼별로 저장합니다. 핑은 왼쪽 버튼만 소유합니다.
    private bool _leftPing;
    private bool IsPing(PointerEventData e) => _leftPing && e.button == PointerEventData.InputButton.Left;
    private void OnDisable() => _leftPing = false;
    public void OnPointerEnter(PointerEventData e) { if(!IsOverview)View.Owner?.SetMapPointerInside(true); }
    public void OnPointerExit(PointerEventData e) { if(!IsOverview)View.Owner?.SetMapPointerInside(false); }
    public void OnPointerDown(PointerEventData e)
    {
        if (e.button != PointerEventData.InputButton.Left) return;
        _leftPing = GameInput.TeamPingModifierPressed && View.Owner?.TeamPings?.CanPlace == true;
        GameInput.TryConsumePrimaryPointerPress();
        if (_leftPing) View.Owner.BeginMapPing(e.position, IsOverview);
    }
    public void OnPointerClick(PointerEventData e)
    {
        if (e.dragging || e.button == PointerEventData.InputButton.Middle || View.Owner == null) return;
        if (IsPing(e))
        {
            _leftPing = false;
            e.clickCount = 0;
            e.Use();
            return;
        }
        View.Owner.PointerClick(e.position, IsOverview, e.button == PointerEventData.InputButton.Right);
    }
    public void OnBeginDrag(PointerEventData e)
    {
        e.eligibleForClick = false;
        if (!IsPing(e)) View.Owner?.BeginPointerDrag(e.pressPosition, IsOverview);
    }
    public void OnDrag(PointerEventData e)
    {
        if (!IsPing(e))
            View.Owner?.PointerDrag(e.pressPosition, e.position, e.delta, IsOverview, e.button == PointerEventData.InputButton.Left);
    }
    public void OnEndDrag(PointerEventData e)
    {
        // 오른쪽·가운데 버튼의 이동을 끝낼 때 왼쪽 선택 영역을 확정하지 않습니다.
        if (e.button != PointerEventData.InputButton.Left) return;
        if (!_leftPing) View.Owner?.EndPointerDrag(e.pressPosition, e.position, IsOverview);
        _leftPing = false;
    }
    public void OnScroll(PointerEventData e)
    {
        // UI 모듈이 한 눈금에 적용한 배율을 되돌려 고해상도 휠의 부분 입력도 보존한다.
        float tick = e.currentInputModule is InputSystemUIInputModule module ? Mathf.Abs(module.scrollDeltaPerTick) : 1f;
        if (tick > 0) View.Owner?.ZoomAt(e.scrollDelta.y / tick, e.position, IsOverview);
    }
}
