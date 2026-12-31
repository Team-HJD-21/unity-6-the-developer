using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;
using static PlayerTerminalUi;

/// <summary>우주선과 필드에서 같은 단말을 쓰도록 기존 HUD의 버튼과 텍스트를 재배치합니다.</summary>
public sealed partial class PlayerSkillTreePanel
{
    private const float MenuScale = .675f, PassiveWidth = 1490;
    private const int WeaponRows = 3;
    private const float PassivePitch = 350, PassiveHeight = 250;
    private Button _activeTab, _passiveTab;
    private RectTransform _candidates, _globals, _details;
    private TMP_Text _detailType, _detailLevel, _summary, _requirement, _effectLabel;
    private RectTransform _timing;
    private readonly (TMP_Text label, TMP_Text value)[] _timingRows = new (TMP_Text, TMP_Text)[3];
    private Image _detailIcon;
    private Image[] _progress;
    private Vector2 _originalPosition;
    private Vector3 _originalScale;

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
        FormatText(MenuFont, text, x, y, w, h, size, tint, align);
        text.wordSpacing = -4f;
        text.enableAutoSizing = true;
        text.fontSizeMax = size;
        text.fontSizeMin = Mathf.Min(size, 11);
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
        StyleStatus();
        var sections = new System.Collections.Generic.List<GameObject>();
        foreach (Transform item in _windowBackground)
            if (item != root && item.gameObject.activeSelf) sections.Add(item.gameObject);
        _statusSections = sections.ToArray();

        var title = root.Find("Skill Tree Title").GetComponent<TMP_Text>();
        Format(title, 36, 18, 355, 62, 37, Paper);
        title.fontStyle = FontStyles.Bold;
        title.text = "스킬 강화";
        _activeTab = NewKey(root, "Active Tab", "액티브 스킬", 326, 18, 214, 62, () => ChangePage(false));
        _passiveTab = NewKey(root, "Passive Tab", "패시브 강화", 550, 18, 214, 62, () => ChangePage(true));
        _turretTab = NewKey(root, "Turret Tab", "터렛 연구", 774, 18, 214, 62, OpenTurrets);
        Format(_tokens, 1026, 18, 367, 60, 26, Gold, TextAlignmentOptions.Right);
        Key(_backButton, 1430, 20, 164, 56, 23);
        SurfaceAt(root, "Header Rule", 26, 96, 1568, 2, Line);
        _map = SurfaceAt(root, "Skill Rows", 26, 118, 1526, 883, GridInk).rectTransform;
        _map.pivot = new Vector2(0, 1);
        _map.anchoredPosition = new Vector2(26, -118);
        BuildCandidates(root);
        BuildDetails(root);
        PlayerGraph();
        BuildCards();
    }

    private void EquipmentRow(RectTransform parent, float y, float width)
    {
        var strip = SurfaceAt(parent, "Equipment bay", 18, y, width, 250, new Color32(58, 89, 117, 82));
        SurfaceAt(strip.transform, "Deck", 2, 2, width - 4, 246, new Color32(12, 25, 41, 215));
        for (int i = 0; i < 3; i++)
            SurfaceAt(strip.transform, "Mark", width - 55 + i * 12, 223, 6, 13, Line).transform.localRotation = Quaternion.Euler(0, 0, -25);
    }

    private void BuildGroup(RectTransform parent, int row, string name)
    {
        float y = row * PassivePitch;
        string category = name switch
        {
            "전투 특성" => "COMBAT\nTRAITS",
            "기본 전투" => "BASIC\nCOMBAT",
            "전술 배치" => "TACTICAL\nDEPLOYMENT",
            "궁극기" => "ULTIMATE",
            _ => name
        };
        string[] lines = category.Split('\n');
        EquipmentRow(parent, y, 1454);
        for (int i = 0; i < lines.Length; i++)
            Caption(parent, "Group", lines[i], 40, y + 16 + i * 34, 215, 32, 20, Ready);
    }

    private void BuildPassiveList()
    {
        // 프리팹의 스크롤바와 뷰포트는 유지하고, 옛 트리의 연결선은 새 목록에서 제외합니다.
        _scroll.content.gameObject.SetActive(false);
        const float visibleHeight = 784;
        Box(_scroll.transform, 26, 118, 1030, visibleHeight);
        Box(_scroll.viewport, 0, 0, 1006, visibleHeight);
        _scroll.viewport.GetComponent<Image>().color = Surface;
        if (!_scroll.viewport.TryGetComponent<RectMask2D>(out _))
            _scroll.viewport.gameObject.AddComponent<RectMask2D>();
        Grid(_scroll.viewport, 1006, visibleHeight);
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.scrollSensitivity = 0;
        _scroll.gameObject.AddComponent<PassiveSkillScroll>();
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.viewport.GetComponent<Image>().raycastTarget = true;
        _scroll.content = SurfaceAt(_scroll.viewport, "Passive Rows", 0, 0, PassiveWidth,
            6 * PassivePitch + PassiveHeight + 20, Color.clear).rectTransform;
        _scroll.content.pivot = new Vector2(.5f, 1);
        _scroll.content.anchoredPosition = new Vector2(503, 0);
        _scroll.content.localScale = Vector3.one * MenuScale;

        BuildGroup(_scroll.content, WeaponRows, "전투 특성");
    }

    private void BuildCandidates(RectTransform root)
    {
        _candidates = Frame(root, "Skill Candidates", 26, 727, 1030, 175);
        var title = root.Find("Candidate Section Title").GetComponent<TMP_Text>();
        title.transform.SetParent(_candidates, false);
        Format(title, 23, 10, 350, 39, 23, Gold);
        title.text = "원형 선택창 후보";
        root.Find("Candidate Section Hint").gameObject.SetActive(false);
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
    }

    private static void DetailSpacing(params TMP_Text[] texts)
    {
        foreach (var text in texts)
        {
            text.wordSpacing = -30;
            text.lineSpacing = 28;
            text.characterSpacing = 0;
        }
    }

    private void ShowTiming(PlayerSkillId skill)
    {
        var stats = PlayerSkillDescriptions.Timing(skill, _owner);
        for (int i = 0; i < _timingRows.Length; i++)
        {
            var row = _timingRows[i];
            row.label.transform.parent.gameObject.SetActive(i < stats.Length);
            if (i >= stats.Length) continue;
            Box(row.label.transform.parent, 0, (3 - stats.Length) * 21 + i * 42, 456, 40);
            row.label.text = stats[i].label;
            row.value.text = stats[i].value;
        }
    }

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
        _summary = Caption(_details, "Summary", "", 30, 208, 456, 86, 21, Paper);
        _summary.textWrappingMode = TextWrappingModes.Normal;
        _timing = SurfaceAt(_details, "Specifications", 30, 303, 456, 126, Color.clear).rectTransform;
        for (int i = 0; i < _timingRows.Length; i++)
        {
            var row = SurfaceAt(_timing, "Specification", 0, i * 42, 456, 40, new Color32(11, 23, 37, 165));
            var label = Caption(row.transform, "Label", "", 14, 0, 214, 40, 20, Quiet);
            var value = Caption(row.transform, "Value", "", 232, 0, 210, 40, 20, Ready, TextAlignmentOptions.Right);
            DetailSpacing(label, value);
            _timingRows[i] = (label, value);
        }
        _effectLabel = Caption(_details, "Effect", "강화 효과", 30, 412, 460, 42, 22, Quiet);
        _upgradeStats.transform.SetParent(_details, false);
        _requirement = Caption(_details, "Requirement", "", 30, 607, 456, 62, 22, Gold);
        SurfaceAt(_details, "Action rule", 30, 600, 456, 2, Line);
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

        BuildPassiveList();
        // 선행 스킬이 먼저 보이도록 배치하되 실제 해금 판정은 연구 상태에서만 처리합니다.
        for (int row = 0; row < PlayerSkillDescriptions.ActiveRows.Length; row++)
        {
            var group = PlayerSkillDescriptions.ActiveRows[row];
            BuildSkillRow(row, group.Title, group.Skills);
        }
        WeaponRow(0, PlayerPassiveSkill.DefaultGunTrait);
        WeaponRow(1, PlayerPassiveSkill.CryoTrait);
        WeaponRow(2, PlayerPassiveSkill.SniperTrait);
        Place(Passive(PlayerPassiveSkill.SpannerRepair), WeaponRows, 0, 3);
        Place(Passive(PlayerPassiveSkill.EmergencyRepair), WeaponRows, 1, 3);
        Place(Passive(PlayerPassiveSkill.CryoShatter), WeaponRows, 2, 3);
        AddAttribute(PlayerPassiveSkill.Attack, 0);
        AddAttribute(PlayerPassiveSkill.Movement, 1);
        AddAttribute(PlayerPassiveSkill.CriticalChance, 2);
    }

    private void AddAttribute(PlayerPassiveSkill passive, int index)
    {
        var card = Passive(passive);
        PrepareCard(card, _globals, 18, 87 + index * 63, 408, 58);
        Format(card.Title, 52, 0, 123, 58, 20, Paper);
        Format(card.State, 309, 0, 106, 58, 19, Learned, TextAlignmentOptions.Center);
        Box(card.Icon.transform, 8, 12, 34, 34);
        DetailSpacing(card.Title, card.State);
        card.Bars = Segments(card.Button.transform, 178, 23, 125);
        card.Plus = NewKey(_globals, passive + " Plus", "+", 439, 91 + index * 63, 49, 49, () =>
        {
            if (!IsOpen || _selectedPassive == null || !card.Plus.interactable) return;
            Select(card);
            Upgrade();
        });
    }

    private void WeaponRow(int row, PlayerPassiveSkill id)
    {
        var card = Passive(id);
        float y = row * PassivePitch;
        SurfaceAt(_scroll.content, "Weapon progression", 125, y + 124, 1240, 2, Trace);
        PrepareCard(card, _scroll.content, 0, y, PassiveWidth, PassiveHeight);
        var rect = (RectTransform)card.Button.transform;

        AddCardIcon(card, 37, 37);

        // 총기당 한 번에 한 단계만 구매합니다. 단계별 그림과 이름은 아래 선택 정보와 같은 순서를 따릅니다.
        card.Bars = new Image[PlayerSkillResearch.MaximumPassiveNodeLevel];
        card.RankGates = new Image[card.Bars.Length];
        for (int i = 0; i < card.Bars.Length; i++)
        {
            int rank = i + 1;
            var step = SurfaceAt(rect, $"Rank {rank}", 285 + i * 248, 37, 176, 176, Line);
            card.Bars[i] = step;
            var inset = SurfaceAt(step.transform, "Inset", 2, 2, 172, 172, Surface);
            NodeScreen(inset, SkillTint(card));
            var icon = SurfaceAt(step.transform, "Icon", 30, 32, 116, 116, Color.white);
            icon.preserveAspect = true;
            icon.sprite = Glyph($"{id}-{rank}") ?? PlayerSkillTreeIcons.WeaponTrait(id, rank);
            icon.color = Color.white;
            NodeName(step.transform, WeaponLabel(id, rank));
            step.raycastTarget = true;
            card.RankGates[i] = SurfaceAt(step.transform, "Progress Lock", 2, 28, 172, 144, new Color(0, 0, 0, .65f));
            var levelLabel = Caption(card.RankGates[i].transform, "Rank", $"PLAYER\nLV.{PlayerSkillResearch.WeaponRankRequiredLevel(id, rank)}",
                0, 26, 172, 72, 19, Paper, TextAlignmentOptions.Center);
            levelLabel.lineSpacing = 35;
            levelLabel.raycastTarget = false;

            var button = step.gameObject.AddComponent<Button>();
            button.targetGraphic = inset;
            EnableNavigation(button);
            var colors = button.colors;
            colors.highlightedColor = new Color(1.6f, 1.6f, 1.6f);
            button.colors = colors;
            button.onClick.AddListener(() =>
            {
                if (!IsOpen || _selectedPassive == null) return;
                GameInput.TryConsumePrimaryPointerPress();
                Select(card, rank);
            });
        }
    }

    private void BuildSkillRow(int row, string title, params PlayerSkillId[] skills)
    {
        int traitRow = WeaponRows + 1 + row;
        BuildGroup(_scroll.content, traitRow, title);
        for (int column = 0; column < skills.Length; column++)
        {
            var skill = skills[column];
            Place(Skill(skill), row, column, skills.Length);
            BuildSkillTrait(skill, traitRow, column, skills.Length);
        }
    }

    private void BuildSkillTrait(PlayerSkillId skill, int row, int column, int count)
    {
        switch (skill)
        {
            case PlayerSkillId.Bomb: Place(Passive(PlayerPassiveSkill.ChainDetonation), row, column, count); break;
            case PlayerSkillId.PlayerTurret: Preview("집중 조준", "터렛이 같은 적을 계속 공격하면 피해가 증가합니다."); break;
            case PlayerSkillId.DualWield: Preview("교차 사격", "두 총으로 같은 적을 맞히면 추가 피해를 줍니다."); break;
            case PlayerSkillId.AttackDrone: Place(Passive(PlayerPassiveSkill.LaserAmplifier), row, column, count); break;
            case PlayerSkillId.EnergyBarrier: Preview("반사 장갑", "방벽이 받은 피해 일부를 공격자에게 돌려줍니다."); break;
            case PlayerSkillId.LureBeacon: Preview("유도 펄스", "비콘이 주기적으로 더 멀리 있는 적을 끌어들입니다."); break;
            case PlayerSkillId.Portal: Preview("잔류 가속", "포털을 통과하면 잠시 이동 속도가 빨라집니다."); break;
            case PlayerSkillId.Hologram: Place(Passive(PlayerPassiveSkill.ProjectionTime), row, column, count); break;
            case PlayerSkillId.FocusedBarrage: Preview("과열 탄막", "연사 후반부에 발사하는 탄환의 피해가 증가합니다."); break;
            case PlayerSkillId.CryoBurst: Preview("빙결 지대", "폭발한 자리에 적을 느리게 하는 얼음 지대가 남습니다."); break;
            case PlayerSkillId.PrecisionShot: Preview("최후의 일격", "정밀 저격 마지막 발의 피해가 증가합니다."); break;
            case PlayerSkillId.OrbitalStrike: Place(Passive(PlayerPassiveSkill.BlastRadius), row, column, count); break;
        }
        if (skill == PlayerSkillId.Bomb) AddTraitGate(Passive(PlayerPassiveSkill.ChainDetonation).Button.transform, skill);
        if (skill == PlayerSkillId.AttackDrone) AddTraitGate(Passive(PlayerPassiveSkill.LaserAmplifier).Button.transform, skill);
        if (skill == PlayerSkillId.Hologram) AddTraitGate(Passive(PlayerPassiveSkill.ProjectionTime).Button.transform, skill);
        if (skill == PlayerSkillId.OrbitalStrike) AddTraitGate(Passive(PlayerPassiveSkill.BlastRadius).Button.transform, skill);

        void Preview(string name, string description)
        {
            var hitArea = SurfaceAt(_scroll.content, $"{skill} Preview", CardX(PassiveWidth, column, count),
                row * PassivePitch + 37, 176, 176, Color.clear);
            hitArea.raycastTarget = true;
            var frame = SurfaceAt(hitArea.transform, "Icon Frame", 0, 0, 176, 176, Line);
            var inset = SurfaceAt(frame.transform, "Inset", 2, 2, 172, 172, Surface);
            NodeScreen(inset, Ready);
            var icon = SurfaceAt(frame.transform, "Icon", 30, 30, 116, 116, Color.white);
            icon.sprite = Glyph(skill.ToString()) ?? PlayerSkillTreeIcons.Active(skill);
            icon.preserveAspect = true;
            NodeName(frame.transform, PreviewLabel(skill));
            Caption(frame.transform, "State", "준비 중", 8, 141, 160, 30, 18, Quiet, TextAlignmentOptions.Center);
            var button = hitArea.gameObject.AddComponent<Button>();
            button.targetGraphic = inset;
            BindPreview(button, frame, icon.sprite, name, PlayerSkillDescriptions.Name(skill), description);
            AddTraitGate(hitArea.transform, skill);
        }
    }

    private void AddTraitGate(Transform parent, PlayerSkillId skill)
    {
        if (_traitGates.TryGetValue(skill, out var old) && old != null) Destroy(old.gameObject);
        var gate = SurfaceAt(parent, "Trait Lock", 2, 30, 172, 108, new Color(0, 0, 0, .72f));
        gate.raycastTarget = false;
        Caption(gate.transform, "Required skill", "LOCKED", 10, 30, 152, 48, 19, Paper, TextAlignmentOptions.Center).raycastTarget = false;
        _traitGates[skill] = gate;
    }
    private void BindPreview(Button button, Image frame, Sprite icon, string name, string source, string description)
    {
        var colors = button.colors;
        colors.highlightedColor = colors.selectedColor = new Color(1.6f, 1.6f, 1.6f);
        button.colors = colors;
        var preview = new TraitPreview { Frame = frame, Icon = icon, Name = name, Source = source, Description = description };
        button.onClick.AddListener(() =>
        {
            if (!IsOpen || _selectedPassive == null) return;
            GameInput.TryConsumePrimaryPointerPress();
            ClearPreview();
            _preview = preview;
            frame.color = Gold;
            Refresh();
        });
    }

    private static float CardX(float width, int column, int count) =>
        Mathf.Round(242 + (column + .5f) * ((width - 290) / count) - 88);

    private void Place(SkillCard card, int row, int column, int count)
    {
        bool passive = card.Passive.HasValue;
        var parent = passive ? _scroll.content : _map;
        float x = CardX(parent.rect.width, column, count);
        float y = 37 + row * PassivePitch;
        if (!passive)
        {
            int index = _menuOrder[card.Skill];
            x = 150 + index % 4 * 350;
            y = 59 + index / 4 * 286;
        }
        PrepareCard(card, parent, x, y, 176, 176);
        AddCardIcon(card, 0, 0);
    }

    private static string WeaponLabel(PlayerPassiveSkill weapon, int rank) => weapon switch
    {
        PlayerPassiveSkill.CryoTrait => rank switch { 1 => "Long Reach", 2 => "Wide Nozzle", 3 => "Slow Field", 4 => "Frostbite", _ => "Ice Age" },
        PlayerPassiveSkill.SniperTrait => rank switch { 1 => "Long Shot", 2 => "Rapid Fire", 3 => "Focus", 4 => "Quick Scope", _ => "Weak Spot" },
        _ => rank switch { 1 => "Ext. Mag", 2 => "Hard Round", 3 => "Fire Rate", 4 => "Blast Tip", _ => "Overclock" }
    };

    private static string PreviewLabel(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.PlayerTurret => "Target Lock", PlayerSkillId.DualWield => "Crossfire",
        PlayerSkillId.EnergyBarrier => "Reflect", PlayerSkillId.LureBeacon => "Lure Pulse",
        PlayerSkillId.Portal => "Afterburn", PlayerSkillId.FocusedBarrage => "Heat Volley",
        PlayerSkillId.CryoBurst => "Ice Field", PlayerSkillId.PrecisionShot => "Final Shot",
        _ => skill.ToString()
    };

    private static string SkillLabel(SkillCard card) => card.Passive switch
    {
        PlayerPassiveSkill.DefaultGunTrait => "Rifle", PlayerPassiveSkill.CryoTrait => "Cryo Gun",
        PlayerPassiveSkill.SniperTrait => "Sniper", PlayerPassiveSkill.SpannerRepair => "Repair",
        PlayerPassiveSkill.EmergencyRepair => "First Aid", PlayerPassiveSkill.CryoShatter => "Shatter",
        PlayerPassiveSkill.ChainDetonation => "Chain Blast", PlayerPassiveSkill.LaserAmplifier => "Laser Amp",
        PlayerPassiveSkill.ProjectionTime => "Projection", PlayerPassiveSkill.BlastRadius => "Blast Radius",
        _ => card.Skill switch
        {
            PlayerSkillId.Bomb => "Time Bomb", PlayerSkillId.PlayerTurret => "Turret",
            PlayerSkillId.AttackDrone => "Drone", PlayerSkillId.EnergyBarrier => "Barrier",
            PlayerSkillId.LureBeacon => "Beacon", PlayerSkillId.DualWield => "Dual Wield",
            PlayerSkillId.FocusedBarrage => "Barrage", PlayerSkillId.CryoBurst => "Cryo Burst",
            PlayerSkillId.PrecisionShot => "Deadeye", PlayerSkillId.OrbitalStrike => "Orbital",
            _ => card.Skill.ToString()
        }
    };

    private void NodeName(Transform parent, string title) =>
        Caption(parent, "Name", title, 9, 4, 158, 26, 17, Paper).raycastTarget = false;

    private void AddCardIcon(SkillCard card, float x, float y)
    {
        var rect = (RectTransform)card.Button.transform;
        card.Frame = SurfaceAt(rect, "Icon Frame", x, y, 176, 176, Line);
        card.Frame.transform.SetAsFirstSibling();
        card.Inset = SurfaceAt(card.Frame.transform, "Inset", 2, 2, 172, 172, Surface);
        NodeScreen(card.Inset, SkillTint(card));
        NodeName(card.Frame.transform, SkillLabel(card));
        card.Title.gameObject.SetActive(false);
        card.State.gameObject.SetActive(false);
        int count = card.Passive.HasValue ? PlayerSkillResearch.MaximumPassiveRank(card.Passive.Value) : PlayerSkillResearch.MaximumLevel;
        card.Gauge = RankGauge(card.Frame.transform, count);
        float size = card.Passive.HasValue && PlayerSkillResearch.IsWeaponTrait(card.Passive.Value) ? 158 : 116;
        Box(card.Icon.transform, x + 88 - size / 2, y + 88 - size / 2, size, size);
        if (!card.Passive.HasValue || PlayerSkillResearch.IsWeaponTrait(card.Passive.Value))
        {
            card.Gate = SurfaceAt(rect, "Progress Lock", x + 2, y + 30, 172, 114, new Color(0, 0, 0, .66f));
            SurfaceAt(card.Gate.transform, "Readout", 0, 23, 172, 68, new Color32(6, 12, 27, 165));
            card.GateText = Caption(card.Gate.transform, "Requirement", "", 12, 23, 148, 68, 19, Paper, TextAlignmentOptions.Center);
            card.GateText.lineSpacing = 35;
            card.GateText.raycastTarget = false;
        }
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
            ? Glyph(passive.ToString()) ?? PlayerSkillTreeIcons.Passive(passive)
            : Glyph(card.Skill.ToString()) ?? PlayerSkillTreeIcons.Active(card.Skill);
        card.Icon.enabled = true;
        card.Icon.preserveAspect = true;
        card.Icon.raycastTarget = false;
        card.Title.text = card.Passive.HasValue ? PassiveName(card.Passive.Value) : PlayerSkillDescriptions.Name(card.Skill);
    }

    private void ShowPage(bool passive)
    {
        ClearPreview();
        _turretPage = false;
        _session = null;
        if (_researchRoot != null) _researchRoot.gameObject.SetActive(false);
        _details.gameObject.SetActive(true);
        SetKeyFace(_turretTab, false);
        _map.gameObject.SetActive(!passive);
        _scroll.gameObject.SetActive(passive);
        _globals.gameObject.SetActive(passive);
        _candidates.gameObject.SetActive(!passive);
        SetKeyFace(_activeTab, !passive);
        SetKeyFace(_passiveTab, passive);

        float height = passive ? 477 : 784;
        Box(_details, 1078, 902 - height, 516, height);
        Box(_details.Find("Inset"), 2, 2, 512, height - 4);
        float size = passive ? 76 : 100, left = passive ? 124 : 150;
        Box(_detailIcon.transform, 30, passive ? 63 : 66, size, size);
        Format(_selectionText, left, passive ? 58 : 67, 486 - left, 46, 29, Paper);
        _selectionText.fontStyle = FontStyles.Bold;
        Box(_detailLevel.transform, left, passive ? 104 : 119, 486 - left, 36);
        _summary.gameObject.SetActive(!passive);
        _timing.gameObject.SetActive(!passive);
        Box(_effectLabel.transform, 30, passive ? 179 : 439, 456, 36);
        Format(_upgradeStats, 30, passive ? 220 : 481, 456, passive ? 72 : 112, 21, Paper, TextAlignmentOptions.TopLeft);
        _upgradeStats.textWrappingMode = TextWrappingModes.Normal;
        DetailSpacing(_detailType, _selectionText, _detailLevel, _summary, _effectLabel, _upgradeStats, _requirement);
        Box(_details.Find("Action rule"), 30, height - 182, 456, 2);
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
        FitTerminal(_window);
        _window.anchoredPosition = Vector2.zero;
        _status.FitDebugPanel();
    }
}
