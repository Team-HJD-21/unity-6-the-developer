// Player와 CU의 독립 자동/고정 표시를 처리합니다. CU의 두 바는 같은 이 인스턴스에 속합니다.
using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;

public sealed class CombatVitalsGroup : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public CombatHudStyle Style;
    public RectTransform Slide;
    public CanvasGroup Group;
    public CombatVitalsBar Primary, Secondary;
    public TMP_Text Details;
    public GameObject Pin;
    public bool RightEdge;
    public bool StartPinned = true;
    public bool IsPinned { get; private set; }
    internal bool HasPointerFocus => _pointerInside || _hover != null;
    private bool KeepControlUnitVisible => RightEdge && Secondary != null;
    internal bool BattleReadout { get; set; }
    public float Visibility => _motion.Value;
    public bool HasSource => Primary.Maximum > 0 || (Secondary != null && Secondary.Maximum > 0);
    private readonly CombatHudTransition _motion = new();
    private float _visibleUntil;
    private CombatVitalsBar _hover;
    private bool _contextVisible = true;
    private bool _pointerInside;
    private float _hitAt = float.NegativeInfinity;
    private FieldVitalsReadout _readout;
    private int _pendingPower;
    public void NotifyDamage() { if (_contextVisible) _hitAt = Time.unscaledTime; }

    public void SetContextVisible(bool visible)
    {
        if (_contextVisible == visible) return;
        _contextVisible = visible;
        if (!visible)
        {
            _hover = null; _pointerInside = false; _motion.Snap(0); Apply(0);
            Pin.SetActive(false); Details.enabled = false;
        }
    }

    private void Awake()
    {
        if (Style != null)
            _readout = new FieldVitalsReadout(this);
        IsPinned = StartPinned;
        _motion.Snap(0);
        Apply(0);
    }
    public void SetPrimary(int current, int maximum) => Set(Primary, current, maximum);
    public void SetSecondary(int current, int maximum) { if (Secondary != null) Set(Secondary, current, maximum); }
    public void ShowPendingPower(int pending) => _pendingPower = Mathf.Max(0, pending);
#if UNITY_EDITOR
    // 에디터에서 실제 필드 미터를 설정 미리보기의 비대화형 파츠로 굽습니다.
    public void RenderPreview(int health, int maximum, int availablePower, int maximumPower)
    {
        _readout ??= new FieldVitalsReadout(this);
        SetPrimary(health, maximum);
        SetSecondary(availablePower, maximumPower);
        IsPinned = StartPinned;
        Group.alpha = 1;
        Pin.SetActive(true);
        _readout.Present(0, 0, preview: true);
    }
#endif
    public void PlaceReadout(Vector2 offset, float scale)
    {
        if (_readout != null)
            ((RectTransform)transform).anchoredPosition = offset * scale;
    }
    public void SetPrimaryShield(int shield)
    {
        if (Primary.Shield != shield) _visibleUntil = Time.unscaledTime + Style.AutoHideSeconds;
        Primary.SetShield(shield);
    }
    private void Set(CombatVitalsBar bar, int current, int maximum)
    {
        if (bar.Current != current || bar.Maximum != maximum) _visibleUntil = Time.unscaledTime + Style.AutoHideSeconds;
        bar.Set(current, maximum);
    }
    public void Hover(CombatVitalsBar bar, bool over)
    {
        if (over) _hover = bar;
        else if (_hover == bar) _hover = null;
    }
    public void TogglePin()
    {
        if (!HasSource) return;
        IsPinned = !IsPinned;
        _visibleUntil = Time.unscaledTime + Style.AutoHideSeconds;
    }
    public void OnPointerEnter(PointerEventData _) => _pointerInside = true;
    public void OnPointerExit(PointerEventData _) => _pointerInside = false;

    public void Clear()
    {
        IsPinned = StartPinned; _hover = null; _pointerInside = false; _visibleUntil = 0;
        _pendingPower = 0;
        _readout?.ResetFeedback();
        _hitAt = float.NegativeInfinity;
        Primary.SetShield(0); Primary.Set(0, 0); if (Secondary != null) Secondary.Set(0, 0);
        _motion.Snap(0); Apply(0);
    }
    private void LateUpdate()
    {
        bool edge = RightEdge ? GameInput.PointerPosition.x >= Screen.width - Screen.width * .052f : GameInput.PointerPosition.x <= Screen.width * .052f;
        bool critical = Primary.Maximum > 0 && Primary.Current <= Primary.Maximum * .30f;
        _motion.Set(_contextVisible && HasSource && (BattleReadout || KeepControlUnitVisible || IsPinned || edge || _hover != null || _pointerInside || critical ||
            Time.unscaledTime < _visibleUntil || _readout?.HasRecentChange == true) ? 1 : 0, Style.SlideSeconds);
        Apply(_motion.Tick(Time.unscaledDeltaTime));
        Pin.SetActive(!KeepControlUnitVisible && !BattleReadout && !HudPresentationVisibility.IsSuppressed && _contextVisible && HasSource &&
            (_readout != null ? _motion.Value > .8f : IsPinned));
        Details.enabled = _readout == null && !HudPresentationVisibility.IsSuppressed &&
            _hover != null && _hover.Maximum > 0 && _motion.Value > .1f;
        if (Details.enabled) Details.text = $"{_hover.Current} / {_hover.Maximum}" +
            (_hover.Shield > 0 ? $"  <color=#6EC9FF>+{_hover.Shield}</color>" : "");
        _readout?.Present(_pendingPower, Mathf.Clamp01(1f - (Time.unscaledTime - _hitAt) / .85f));
    }
    private void Apply(float progress)
    {
        float elapsed = Time.unscaledTime - _hitAt;
        float shake = 1 - Mathf.SmoothStep(0, 1, elapsed / .32f);
        Vector2 offset = shake > 0 && !RightEdge && _readout == null
            ? new Vector2(Mathf.Sin(elapsed * 81) * 3 * shake, Mathf.Sin(elapsed * 57) * 1.5f * shake)
            : Vector2.zero;
        Slide.anchoredPosition = new Vector2((RightEdge ? 120 : -120) * (1 - progress), 0) + offset;
        Group.alpha = HudPresentationVisibility.IsSuppressed ? 0 : progress;
        Group.blocksRaycasts = !HudPresentationVisibility.IsSuppressed && progress > .8f;
    }
    private void OnDisable() => Clear();
}
