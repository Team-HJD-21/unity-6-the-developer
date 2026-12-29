using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.UI;
using static PlayerTerminalUi;

/// <summary>제작된 무기고 UI를 실제 전투 계산과 같은 스탯으로 갱신합니다.</summary>
public sealed class PlayerArmoryView : MonoBehaviour
{
    [SerializeField] private GameObject _panel;
    [SerializeField] private TMP_Text _prompt, _tokens, _loadout, _comparison;
    [SerializeField] private Button _close, _upgrade, _equipFirst, _equipSecond;
    [SerializeField] private Button[] _weapons;
    [SerializeField] private TMP_Text[] _weaponLabels;
    [SerializeField] private Image _selectedIcon;
    [SerializeField] private Sprite[] _weaponIcons;
    private PlayerArmory _owner;
    private PlayerBaseStats _stats;
    private PlayerArmoryStation _station;
    private WeaponType _selected = WeaponType.DefaultGun;
    private static readonly WeaponType[] Guns = { WeaponType.Spanner, WeaponType.DefaultGun, WeaponType.CryoBlaster, WeaponType.Sniper };
    public bool IsConfigured => _panel != null && _prompt != null && _tokens != null && _loadout != null && _comparison != null &&
        _close != null && _upgrade != null && _equipFirst != null && _equipSecond != null && _weapons != null && _weapons.Length == 4 &&
        System.Array.TrueForAll(_weapons, b => b != null) && _weaponLabels != null && _weaponLabels.Length == 4 &&
        System.Array.TrueForAll(_weaponLabels, t => t != null) && _selectedIcon != null && _weaponIcons != null && _weaponIcons.Length == 4;
    public bool IsOpen => _panel != null && _panel.activeSelf;
    public string ComparisonText => _comparison != null ? _comparison.text : "";
    private RectTransform _border, _frame;
    private TMP_Text _hint, _upgradeLabel;
    private readonly Image[] _cardFaces = new Image[Guns.Length];
    private readonly Image[,] _levels = new Image[Guns.Length, PlayerArmorySettings.MaximumLevel];

    // 버튼과 문구는 프리팹의 참조를 유지하고, 테두리와 레벨 표시만 입력을 받지 않는 장식으로 추가합니다.
    private void LayoutTerminal()
    {
        var backdrop = (RectTransform)_panel.transform;
        backdrop.anchorMin = Vector2.zero;
        backdrop.anchorMax = Vector2.one;
        backdrop.sizeDelta = Vector2.zero;
        backdrop.GetComponent<Image>().color = new Color(0, .02f, .05f, .72f);
        _border = (RectTransform)backdrop.Find("Panel Border");
        _frame = (RectTransform)backdrop.Find("Frame");
        MissionUiArt.UseSprite(_border.GetComponent<Image>(), MissionUiArt.Shell, Color.white);
        _border.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        _frame.sizeDelta = _border.sizeDelta - Vector2.one * 20;
        _frame.GetComponent<Image>().color = Surface;

        var font = Resources.Load<AppScreenStyle>("Core/AppScreenStyle")?.VitalsNumberFont ?? _tokens.font;
        var title = _frame.Find("Title").GetComponent<TMP_Text>();
        FormatText(font, title, 36, 18, 355, 62, 37, Paper);
        title.fontStyle = FontStyles.Bold;
        FormatText(font, _tokens, 1026, 18, 367, 60, 26, Gold, TextAlignmentOptions.Right);
        Key(_close, 1430, 20, 164, 56, "닫기");
        SurfaceAt(_frame, "Header Rule", 26, 96, 1568, 2, Line);

        for (int i = 0; i < Guns.Length; i++)
        {
            var button = _weapons[i];
            Box(button.transform, 26, 118 + i * 173, 744, 161);
            button.image.sprite = null;
            button.image.type = Image.Type.Simple;
            var colors = ColorBlock.defaultColorBlock;
            colors.highlightedColor = colors.selectedColor = new Color(1.6f, 1.6f, 1.6f);
            button.colors = colors;
            button.transition = Selectable.Transition.ColorTint;
            _cardFaces[i] = SurfaceAt(button.transform, "Card", 3, 3, 738, 155, RowColor);
            _cardFaces[i].transform.SetAsFirstSibling();
            SurfaceAt(_cardFaces[i].transform, "Preview", 17, 17, 188, 121, Surface);
            var icon = button.transform.Find("Weapon Icon").GetComponent<Image>();
            Box(icon.transform, 35, 33, 158, 95);
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            FormatText(font, _weaponLabels[i], 240, 27, 485, 105, 30, Paper, TextAlignmentOptions.TopLeft);
            for (int j = 0; j < PlayerArmorySettings.MaximumLevel; j++)
                _levels[i, j] = SurfaceAt(button.transform, "Level", 240 + j * 70, 122, 64, 8, Line);
        }

        var details = Frame(_frame, "Weapon Details", 792, 118, 802, 680);
        details.SetAsFirstSibling();
        SurfaceAt(details, "Weapon Rule", 30, 105, 742, 2, Line);
        SurfaceAt(details, "Actions Rule", 30, 404, 742, 2, Line);
        Box(_selectedIcon.transform, 1378, 134, 178, 72);
        _selectedIcon.raycastTarget = false;
        FormatText(font, _comparison, 826, 147, 732, 372, 25, Paper, TextAlignmentOptions.TopLeft);
        _hint = _frame.Find("Loadout Hint").GetComponent<TMP_Text>();
        FormatText(font, _hint, 826, 537, 734, 45, 22, Quiet, TextAlignmentOptions.Center);
        Key(_equipFirst, 826, 594, 358, 68, "총기 1에 장착");
        Key(_equipSecond, 1202, 594, 358, 68, "총기 2에 장착");
        _upgradeLabel = Key(_upgrade, 826, 686, 734, 78, "", true);

        Frame(_frame, "Loadout", 26, 816, 1568, 86).SetAsFirstSibling();
        FormatText(font, _loadout, 55, 834, 1090, 50, 25, Paper);
        var controls = _frame.Find("Controls").GetComponent<TMP_Text>();
        FormatText(font, controls, 1148, 834, 414, 50, 22, Quiet, TextAlignmentOptions.Right);
        controls.text = "Tab / 휠   무기 전환";

        TMP_Text Key(Button button, float x, float y, float w, float h, string caption, bool brass = false)
        {
            Box(button.transform, x, y, w, h);
            MissionUiArt.SkinButton(button, brass ? MissionUiArt.KeyFace.Brass : MissionUiArt.KeyFace.Steel);
            var label = button.GetComponentInChildren<TMP_Text>(true);
            FormatText(font, label, 4, 0, w - 8, h, brass ? 26 : 23, brass ? MissionUiArt.Ink : Paper, TextAlignmentOptions.Center);
            label.text = caption;
            return label;
        }
    }

    private void Awake()
    {
        Hide();
        LayoutTerminal();
        _close.onClick.AddListener(() => _station?.Close());
        _upgrade.onClick.AddListener(() => _owner?.TryUpgrade(_selected));
        _equipFirst.onClick.AddListener(() => _owner?.TryEquip(0, _selected));
        _equipSecond.onClick.AddListener(() => _owner?.TryEquip(1, _selected));
        for (int i = 0; i < Guns.Length; i++) { WeaponType weapon = Guns[i]; _weapons[i].onClick.AddListener(() => Select(weapon)); }
    }
    public void Bind(PlayerArmory owner, PlayerArmoryStation station)
    {
        Hide(); _owner = owner; _station = station; _selected = owner.State.First;
        _owner.Changed += Refresh;
        _stats = owner.GetComponent<PlayerBaseStats>();
        if (_stats != null) _stats.Changed += Refresh;
        _panel.SetActive(true); ShowPrompt(false); Refresh();
    }
    public void Select(WeaponType weapon) { if (PlayerArmoryState.IsUpgradeable(weapon)) { _selected = weapon; Refresh(); } }
    public void ShowPrompt(bool visible) { if (_prompt != null) _prompt.gameObject.SetActive(visible); }
    public void Hide()
    {
        if (_owner != null) _owner.Changed -= Refresh;
        if (_stats != null) _stats.Changed -= Refresh;
        _stats = null;
        _owner = null; _station = null;
        if (_panel != null) _panel.SetActive(false); ShowPrompt(false);
    }
    public static string Name(WeaponType weapon) => weapon switch
    { WeaponType.DefaultGun => "기본총", WeaponType.CryoBlaster => "냉각 스프레이", WeaponType.Sniper => "스나이퍼", _ => "스패너" };
    // 매 프레임 바뀔 수 있는 화면 크기와 강화 가능 여부만 확인합니다. 비교 문구는 선택·장착·능력치 변경 시 다시 만듭니다.
    internal void RefreshControls()
    {
        FitTerminal(_border);
        _frame.localScale = _border.localScale;
        _frame.anchoredPosition = _border.anchoredPosition;
        _upgrade.interactable = _owner != null && _owner.CanUpgrade(_selected);
    }
    public void Refresh()
    {
        if (_owner == null || !_owner.IsConfigured) return;
        RefreshControls();
        var state = _owner.State; int level = state.Level(_selected); bool max = level == PlayerArmorySettings.MaximumLevel;
        _tokens.text = $"강화 토큰  {state.Tokens}개";
        _loadout.text = $"<color=#A7BBCD>고정</color>  스패너<pos=275><color=#A7BBCD>총기 1</color>  {Name(state.First)}<pos=651><color=#A7BBCD>총기 2</color>  {Name(state.Second)}";
        for (int i = 0; i < Guns.Length; i++)
        {
            var weapon = Guns[i];
            bool selected = weapon == _selected;
            string slot = weapon == WeaponType.Spanner ? "고정 장착" : state.First == weapon ? "총기 1 장착" : state.Second == weapon ? "총기 2 장착" : "미장착";
            int rank = state.Level(weapon);
            _weapons[i].image.color = selected ? Gold : Line;
            _cardFaces[i].color = selected ? new Color32(48, 54, 56, 255) : RowColor;
            _weaponLabels[i].color = selected ? Gold : Paper;
            bool equipped = weapon == WeaponType.Spanner || state.First == weapon || state.Second == weapon;
            string tint = equipped ? "6FE8B5" : "A7BBCD";
            _weaponLabels[i].text = $"<line-height=49><b>{Name(weapon)}</b>\n<size=23><color=#A7BBCD>레벨  {rank} / {PlayerArmorySettings.MaximumLevel}</color><pos=303><color=#{tint}>{slot}</color></size>";
            for (int j = 0; j < PlayerArmorySettings.MaximumLevel; j++)
                _levels[i, j].color = j < rank ? (rank == PlayerArmorySettings.MaximumLevel ? Gold : Learned) : Line;
        }
        _selectedIcon.sprite = _weaponIcons[System.Array.IndexOf(Guns, _selected)];
        _selectedIcon.preserveAspect = true;
        bool gun = PlayerArmoryState.IsGun(_selected);
        _equipFirst.interactable = gun && state.First != _selected;
        _equipSecond.interactable = gun && state.Second != _selected;
        _upgradeLabel.text = max ? "최고 레벨" : "강화    /    토큰 1개";
        _hint.text = !gun ? "스패너는 고정 장착됩니다." : !max && state.Tokens == 0
            ? "레벨 보상을 수령하면 강화 토큰을 얻을 수 있습니다." : "장착할 총기 슬롯을 선택하세요.";
        if (!_owner.TryGetStats(_selected, false, out var before) || !_owner.TryGetStats(_selected, true, out var after))
        { _comparison.text = "무기 설정을 확인할 수 없습니다."; return; }
        string row(string name, string current, string next)
        {
            string color = current == next ? "A7BBCD" : "6FE8B5";
            return $"<color=#A7BBCD>{name}</color><pos=342>{current}<pos=507><color=#A7BBCD>></color><pos=598><color=#{color}>{next}</color>\n";
        }
        _comparison.text = $"<line-height=98><size=33><b>{Name(_selected)}</b></size>\n<line-height=44>" +
            $"<color=#62D4F3>능력치<pos=342>현재<pos=598>{(max ? "최고 단계" : "강화 후")}</color>\n" +
            row("무기 레벨", level.ToString(), Mathf.Min(level + 1, PlayerArmorySettings.MaximumLevel).ToString()) +
            row("피해량", before.Damage.ToString("0.#"), after.Damage.ToString("0.#")) +
            row("공격 간격", before.Interval.ToString("0.###") + "초", after.Interval.ToString("0.###") + "초") +
            row("사거리", before.Range.ToString("0.#"), after.Range.ToString("0.#"));
        int nextLevel = Mathf.Min(level + 1, PlayerArmorySettings.MaximumLevel);
        if (_selected == WeaponType.DefaultGun) _comparison.text += row("발사 탄환 수", before.ProjectileCount.ToString(), after.ProjectileCount.ToString());
        if (_selected == WeaponType.Sniper) _comparison.text += row("최대 적중 적 수", _owner.Settings.SniperTargets(level).ToString(), _owner.Settings.SniperTargets(nextLevel).ToString());
        if (_selected == WeaponType.CryoBlaster)
            _comparison.text += row("둔화율", $"{(1 - _owner.Settings.SlowMultiplier(level)) * 100:0}%", $"{(1 - _owner.Settings.SlowMultiplier(nextLevel)) * 100:0}%");
        if (_selected == WeaponType.Spanner)
        {
            float fraction = _owner.GetComponent<PlayerTurretRepair>()?.RepairFractionPerSecond ?? .1f;
            float interval = _owner.GetComponent<PlayerWeaponSelection>().Spanner.AttackInterval;
            _comparison.text += row("수리량 (최대 HP)", $"{fraction * interval * _owner.RepairMultiplier(level) * 100:0.0}%",
                $"{fraction * interval * _owner.RepairMultiplier(nextLevel) * 100:0.0}%");
        }
    }
    private void OnDisable() { if (_owner != null) _station?.Close(); Hide(); }
}
