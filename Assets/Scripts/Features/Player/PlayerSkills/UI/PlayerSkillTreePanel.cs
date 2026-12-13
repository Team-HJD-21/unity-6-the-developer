using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using TeamHJD.Game.Presentation;

/// <summary>제작된 트리에서 원본 해금 요청과 하단 후보 네 칸 배치를 연결합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerSkillTreePanel : MonoBehaviour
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
        public int PassiveTier;
        [System.NonSerialized] public CombatHudSymbol Lock;
        [System.NonSerialized] public Graphic StatIcon;
        [System.NonSerialized] public Outline Focus;
        [System.NonSerialized] public MissionUiArt.KeyFace? AppliedFace;
        public bool IsConfigured => Title != null && Summary != null && Icon != null &&
            Button != null && State != null;
    }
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
    private SkillCard _focusedCard;
    private GameObject _previousFocus;
    private RectTransform _map;
    private static Sprite[] _treeIcons;
    private const float FirstRow = 69f, RowSpacing = 136f, BranchOffset = 124f, UltimateOffset = 140f;
    private static readonly Vector2 CardSize = new(112, 112);
    private static readonly Color QuietText = new Color32(207, 218, 217, 255);
    private static readonly Color FocusColor = new Color32(214, 191, 124, 255);
    private static readonly Color LinkColor = new Color32(108, 140, 144, 255);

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
        MissionUiArt.SkinButton(_backButton);
        MissionUiArt.SkinButton(_unlock);
        MissionUiArt.SkinButton(_upgrade);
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

    private void BuildMap()
    {
        if (_map != null || !IsConfigured) return;
        var content = _scroll.content;
        var template = System.Array.Find(_cards, card => card.Skill == PlayerSkillId.DualWield);
        if (template == null) return;
        foreach (Transform child in content) child.gameObject.SetActive(false);
        _map = (RectTransform)new GameObject("Vertical Skill Tree", typeof(RectTransform)).transform;
        _map.SetParent(content, false);
        _map.anchorMin = _map.anchorMax = _map.pivot = new Vector2(.5f, 1);
        _map.anchoredPosition = Vector2.zero;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        if (_scroll.verticalScrollbar != null) _scroll.verticalScrollbar.gameObject.SetActive(true);
        ApplyBodyFont(_selectionText);
        ApplyBodyFont(_upgradeStats);
        ApplyBodyFont(_tokens);
        ApplyBodyFont(_unlock.GetComponentInChildren<TMP_Text>(true));
        ApplyBodyFont(_upgrade.GetComponentInChildren<TMP_Text>(true));
        ApplyBodyFont(_backButton.GetComponentInChildren<TMP_Text>(true));
        EnableNavigation(_backButton);
        EnableNavigation(_unlock);
        EnableNavigation(_upgrade);
        for (int i = 0; i < _candidateButtons.Length; i++)
        {
            EnableNavigation(_candidateButtons[i]);
            ApplyBodyFont(_candidateNames[i]);
            ApplyBodyFont(_candidateStates[i]);
            _candidateIcons[i].preserveAspect = true;
            _candidateIcons[i].raycastTarget = false;
        }

        SkillCard Passive(PlayerPassiveSkill passive, int tier = 1) => AddCard(template, PlayerSkillId.None, passive, tier);
        var bomb = Skill(PlayerSkillId.Bomb);
        var firstAttack = Passive(PlayerPassiveSkill.Attack);
        Place(bomb, 0, 0);
        Place(firstAttack, 0, 1);
        Connect(bomb, firstAttack);

        var earlyAttack = PlaceBranch(firstAttack, -BranchOffset, 2,
            Skill(PlayerSkillId.DualWield),
            Passive(PlayerPassiveSkill.Attack, 2),
            Passive(PlayerPassiveSkill.ChainDetonation),
            Passive(PlayerPassiveSkill.CriticalChance),
            Passive(PlayerPassiveSkill.ChainDetonation, 2));
        var earlyInstallation = PlaceBranch(firstAttack, BranchOffset, 2,
            Skill(PlayerSkillId.PlayerTurret),
            Passive(PlayerPassiveSkill.SpannerRepair),
            Skill(PlayerSkillId.EnergyBarrier),
            Skill(PlayerSkillId.LureBeacon),
            Passive(PlayerPassiveSkill.Movement));

        var sharedMovement = Passive(PlayerPassiveSkill.Movement, 2);
        Place(sharedMovement, 0, 7);
        Connect(earlyAttack, sharedMovement);
        Connect(earlyInstallation, sharedMovement);

        var lateAttack = PlaceBranch(sharedMovement, -BranchOffset, 8,
            Passive(PlayerPassiveSkill.DefaultGunTrait),
            Passive(PlayerPassiveSkill.SniperTrait),
            Passive(PlayerPassiveSkill.CryoTrait),
            Passive(PlayerPassiveSkill.CryoShatter),
            Passive(PlayerPassiveSkill.CriticalChance, 2),
            Passive(PlayerPassiveSkill.CryoShatter, 2),
            Passive(PlayerPassiveSkill.CriticalChance, 3),
            Passive(PlayerPassiveSkill.CryoShatter, 3));
        var lateInstallation = PlaceBranch(sharedMovement, BranchOffset, 8,
            Skill(PlayerSkillId.Portal),
            Passive(PlayerPassiveSkill.SpannerRepair, 2),
            Passive(PlayerPassiveSkill.EmergencyRepair),
            Passive(PlayerPassiveSkill.ChainDetonation, 3),
            Passive(PlayerPassiveSkill.SpannerRepair, 3),
            Passive(PlayerPassiveSkill.EmergencyRepair, 2),
            Passive(PlayerPassiveSkill.Movement, 3),
            Passive(PlayerPassiveSkill.EmergencyRepair, 3));

        var sharedAttack = Passive(PlayerPassiveSkill.Attack, 3);
        Place(sharedAttack, 0, 16);
        Connect(lateAttack, sharedAttack);
        Connect(lateInstallation, sharedAttack);

        const int ultimateRow = 17;
        PlaceBranch(sharedAttack, -UltimateOffset, ultimateRow, AddCard(template, PlayerSkillId.FocusedBarrage));
        PlaceBranch(sharedAttack, 0, ultimateRow, AddCard(template, PlayerSkillId.PrecisionShot));
        PlaceBranch(sharedAttack, UltimateOffset, ultimateRow, AddCard(template, PlayerSkillId.CryoBurst));

        _map.sizeDelta = new Vector2(488, 2 * FirstRow + ultimateRow * RowSpacing);
    }

    private SkillCard PlaceBranch(SkillCard previous, float x, int firstRow, params SkillCard[] cards)
    {
        for (int i = 0; i < cards.Length; i++)
        {
            var card = cards[i];
            if (card == null) continue;
            Place(card, x, firstRow + i);
            Connect(previous, card);
            previous = card;
        }
        return previous;
    }

    private SkillCard Skill(PlayerSkillId id) => System.Array.Find(_cards, card => card.Skill == id && !card.Passive.HasValue);

    private SkillCard AddCard(SkillCard template, PlayerSkillId id, PlayerPassiveSkill? passive = null, int tier = 0)
    {
        if (id != PlayerSkillId.None && Skill(id) is SkillCard existing) return existing;
        var node = Instantiate(template.Button, _map);
        node.name = passive.HasValue ? $"{passive} {tier} Node" : $"{id} Node";
        var rect = (RectTransform)node.transform;
        var card = new SkillCard
        {
            Skill = id,
            Passive = passive,
            PassiveTier = tier,
            Button = node,
            Title = rect.Find(template.Title.name)?.GetComponent<TMP_Text>(),
            Summary = rect.Find(template.Summary.name)?.GetComponent<TMP_Text>(),
            State = rect.Find(template.State.name)?.GetComponent<TMP_Text>(),
            Icon = rect.Find(template.Icon.name)?.GetComponent<Image>()
        };
        card.Icon.sprite = null;
        System.Array.Resize(ref _cards, _cards.Length + 1);
        _cards[^1] = card;
        return card;
    }

    private void Place(SkillCard card, float x, int row)
    {
        if (card == null) return;
        var rect = (RectTransform)card.Button.transform;
        rect.SetParent(_map, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
        rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(x, -FirstRow - RowSpacing * row);
        bool passive = card.Passive.HasValue;
        rect.sizeDelta = CardSize;
        card.Button.gameObject.SetActive(true);
        PlaceLabel(card.Title, 0, 39, 100, 16);
        PlaceLabel(card.Summary, 0, -31, 100, 12);
        card.Summary.enabled = IsUltimate(card.Skill);
        PlaceLabel(card.State, passive ? -2 : 5, -43, passive ? 64 : 77, 12);
        CenterIcon(card.Icon);
        card.Icon.preserveAspect = true;

        if (card.Passive is PlayerPassiveSkill skill)
        {
            card.StatIcon = MountStatIcon(rect, skill);
            MountRankBadge(rect, card.PassiveTier);
        }

        var mark = rect.Find("Lock Mark")?.GetComponent<CombatHudSymbol>();
        if (mark == null)
            mark = new GameObject("Lock Mark", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
        mark.rectTransform.SetParent(rect, false);
        mark.rectTransform.anchorMin = mark.rectTransform.anchorMax = Vector2.one * .5f;
        mark.rectTransform.anchoredPosition = new Vector2(-43, -43);
        mark.rectTransform.sizeDelta = new Vector2(14, 14);
        mark.Symbol = CombatHudSymbol.Shape.Lock;
        mark.raycastTarget = false;
        mark.enabled = false;
        card.Lock = mark;

        card.Focus = card.Button.GetComponent<Outline>() ?? card.Button.gameObject.AddComponent<Outline>();
        card.Focus.effectColor = FocusColor;
        card.Focus.effectDistance = new Vector2(1.3f, -1.3f);
        card.Focus.enabled = false;
        if (card.Button.TryGetComponent<UiButtonFeedback>(out var feedback))
        {
            feedback.PreserveLabelColor = true;
            feedback.Icon = null;
        }
        EnableNavigation(card.Button);
    }

    private static void CenterIcon(Graphic graphic)
    {
        var rect = graphic.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(64, 48);
        graphic.raycastTarget = false;
    }

    private static Graphic MountStatIcon(RectTransform parent, PlayerPassiveSkill passive)
    {
        Graphic icon;
        if (passive == PlayerPassiveSkill.Movement)
        {
            var movement = new GameObject("Passive Symbol", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
            movement.Symbol = CombatHudSymbol.Shape.Movement;
            movement.Stroke = 2.6f;
            icon = movement;
        }
        else if (passive == PlayerPassiveSkill.CriticalChance)
        {
            var graphic = new GameObject("Passive Symbol", typeof(RectTransform), typeof(TacticalSymbolGraphic)).GetComponent<TacticalSymbolGraphic>();
            graphic.Shape = TacticalSymbolGraphic.Symbol.Threat;
            icon = graphic;
        }
        else return null;

        icon.rectTransform.SetParent(parent, false);
        CenterIcon(icon);
        return icon;
    }

    private static void MountRankBadge(RectTransform parent, int rank)
    {
        var face = new GameObject("Passive Rank", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        var rect = face.rectTransform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.right;
        rect.anchoredPosition = new Vector2(-8, 8);
        rect.sizeDelta = new Vector2(16, 10 + rank * 6);
        MissionUiArt.UseSprite(face, MissionUiArt.Well, Color.white);
        face.raycastTarget = false;

        var marks = new GameObject("Upgrade Marks", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
        var marksRect = marks.rectTransform;
        marksRect.SetParent(rect, false);
        marksRect.anchorMin = Vector2.zero;
        marksRect.anchorMax = Vector2.one;
        marksRect.offsetMin = marksRect.offsetMax = Vector2.zero;
        marks.Symbol = CombatHudSymbol.Shape.UpgradeRank;
        marks.Rank = rank;
        marks.Stroke = 1.7f;
        marks.color = MissionUiArt.Paper;
        marks.raycastTarget = false;
    }

    private void PlaceLabel(TMP_Text text, float x, float y, float width, float fontSize)
    {
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, 19);
        ApplyBodyFont(text);
        text.enableAutoSizing = false;
        text.raycastTarget = false;
        text.fontSize = fontSize;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.alignment = TextAlignmentOptions.Center;
        text.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void ApplyBodyFont(TMP_Text text)
    {
        var font = _status.BodyFont;
        if (text == null || font == null) return;
        text.font = font;
        text.fontSharedMaterial = font.material;
    }

    private static void EnableNavigation(Button button)
    {
        var navigation = button.navigation;
        navigation.mode = Navigation.Mode.Automatic;
        button.navigation = navigation;
    }

    private void Connect(SkillCard parent, SkillCard child)
    {
        if (parent == null || child == null) return;
        var start = ((RectTransform)parent.Button.transform).anchoredPosition;
        var end = ((RectTransform)child.Button.transform).anchoredPosition;
        start.y -= CardSize.y * .5f;
        end.y += CardSize.y * .5f;
        Color color = IsUltimate(child.Skill) ? FocusColor : LinkColor;
        if (Mathf.Approximately(start.x, end.x))
        {
            DrawConnectionSegment(start, end, color);
            return;
        }
        float middle = (start.y + end.y) * .5f;
        var firstTurn = new Vector2(start.x, middle);
        var secondTurn = new Vector2(end.x, middle);
        DrawConnectionSegment(start, firstTurn, color);
        DrawConnectionSegment(firstTurn, secondTurn, color);
        DrawConnectionSegment(secondTurn, end, color);
    }

    private void DrawConnectionSegment(Vector2 start, Vector2 end, Color color)
    {
        var direction = end - start;
        var line = new GameObject("Skill Connection", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        line.raycastTarget = false;
        line.color = color;
        var rect = line.rectTransform;
        rect.SetParent(_map, false);
        rect.SetAsFirstSibling();
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1);
        rect.anchoredPosition = (start + end) * .5f;
        rect.sizeDelta = new Vector2(direction.magnitude + 2, 3);
        rect.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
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
        _owner = _status.Owner != null ? _status.Owner.GetComponent<PlayerSkillController>() : null;
        var events = EventSystem.current;
        if (!IsOpen) _previousFocus = events != null ? events.currentSelectedGameObject : null;
        _selected = PlayerSkillId.Bomb;
        _selectedPassive = null;
        if (_backLabel != null) _backLabel.text = _status.IsUsingSkillStation ? "닫기" : _statusBackText;
        foreach (var card in _cards)
        {
            bool assigned = card.Skill != PlayerSkillId.None;
            if (card.Passive is PlayerPassiveSkill passive)
                card.Icon.sprite = PassiveIcon(passive);
            else
                card.Icon.sprite = card.Skill switch
                {
                    PlayerSkillId.DualWield => TreeIcon("DefaultGun") ?? card.Icon.sprite,
                    PlayerSkillId.FocusedBarrage => TreeIcon("DefaultGun") ?? PlayerFocusedBarrageSkill.Icon,
                    PlayerSkillId.PrecisionShot => TreeIcon("Sniper") ?? _owner?.PrecisionIcon,
                    PlayerSkillId.CryoBurst => TreeIcon("CryoBlaster") ?? PlayerCryoBurstSkill.Icon,
                    _ => card.Icon.sprite
                };
            card.Title.text = assigned ? PlayerSkillDescriptions.Name(card.Skill) : string.Empty;
            card.Summary.text = assigned ? PlayerSkillDescriptions.Summary(card.Skill) : string.Empty;
            card.Icon.enabled = card.Icon.sprite != null;
        }
        foreach (var section in _statusSections) section.SetActive(false);
        if (!_windowExpanded)
        {
            _originalWindowSize = _window.sizeDelta; _originalBackgroundSize = _windowBackground.sizeDelta;
            _window.sizeDelta = new Vector2(_window.sizeDelta.x, 960);
            _windowBackground.sizeDelta = new Vector2(_windowBackground.sizeDelta.x, 956);
            _windowExpanded = true;
        }
        _panelRoot.SetActive(true);
        if (_map != null)
        {
            var viewport = _scroll.viewport.rect.size;
            float scale = Mathf.Min(1, viewport.x / _map.sizeDelta.x);
            _map.localScale = Vector3.one * scale;
            _scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(viewport.y, _map.sizeDelta.y * scale));
        }
        _scroll.StopMovement();
        _scroll.content.anchoredPosition = Vector2.zero;
        _scroll.verticalNormalizedPosition = 1;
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
        _panelRoot.SetActive(false);
        if (_backLabel != null) _backLabel.text = _statusBackText;
        if (_windowExpanded)
        {
            _window.sizeDelta = _originalWindowSize; _windowBackground.sizeDelta = _originalBackgroundSize;
            _windowExpanded = false;
        }
        if (_statusSections != null)
            foreach (var section in _statusSections) if (section != null) section.SetActive(true);
        if (restoreFocus) events.SetSelectedGameObject(_previousFocus != null && _previousFocus.activeInHierarchy ? _previousFocus : null);
        if (_focusedCard != null) _focusedCard.Focus.enabled = false;
        _focusedCard = null;
        _previousFocus = null;
        return true;
    }

    public void Close() => TryClose();

    private void CloseFromButton()
    {
        if (_status != null && _status.IsUsingSkillStation) _status.Close();
        else Close();
    }

    public void Select(PlayerSkillId skill) { _selected = skill; _selectedPassive = null; Refresh(); }
    private void Select(SkillCard card) { _selected = card.Skill; _selectedPassive = card.Passive.HasValue ? card : null; Refresh(); }
    public bool Assign(int slot)
    {
        GameInput.TryConsumePrimaryPointerPress();
        bool accepted = IsOpen && _owner != null && _owner.Research != null && _owner.Research.TrySetCandidate(slot, _selected);
        Refresh(); return accepted;
    }
    public void Unlock()
    { GameInput.TryConsumePrimaryPointerPress(); if (IsOpen && _owner != null) _owner.Research?.TryUnlock(_selected); Refresh(); }
    public void Upgrade()
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (IsOpen && _owner != null)
        {
            if (_selectedPassive != null) _owner.Research?.TryUpgradePassiveNode(_selectedPassive.Passive.Value, _selectedPassive.PassiveTier);
            else _owner.Research?.TryUpgrade(_selected);
        }
        Refresh();
    }
    private void LateUpdate()
    {
        if (!IsOpen) return;
        RefreshFocus();
        Refresh();
    }

    private void RefreshFocus()
    {
        var events = EventSystem.current;
        var selected = events != null ? events.currentSelectedGameObject : null;
        if (_focusedCard != null && _focusedCard.Button.gameObject == selected) return;
        if (_focusedCard != null) _focusedCard.Focus.enabled = false;
        _focusedCard = selected != null ? System.Array.Find(_cards, card => card.Button.gameObject == selected) : null;
        if (_focusedCard == null) return;
        _focusedCard.Focus.enabled = true;

        var rect = (RectTransform)_focusedCard.Button.transform;
        var viewport = _scroll.viewport;
        float top = viewport.InverseTransformPoint(rect.TransformPoint(0, rect.rect.yMax, 0)).y;
        float bottom = viewport.InverseTransformPoint(rect.TransformPoint(0, rect.rect.yMin, 0)).y;
        float adjustment = top > viewport.rect.yMax ? viewport.rect.yMax - top : Mathf.Max(0, viewport.rect.yMin - bottom);
        if (Mathf.Approximately(adjustment, 0)) return;
        _scroll.StopMovement();
        var content = _scroll.content;
        var position = content.anchoredPosition;
        position.y = Mathf.Clamp(position.y + adjustment, 0, Mathf.Max(0, content.rect.height - viewport.rect.height));
        content.anchoredPosition = position;
    }
    private void Refresh()
    {
        if (!IsOpen || _owner == null || _owner.Research == null) return;
        var research = _owner.Research;
        _tokens.text = $"스킬 토큰  {research.Tokens}개";
        foreach(var card in _cards)
        {
            if (card.Passive is PlayerPassiveSkill passive)
            {
                int level = research.PassiveNodeLevel(passive, card.PassiveTier);
                bool passiveSelected = _selectedPassive == card;
                bool locked = level == 0 && !research.HasPassivePrerequisite(passive, card.PassiveTier);
                card.Title.text = PassiveName(passive);
                card.State.text = locked ? "선행 필요" : $"{level} / {PlayerSkillResearch.MaximumPassiveNodeLevel}레벨";
                ApplyCardFace(card, passiveSelected, locked);
                continue;
            }
            bool unlocked = research.IsUnlocked(card.Skill);
            bool configured = _owner.IsConfiguredSkill(card.Skill);
            card.Title.text = PlayerSkillDescriptions.Name(card.Skill);
            card.Summary.text = IsUltimate(card.Skill) ? "궁극기" : string.Empty;
            card.Icon.enabled = card.Icon.sprite != null;
            bool selected = card.Skill == _selected;
            string required = unlocked ? null : MissingSkillPrerequisite(research, card.Skill);
            card.State.text = !configured ? "준비 중" : unlocked ? $"{research.Level(card.Skill)} / {PlayerSkillResearch.MaximumLevel}레벨" :
                required != null ? "선행 필요" : research.Tokens > 0 ? "토큰 1개" : "토큰 필요";
            ApplyCardFace(card, selected, !configured || required != null);
        }
        _unlock.gameObject.SetActive(_selectedPassive == null);
        if (_selectedPassive != null)
        {
            var passive = _selectedPassive.Passive.Value;
            int tier = _selectedPassive.PassiveTier;
            int level = research.PassiveNodeLevel(passive, tier);
            bool maximum = level >= PlayerSkillResearch.MaximumPassiveNodeLevel;
            string requirement = level > 0 ? null : MissingPassivePrerequisite(research, passive, tier);
            _selectionText.text = $"{PassiveName(passive)} {tier}단계  ·  {level} / {PlayerSkillResearch.MaximumPassiveNodeLevel}레벨";
            if (requirement != null) _selectionText.text += $"  /  선행 {requirement}";
            int current = research.PassiveRank(passive);
            _upgradeStats.text = PassivePreview(passive, current, maximum ? current : current + 1);
            _upgrade.interactable = research.CanUpgradePassiveNode(passive, tier);
            _upgrade.GetComponentInChildren<TMP_Text>().text = maximum ? "최고 레벨" : $"강화 · {CostLabel(research)}";
        }
        else
        {
            bool configured = _owner.IsConfiguredSkill(_selected);
            bool unlocked = research.IsUnlocked(_selected);
            int level = research.Level(_selected);
            string requirement = unlocked ? null : MissingSkillPrerequisite(research, _selected);
            _selectionText.text = PlayerSkillDescriptions.Name(_selected) + (unlocked ? $"  ·  {level}레벨" :
                !configured ? "  /  준비 중" : requirement != null ? $"  /  선행 {requirement}" : $"  ·  {CostLabel(research)}");
            _unlock.interactable = research.CanUnlock(_selected);
            _unlock.GetComponentInChildren<TMP_Text>().text = unlocked ? "해금 완료" : $"해금 · {CostLabel(research)}";
            _upgrade.interactable = research.CanUpgrade(_selected);
            _upgrade.GetComponentInChildren<TMP_Text>().text = level >= PlayerSkillResearch.MaximumLevel ? "최고 레벨" : $"강화 · {CostLabel(research)}";
            _upgradeStats.text = configured
                ? PlayerSkillDescriptions.Summary(_selected, _owner).Replace("\n", " ") + "\n" + PlayerSkillDescriptions.UpgradeStats(_selected, _owner)
                : string.Empty;
        }
        MissionUiArt.SkinButton(_unlock, _unlock.isActiveAndEnabled && _unlock.interactable ? MissionUiArt.KeyFace.Brass : MissionUiArt.KeyFace.Steel);
        MissionUiArt.SkinButton(_upgrade, _upgrade.interactable ? MissionUiArt.KeyFace.Brass : MissionUiArt.KeyFace.Steel);
        bool canChangeCandidates = research.CanChangeCandidates;
        bool inSpaceship = _owner.GetComponent<PlayerControlState>()?.IsInSpaceship == true;
        bool canAssign = canChangeCandidates && research.IsUnlocked(_selected) && _owner.IsConfiguredSkill(_selected);
        var focus = EventSystem.current?.currentSelectedGameObject;
        for (int i=0;i<4;i++)
        {
            var id=research.Candidate(i);
            bool assigned = id != PlayerSkillId.None, selected = assigned && id == _selected;
            _candidateNames[i].text = assigned ? PlayerSkillDescriptions.Name(id) : "빈 슬롯";
            _candidateNames[i].rectTransform.anchoredPosition = new Vector2(0, -20);
            _candidateIcons[i].sprite = assigned ? Skill(id)?.Icon.sprite : MissionUiArt.EmptySkill;
            _candidateIcons[i].enabled = _candidateIcons[i].sprite != null;
            _candidateIcons[i].color = Color.white;
            _candidateStates[i].text = _selectedPassive != null ? string.Empty : !inSpaceship && !canChangeCandidates ? "우주선에서 변경" :
                selected ? "배치됨" : !canAssign ? string.Empty : assigned ? "교체" : "배치";
            _candidateButtons[i].interactable = canAssign && !selected;
            MissionUiArt.SkinButton(_candidateButtons[i], selected ? MissionUiArt.KeyFace.Selected : MissionUiArt.KeyFace.Steel);
            _candidateNames[i].color = selected ? MissionUiArt.Ink : MissionUiArt.Paper;
            _candidateStates[i].color = selected ? MissionUiArt.Ink : QuietText;
            if (_candidateButtons[i].TryGetComponent<Outline>(out var border))
            {
                border.enabled = selected || focus == _candidateButtons[i].gameObject;
                border.effectColor = FocusColor;
            }
        }
    }

    private static string CostLabel(PlayerSkillResearch research) => research.Tokens > 0 ? "토큰 1개" : "토큰 1개 필요";

    private static bool IsUltimate(PlayerSkillId skill) =>
        skill is PlayerSkillId.FocusedBarrage or PlayerSkillId.PrecisionShot or PlayerSkillId.CryoBurst;

    private static string MissingSkillPrerequisite(PlayerSkillResearch research, PlayerSkillId skill)
    {
        if (research.HasSkillPrerequisites(skill)) return null;
        var prerequisite = PlayerSkillResearch.Prerequisite(skill);
        if (prerequisite != PlayerSkillId.None && !research.IsUnlocked(prerequisite)) return PlayerSkillDescriptions.Name(prerequisite);
        return PlayerSkillResearch.WeaponTraitPrerequisite(skill) is PlayerPassiveSkill trait ? $"{PassiveName(trait)} 1레벨" : null;
    }

    private static string MissingPassivePrerequisite(PlayerSkillResearch research, PlayerPassiveSkill passive, int tier)
    {
        if (tier > 1 && research.PassiveNodeLevel(passive, tier - 1) == 0) return $"{PassiveName(passive)} {tier - 1}단계 1레벨";
        if (research.HasPassivePrerequisite(passive, tier)) return null;
        return PlayerSkillResearch.PassivePrerequisite(passive) is PlayerPassiveSkill previous
            ? $"{PassiveName(previous)} 1단계 1레벨" : PlayerSkillDescriptions.Name(PlayerSkillResearch.ActivePrerequisite(passive, tier));
    }

    private static void ApplyCardFace(SkillCard card, bool selected, bool locked)
    {
        var face = selected ? MissionUiArt.KeyFace.Selected : MissionUiArt.KeyFace.Steel;
        if (card.AppliedFace != face)
        {
            MissionUiArt.SkinButton(card.Button, face);
            card.AppliedFace = face;
        }
        card.Title.color = selected ? MissionUiArt.Ink : MissionUiArt.Paper;
        card.Summary.color = card.State.color = selected ? MissionUiArt.Ink : QuietText;
        if (card.StatIcon != null) card.StatIcon.color = card.Title.color;
        if (card.Lock == null) return;
        card.Lock.color = card.State.color;
        card.Lock.enabled = locked;
    }

    // 연구 화면에서만 이 도감을 읽어 무기고와 필드 HUD의 기존 아이콘과 분리합니다.
    private static Sprite TreeIcon(string name) => System.Array.Find(
        _treeIcons ??= Resources.LoadAll<Sprite>("PlayerSkillTreeIcons"), sprite => sprite.name == name);

    private Sprite PassiveIcon(PlayerPassiveSkill passive) => passive switch
    {
        PlayerPassiveSkill.Attack => TreeIcon("AttackPower"),
        PlayerPassiveSkill.DefaultGunTrait => TreeIcon("DefaultGun"),
        PlayerPassiveSkill.SniperTrait => TreeIcon("Sniper"),
        PlayerPassiveSkill.CryoTrait => TreeIcon("CryoBlaster"),
        PlayerPassiveSkill.SpannerRepair => TreeIcon("Spanner"),
        PlayerPassiveSkill.ChainDetonation => Skill(PlayerSkillId.Bomb)?.Icon.sprite,
        PlayerPassiveSkill.CryoShatter => PlayerCryoBurstSkill.Icon ?? TreeIcon("CryoBlaster"),
        PlayerPassiveSkill.EmergencyRepair => Skill(PlayerSkillId.PlayerTurret)?.Icon.sprite ?? MissionUiArt.TurretMark,
        _ => null
    };

    private static string PassiveName(PlayerPassiveSkill passive) => passive switch
    {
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

    private string PassivePreview(PlayerPassiveSkill passive, int current, int next)
    {
        string Compare(string before, string after) => current == next ? before : $"{before} → {after}";
        if (passive == PlayerPassiveSkill.DefaultGunTrait)
            return $"기본총 탄창 {Compare($"+{PlayerSkillResearch.DefaultGunExtraRounds(current)}발", $"+{PlayerSkillResearch.DefaultGunExtraRounds(next)}발")} · 재장전 시 채움";
        if (passive == PlayerPassiveSkill.SniperTrait)
            return $"재장전 시간 단축 {Compare($"{1 - PlayerSkillResearch.SniperReloadMultiplier(current):P0}", $"{1 - PlayerSkillResearch.SniperReloadMultiplier(next):P0}")}";
        if (passive == PlayerPassiveSkill.CryoTrait)
        {
            string range = Compare($"+{PlayerSkillResearch.CryoRangeMultiplier(current) - 1f:P0}", $"+{PlayerSkillResearch.CryoRangeMultiplier(next) - 1f:P0}");
            string slow = Compare($"+{PlayerSkillResearch.CryoExtraSlowSeconds(current):0.0}초", $"+{PlayerSkillResearch.CryoExtraSlowSeconds(next):0.0}초");
            return $"사거리 {range}  /  감속 지속 {slow}";
        }
        if (passive == PlayerPassiveSkill.SpannerRepair)
            return $"포탑 수리량 {Compare($"+{_owner.Research.SpannerRepairBonusAtRank(current):P0}", $"+{_owner.Research.SpannerRepairBonusAtRank(next):P0}")}";
        if (passive == PlayerPassiveSkill.ChainDetonation)
            return $"적 {PlayerSkillResearch.ChainDetonationTargets}마리 명중 시 다음 충전 단축 " +
                Compare($"{PlayerSkillResearch.ChainDetonationSeconds(current)}초", $"{PlayerSkillResearch.ChainDetonationSeconds(next)}초");
        if (passive == PlayerPassiveSkill.CryoShatter)
            return "냉각총으로 감속된 적에게 첫 기본총·스나이퍼 탄환 피해 " +
                Compare($"+{PlayerSkillResearch.CryoShatterBonus(current):P0}", $"+{PlayerSkillResearch.CryoShatterBonus(next):P0}");
        if (passive == PlayerPassiveSkill.EmergencyRepair)
            return $"필드 포탑 수리 시 {PlayerSkillResearch.RepairShieldDuration:0}초 보호막 " +
                Compare($"{PlayerSkillResearch.RepairShieldAmount(current)}", $"{PlayerSkillResearch.RepairShieldAmount(next)}") +
                $"  /  재사용 {PlayerSkillResearch.RepairShieldCooldown:0}초";
        var stats = _owner.GetComponent<PlayerBaseStats>();
        if (stats == null || !stats.IsConfigured) return "스탯 설정을 확인하세요";
        var stat = (PlayerBaseStat)passive;
        int priorInvestment = stats.Invested(stat) - current;
        return Compare($"+{stats.BonusAtRank(stat, priorInvestment + current):P0}", $"+{stats.BonusAtRank(stat, priorInvestment + next):P0}");
    }
}
