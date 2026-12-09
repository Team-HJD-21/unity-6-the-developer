using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public sealed class TacticalHudView : MonoBehaviour
{
    // 월드 표식·지도 조작은 전투 HUD(20/30) 아래, 전환막은 자체 Canvas 순서를 유지합니다.
    public const int SortingOrder = 10;
    public Canvas Canvas;
    public TacticalModeEffect ModeEffect;
    public CanvasGroup CommandGroup;
    public RectTransform CommandRoot, Dock, UpgradeDrawer, Overview, Tooltip, Prompt, Goal;
    public RectTransform WorldClip;
    public RectTransform[] ViewportMatte;
    public Button ToggleMap, Close, ToggleTurret, Upgrade, LevelUp, LevelDown, LowPlus, LowMinus, FirePlus, FireMinus;
    public Button AutoActivate, BatchActivate, BatchDeactivate, SelectMultiple, FocusPlayer, FocusCU;
    [HideInInspector] public Button Back;
    public Button MapSettings, Ranges, Scenery, ClearGoal;
    public RectTransform SettingsDrawer;
    public TacticalHealthGraphic DockHealth, TooltipHealth;
    public TacticalHealthGraphic[] IncidentHealth;
    public Image[] IncidentIcons;
    public TacticalSymbolGraphic[] IncidentStates;
    public TacticalSymbolGraphic DockState, TooltipState, RangeState, SceneryState;
    public TMP_Text PowerValue, ThreatValue, TooltipPower;
    public Image ThreatIcon;
    public TacticalActionHint DockStateHint;
    public TMP_Text RangeLabel, SceneryLabel;
    public Button[] Incidents;
    public TMP_Text[] IncidentLabels, EnemyLabels;
    public TMP_Text Title, Stats, Restriction, ToggleLabel, SelectionLabel, LowLabel, FireLabel, TooltipLabel, PromptLabel, GoalLabel;
    public Image TurretIcon, TooltipIcon, PlayerMarker;
    public Image ControlMarker, GoalPin, PromptAction;
    public Image[] TurretGlyphs, EnemyIcons;
    public Graphic GoalArrow;
    public RawImage OverviewFill, TerritoryFill;
    public CanvasGroup FieldStatusGroup;
    public RectTransform FieldStatusContent;
    public TMP_Text FieldStatusLabel;
    public TacticalSymbolGraphic FieldStatusIcon;
    public RawImage OverviewTerrain;
    public RectTransform SelectionBox;
    public TacticalMapGraphic WorldGraphic, OverviewGraphic;
    internal RectTransform VitalsStrip => _vitals?.Rect;
    public TacticalCommandController Owner { get; private set; }
    private TacticalVitalsReadout _vitals;

    // Camera.rect와 Canvas anchor는 같은 정규화 좌표입니다. 해상도 변경 중에도 픽셀 변환이 필요 없습니다.
    internal static void FitViewport(RectTransform surface, Rect viewport)
    {
        surface.anchorMin = viewport.min;
        surface.anchorMax = viewport.max;
        surface.offsetMin = surface.offsetMax = Vector2.zero;
    }

    private void Awake()
    {
        if(Canvas==null)Canvas=GetComponent<Canvas>();
        if(Canvas!=null){Canvas.overrideSorting=true;Canvas.sortingOrder=SortingOrder;}
        foreach (var panel in new[] { Dock, UpgradeDrawer, SettingsDrawer })
            if (panel != null) MissionUiArt.UseSprite(panel.GetComponent<Image>(), MissionUiArt.Shell, Color.white);
        CenterDock(Dock, 24);
        CenterDock(UpgradeDrawer, 154);
        if (Title != null)
        {
            Title.fontSize = 22;
            Title.rectTransform.sizeDelta = new Vector2(172, 28);
        }
        if (Stats != null)
        {
            Stats.rectTransform.anchorMin = Stats.rectTransform.anchorMax = Stats.rectTransform.pivot = Vector2.up;
            Stats.rectTransform.anchoredPosition = new Vector2(281, -12);
            Stats.rectTransform.sizeDelta = new Vector2(95, 24);
            Stats.alignment = TextAlignmentOptions.MidlineRight;
            Stats.color = MissionUiArt.Paper;
        }
        if (PowerValue != null)
        {
            PowerValue.fontSize = 20;
            PowerValue.rectTransform.sizeDelta = new Vector2(112, 26);
        }
        if (ThreatIcon != null) ThreatIcon.rectTransform.anchoredPosition = new Vector2(302, -76);
        if (ThreatValue != null) ThreatValue.rectTransform.anchoredPosition = new Vector2(331, -74);
        if (DockHealth != null) DockHealth.rectTransform.sizeDelta = new Vector2(272, 11);
        foreach (var button in new[] { ToggleMap, Close, Upgrade, LevelUp, LevelDown, LowPlus,
            LowMinus, FirePlus, FireMinus, AutoActivate, BatchActivate, BatchDeactivate, SelectMultiple,
            FocusPlayer, FocusCU, MapSettings, Ranges, Scenery, ClearGoal })
            MissionUiArt.SkinButton(button);
        MissionUiArt.SkinButton(ToggleTurret, MissionUiArt.KeyFace.Brass);
        if (Back != null) Back.gameObject.SetActive(false);
        if (ToggleMap != null) MissionUiArt.SkinMapShortcut((RectTransform)ToggleMap.transform);
        if (PlayerMarker != null)
        {
            MissionUiArt.UseSprite(PlayerMarker, MissionUiArt.PlayerLocator, Color.white);
            PlayerMarker.raycastTarget = false;
            PlayerMarker.transform.SetAsLastSibling();
        }
        if (FocusPlayer != null && FocusPlayer.GetComponent<UiButtonFeedback>()?.Icon is Image focusIcon)
            MissionUiArt.UseSprite(focusIcon, MissionUiArt.PlayerLocator, Color.white);
    }
    private static void CenterDock(RectTransform panel, float bottom)
    {
        if (panel == null) return;
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(.5f, 0);
        panel.anchoredPosition = new Vector2(0, bottom);
    }
    public void Bind(TacticalCommandController owner)
    {
        Owner = owner;
        if (ModeEffect != null && WorldGraphic != null) ModeEffect.PlaceMapFrame(WorldClip, WorldGraphic.transform);
    }
    internal void BindVitals(TacticalHudStyle style) => _vitals = new TacticalVitalsReadout(CommandRoot, style.Common);

    internal void RefreshVitals(TacticalPresentationRules.Vitality player, TacticalPresentationRules.Vitality controlUnit,
        int power, int maximumPower, float scale)
    {
        _vitals?.Render(player, controlUnit, power, maximumPower, scale);
    }

    internal void PlaceFieldMapButton(float minimapSize, float hudScale)
    {
        var rect = (RectTransform)ToggleMap.transform;
        rect.anchorMin = rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = Vector2.one * FieldHudLayout.MapButtonSize;
        rect.anchoredPosition = FieldHudLayout.MapButtonCenter(minimapSize) * hudScale;
        rect.localScale = Vector3.one * hudScale;
    }
    private void LateUpdate()
    {
        // EventSystem의 클릭이 Controller.Update 뒤에 와도 첫 전환 프레임에 필드 UI를 남기지 않습니다.
        if(!HudPresentationVisibility.IsSuppressed)return;
        ToggleMap.gameObject.SetActive(false);
        Tooltip.gameObject.SetActive(false);Prompt.gameObject.SetActive(false);Goal.gameObject.SetActive(false);
        FieldStatusGroup.alpha=0;FieldStatusGroup.gameObject.SetActive(false);
    }
    public void ShowCommand(bool show)
    {
        CommandRoot.gameObject.SetActive(show);
        if (!show) UpgradeDrawer.gameObject.SetActive(false);
        if (!show && SettingsDrawer!=null) SettingsDrawer.gameObject.SetActive(false);
        Close.gameObject.SetActive(show);
    }
}

/// <summary>전술 화면 상단에서 자신의 체력과 CU의 체력·전력을 한 줄로 읽습니다.</summary>
internal sealed class TacticalVitalsReadout
{
    private readonly CombatHudStyle _style;
    private readonly RectTransform _controlUnit;
    private readonly TMP_Text _playerValue, _cuValue, _powerValue;
    private readonly TacticalHealthGraphic _playerHealth, _cuHealth;
    private readonly MissionMeter _powerMeter;
    private readonly PowerSpendFeedback _powerSpend = new();
    private (int current, int max) _shownPlayer, _shownCu, _shownPower;
    internal RectTransform Rect { get; }

    internal TacticalVitalsReadout(RectTransform parent, CombatHudStyle style)
    {
        _style = style;
        // 위쪽 중앙에는 전장의 시계가 남습니다.
        Rect = NewRect("Tactical vitals", parent, new Vector2(-32, -30), new Vector2(464, 58));
        Rect.anchorMin = Rect.anchorMax = Rect.pivot = Vector2.one;
        var plate = Rect.gameObject.AddComponent<Image>();
        plate.sprite = style.Get("panel_surface");
        plate.type = Image.Type.Sliced;
        plate.color = new Color(.82f, .87f, .84f, .96f);
        var edge = Graphic<Image>("Edge", Rect, Vector2.zero, Rect.sizeDelta);
        edge.sprite = style.Get("panel_edge_idle");
        edge.type = Image.Type.Sliced;
        edge.color = new Color(.68f, .72f, .66f, .77f);

        Glyph("Player", Rect, "owner_player", new Vector2(11, -11), 32, style.Text);
        _playerValue = Value("Player health", Rect, new Vector2(50, -8), 108, style.Text);
        _playerHealth = Graphic<TacticalHealthGraphic>("HP", Rect, new Vector2(50, -34), new Vector2(107, 8));
        _controlUnit = NewRect("CU status", Rect, new Vector2(170, 0), new Vector2(294, 58));
        var line = Graphic<Image>("Divider", _controlUnit, new Vector2(0, -10), new Vector2(1, 35));
        line.color = new Color(.58f, .65f, .58f, .48f);
        Glyph("Relay", _controlUnit, "owner_cu", new Vector2(12, -9), 35, style.Text);
        _cuValue = Value("CU health", _controlUnit, new Vector2(55, -8), 118, style.Text);
        _cuHealth = Graphic<TacticalHealthGraphic>("CU HP", _controlUnit, new Vector2(55, -34), new Vector2(116, 8));
        Glyph("Power", _controlUnit, "stat_power", new Vector2(181, -11), 19, style.Power);
        _powerValue = Value("Available power", _controlUnit, new Vector2(202, -8), 78, style.Power);
        _powerValue.alignment = TextAlignmentOptions.MidlineRight;
        _powerMeter = MissionMeter.Mount(NewRect("CU power meter", _controlUnit, new Vector2(183, -34), new Vector2(98, 8)));
    }

    internal void Render(TacticalPresentationRules.Vitality player, TacticalPresentationRules.Vitality cu,
        int power, int maxPower, float scale)
    {
        float now = Time.unscaledTime;
        _powerSpend.Sample(power, cu.Maximum > 0 && player.Maximum > 0 ? maxPower : 0, now);
        Rect.gameObject.SetActive(player.Maximum > 0);
        if (player.Maximum <= 0) return;
        Rect.localScale = Vector3.one * Mathf.Clamp(scale, .85f, 1.1f);
        UpdateValue(_playerValue, ref _shownPlayer, player.Health, player.Maximum);
        RefreshBar(_playerHealth, player);
        _controlUnit.gameObject.SetActive(cu.Maximum > 0);
        if (cu.Maximum <= 0) return;
        UpdateValue(_cuValue, ref _shownCu, cu.Health, cu.Maximum);
        UpdateValue(_powerValue, ref _shownPower, power, maxPower);
        float balance = maxPower > 0 ? power / (float)maxPower : 0;
        // 확정 수치와 기호의 톤은 고정하고 소모 잔상만 게이지에 남깁니다.
        _powerMeter.Set(balance, _style.Power, cells: 6, trail: _powerSpend.Trail(balance));
        RefreshBar(_cuHealth, cu);
    }

    private static void UpdateValue(TMP_Text label, ref (int current, int max) previous, int current, int max)
    {
        if (previous == (current, max) && !string.IsNullOrEmpty(label.text)) return;
        previous = (current, max);
        label.text = max > 0 ? $"{current}/{max}" : "—";
    }

    private void RefreshBar(TacticalHealthGraphic bar, TacticalPresentationRules.Vitality value)
    {
        float trail = value.Trail(Time.unscaledTime);
        Color tone = value.Fraction <= .30f ? new Color(1f, .55f, .4f) : _style.Health;
        if (!Mathf.Approximately(bar.Fraction, value.Fraction) || !Mathf.Approximately(bar.Trail, trail) || bar.color != tone)
            bar.Set(value.Fraction, trail, tone);
    }

    private Image Glyph(string name, RectTransform parent, string sprite, Vector2 point, int size, Color color)
    {
        var image = Graphic<Image>(name, parent, point, Vector2.one * size);
        image.sprite = _style.Get(sprite);
        image.preserveAspect = true;
        image.color = color;
        return image;
    }

    private TMP_Text Value(string name, RectTransform parent, Vector2 point, int width, Color color)
    {
        var text = Graphic<TextMeshProUGUI>(name, parent, point, new Vector2(width, 25));
        text.font = _style.BodyFont != null ? _style.BodyFont : _style.LabelFont;
        text.enableAutoSizing = true;
        text.fontSizeMin = 12;
        text.fontSizeMax = 18;
        text.fontSize = 18;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.color = color;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        return text;
    }

    private static T Graphic<T>(string name, RectTransform parent, Vector2 point, Vector2 size) where T : Graphic
    {
        var graphic = NewRect(name, parent, point, size).gameObject.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private static RectTransform NewRect(string name, RectTransform parent, Vector2 point, Vector2 size)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.gameObject.layer = parent.gameObject.layer;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
        rect.anchoredPosition = point;
        rect.sizeDelta = size;
        return rect;
    }
}
