using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using TeamHJD.Game.Presentation;
using static PlayerTerminalUi;

/// <summary>스킬 단말의 액티브·패시브 선택과 강화, 원형 선택창 후보 네 칸을 연구 상태에 연결합니다.</summary>
[DisallowMultipleComponent]
public sealed partial class PlayerSkillTreePanel : MonoBehaviour
{
    [System.Serializable]
    private sealed class SkillCard
    {
        public PlayerSkillId Skill;
        public TMP_Text Title;
        public TMP_Text Summary;
        public Image Icon;
        public Button Button;
        public TMP_Text State;
        public PlayerPassiveSkill? Passive;
        public Image Frame, Inset, Gate;
        public TMP_Text GateText;
        public Image[] Bars;
        public Image[] RankGates;
        public Image[] Gauge;
        public Button Plus;
        public bool IsConfigured => Title != null && Summary != null && Icon != null &&
            Button != null && State != null;
    }
    // 미리보기는 저장·해금용 스킬 ID가 없으므로 연구 목록과 분리합니다.
    private sealed class TraitPreview
    {
        public Image Frame;
        public Sprite Icon;
        public string Name, Source, Description;
    }

    private TraitPreview _preview;
    private readonly System.Collections.Generic.Dictionary<PlayerSkillId, Image> _traitGates = new System.Collections.Generic.Dictionary<PlayerSkillId, Image>();
    // 0은 총기 행 전체를 선택한 상태로, 강화 후 자동으로 다음 단계의 설명을 보여 줍니다.
    private int _selectedWeaponRank;
    [SerializeField] private PlayerStatusPanel _status;
    [SerializeField] private GameObject _panelRoot;
    [SerializeField] private Button _openButton;
    [SerializeField] private Button _backButton;
    [SerializeField] private ScrollRect _scroll;
    [SerializeField] private GameObject[] _statusSections;
    [SerializeField] private SkillCard[] _cards;
    [SerializeField] private TMP_Text _tokens, _selectionText;
    [SerializeField] private Button _unlock;
    [SerializeField] private Button _upgrade;
    [SerializeField] private TMP_Text _upgradeStats;
    [SerializeField] private Button[] _candidateButtons;
    [SerializeField] private Image[] _candidateIcons;
    [SerializeField] private TMP_Text[] _candidateNames, _candidateStates;
    [SerializeField] private RectTransform _window, _windowBackground;
    private Vector2 _originalWindowSize, _originalBackgroundSize;
    private bool _windowExpanded;
    private PlayerSkillController _owner;
    private TMP_Text _backLabel;
    private string _statusBackText;
    private PlayerSkillId _selected = PlayerSkillId.Bomb;
    private SkillCard _selectedPassive;
    private SkillCard _lastPassive;
    private bool _dirty, _canModify, _canAssign;
    private int _shownTokens, _shownLevel, _shownStage;
    private GameObject _previousFocus;
    private RectTransform _map;
    public bool IsOpen => _panelRoot != null && _panelRoot.activeSelf;
    public bool IsConfigured => _status != null && _panelRoot != null && _panelRoot != gameObject &&
        _panelRoot.transform.IsChildOf(transform) && _backButton != null &&
        _scroll != null && _scroll.content != null && _scroll.viewport != null &&
        _statusSections != null && _statusSections.Length > 0 &&
        System.Array.TrueForAll(_statusSections, section => section != null && section != gameObject && section != _panelRoot) &&
        _cards != null && _cards.Length >= 6 && System.Array.TrueForAll(_cards, card => card != null && card.IsConfigured) &&
        _tokens != null && _selectionText != null && _unlock != null && _upgrade != null && _upgradeStats != null && _candidateButtons != null && _candidateButtons.Length == 4 &&
        System.Array.TrueForAll(_candidateButtons, button => button != null) &&
        _candidateIcons != null && _candidateIcons.Length == 4 && System.Array.TrueForAll(_candidateIcons, icon => icon != null) &&
        _candidateNames != null && _candidateNames.Length == 4 && System.Array.TrueForAll(_candidateNames, text => text != null) &&
        _candidateStates != null && _candidateStates.Length == 4 && System.Array.TrueForAll(_candidateStates, text => text != null) &&
        _window != null && _windowBackground != null;

    private void OnEnable()
    {
        if (_openButton != null)
        {
            // 기존 HUD의 상태 영역을 복원할 때 스킬 바로 가기가 다시 표시되지 않게 합니다.
            var shortcut = _openButton.gameObject;
            shortcut.SetActive(false);
            if (_statusSections != null)
                _statusSections = System.Array.FindAll(_statusSections, section => section != shortcut);
        }
        Close();
        BuildMap();
        if (_windowBackground != null)
            MissionUiArt.UseSprite(_windowBackground.GetComponent<Image>(), MissionUiArt.Shell, Color.white);
        if (_backButton != null)
        {
            _backLabel = _backButton.GetComponentInChildren<TMP_Text>(true);
            if (_backLabel != null) _statusBackText = _backLabel.text;
            _backButton.onClick.AddListener(CloseFromButton);
        }
        if (_unlock != null) _unlock.onClick.AddListener(Unlock);
        if (_upgrade != null) _upgrade.onClick.AddListener(Upgrade);
        if (_cards != null) foreach (var card in _cards)
        { if (card?.Button == null) continue; card.Button.onClick.AddListener(() => Select(card)); }
        if (_candidateButtons != null) for (int i=0;i<_candidateButtons.Length;i++)
        { int slot=i; if (_candidateButtons[i] != null) _candidateButtons[i].onClick.AddListener(() => Assign(slot)); }
    }

    private SkillCard Skill(PlayerSkillId id) => System.Array.Find(_cards, card => card.Skill == id && !card.Passive.HasValue);

    private SkillCard Passive(PlayerPassiveSkill id) => System.Array.Find(_cards, card => card.Passive == id);

    private void AddCard(SkillCard template, PlayerSkillId id, PlayerPassiveSkill? passive = null)
    {
        var node = Instantiate(template.Button, _map);
        node.name = passive.HasValue ? $"{passive} Node" : $"{id} Node";
        var rect = (RectTransform)node.transform;
        var card = new SkillCard
        {
            Skill = id,
            Passive = passive,
            Button = node,
            Title = rect.Find(template.Title.name)?.GetComponent<TMP_Text>(),
            Summary = rect.Find(template.Summary.name)?.GetComponent<TMP_Text>(),
            State = rect.Find(template.State.name)?.GetComponent<TMP_Text>(),
            Icon = rect.Find(template.Icon.name)?.GetComponent<Image>()
        };
        card.Icon.sprite = null;
        System.Array.Resize(ref _cards, _cards.Length + 1);
        _cards[^1] = card;
    }

    private void OnDisable()
    {
        if (_backButton != null) _backButton.onClick.RemoveListener(CloseFromButton);
        if (_unlock != null) _unlock.onClick.RemoveListener(Unlock);
        if (_upgrade != null) _upgrade.onClick.RemoveListener(Upgrade);
        if (_cards != null) foreach(var card in _cards) card?.Button?.onClick.RemoveAllListeners();
        if (_candidateButtons != null) foreach(var button in _candidateButtons) if(button != null) button.onClick.RemoveAllListeners();
        Close();
    }

    public void Open()
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (!isActiveAndEnabled || !IsConfigured || !_status.isActiveAndEnabled || !_status.IsOpen) return;
        if (IsOpen) return;
        _owner = _status.Owner != null ? _status.Owner.GetComponent<PlayerSkillController>() : null;
        var events = EventSystem.current;
        _previousFocus = events != null ? events.currentSelectedGameObject : null;
        _selected = PlayerSkillId.Bomb;
        _selectedPassive = null;
        if (_backLabel != null) _backLabel.text = _status.IsUsingSkillStation ? "닫기" : _statusBackText;
        if (_owner?.Research != null) _owner.Research.Changed += MarkDirty;
        _lastPassive = null;
        ResetView(_scroll);
        ResetView(_turretScroll);
        foreach (var section in _statusSections) section.SetActive(false);
        _originalWindowSize = _window.sizeDelta;
        _originalBackgroundSize = _windowBackground.sizeDelta;
        _originalPosition = _window.anchoredPosition;
        _originalScale = _window.localScale;
        _window.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        _windowBackground.sizeDelta = _window.sizeDelta - Vector2.one * 4;
        _windowExpanded = true;
        FitWindow();
        _turretTab.gameObject.SetActive(true);
        ShowPage(false);
        _panelRoot.SetActive(true);
        if (events != null) events.SetSelectedGameObject(Skill(PlayerSkillId.Bomb)?.Button.gameObject);
        Refresh();
    }

    public bool TryClose()
    {
        if (!IsOpen) return false;
        GameInput.TryConsumePrimaryPointerPress();
        var events = EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        bool restoreFocus = selected != null && (selected.transform.IsChildOf(_panelRoot.transform) || selected == _backButton.gameObject);
        if (_owner != null && _owner.Research != null) _owner.Research.Changed -= MarkDirty;
        _session = null;
        _turretPage = false;
        _owner = null;
        _panelRoot.SetActive(false);
        if (_backLabel != null) _backLabel.text = _statusBackText;
        if (_windowExpanded)
        {
            _window.sizeDelta = _originalWindowSize; _windowBackground.sizeDelta = _originalBackgroundSize;
            _window.anchoredPosition = _originalPosition;
            _window.localScale = _originalScale;
            _status.FitDebugPanel();
            _windowExpanded = false;
        }
        if (_statusSections != null)
            foreach (var section in _statusSections) if (section != null) section.SetActive(true);
        if (restoreFocus) events.SetSelectedGameObject(_previousFocus != null && _previousFocus.activeInHierarchy ? _previousFocus : null);
        _previousFocus = null;
        return true;
    }

    public void Close() => TryClose();

    private void CloseFromButton()
    {
        if (_status != null && _status.IsUsingSkillStation) _status.Close();
        else Close();
    }

    private void ChangePage(bool passive)
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (!IsOpen || !_turretPage && passive == (_selectedPassive != null)) return;
        _selectedPassive = passive ? _lastPassive ?? Passive(PlayerPassiveSkill.Attack) : null;
        ShowPage(passive);
        Refresh();
    }

    public void Select(PlayerSkillId skill)
    {
        if (!IsOpen || skill == PlayerSkillId.None || Skill(skill) == null) return;
        _selected = skill;
        if (_turretPage || _selectedPassive != null) ChangePage(false);
        else Refresh();
    }

    private void Select(SkillCard card, int weaponRank = 0)
    {
        if (!card.Passive.HasValue) { Select(card.Skill); return; }
        ClearPreview();
        _selectedWeaponRank = weaponRank;
        _lastPassive = card;
        if (_selectedPassive == null) ChangePage(true);
        else { _selectedPassive = card; Refresh(); }
    }

    public bool Assign(int slot)
    {
        GameInput.TryConsumePrimaryPointerPress();
        bool accepted = IsOpen && !_turretPage && _selectedPassive == null && _owner != null && _owner.Research != null &&
            _owner.Research.TrySetCandidate(slot, _selected);
        Refresh();
        return accepted;
    }

    public void Unlock()
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (IsOpen && !_turretPage && _selectedPassive == null && _owner != null) _owner.Research?.TryUnlock(_selected);
        Refresh();
    }

    public void Upgrade()
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (!IsOpen || _turretPage || _owner == null || _preview != null) return;
        // 여러 단계에 나눠 저장한 랭크도 원본이 투자 가능한 순서대로 한 번만 올립니다.
        if (_selectedPassive != null)
        {
            var passive = _selectedPassive.Passive.Value;
            if (_selectedWeaponRank > 0 && _selectedWeaponRank != _owner.Research.PassiveRank(passive) + 1) return;
            _owner.Research.TryUpgradePassive(passive);
        }
        else _owner.Research?.TryUpgrade(_selected);
        Refresh();
    }

    private void MarkDirty() => _dirty = true;

    private void LateUpdate()
    {
        if (!IsOpen || _owner == null || _owner.Research == null) return;
        FitWindow();
        var research = _owner.Research;
        if (_turretPage && _session == null && research.HasCampaignResearch && Time.frameCount % 30 == 0)
        {
            _session = research.OpenCampaignResearch();
            if (_session != null) _dirty = true;
        }
        if (_dirty || (_turretPage && _session != null && _canResearch != _session.CanPurchase) || _canModify != research.CanModify || _canAssign != research.CanChangeCandidates ||
            _shownTokens != research.Tokens || _shownLevel != research.PlayerLevel ||
            _shownStage != research.HighestStage) Refresh();
    }

    private void Refresh()
    {
        if (!IsOpen || _owner == null || _owner.Research == null) return;
        var research = _owner.Research;
        foreach (var gate in _traitGates)
            if (gate.Value != null) gate.Value.gameObject.SetActive(!research.PracticeEnabled && research.Level(gate.Key) == 0);
        _dirty = false;
        _canModify = research.CanModify;
        _canAssign = research.CanChangeCandidates;
        _shownTokens = research.Tokens;
        _shownLevel = research.PlayerLevel;
        _shownStage = research.HighestStage;
        _tokens.text = $"스킬 토큰    {_shownTokens:00}";
        if (_turretPage) { RefreshResearch(); return; }
        bool passives = _selectedPassive != null;
        foreach (var card in _cards)
        {
            if (card.Passive.HasValue != passives) continue;
            bool selected = passives ? _preview == null && card == _selectedPassive : card.Skill == _selected;
            int level, limit;
            string missing;
            bool available;
            if (card.Passive is PlayerPassiveSkill passive)
            {
                level = research.PassiveRank(passive);
                limit = PlayerSkillResearch.MaximumPassiveRank(passive);
                missing = MissingPassivePrerequisite(research, passive);
                available = research.CanUpgradePassive(passive);
            }
            else
            {
                level = research.Level(card.Skill);
                limit = PlayerSkillResearch.MaximumLevel;
                missing = !_owner.IsConfiguredSkill(card.Skill) ? "준비 중" :
                    level > 0 ? null : MissingSkillPrerequisite(research, card.Skill);
                available = level > 0 ? research.CanUpgrade(card.Skill) : research.CanUnlock(card.Skill);
            }

            if (card.Plus != null)
            {
                var id = card.Passive.Value;
                card.State.text = PassivePreview(id, level, level).Replace(" %", "%");
                card.Title.color = selected ? Gold : Paper;
                card.State.color = level == limit ? Gold : Learned;
                card.Plus.interactable = available;
                for (int i = 0; i < card.Bars.Length; i++)
                    card.Bars[i].color = i < level ? card.State.color : Line;
            }
            else
            {
                FillGauge(card.Gauge, level);
                bool gated = !passives && !research.MeetsUnlockProgress(card.Skill);
                if (card.Gate != null && card.Passive is PlayerPassiveSkill root)
                {
                    int next = research.PassiveRank(root) + 1; // 루트에는 다음 투자 단계의 레벨 조건만 표시
                    gated = !research.PracticeEnabled && next <= card.Bars.Length &&
                        research.PlayerLevel < PlayerSkillResearch.WeaponRankRequiredLevel(root, next);
                    card.Gate.gameObject.SetActive(gated);
                    if (gated) card.GateText.text = $"PLAYER\nLV.{PlayerSkillResearch.WeaponRankRequiredLevel(root, next)}";
                }
                else if (card.Gate != null)
                {
                    card.Gate.gameObject.SetActive(gated);
                    var requirement = PlayerSkillResearch.UnlockRequirement(card.Skill);
                    card.GateText.text = research.HighestStage < requirement.Stage
                        ? $"STAGE {requirement.Stage:00}" : $"PLAYER\nLV.{requirement.Level}";
                }
                bool locked = gated || missing != null;
                if (card.RankGates != null && card.Passive is PlayerPassiveSkill weapon)
                    for (int i = 0; i < card.RankGates.Length; i++)
                        card.RankGates[i].gameObject.SetActive(!research.PracticeEnabled && research.PassiveRank(weapon) < i + 1 &&
                            research.PlayerLevel < PlayerSkillResearch.WeaponRankRequiredLevel(weapon, i + 1));
                if (card.Bars is { Length: > 0 })
                {
                    for (int i = 0; i < card.Bars.Length; i++)
                        card.Bars[i].color = i < level ? (level == limit ? Gold : Learned) :
                            i == level && !locked ? Ready : NodeEdge;
                    if (selected && _selectedWeaponRank > 0)
                        card.Bars[_selectedWeaponRank - 1].color = Gold;
                }
                Color state = level == limit ? Gold : level > 0 ? Learned : locked ? Quiet : Ready;
                card.Icon.color = !selected && locked && level == 0 ? new Color(1, 1, 1, .76f) : Color.white;
                card.Frame.color = selected ? Gold : locked ? NodeEdge : state;
                card.Inset.color = selected ? new Color32(26, 26, 36, 255) : NodeInk;
            }
            if (selected) ShowSelection(card, level, limit, missing, available);
        }
        if (_preview != null) ShowPreview(_preview);
        if (!passives) RefreshCandidates(research);
    }

    private void ClearPreview()
    {
        _selectedWeaponRank = 0;
        if (_preview == null) return;
        _preview.Frame.color = Line;
        _preview = null;
    }

    private void ShowPreview(TraitPreview preview)
    {
        _detailType.text = "특성 미리보기";
        _selectionText.text = preview.Name;
        _detailIcon.sprite = preview.Icon;
        _detailLevel.text = preview.Source;
        foreach (var bar in _progress) bar.gameObject.SetActive(false);
        _effectLabel.text = "예정 효과";
        _upgradeStats.text = preview.Description;
        _requirement.text = "아직 적용되지 않는 효과입니다.";
        _unlock.gameObject.SetActive(false);
        _upgrade.gameObject.SetActive(true);
        _upgrade.interactable = false;
        SetKeyFace(_upgrade, false);
        _upgrade.GetComponentInChildren<TMP_Text>(true).text = "준비 중";
    }

    private void ShowSelection(SkillCard card, int level, int limit, string missing, bool available)
    {
        bool maximum = level >= limit, passive = card.Passive.HasValue;
        bool unlock = !passive && level == 0;
        _detailIcon.sprite = card.Icon.sprite;
        _selectionText.text = card.Title.text;
        _detailType.text = passive ? "선택한 패시브" : IsUltimate(card.Skill) ? "궁극기" : "액티브 스킬";
        _detailLevel.text = maximum ? $"LV.{level} / {limit} MAX" : $"LV.{level} / {limit}";
        for (int i = 0; i < _progress.Length; i++)
        {
            var bar = _progress[i];
            bar.gameObject.SetActive(i < limit);
            if (i >= limit) continue;
            Box(bar.transform, 30 + i * 456f / limit, passive ? 154 : 185, 456f / limit - 5, 12);
            bar.color = i < level ? maximum ? Gold : Learned : Line;
        }
        _effectLabel.text = maximum ? "현재 효과" : unlock ? "해금 조건" : "강화 효과";
        if (card.Passive is PlayerPassiveSkill weapon && PlayerSkillResearch.IsWeaponTrait(weapon))
        {
            ShowWeaponRank(weapon, level, limit, available);
            return;
        }
        if (passive)
            _upgradeStats.text = PassivePreview(card.Passive.Value, level, maximum ? level : level + 1).Replace(" %", "%");
        else
        {
            _summary.text = PlayerSkillDescriptions.Summary(card.Skill, _owner);
            ShowTiming(card.Skill);
            _upgradeStats.text = unlock ? missing == null ? "선행 조건 충족" : $"필요한 연구 / {missing}" :
                PlayerSkillDescriptions.UpgradeStats(card.Skill, _owner);
        }
        _requirement.text = maximum ? "모든 강화를 완료했습니다." :
            missing != null ? unlock ? "선행 연구를 먼저 완료하세요." : $"선행 필요 / {missing}" :
            available ? "필요 토큰 1개" : _shownTokens == 0 ? "스킬 토큰이 1개 필요합니다." : "현재 강화할 수 없습니다.";
        if (unlock && !_owner.Research.MeetsUnlockProgress(card.Skill))
        {
            var gate = PlayerSkillResearch.UnlockRequirement(card.Skill);
            bool stageLocked = _shownStage < gate.Stage;
            _upgradeStats.text = stageLocked ? $"스테이지 {gate.Stage} 도달 필요" : $"플레이어 Lv.{gate.Level} 필요";
            _requirement.text = stageLocked ? $"현재 스테이지 {_shownStage}" : $"현재 Lv.{_shownLevel}";
        }
        _unlock.gameObject.SetActive(unlock);
        _upgrade.gameObject.SetActive(!unlock);
        _unlock.interactable = unlock && available;
        _upgrade.interactable = !unlock && available;
        var action = unlock ? _unlock : _upgrade;
        SetKeyFace(action, available);
        action.GetComponentInChildren<TMP_Text>(true).text = maximum ? "최고 레벨" : unlock ? "스킬 해금" : "레벨 강화";
    }

    private void ShowWeaponRank(PlayerPassiveSkill weapon, int level, int limit, bool available)
    {
        int rank = _selectedWeaponRank > 0 ? _selectedWeaponRank : Mathf.Min(level + 1, limit);
        int required = PlayerSkillResearch.WeaponRankRequiredLevel(weapon, rank);
        bool learned = rank <= level;
        bool next = rank == level + 1;
        bool canBuy = next && available;
        _detailType.text = $"{PassiveName(weapon)} / {rank}단계";
        _selectionText.text = WeaponRankName(weapon, rank);
        _detailIcon.sprite = Glyph($"{weapon}-{rank}") ?? PlayerSkillTreeIcons.WeaponTrait(weapon, rank);
        _detailLevel.text = $"필요 Lv.{required} / 현재 Lv.{_shownLevel}";
        _effectLabel.text = learned ? "적용 중인 효과" : "강화 효과";
        _upgradeStats.text = WeaponEffect(weapon, rank);
        _requirement.text = learned ? "이미 습득한 특성입니다." :
            !next ? $"먼저 {rank - 1}단계 {WeaponRankName(weapon, rank - 1)} 습득" :
            !_owner.Research.PracticeEnabled && _shownLevel < required ? $"플레이어 Lv.{required}에 강화 가능" :
            _owner.Research.PracticeEnabled ? "연습장 무료 강화" :
            _shownTokens == 0 ? "스킬 토큰이 1개 필요합니다." : "필요 토큰 1개";
        _unlock.gameObject.SetActive(false);
        _upgrade.gameObject.SetActive(true);
        _upgrade.interactable = canBuy;
        SetKeyFace(_upgrade, canBuy);
        _upgrade.GetComponentInChildren<TMP_Text>(true).text = learned ? "습득 완료" : $"{rank}단계 강화";
    }

    private void RefreshCandidates(PlayerSkillResearch research)
    {
        bool canAssign = _canAssign && research.IsUnlocked(_selected) && _owner.IsConfiguredSkill(_selected);
        bool field = !_canAssign && _owner.GetComponent<PlayerControlState>()?.IsInSpaceship != true;
        for (int i = 0; i < _candidateButtons.Length; i++)
        {
            var id = research.Candidate(i);
            bool assigned = id != PlayerSkillId.None, selected = assigned && id == _selected;
            var button = _candidateButtons[i];
            _candidateNames[i].text = assigned ? PlayerSkillDescriptions.Name(id) : "빈 슬롯";
            _candidateIcons[i].sprite = assigned ? Skill(id)?.Icon.sprite : MissionUiArt.EmptySkill;
            _candidateIcons[i].enabled = _candidateIcons[i].sprite != null;
            _candidateIcons[i].color = Color.white;
            _candidateStates[i].text = field ? "우주선에서 변경" :
                selected ? "배치됨" : !canAssign ? "" : assigned ? "교체" : "배치";
            button.interactable = canAssign && !selected;
            MissionUiArt.SkinButton(button);
            _candidateNames[i].color = Paper;
            _candidateStates[i].color = selected ? Gold : Quiet;
            if (button.TryGetComponent<Outline>(out var border))
            {
                border.enabled = selected;
                border.effectColor = Gold;
            }
        }
    }

    private static bool IsUltimate(PlayerSkillId skill) =>
        skill is PlayerSkillId.FocusedBarrage or PlayerSkillId.PrecisionShot or PlayerSkillId.CryoBurst or PlayerSkillId.OrbitalStrike;

    private static string MissingSkillPrerequisite(PlayerSkillResearch research, PlayerSkillId skill)
    {
        if (research.HasSkillPrerequisites(skill)) return null;
        if (skill == PlayerSkillId.OrbitalStrike) return "무기 궁극기 중 하나";
        var prerequisite = PlayerSkillResearch.Prerequisite(skill);
        if (prerequisite != PlayerSkillId.None && !research.IsUnlocked(prerequisite)) return PlayerSkillDescriptions.Name(prerequisite);
        return PlayerSkillResearch.WeaponTraitPrerequisite(skill) is PlayerPassiveSkill trait ? $"{PassiveName(trait)} 1레벨" : null;
    }

    private static string MissingPassivePrerequisite(PlayerSkillResearch research, PlayerPassiveSkill passive)
    {
        // 저장된 단계는 그대로 두고 다음에 투자할 첫 번째 미완성 단계의 조건만 보여 줍니다.
        for (int tier = 1; tier <= PlayerSkillResearch.PassiveTierCount(passive); tier++)
        {
            if (research.PassiveNodeLevel(passive, tier) >= PlayerSkillResearch.MaximumPassiveNodeLevel) continue;
            if (research.HasPassivePrerequisite(passive, tier)) return null;
            if (PlayerSkillResearch.IsWeaponTrait(passive))
                return $"Lv.{PlayerSkillResearch.WeaponRankRequiredLevel(passive, research.PassiveRank(passive) + 1)}";
            return PlayerSkillResearch.PassivePrerequisite(passive) is PlayerPassiveSkill previous
                ? $"{PassiveName(previous)} 1레벨" : PlayerSkillDescriptions.Name(PlayerSkillResearch.ActivePrerequisite(passive, tier));
        }
        return null;
    }

    internal static string PassiveName(PlayerPassiveSkill passive) => passive switch
    {
        PlayerPassiveSkill.ProjectionTime => "투영 연장",
        PlayerPassiveSkill.LaserAmplifier => "레이저 증폭",
        PlayerPassiveSkill.BlastRadius => "광역 폭격",
        PlayerPassiveSkill.Attack => "공격력",
        PlayerPassiveSkill.Movement => "이동속도",
        PlayerPassiveSkill.CriticalChance => "치명타 확률",
        PlayerPassiveSkill.SpannerRepair => "스패너 수리",
        PlayerPassiveSkill.ChainDetonation => "연쇄 폭파",
        PlayerPassiveSkill.CryoShatter => "냉기 파쇄",
        PlayerPassiveSkill.EmergencyRepair => "긴급 정비",
        PlayerPassiveSkill.DefaultGunTrait => "기본총 특성",
        PlayerPassiveSkill.SniperTrait => "스나이퍼 특성",
        PlayerPassiveSkill.CryoTrait => "냉각총 특성",
        _ => ""
    };

    private static string DefaultGunRankName(int rank) => rank switch
    {
        1 => "확장 탄창", 2 => "강화 탄환", 3 => "가속 사격", 4 => "폭발 탄두", 5 => "오버클럭",
        _ => ""
    };

    private static string DefaultGunEffect(int rank) => rank switch
    {
        1 => $"탄창 용량 +{PlayerSkillResearch.ExtendedMagazineRounds}발",
        2 => $"{PlayerSkillResearch.EnhancedShotPeriod}회 격발 시마다 모든 탄환 피해 {PlayerSkillResearch.EnhancedShotDamage * 100:0}%",
        3 => $"연속 발사 시 공격 속도 최대 +{PlayerSkillResearch.MaxFireRateStacks * PlayerSkillResearch.FireRatePerStack * 100:0}%",
        4 => $"반경 {PlayerSkillResearch.SplashRadius:0.#} 내 주변 적에게 강화탄 피해의 {PlayerSkillResearch.SplashDamageRatio * 100:0}%",
        5 => $"강화탄 발사 주기 {PlayerSkillResearch.EnhancedShotPeriod}회 → {PlayerSkillResearch.OverclockShotPeriod}회",
        _ => ""
    };

    internal static string WeaponRankName(PlayerPassiveSkill id, int rank) => (id, rank) switch
    {
        (PlayerPassiveSkill.CryoTrait, 1) => "사거리 증가",
        (PlayerPassiveSkill.CryoTrait, 2) => "확장 노즐",
        (PlayerPassiveSkill.CryoTrait, 3) => "감속 지대",
        (PlayerPassiveSkill.CryoTrait, 4) => "동상",
        (PlayerPassiveSkill.CryoTrait, 5) => "빙하기",
        (PlayerPassiveSkill.SniperTrait, 1) => "장거리 저격",
        (PlayerPassiveSkill.SniperTrait, 2) => "연속 사격",
        (PlayerPassiveSkill.SniperTrait, 3) => "집중 사격",
        (PlayerPassiveSkill.SniperTrait, 4) => "퀵 스코프",
        (PlayerPassiveSkill.SniperTrait, 5) => "약점 간파",
        _ => DefaultGunRankName(rank)
    };

    private static string WeaponEffect(PlayerPassiveSkill id, int rank) => (id, rank) switch
    {
        (PlayerPassiveSkill.CryoTrait, 1) => "냉기 분사 사거리 +35%",
        (PlayerPassiveSkill.CryoTrait, 2) => "냉기 분사 각도 +75%",
        (PlayerPassiveSkill.CryoTrait, 3) => "적 크기에 따라 발밑에 감속 지대 생성\n반경 2~4m · 지속 3초",
        (PlayerPassiveSkill.CryoTrait, 4) => "내 감속 지대 안의 적에게\n냉각총 분사 피해 +30%",
        (PlayerPassiveSkill.CryoTrait, 5) => "탄창 소진 시 내 지대가 모두 폭발\n피해 40 · 빙결 1초 (보스는 감속)",
        (PlayerPassiveSkill.SniperTrait, 1) => "거리에 비례해 피해 최대 +50% (24m)",
        (PlayerPassiveSkill.SniperTrait, 2) => "명중마다 피해 +10% (최대 5회)\n빗나가면 초기화",
        (PlayerPassiveSkill.SniperTrait, 3) => $"좌클릭을 놓으면 발사 · 최대 {PlayerSkillResearch.SniperChargeSeconds:0.#}초\n완충 시 피해 {PlayerSkillResearch.SniperFullChargeMultiplier * 100f:0}%",
        (PlayerPassiveSkill.SniperTrait, 4) => "연속 명중마다 충전 시간 10% 단축\n최대 50% 단축",
        (PlayerPassiveSkill.SniperTrait, 5) => "충전 0.2초 후 약점 노출\n금색 표시를 맞히면 확정 치명타",
        _ => DefaultGunEffect(rank)
    };

    private string PassivePreview(PlayerPassiveSkill passive, int current, int next)
    {
        string Compare(string before, string after) => current == next ? before : $"{before}  →  <color=#6FE8B5>{after}</color>";
        if (passive == PlayerPassiveSkill.ProjectionTime)
            return "홀로그램 지속시간 " + Compare($"+{current}초", $"+{next}초");
        if (passive == PlayerPassiveSkill.LaserAmplifier)
            return "드론 추가 피해 " + Compare($"+{current * 10}%", $"+{next * 10}%");
        if (passive == PlayerPassiveSkill.BlastRadius)
            return "위성 폭격 반경 " + Compare($"+{current * 5}%", $"+{next * 5}%");
        if (passive == PlayerPassiveSkill.SpannerRepair)
            return $"포탑 수리량 {Compare($"+{_owner.Research.SpannerRepairBonusAtRank(current):P0}", $"+{_owner.Research.SpannerRepairBonusAtRank(next):P0}")}";
        if (passive == PlayerPassiveSkill.ChainDetonation)
            return $"폭탄으로 적 {PlayerSkillResearch.ChainDetonationTargets}마리 이상 명중 시\n다음 충전 단축  " +
                Compare($"{PlayerSkillResearch.ChainDetonationSeconds(current)}초", $"{PlayerSkillResearch.ChainDetonationSeconds(next)}초");
        if (passive == PlayerPassiveSkill.CryoShatter)
            return "냉각총 감속 후 기본총·스나이퍼\n첫 타격 피해  " +
                Compare($"+{PlayerSkillResearch.CryoShatterBonus(current):P0}", $"+{PlayerSkillResearch.CryoShatterBonus(next):P0}");
        if (passive == PlayerPassiveSkill.EmergencyRepair)
            return $"필드 포탑 수리 시 보호막  " +
                Compare($"{PlayerSkillResearch.RepairShieldAmount(current)}", $"{PlayerSkillResearch.RepairShieldAmount(next)}") +
                $"\n지속 {PlayerSkillResearch.RepairShieldDuration:0}초 / 재사용 {PlayerSkillResearch.RepairShieldCooldown:0}초";
        var stats = _owner.GetComponent<PlayerBaseStats>();
        if (stats == null || !stats.IsConfigured) return "스탯 설정을 확인하세요";
        var stat = (PlayerBaseStat)passive;
        int priorInvestment = stats.Invested(stat) - current;
        return Compare($"+{stats.BonusAtRank(stat, priorInvestment + current):P0}", $"+{stats.BonusAtRank(stat, priorInvestment + next):P0}");
    }
}
