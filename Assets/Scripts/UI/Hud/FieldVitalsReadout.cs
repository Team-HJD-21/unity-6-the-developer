using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>기존 미터와 실제 수치를 같은 프레임 안에 표시합니다.</summary>
internal sealed class FieldVitalsReadout
{
    private static readonly Color Muted = new(.70f, .74f, .69f);
    private static readonly Color Warning = new(1f, .59f, .49f);
    private static readonly Color Shield = new(.52f, .81f, 1f);
    private readonly CombatVitalsGroup _owner;
    private readonly bool _isControlUnit;
    private readonly Image _pinGlyph, _emblem;
    private readonly MissionMeter _healthCells, _powerCells;
    private readonly TMP_Text _hp, _power, _recovery, _shield;
    private int _hpNow = -1, _hpMax = -1, _shieldNow = -1;
    private int _powerNow = -1, _powerMax = -1, _pending = -1;
    private bool _danger;

    public FieldVitalsReadout(CombatVitalsGroup owner)
    {
        _owner = owner;
        _isControlUnit = owner.RightEdge && owner.Secondary != null;
        Vector2 size = _isControlUnit ? new(FieldHudLayout.ControlWidth, FieldHudLayout.ControlHeight) :
            new(FieldHudLayout.PlayerVitalsWidth, FieldHudLayout.VitalsHeight);
        var root = (RectTransform)owner.transform;
        root.anchorMin = root.anchorMax = _isControlUnit ? Vector2.right : Vector2.zero;
        root.pivot = _isControlUnit ? Vector2.one : Vector2.up;
        root.sizeDelta = size;
        owner.Slide.anchorMin = owner.Slide.anchorMax = owner.Slide.pivot = Vector2.up;
        owner.Slide.sizeDelta = size;

        Vector2 center = new(size.x * .5f, -size.y * .5f);
        Image backing = Graphic<Image>("Vitals backing", center, size);
        MissionUiArt.UseSprite(backing, MissionUiArt.Shell, new Color(1, 1, 1, .92f));
        // 읽기 전용 바탕도 월드 발사와 지도 선택까지 클릭을 통과시키지 않습니다.
        backing.raycastTarget = true;
        backing.transform.SetAsFirstSibling();

        var emblem = owner.Slide.Find("Owner") as RectTransform;
        if (emblem != null)
        {
            float icon = _isControlUnit ? 46 : 40;
            Place(emblem, new Vector2(_isControlUnit ? 33 : 29, -size.y * .5f), new Vector2(icon, icon));
            _emblem = emblem.GetComponent<Image>();
            if (_emblem != null) _emblem.preserveAspect = true;
        }
        _pinGlyph = ConfigurePin(owner, new Vector2(size.x - 20, -19));

        if (_isControlUnit)
        {
            _hp = Label("CU health value", "", new Vector2(70, -23), 146, 22, true, owner.Style.Text);
            _power = Label("CU power value", "", new Vector2(103, -62), 137, 19, true, owner.Style.Power);
            _recovery = Label("CU recovering power", "", new Vector2(91, -90), 149, 15, true, owner.Style.Power);
            var bolt = Graphic<Image>("Power glyph", new Vector2(77, -62), new Vector2(19, 19));
            bolt.sprite = owner.Style.Get("stat_power");
            bolt.color = owner.Style.Power;
            bolt.preserveAspect = true;
            _healthCells = PlaceMeter(owner.Primary, "CU health cells", new Vector2(154.5f, -42), new Vector2(177, 12));
            _powerCells = PlaceMeter(owner.Secondary, "CU power cells", new Vector2(154.5f, -76), new Vector2(177, 10));
        }
        else
        {
            _shield = Label("Player shield value", "", new Vector2(62, -22), 64, 19, false, Shield);
            _hp = Label("Player health value", "", new Vector2(115, -22), 150, 25, true, owner.Style.Text);
            _healthCells = PlaceMeter(owner.Primary, "Player health cells", new Vector2(179.5f, -41), new Vector2(243, 14));
        }
    }

    public void Present(int pendingPower, float recentHit, bool preview = false)
    {
        var health = _owner.Primary;
        if (_hpNow != health.Current || _hpMax != health.Maximum)
        {
            _hpNow = health.Current;
            _hpMax = health.Maximum;
            _hp.text = Value(_hpNow, _hpMax);
            _danger = health.Maximum > 0 && health.Current <= health.Maximum * .30f;
            _hp.color = _danger ? Warning : _owner.Style.Text;
        }
        if (_isControlUnit) PresentControlUnit(pendingPower);
        else PresentPlayer(health.Shield);
        bool detail = preview || _owner.BattleReadout || _owner.HasPointerFocus || _danger || recentHit > .01f;
        _hp.enabled = detail;
        if (_power != null) _power.enabled = detail || pendingPower > 0 || _powerNow < _powerMax * .2f;
        _healthCells.Set(health.Fill.fillAmount, Color.Lerp(MissionUiArt.Health, Warning, recentHit * .7f),
            trail: health.DamageTrail != null ? health.DamageTrail.fillAmount : 0,
            shield: health.Shield > 0 && health.ShieldFill != null ? health.ShieldFill.fillAmount : 0);
        if (_powerCells != null) _powerCells.Set(_owner.Secondary.Fill.fillAmount, MissionUiArt.Power, cells: 6);
        _pinGlyph.color = _owner.IsPinned ? _owner.Style.Accent : Muted;
        if (_emblem != null) _emblem.color = Color.Lerp(_owner.Style.Text, Warning, Mathf.Max(_danger ? .75f : 0, recentHit));
    }

    private void PresentPlayer(int shield)
    {
        if (_shieldNow == shield) return;
        _shieldNow = shield;
        _shield.text = shield > 0 ? $"+{shield}" : "";
    }

    private void PresentControlUnit(int pendingPower)
    {
        var power = _owner.Secondary;
        if (_powerNow != power.Current || _powerMax != power.Maximum || _pending != pendingPower)
        {
            _powerNow = power.Current;
            _powerMax = power.Maximum;
            _pending = pendingPower;
            _power.text = Value(_powerNow, _powerMax);
            _recovery.text = pendingPower > 0 ? $"+{pendingPower} 회수 대기" : "";
        }
    }

    private static string Value(int current, int maximum) => maximum > 0 ? $"{current} / {maximum}" : "—";

    private Image ConfigurePin(CombatVitalsGroup owner, Vector2 position)
    {
        var pin = (RectTransform)owner.Pin.transform;
        Place(pin, position, new Vector2(24, 24));
        foreach (var graphic in pin.GetComponentsInChildren<Graphic>(true))
        {
            graphic.enabled = false;
            graphic.raycastTarget = false;
        }
        var surface = pin.GetComponent<Image>();
        if (surface == null) surface = pin.gameObject.AddComponent<Image>();
        surface.enabled = true;
        surface.raycastTarget = true;
        surface.sprite = owner.Style.Get("button_surface");
        surface.type = Image.Type.Sliced;
        surface.color = new Color(.86f, .89f, .87f, .75f);

        var icon = Graphic<Image>("Pin glyph", position, new Vector2(16, 16));
        icon.rectTransform.SetParent(pin, false);
        icon.rectTransform.anchorMin = icon.rectTransform.anchorMax = Vector2.one * .5f;
        icon.rectTransform.anchoredPosition = Vector2.zero;
        icon.sprite = owner.Style.Get("pin");
        icon.preserveAspect = true;
        var button = pin.gameObject.AddComponent<Button>();
        button.targetGraphic = surface;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(owner.TogglePin);
        return icon;
    }

    private MissionMeter PlaceMeter(CombatVitalsBar bar, string name, Vector2 center, Vector2 size)
    {
        if (!bar.TryGetComponent<CanvasGroup>(out var previous))
            previous = bar.gameObject.AddComponent<CanvasGroup>();
        previous.alpha = 0;
        previous.blocksRaycasts = false;
        return Graphic<MissionMeter>(name, center, size);
    }

    private TMP_Text Label(string name, string caption, Vector2 position, float width, float fontSize,
        bool rightAligned, Color color)
    {
        var label = Graphic<TextMeshProUGUI>(name, position + new Vector2(width * .5f, 0), new Vector2(width, 25));
        label.font = _owner.Style.BodyFont;
        label.fontSize = fontSize;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.alignment = rightAligned ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.MidlineLeft;
        label.color = color;
        label.text = caption;
        return label;
    }

    private T Graphic<T>(string name, Vector2 position, Vector2 size) where T : Graphic
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)child.transform;
        rect.SetParent(_owner.Slide, false);
        Place(rect, position, size);
        var graphic = child.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private static void Place(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = Vector2.up;
        rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }
}
