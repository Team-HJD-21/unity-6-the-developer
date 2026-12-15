using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;

/// <summary>우주선과 필드에서 같은 단말을 쓰도록 기존 HUD의 버튼과 텍스트를 재배치합니다.</summary>
public sealed partial class PlayerSkillTreePanel
{
    private const float PanelWidth = 1640, PanelHeight = 948;
    private static readonly Color Surface = new Color32(16, 25, 37, 255);
    private static readonly Color RowColor = new Color32(25, 37, 53, 255);
    private static readonly Color Line = new Color32(64, 85, 107, 255);
    private static readonly Color Quiet = new Color32(167, 187, 205, 255);
    private static readonly Color Ready = new Color32(98, 212, 243, 255);
    private static readonly Color Learned = new Color32(111, 232, 181, 255);
    private static readonly Color Gold = MissionUiArt.Return;
    private static readonly Color Paper = new Color32(237, 243, 243, 255);
    private readonly TMP_Text[] _rowNames = new TMP_Text[3];
    private readonly TMP_Text[] _rowCounts = new TMP_Text[3];
    private Button _activeTab, _passiveTab;
    private RectTransform _candidates, _globals, _details;
    private TMP_Text _hint, _detailType, _detailLevel, _summary, _timing, _requirement, _effectLabel;
    private Image _detailIcon;
    private Image[] _progress;
    private Vector2 _originalPosition;
    private Vector3 _originalScale;

    // 좌측 상단 원점으로 배치해 서로 다른 프리팹의 기존 앵커에 영향을 받지 않습니다.
    private static void Box(Transform target, float x, float y, float width, float height)
    {
        var rect = (RectTransform)target;
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x + width * .5f, -y - height * .5f);
    }

    private static Image SurfaceAt(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        Box(image.transform, x, y, w, h);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RectTransform Frame(Transform parent, string name, float x, float y, float w, float h)
    {
        var outer = SurfaceAt(parent, name, x, y, w, h, Line).rectTransform;
        SurfaceAt(outer, "Inset", 2, 2, w - 4, h - 4, RowColor);
        return outer;
    }

    private TMP_Text Caption(Transform parent, string name, string value, float x, float y, float w, float h,
        float fontSize, Color tint, TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        var text = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI)).GetComponent<TextMeshProUGUI>();
        text.transform.SetParent(parent, false);
        Format(text, x, y, w, h, fontSize, tint, align);
        text.text = value;
        return text;
    }

    private void Format(TMP_Text text, float x, float y, float w, float h, float size, Color tint,
        TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        Box(text.transform, x, y, w, h);
        if (_status.BodyFont != null)
        {
            text.font = _status.BodyFont;
            text.fontSharedMaterial = text.font.material;
        }
        text.enableAutoSizing = false;
        text.richText = true;
        text.margin = Vector4.zero;
        text.fontSize = size;
        text.fontStyle = FontStyles.Normal;
        text.characterSpacing = 0;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = align;
        text.color = tint;
        text.raycastTarget = false;
    }

    private static void EnableNavigation(Button button)
    {
        var nav = button.navigation;
        nav.mode = Navigation.Mode.Automatic;
        button.navigation = nav;
    }

    private void Key(Button button, float x, float y, float w, float h, float fontSize)
    {
        Box(button.transform, x, y, w, h);
        EnableNavigation(button);
        MissionUiArt.SkinButton(button);
        Format(button.GetComponentInChildren<TMP_Text>(true), 4, 0, w - 8, h, fontSize, Paper, TextAlignmentOptions.Center);
    }

    private Button NewKey(Transform parent, string name, string label, float x, float y, float w, float h,
        UnityEngine.Events.UnityAction click)
    {
        var button = Instantiate(_backButton, parent, false);
        button.name = name;
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(click);
        Key(button, x, y, w, h, h > 50 ? 25 : 28);
        button.GetComponentInChildren<TMP_Text>(true).text = label;
        return button;
    }

    private void BuildMap()
    {
        if (_map != null || !IsConfigured) return;
        var root = (RectTransform)_panelRoot.transform;
        _scroll.gameObject.SetActive(false);
        root.GetComponent<Image>().color = Surface;
        root.anchoredPosition = Vector2.zero;
        root.sizeDelta = new Vector2(PanelWidth - 20, PanelHeight - 20);
        root.Find("Selection Divider").gameObject.SetActive(false);
        root.Find("Selection Detail Background").gameObject.SetActive(false);
        root.Find("Candidate Section Background").gameObject.SetActive(false);

        // 단말을 열 때 캐릭터 정보와 상태창의 닫기 버튼까지 함께 숨깁니다.
        var sections = new System.Collections.Generic.List<GameObject>();
        foreach (Transform item in _windowBackground)
            if (item != root && item.gameObject.activeSelf) sections.Add(item.gameObject);
        _statusSections = sections.ToArray();

        var title = root.Find("Skill Tree Title").GetComponent<TMP_Text>();
        Format(title, 36, 12, 355, 50, 37, Paper);
        title.fontStyle = FontStyles.Bold;
        title.text = "스킬 강화";
        var code = Caption(root, "Terminal", "SKILL UPGRADE TERMINAL", 38, 59, 370, 22, 16, Quiet);
        code.characterSpacing = 8;
        _activeTab = NewKey(root, "Active Tab", "액티브 스킬", 453, 18, 214, 62, () => ChangePage(false));
        _passiveTab = NewKey(root, "Passive Tab", "패시브 강화", 677, 18, 214, 62, () => ChangePage(true));
        Format(_tokens, 1026, 18, 367, 60, 26, Gold, TextAlignmentOptions.Right);
        Key(_backButton, 1430, 20, 164, 56, 23);
        SurfaceAt(root, "Header Rule", 26, 96, 1568, 2, Line);
        _map = SurfaceAt(root, "Skill Rows", 26, 118, 1030, 784, Surface).rectTransform;
        for (int i = 0; i < 3; i++)
        {
            var row = Frame(_map, $"Row {i + 1}", 0, i * 202, 1030, 190);
            Caption(row, "Index", $"0{i + 1}", 26, 32, 120, 28, 20, Ready);
            _rowNames[i] = Caption(row, "Group", "", 25, 64, 157, 42, 26, Paper);
            _rowCounts[i] = Caption(row, "Progress", "", 26, 114, 146, 32, 20, Quiet);
            SurfaceAt(row, "Separator", 177, 30, 2, 130, Line);
        }
        BuildCandidates(root);
        BuildDetails(root);
        BuildCards();
    }

    private void BuildCandidates(RectTransform root)
    {
        _candidates = Frame(root, "Skill Candidates", 26, 727, 1030, 175);
        var title = root.Find("Candidate Section Title").GetComponent<TMP_Text>();
        title.transform.SetParent(_candidates, false);
        Format(title, 23, 10, 350, 39, 23, Gold);
        title.text = "원형 선택창 후보";
        _hint = root.Find("Candidate Section Hint").GetComponent<TMP_Text>();
        _hint.transform.SetParent(_candidates, false);
        Format(_hint, 360, 10, 647, 39, 20, Quiet, TextAlignmentOptions.Right);
        for (int i = 0; i < _candidateButtons.Length; i++)
        {
            var button = _candidateButtons[i];
            button.transform.SetParent(_candidates, false);
            Box(button.transform, 18 + i * 251, 57, 241, 100);
            EnableNavigation(button);
            if (button.TryGetComponent<UiButtonFeedback>(out var feedback))
            {
                feedback.PreserveLabelColor = true;
                feedback.Icon = null;
            }
            Format(button.transform.Find("Slot Number").GetComponent<TMP_Text>(), 6, 4, 30, 29, 18, Gold, TextAlignmentOptions.Center);
            Format(_candidateNames[i], 83, 16, 154, 38, 22, Paper);
            Format(_candidateStates[i], 83, 52, 154, 31, 18, Quiet);
            Box(_candidateIcons[i].transform, 22, 25, 52, 52);
            _candidateIcons[i].preserveAspect = true;
            _candidateIcons[i].raycastTarget = false;
        }

        var legend = SurfaceAt(root, "Passive Legend", 26, 728, 1030, 174, Surface).rectTransform;
        _legend = legend;
        Caption(legend, "Legend Title", "연구 상태", 4, 18, 240, 36, 22, Quiet);
        string[] states = { "최대 레벨", "습득함", "강화 가능", "선행 필요" };
        Color[] colors = { Gold, Learned, Ready, Quiet };
        for (int i = 0; i < states.Length; i++)
        {
            SurfaceAt(legend, "Swatch", 6 + 238 * i, 73, 22, 22, colors[i]);
            SurfaceAt(legend, "Center", 10 + 238 * i, 77, 14, 14, Surface);
            Caption(legend, "State", states[i], 44 + 238 * i, 64, 184, 38, 23, colors[i]);
        }
        Caption(legend, "Passive Hint", "패시브는 강화하면 바로 적용됩니다.   ·   강화 1회당 스킬 토큰 1개", 4, 119, 1026, 40, 21, Quiet);
    }

    private RectTransform _legend;
    private void BuildDetails(RectTransform root)
    {
        _globals = Frame(root, "Base Attributes", 1078, 118, 516, 291);
        Caption(_globals, "Title", "기본 능력 강화", 28, 16, 320, 46, 30, Paper);
        Caption(_globals, "Type", "PASSIVE", 329, 20, 158, 38, 18, Ready, TextAlignmentOptions.Right);
        SurfaceAt(_globals, "Rule", 28, 75, 460, 2, Line);
        _details = Frame(root, "Selected Skill", 1078, 118, 516, 784);
        _detailType = Caption(_details, "Type", "", 30, 22, 388, 36, 20, Ready);
        _detailIcon = SurfaceAt(_details, "Preview", 30, 74, 96, 96, Color.white);
        _detailIcon.preserveAspect = true;
        _selectionText.transform.SetParent(_details, false);
        _detailLevel = Caption(_details, "Level", "", 155, 137, 314, 32, 22, Gold);
        _progress = Segments(_details, 30, 207, 456);
        _summary = Caption(_details, "Summary", "", 30, 234, 455, 78, 23, Paper);
        _summary.textWrappingMode = TextWrappingModes.Normal;
        _timing = Caption(_details, "Timing", "", 30, 324, 456, 78, 22, Ready);
        _effectLabel = Caption(_details, "Effect", "강화 효과", 30, 412, 460, 42, 22, Quiet);
        _upgradeStats.transform.SetParent(_details, false);
        _requirement = Caption(_details, "Requirement", "", 30, 607, 456, 62, 22, Gold);
        _requirement.textWrappingMode = TextWrappingModes.Normal;
        foreach (var button in new[] { _unlock, _upgrade })
        {
            button.transform.SetParent(_details, false);
            if (button.TryGetComponent<UiButtonFeedback>(out var feedback)) feedback.PreserveLabelColor = true;
        }
    }

    private static Image[] Segments(Transform parent, float x, float y, float width)
    {
        var bars = new Image[15];
        for (int i = 0; i < bars.Length; i++)
            bars[i] = SurfaceAt(parent, "Level", x + i * width / bars.Length, y, width / bars.Length - 3, 13, Line);
        return bars;
    }

    private void BuildCards()
    {
        var template = Skill(PlayerSkillId.DualWield);
        // 복제할 때는 프레임과 잠금 표시를 붙이기 전의 원본 카드를 사용합니다.
        foreach (PlayerSkillId id in System.Enum.GetValues(typeof(PlayerSkillId)))
            if (id != PlayerSkillId.None && Skill(id) == null) AddCard(template, id);
        foreach (PlayerPassiveSkill id in System.Enum.GetValues(typeof(PlayerPassiveSkill)))
            AddCard(template, PlayerSkillId.None, id);

        void ActiveRow(int row, params PlayerSkillId[] ids)
        {
            for (int i = 0; i < ids.Length; i++)
                Place(Skill(ids[i]), row, i, ids.Length);
        }
        void PassiveRow(int row, params PlayerPassiveSkill[] ids)
        {
            for (int i = 0; i < ids.Length; i++)
                Place(Passive(ids[i]), row, i, ids.Length);
        }
        ActiveRow(0, PlayerSkillId.Bomb, PlayerSkillId.DualWield, PlayerSkillId.Hologram, PlayerSkillId.AttackDrone);
        ActiveRow(1, PlayerSkillId.PlayerTurret, PlayerSkillId.EnergyBarrier, PlayerSkillId.LureBeacon, PlayerSkillId.Portal);
        ActiveRow(2, PlayerSkillId.FocusedBarrage, PlayerSkillId.PrecisionShot, PlayerSkillId.CryoBurst, PlayerSkillId.OrbitalStrike);
        PassiveRow(0, PlayerPassiveSkill.DefaultGunTrait, PlayerPassiveSkill.SniperTrait, PlayerPassiveSkill.CryoTrait);
        PassiveRow(1, PlayerPassiveSkill.ChainDetonation, PlayerPassiveSkill.CryoShatter,
            PlayerPassiveSkill.SpannerRepair, PlayerPassiveSkill.EmergencyRepair);
        PassiveRow(2, PlayerPassiveSkill.ProjectionTime, PlayerPassiveSkill.LaserAmplifier, PlayerPassiveSkill.BlastRadius);
        AddAttribute(PlayerPassiveSkill.Attack, 0);
        AddAttribute(PlayerPassiveSkill.Movement, 1);
        AddAttribute(PlayerPassiveSkill.CriticalChance, 2);
    }

    private void AddAttribute(PlayerPassiveSkill passive, int index)
    {
        var card = Passive(passive);
        PrepareCard(card, _globals, 18, 87 + index * 63, 408, 58);
        card.Row = -1;
        Format(card.Title, 52, 0, 137, 58, 21, Paper);
        Format(card.State, 315, 0, 90, 58, 21, Learned, TextAlignmentOptions.Center);
        Box(card.Icon.transform, 8, 12, 34, 34);
        card.Bars = Segments(card.Button.transform, 178, 23, 145);
        card.Plus = NewKey(_globals, passive + " Plus", "+", 439, 91 + index * 63, 49, 49, () =>
        {
            if (!IsOpen || _selectedPassive == null || !card.Plus.interactable) return;
            Select(card);
            Upgrade();
        });
    }

    private void Place(SkillCard card, int row, int column, int count)
    {
        card.Row = row;
        float center = 186 + (column + .5f) * (832f / count);
        PrepareCard(card, _map, Mathf.Round(center - 94), 9 + row * 202, 188, 172);
        var rect = (RectTransform)card.Button.transform;
        card.Frame = SurfaceAt(rect, "Icon Frame", 44, 4, 100, 100, Line);
        card.Frame.transform.SetAsFirstSibling();
        card.Inset = SurfaceAt(card.Frame.transform, "Inset", 3, 3, 94, 94, Surface);
        Box(card.Icon.transform, 62, 22, 64, 64);
        Format(card.Title, 0, 108, 188, 34, 23, Paper, TextAlignmentOptions.Center);
        Format(card.State, 0, 141, 188, 29, 19, Quiet, TextAlignmentOptions.Center);
        card.Lock = new GameObject("Lock Mark", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
        card.Lock.transform.SetParent(rect, false);
        Box(card.Lock.transform, 119, 79, 22, 22);
        card.Lock.Symbol = CombatHudSymbol.Shape.Lock;
        card.Lock.color = Quiet;
        card.Lock.raycastTarget = false;
    }

    private void PrepareCard(SkillCard card, RectTransform parent, float x, float y, float w, float h)
    {
        var button = card.Button;
        button.transform.SetParent(parent, false);
        Box(button.transform, x, y, w, h);
        button.gameObject.SetActive(true);
        button.targetGraphic = button.GetComponent<Image>();
        button.image.sprite = null;
        button.image.type = Image.Type.Simple;
        button.image.color = Color.white;
        button.transition = Selectable.Transition.ColorTint;
        var colors = ColorBlock.defaultColorBlock;
        colors.normalColor = Color.clear;
        colors.highlightedColor = new Color(.39f, .72f, .91f, .12f);
        colors.selectedColor = new Color(.39f, .72f, .91f, .1f);
        colors.pressedColor = new Color(.39f, .72f, .91f, .22f);
        colors.fadeDuration = .08f;
        button.colors = colors;
        if (button.TryGetComponent<Outline>(out var outline)) outline.enabled = false;
        EnableNavigation(button);
        card.Summary.gameObject.SetActive(false);
        card.Icon.sprite = card.Passive is PlayerPassiveSkill passive
            ? PlayerSkillTreeIcons.Passive(passive) : PlayerSkillTreeIcons.Active(card.Skill);
        card.Icon.enabled = true;
        card.Icon.preserveAspect = true;
        card.Icon.raycastTarget = false;
        card.Title.text = card.Passive.HasValue ? PassiveName(card.Passive.Value) : PlayerSkillDescriptions.Name(card.Skill);
    }

    private void ShowPage(bool passive)
    {
        foreach (var card in _cards) card.Button.gameObject.SetActive(card.Passive.HasValue == passive);
        _globals.gameObject.SetActive(passive);
        _legend.gameObject.SetActive(passive);
        _candidates.gameObject.SetActive(!passive);
        _rowNames[0].text = passive ? "무기 특성" : "전투 지원";
        _rowNames[1].text = passive ? "전투 특성" : "설치 장치";
        _rowNames[2].text = passive ? "스킬 특성" : "궁극기";
        SetKeyFace(_activeTab, !passive);
        SetKeyFace(_passiveTab, passive);

        float height = passive ? 477 : 784;
        Box(_details, 1078, 902 - height, 516, height);
        Box(_details.Find("Inset"), 2, 2, 512, height - 4);
        float size = passive ? 74 : 108, left = passive ? 128 : 164;
        Box(_detailIcon.transform, 31, 74, size, size);
        Format(_selectionText, left, passive ? 65 : 82, 497 - left, 53, 32, Paper);
        _selectionText.fontStyle = FontStyles.Bold;
        Box(_detailLevel.transform, left, passive ? 114 : 137, 316, 36);
        _summary.gameObject.SetActive(!passive);
        _timing.gameObject.SetActive(!passive);
        Box(_effectLabel.transform, 30, passive ? 182 : 412, 456, 41);
        Format(_upgradeStats, 30, passive ? 222 : 455, 456, passive ? 80 : 149, 22, Paper, TextAlignmentOptions.TopLeft);
        _upgradeStats.textWrappingMode = TextWrappingModes.Normal;
        Box(_requirement.transform, 30, height - 176, 456, 64);
        Key(_unlock, 30, height - 102, 456, 72, 26);
        Key(_upgrade, 30, height - 102, 456, 72, 26);
    }

    private static void SetKeyFace(Button button, bool highlighted)
    {
        MissionUiArt.SkinButton(button, highlighted ? MissionUiArt.KeyFace.Brass : MissionUiArt.KeyFace.Steel);
        button.GetComponentInChildren<TMP_Text>(true).color = highlighted ? MissionUiArt.Ink : Paper;
    }

    // 개발용 경험치 패널까지 합친 너비로 맞춰 좁은 창에서도 양쪽 버튼이 잘리지 않게 합니다.
    private void FitWindow()
    {
        var area = ((RectTransform)_window.parent).rect.size;
        if (area.x <= 0 || area.y <= 0) return;
        float extra = PlayerProgressionDebugPanel.IsAvailable ? 238 : 0;
        float scale = Mathf.Min(1, Mathf.Min((area.x - 24) / (PanelWidth + extra), (area.y - 24) / PanelHeight));
        _window.localScale = Vector3.one * Mathf.Max(.01f, scale);
        _window.anchoredPosition = new Vector2(-extra * scale * .5f, 0);
    }
}
