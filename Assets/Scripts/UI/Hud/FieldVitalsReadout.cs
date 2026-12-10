using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.UI;

/// <summary>승인된 Field HUD에 실제 플레이어·CU 수치와 변화 시점을 전달합니다.</summary>
internal sealed class FieldVitalsReadout
{
    private static readonly Color Muted = new(.70f, .74f, .69f);
    private static readonly Color Warning = new(1f, .59f, .49f);
    private readonly CombatVitalsGroup _owner;
    private readonly FieldVitalsFace _face;
    private readonly Image _pinGlyph;
    private readonly ValueChange _healthChange = new();
    private readonly ValueChange _powerChange = new();
    private readonly PowerSpendFeedback _powerSpend = new();
    private int _pendingPower;
    public bool HasRecentChange => _healthChange.IsVisible(Time.unscaledTime);

    public FieldVitalsReadout(CombatVitalsGroup owner)
    {
        _owner = owner;
        bool control = owner.RightEdge && owner.Secondary != null;
        Vector2 size = control ? new(FieldHudLayout.ControlWidth, FieldHudLayout.ControlHeight) :
            new(FieldHudLayout.PlayerVitalsWidth, FieldHudLayout.VitalsHeight);
        var root = (RectTransform)owner.transform;
        root.anchorMin = root.anchorMax = control ? Vector2.right : Vector2.zero;
        root.pivot = control ? Vector2.one : Vector2.up;
        root.sizeDelta = size;
        owner.Slide.anchorMin = owner.Slide.anchorMax = owner.Slide.pivot = Vector2.up;
        owner.Slide.sizeDelta = size;

        var oldOwner = owner.Slide.Find("Owner")?.GetComponent<Image>();
        Sprite emblem = oldOwner != null ? oldOwner.sprite : null;
        if (oldOwner != null) oldOwner.gameObject.SetActive(false);
        if (owner.Slide.Find("Power glyph") is Transform oldPower) oldPower.gameObject.SetActive(false);
        if (owner.Slide.Find("Vitals edge") is Transform oldEdge) oldEdge.gameObject.SetActive(false);
        HideOldBar(owner.Primary);
        if (owner.Secondary != null) HideOldBar(owner.Secondary);
        _face = new FieldVitalsFace(owner.Slide, control, emblem, owner.Style.Get("stat_health"),
            owner.Style.Get("stat_power"), owner.Style.BodyFont);
        // 읽기 전용 바탕도 월드 발사와 지도 선택까지 클릭을 통과시키지 않습니다.
        _face.Backing.raycastTarget = true;
        _face.Backing.transform.SetAsFirstSibling();
        if (!control) _pinGlyph = ConfigurePin(owner, new Vector2(size.x - 13, -10));
    }

    public void Present(int pendingPower, float recentHit, bool preview = false)
    {
        float now = Time.unscaledTime;
        bool inspect = preview || _owner.HasPointerFocus;
        var health = _owner.Primary;
        _healthChange.Sample(health.Current, health.Maximum, now);
        bool critical = health.Maximum > 0 && health.Current <= health.Maximum * .25f;
        _face.ShowHealth(health.Current, health.Maximum, inspect || _healthChange.IsVisible(now),
            _healthChange.DeltaAt(now), critical, animate: !preview);
        _face.Health.Set(health.Fill.fillAmount, Color.Lerp(MissionUiArt.Health, Warning, recentHit * .7f),
            trail: health.DamageTrail != null ? health.DamageTrail.fillAmount : 0,
            shield: health.Shield > 0 && health.ShieldFill != null ? health.ShieldFill.fillAmount : 0);
        _healthChange.PaintGain(_face.Health, Mathf.Max(health.Maximum, (float)health.Current + health.Shield), now);

        if (_face.Power != null)
        {
            var power = _owner.Secondary;
            if (pendingPower > _pendingPower && power.Current >= _powerChange.Current)
                _powerChange.ClearDelta();
            bool credited = (_pendingPower > 0 || pendingPower > 0) && power.Current > _powerChange.Current;
            _powerChange.Sample(power.Current, power.Maximum, now, showDelta: !credited);
            _pendingPower = pendingPower;
            _powerSpend.Sample(power.Current, power.Maximum, now);
            float balance = power.Fill.fillAmount;
            float projected = power.Maximum > 0 ? (power.Current + (float)pendingPower) / power.Maximum : balance;
            _face.Power.SetPower(balance, _powerSpend.Trail(balance), projected);
            _powerChange.PaintGain(_face.Power, power.Maximum, now);
            _face.ShowPower(power.Current, power.Maximum, inspect || pendingPower > 0 || _powerChange.IsVisible(now),
                _powerChange.DeltaAt(now), pendingPower, animate: !preview);
        }
        if (_pinGlyph != null) _pinGlyph.color = _owner.IsPinned ? _owner.Style.Accent : Muted;
    }

    public void ResetFeedback()
    {
        _healthChange.Clear();
        _powerChange.Clear();
        _pendingPower = 0;
        _powerSpend.Sample(0, 0, Time.unscaledTime);
        _face.ShowHealth(0, 0, false);
        if (_face.Power != null) _face.ShowPower(0, 0, false);
    }

    private static void HideOldBar(CombatVitalsBar bar)
    {
        if (!bar.TryGetComponent<CanvasGroup>(out var previous)) previous = bar.gameObject.AddComponent<CanvasGroup>();
        previous.alpha = 0;
        previous.blocksRaycasts = false;
    }

    private static Image ConfigurePin(CombatVitalsGroup owner, Vector2 position)
    {
        var pin = (RectTransform)owner.Pin.transform;
        FieldVitalsFace.Place(pin, position, new Vector2(18, 18));
        foreach (var graphic in pin.GetComponentsInChildren<Graphic>(true))
        {
            graphic.enabled = false;
            graphic.raycastTarget = false;
        }
        if (!pin.TryGetComponent<Image>(out var surface)) surface = pin.gameObject.AddComponent<Image>();
        surface.enabled = true;
        surface.raycastTarget = true;
        MissionUiArt.UseSprite(surface, owner.Style.Get("button_surface"), new Color(.86f, .89f, .87f, .75f));
        var icon = new GameObject("Pin glyph", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).GetComponent<Image>();
        icon.rectTransform.SetParent(pin, false);
        icon.rectTransform.sizeDelta = Vector2.one * 12;
        icon.sprite = owner.Style.Get("pin");
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        var button = pin.GetComponent<Button>();
        if (button == null) button = pin.gameObject.AddComponent<Button>();
        button.targetGraphic = surface;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(owner.TogglePin);
        pin.SetAsLastSibling();
        return icon;
    }

    private sealed class ValueChange
    {
        private const float HoldSeconds = 3f;
        private const float GainSeconds = .42f;
        private int _maximum, _delta;
        private float _until;
        private int _gainStart;
        private float _gainAt = float.NegativeInfinity;
        public int Current { get; private set; }

        public void Sample(int current, int maximum, float now, bool showDelta = true)
        {
            if (current == Current && maximum == _maximum) return;
            if (_maximum > 0 && maximum > 0)
            {
                int change = showDelta && _maximum == maximum ? current - Current : 0;
                _delta = change != 0 && IsVisible(now) && (_delta > 0) == (change > 0) ? _delta + change : change;
                _until = now + HoldSeconds;
                _gainStart = Current;
                _gainAt = _maximum == maximum && current > Current ? now : float.NegativeInfinity;
            }
            else { _delta = 0; _until = 0; _gainAt = float.NegativeInfinity; }
            Current = current;
            _maximum = maximum;
        }

        public bool IsVisible(float now) => now < _until;
        public int DeltaAt(float now) => IsVisible(now) ? _delta : 0;
        public void ClearDelta() => _delta = 0;

        public void PaintGain(MissionMeter meter, float capacity, float now)
        {
            float amount = Mathf.Clamp01(1 - (now - _gainAt) / GainSeconds);
            meter.SetGain(amount > 0 && capacity > 0 ? _gainStart / capacity : 0, amount);
        }

        public void Clear()
        {
            Current = _maximum = _delta = 0;
            _until = 0;
            _gainAt = float.NegativeInfinity;
        }
    }
}

/// <summary>같은 CU의 확정 가용 전력이 감소했을 때 직전 구간을 잠깐 남깁니다.</summary>
internal sealed class PowerSpendFeedback
{
    private const float Duration = .62f;
    private int _current, _maximum;
    private float _from, _elapsed = Duration, _lastSample;

    internal void Sample(int current, int maximum, float now)
    {
        // 한 프레임이 밀려도 표시를 한꺼번에 끝내지 않습니다. 같은 프레임의 중복 갱신은 진행하지 않습니다.
        _elapsed = Mathf.Min(Duration, _elapsed + Mathf.Clamp(now - _lastSample, 0, .05f));
        _lastSample = now;
        if (maximum <= 0 || maximum != _maximum || current > _current)
            _elapsed = Duration;
        else if (current < _current)
        {
            _from = Trail(_current / (float)maximum);
            _elapsed = 0;
        }
        _current = current;
        _maximum = maximum;
    }

    internal float Trail(float balance) => Mathf.Lerp(balance, Mathf.Max(balance, _from), Pulse);
    private float Pulse => 1 - Mathf.SmoothStep(0, 1, _elapsed / Duration);
}
