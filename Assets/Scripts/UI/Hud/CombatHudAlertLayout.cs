using TeamHJD.Game.Presentation;
using UnityEngine;

/// <summary>Alert가 현재 열려 있는 스킬 선택과 명령 조작을 가리지 않도록 배치합니다.</summary>
[DefaultExecutionOrder(1000)]
public sealed class CombatHudAlertLayout : MonoBehaviour
{
    public PlayerSkillHud Hud;
    public CombatSkillPicker Picker;
    public RectTransform CompactTooltip;
    [Min(0)] public float CollisionPadding = 6;
    public AlertStripView View;
    private Canvas _canvas;
    private float _nextSearch;
    private bool _reserved;
    private TacticalCommandController _tactical;
    private float _nextTacticalSearch;
    private readonly Vector3[] _corners = new Vector3[4];

    private void LateUpdate() => RefreshLayout();
    public void RefreshLayout()
    {
        if (View == null && Time.unscaledTime >= _nextSearch)
        { _nextSearch = Time.unscaledTime + .5f; View = FindFirstObjectByType<AlertStripView>(); }
        if (View == null || Hud == null || Picker == null) return;
        if (_canvas == null) _canvas = Hud.GetComponent<Canvas>();
        if(_tactical==null && Time.unscaledTime>=_nextTacticalSearch)
        {
            _nextTacticalSearch=Time.unscaledTime+.5f;
            foreach(var tactical in FindObjectsByType<TacticalCommandController>(FindObjectsSortMode.None))
                if(tactical.gameObject.scene==Hud.gameObject.scene){_tactical=tactical;break;}
        }
        if(_tactical!=null && _tactical.IsOpen)
        {
            View.ResetBottomClearance(); _reserved=true;
            var tactical=_tactical.View;
            for(int pass=0;pass<3;pass++)
            {
                Avoid(tactical.Dock,true); Avoid(tactical.UpgradeDrawer,true);
                Avoid(tactical.VitalsStrip,true);
                Avoid(tactical.Overview.parent as RectTransform,true);
                Avoid(tactical.AutoActivate.transform as RectTransform,true);
                Avoid(tactical.BatchActivate.transform as RectTransform,true);
                Avoid(tactical.BatchDeactivate.transform as RectTransform,true);
                Avoid(tactical.SelectMultiple.transform as RectTransform,true);
            }
            return;
        }
        if (!Hud.AreCombatControlsVisible || !_canvas.enabled)
        { ResetReservation(); return; }

        View.ResetBottomClearance(); _reserved = true;
        for (int pass = 0; pass < 3; pass++)
        {
            Avoid(Hud.SlotRect(0), Picker.CompactGroup.alpha > .001f);
            Avoid(Hud.SlotRect(1), Picker.CompactGroup.alpha > .001f);
            foreach (var arrow in Picker.EmptySlotArrows)
                Avoid(arrow.rectTransform, arrow.enabled);
            Avoid(Picker.PickerRect, Picker.PickerGroup != null && Picker.PickerGroup.alpha > .001f);
            Avoid(CompactTooltip, CompactTooltip != null && CompactTooltip.gameObject.activeInHierarchy);
            Avoid(Picker.TooltipRect, Picker.TooltipGroup != null && Picker.TooltipGroup.alpha > .001f);
            Avoid(Picker.PlacementHint != null ? Picker.PlacementHint.rectTransform : null, Picker.PlacementHint != null && Picker.PlacementHint.enabled);
        }
    }
    private void Avoid(RectTransform target, bool visible)
    {
        if (!visible || target == null || !target.gameObject.activeInHierarchy) return;
        Rect obstacle = ScreenRect(target), alert = ScreenRect((RectTransform)View.transform);
        float padding = CollisionPadding * _canvas.scaleFactor;
        obstacle.xMin -= padding; obstacle.xMax += padding;
        obstacle.yMin -= padding; obstacle.yMax += padding;
        if (obstacle.Overlaps(alert)) View.SetScreenBottomClearance(obstacle.yMax);
    }
    private Rect ScreenRect(RectTransform rect)
    {
        rect.GetWorldCorners(_corners); Camera camera = UiCamera(rect);
        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity), max = new(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var corner in _corners)
        { Vector2 point = RectTransformUtility.WorldToScreenPoint(camera, corner); min = Vector2.Min(min, point); max = Vector2.Max(max, point); }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }
    private static Camera UiCamera(RectTransform rect)
    {
        var canvas = rect.GetComponentInParent<Canvas>();
        return canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
    }
    private void ResetReservation()
    { if (_reserved && View != null) View.ResetBottomClearance(); _reserved = false; }
    private void OnDisable() => ResetReservation();
    private void OnDestroy() => ResetReservation();
}
