using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;
using static PlayerTerminalUi;

/// <summary>우주선과 필드에서 같은 단말을 쓰도록 기존 HUD의 버튼과 텍스트를 재배치합니다.</summary>
public sealed partial class PlayerSkillTreePanel
{
    private const float RowHeight = 190, RowPitch = 202, PassiveWidth = 1006;
    private const int ActiveRows = 3, WeaponRows = 3, GroupCount = ActiveRows + 1;
    private const float PassivePitch = 199, PassiveHeight = 187;
    private readonly TMP_Text[] _rowCounts = new TMP_Text[GroupCount];
    private Button _activeTab, _passiveTab;
    private RectTransform _candidates, _globals, _details;
    private TMP_Text _hint, _detailType, _detailLevel, _summary, _timing, _requirement, _effectLabel;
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
        TextAlignmentOptions align = TextAlignmentOptions.Left) =>
        FormatText(_status.BodyFont, text, x, y, w, h, size, tint, align);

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
        Format(title, 36, 18, 355, 62, 37, Paper);
        title.fontStyle = FontStyles.Bold;
        title.text = "스킬 강화";
        _activeTab = NewKey(root, "Active Tab", "액티브 스킬", 453, 18, 214, 62, () => ChangePage(false));
        _passiveTab = NewKey(root, "Passive Tab", "패시브 강화", 677, 18, 214, 62, () => ChangePage(true));
        Format(_tokens, 1026, 18, 367, 60, 26, Gold, TextAlignmentOptions.Right);
        Key(_backButton, 1430, 20, 164, 56, 23);
        SurfaceAt(root, "Header Rule", 26, 96, 1568, 2, Line);
        _map = SurfaceAt(root, "Skill Rows", 26, 118, 1030, 784, Surface).rectTransform;
        BuildCandidates(root);
        BuildDetails(root);
        BuildCards();
    }

    private void BuildGroup(RectTransform parent, int row, int group, string name)
    {
        bool active = parent == _map;
        var frame = Frame(parent, $"Row {row + 1}", 0, row * (active ? RowPitch : PassivePitch),
            parent.rect.width, active ? RowHeight : PassiveHeight);
        Caption(frame, "Index", $"0{row + 1}", 26, 32, 120, 28, 20, Ready);
        Caption(frame, "Group", name, 25, 64, 157, 42, 26, Paper);
        var progress = Caption(frame, "Progress", group < 0 ? "스킬 특성" : "", 26, 114, 146, 32, 20, Quiet);
        if (group >= 0) _rowCounts[group] = progress;
        SurfaceAt(frame, "Separator", 177, 30, 2, 130, Line);
    }

    private void BuildPassiveList()
    {
        // 프리팹의 스크롤바와 뷰포트는 유지하고, 옛 트리의 연결선은 새 목록에서 제외합니다.
        _scroll.content.gameObject.SetActive(false);
        const float visibleHeight = WeaponRows * PassivePitch + PassiveHeight;
        Box(_scroll.transform, 26, 118, 1030, visibleHeight);
        Box(_scroll.viewport, 0, 0, PassiveWidth, visibleHeight);
        _scroll.viewport.GetComponent<Image>().color = Surface;
        if (!_scroll.viewport.TryGetComponent<RectMask2D>(out _))
            _scroll.viewport.gameObject.AddComponent<RectMask2D>();
        _scroll.content = SurfaceAt(_scroll.viewport, "Passive Rows", 0, 0, PassiveWidth,
            visibleHeight + ActiveRows * PassivePitch, Surface).rectTransform;
        _scroll.content.pivot = new Vector2(.5f, 1);
        _scroll.content.anchoredPosition = new Vector2(PassiveWidth * .5f, 0);
        BuildGroup(_scroll.content, WeaponRows, ActiveRows, "전투 특성");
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

    private void WeaponRow(int row, PlayerPassiveSkill id)
    {
        var card = Passive(id);
        float y = row * PassivePitch;
        Frame(_scroll.content, $"{id} Row", 0, y, PassiveWidth, PassiveHeight);
        card.Row = -1;
        PrepareCard(card, _scroll.content, 0, y, PassiveWidth, PassiveHeight);
        var rect = (RectTransform)card.Button.transform;
        SurfaceAt(rect, "Separator", 177, 26, 2, 135, Line);
        AddCardIcon(card, 38, 10);
        Format(card.Title, 0, 113, 177, 35, 23, Paper, TextAlignmentOptions.Center);
        Format(card.State, 0, 147, 177, 28, 19, Quiet, TextAlignmentOptions.Center);

        // 총기당 한 번에 한 단계만 구매합니다. 단계별 그림과 이름은 아래 선택 정보와 같은 순서를 따릅니다.
        card.Bars = new Image[PlayerSkillResearch.MaximumPassiveNodeLevel];
        card.RankGates = new Image[card.Bars.Length];
        for (int i = 0; i < card.Bars.Length; i++)
        {
            int rank = i + 1;
            var step = SurfaceAt(rect, $"Rank {rank}", 200 + i * 161, 19, 141, 149, Line);
            card.Bars[i] = step;
            var inset = SurfaceAt(step.transform, "Inset", 3, 3, 135, 143, Surface);
            Caption(step.transform, "Rank", $"Lv.{PlayerSkillResearch.WeaponRankRequiredLevel(rank)}",
                0, 7, 141, 29, 18, Paper, TextAlignmentOptions.Center);
            var icon = SurfaceAt(step.transform, "Icon", 43, 43, 55, 55, Color.white);
            icon.sprite = PlayerSkillTreeIcons.WeaponTrait(id, rank);
            Caption(step.transform, "Title", WeaponRankName(id, rank), 0, 105, 141, 35, 22, Paper, TextAlignmentOptions.Center);
            step.raycastTarget = true;
            card.RankGates[i] = SurfaceAt(step.transform, "Progress Lock", 3, 3, 135, 143, new Color(0, 0, 0, .72f));
            card.RankGates[i].raycastTarget = false;
            Caption(card.RankGates[i].transform, "Required Level", $"Lv.{PlayerSkillResearch.WeaponRankRequiredLevel(rank)}", 0, 49, 135, 42, 28, Paper, TextAlignmentOptions.Center).raycastTarget = false;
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

    // 두 탭의 같은 칸에 스킬과 전용 특성이 오도록 순서는 한 곳에서만 정합니다.
    private void BuildSkillRow(int row, string title, params PlayerSkillId[] skills)
    {
        int traitRow = WeaponRows + 1 + row;
        BuildGroup(_map, row, row, title);
        BuildGroup(_scroll.content, traitRow, -1, title);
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
                row * PassivePitch + 9, 188, 172, Color.clear);
            hitArea.raycastTarget = true;
            var frame = SurfaceAt(hitArea.transform, "Icon Frame", 44, 4, 100, 100, Line);
            var inset = SurfaceAt(frame.transform, "Inset", 3, 3, 94, 94, Surface);
            var icon = SurfaceAt(frame.transform, "Icon", 18, 18, 64, 64, Color.white);
            icon.sprite = PlayerSkillTreeIcons.Active(skill);
            icon.preserveAspect = true;
            Caption(frame.transform, "Title", name, -44, 104, 188, 34, 23, Paper, TextAlignmentOptions.Center);
            Caption(frame.transform, "State", "준비 중", -44, 137, 188, 29, 19, Quiet, TextAlignmentOptions.Center);
            var button = hitArea.gameObject.AddComponent<Button>();
            button.targetGraphic = inset;
            BindPreview(button, frame, icon.sprite, name, PlayerSkillDescriptions.Name(skill), description);
            AddTraitGate(hitArea.transform, skill);
        }
    }

    private void AddTraitGate(Transform parent, PlayerSkillId skill)
    {
        if (_traitGates.TryGetValue(skill, out var old) && old != null) Destroy(old.gameObject);
        var gate = SurfaceAt(parent, "Trait Lock", 47, 7, 94, 94, new Color(0, 0, 0, .72f));
        gate.raycastTarget = false;
        Caption(gate.transform, "Required Level", $"Lv.{PlayerSkillResearch.UnlockRequirement(skill).Level}\n해금 필요", 0, 17, 94, 60, 20, Paper, TextAlignmentOptions.Center).raycastTarget = false;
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
        Mathf.Round(186 + (column + .5f) * ((width - 198) / count) - 94);

    private void Place(SkillCard card, int row, int column, int count)
    {
        bool passive = card.Passive.HasValue;
        var parent = passive ? _scroll.content : _map;
        card.Row = passive ? (row == WeaponRows ? ActiveRows : -1) : row;
        PrepareCard(card, parent, CardX(parent.rect.width, column, count), 9 + row * (passive ? PassivePitch : RowPitch), 188, 172);
        card.Button.transform.SetAsLastSibling();
        AddCardIcon(card, 44, 4);
        Format(card.Title, 0, 108, 188, 34, 23, Paper, TextAlignmentOptions.Center);
        Format(card.State, 0, 141, 188, 29, 19, Quiet, TextAlignmentOptions.Center);
    }

    private void AddCardIcon(SkillCard card, float x, float y)
    {
        var rect = (RectTransform)card.Button.transform;
        card.Frame = SurfaceAt(rect, "Icon Frame", x, y, 100, 100, Line);
        card.Frame.transform.SetAsFirstSibling();
        card.Inset = SurfaceAt(card.Frame.transform, "Inset", 3, 3, 94, 94, Surface);
        Box(card.Icon.transform, x + 18, y + 18, 64, 64);
        if (!card.Passive.HasValue)
        {
            var gate = PlayerSkillResearch.UnlockRequirement(card.Skill);
            card.Gate = SurfaceAt(rect, "Progress Lock", x + 3, y + 3, 94, 94, new Color(0, 0, 0, .72f));
            var label = Caption(card.Gate.transform, "Required Level", $"Lv.{gate.Level}",
                0, 22, 94, 46, 28, Paper, TextAlignmentOptions.Center);
            label.raycastTarget = false;
        }
        card.Lock = new GameObject("Lock Mark", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
        card.Lock.transform.SetParent(rect, false);
        Box(card.Lock.transform, x + 75, y + 75, 22, 22);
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
        ClearPreview();
        _map.gameObject.SetActive(!passive);
        _scroll.gameObject.SetActive(passive);
        _globals.gameObject.SetActive(passive);
        _candidates.gameObject.SetActive(!passive);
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
    private void FitWindow() => FitTerminal(_window);
}
