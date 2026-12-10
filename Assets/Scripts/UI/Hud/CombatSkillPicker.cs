using System;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>로컬 Field HUD에서 Q/E 한 칸의 후보를 표시하고 장착 요청을 보냅니다.</summary>
[DefaultExecutionOrder(-250)]
public sealed class CombatSkillPicker : MonoBehaviour
{
    public enum PointerMode { None, Open, Browse, Choose }

    [Serializable]
    public sealed class Card
    {
        public RectTransform Rect;
        public Image Face, Edge;
        public CombatHudArt Art;
        [NonSerialized] public CanvasGroup Tone;
    }

    public CombatHudStyle Style;
    public RectTransform CanvasRect, CompactRect, PickerRect, TooltipRect;
    public CanvasGroup CompactGroup, PickerGroup, TooltipGroup;
    public TMP_Text TooltipTitle, TooltipBody, PlacementHint;
    public CombatHudSymbol[] EmptySlotArrows;
    public Card[] Cards;

    public PlayerSkillHud Hud { get; private set; }
    public bool IsOpen => _slot >= 0 || Reveal > .001f;
    public bool AcceptsSelectionInput => _slot >= 0 && _engaged;
    public float Reveal => _reveal.Value;
    public int EditingSlot => _slot;
    public PlayerSkillId FocusedSkill => _count > 0 ? _candidates[_focus] : PlayerSkillId.None;
    public PointerMode PointerHint { get; private set; }
    public float WheelPulse => 1 - Mathf.SmoothStep(0, 1, (Time.unscaledTime - _wheelAt) / .16f);

    private readonly PlayerSkillId[] _candidates = new PlayerSkillId[4];
    private readonly bool[] _cleared = new bool[2];
    private readonly float[] _promptUntil = new float[2];
    private readonly CombatHudTransition _reveal = new(), _cardFocus = new();
    private int _count, _focus, _slot = -1, _blockedSlot = -1;
    private int _shownSlot;
    private bool _engaged, _waitForPointerExit;
    private float _leaveAt;
    private float _wheelAt = float.NegativeInfinity;
    private SkillDockPosition _dock;
    private Vector2 _hintSide;
    private bool _dockPlaced, _battleDock;
    private SkillPickerInput _input;
    private PlayerSkillId _described;

    public void Bind(PlayerSkillHud hud)
    {
        Hud = hud;
        MissionUiArt.SkinEquipmentPanel(TooltipRect, "V6 Surface", "V6 Panel Edge");
        FitDetails();
        foreach (var card in Cards)
        {
            MissionUiArt.UseSprite(card.Face, MissionUiArt.Shell, Color.white);
            if (card.Edge != null) card.Edge.enabled = false;
            card.Tone = card.Rect.GetComponent<CanvasGroup>();
            if (card.Tone == null) card.Tone = card.Rect.gameObject.AddComponent<CanvasGroup>();
        }
        Array.Clear(_cleared, 0, _cleared.Length);
        ResetView();
    }

    public void Unbind()
    {
        ResetView();
        Hud = null;
    }

    public void Close()
    {
        if (_slot >= 0) _blockedSlot = _slot;
        _slot = -1;
        _engaged = false;
        PointerHint = PointerMode.None;
        if (PickerGroup != null) PickerGroup.blocksRaycasts = false;
        if (TooltipGroup != null) TooltipGroup.blocksRaycasts = false;
        _reveal.Set(0, Style != null ? Style.HoverSeconds : .12f);
    }

    private void Update()
    {
        PointerHint = PointerMode.None;
        if (Hud?.Owner == null || PickerGroup == null || Cards == null || Cards.Length != _candidates.Length) return;

        var owner = Hud.Owner;
        bool visible = Hud.AreCombatControlsVisible;
        CompactGroup.alpha = visible ? 1 : 0;
        CompactGroup.blocksRaycasts = visible;
        ApplyDock();
        bool canEdit = visible && owner.CanPrepare && !owner.IsPlacingSkill && !owner.IsPrecisionAiming;
        if (!canEdit)
        {
            if (visible && owner.IsPlacingSkill && UIEscapeInput.TryConsume()) owner.CancelPlacementFromHud();
            if (_slot >= 0 || !visible) _waitForPointerExit = true;
            Close();
            Present(-1, false);
            return;
        }

        ReadCandidates(owner);
        int hoveredSlot = HoveredSlot();
        if (hoveredSlot < 0) _waitForPointerExit = false;
        if (hoveredSlot != _blockedSlot) _blockedSlot = -1;
        ReadPointer(owner, hoveredSlot);
        Present(hoveredSlot, true);
    }

    private void ApplyDock()
    {
        var settings = Hud.DisplaySettings;
        bool battle = Hud.IsBattleLayout;
        var dock = battle ? SkillDockPosition.Center : settings?.SkillDock ?? SkillDockPosition.Left;
        var input = settings?.SkillInput ?? SkillPickerInput.Scroll;
        if (_slot >= 0 && (_dock != dock || _battleDock != battle || _input != input))
        {
            Close();
            _waitForPointerExit = true;
        }
        var dockRect = (RectTransform)CompactRect.parent;
        if (!_dockPlaced || _dock != dock || _battleDock != battle)
        {
            _dock = dock;
            _battleDock = battle;
            _dockPlaced = true;
            _hintSide = dock == SkillDockPosition.Left ? Vector2.right : dock == SkillDockPosition.Right ? Vector2.left : Vector2.up;
            dockRect.anchorMin = dockRect.anchorMax = battle ? Vector2.right : SkillDockLayout.Anchor(dock);
            dockRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                SkillDockLayout.SlotOffset(dock, 0, battle).y + SkillDockLayout.SlotSize.y * .5f + 10);
            for (int slot = 0; slot < 2; slot++)
            {
                var rect = Hud.SlotRect(slot);
                rect.anchoredPosition = SkillDockLayout.SlotOffset(dock, slot, battle);
                SkillDockLayout.PlaceCardContents(rect.Find("Skill Card Face") as RectTransform, dock);
                var hint = EmptySlotArrows[slot].rectTransform;
                hint.anchorMin = hint.anchorMax = (Vector2.one + _hintSide) * .5f;
                hint.localRotation = Quaternion.Euler(0, 0, -90 * _hintSide.x);
            }
        }
        _input = input;
        float edgeOffset = SkillDockLayout.Offset(dock, dockRect.localScale.x, battle);
        var position = new Vector2(edgeOffset, dockRect.anchoredPosition.y);
        if (dockRect.anchoredPosition != position) dockRect.anchoredPosition = position;
    }

    private void ReadCandidates(PlayerSkillController owner)
    {
        var focused = FocusedSkill;
        _count = 0;
        for (int i = 0; i < _candidates.Length; i++)
        {
            var candidate = owner.Candidate(i);
            if (candidate != PlayerSkillId.None && owner.IsAvailable(candidate))
                _candidates[_count++] = candidate;
        }

        if (_count == 0)
        {
            _focus = 0;
            Close();
            return;
        }
        int known = Array.IndexOf(_candidates, focused, 0, _count);
        _focus = known >= 0 ? known : Mathf.Clamp(_focus, 0, _count - 1);
    }

    private int HoveredSlot()
    {
        for (int i = 0; i < 2; i++)
            if (Contains(Hud.SlotRect(i)) && GameInput.IsPointerOverUi(Hud.SlotRect(i))) return i;
        return -1;
    }

    private void ReadPointer(PlayerSkillController owner, int hoveredSlot)
    {
        if (hoveredSlot >= 0 && GameInput.SecondaryPointerWasPressedThisFrame)
        {
            // 이미 선택 중인 포탑/설치의 우클릭은 기존 소유자가 처리합니다.
            if (owner.TryUnequip(hoveredSlot))
            {
                _cleared[hoveredSlot] = true;
                Hud.Slot(hoveredSlot).ShowEquipConfirmation();
            }
            Close();
            _blockedSlot = hoveredSlot;
            return;
        }

        if (_slot >= 0 && UIEscapeInput.TryConsume())
        {
            Close();
            return;
        }
        if (_slot >= 0 && (GameInput.WasPressedThisFrame(GameKey.Q) || GameInput.WasPressedThisFrame(GameKey.E)))
        {
            Close(); // Q/E는 장착 대신 시전 입력으로 전달합니다.
            return;
        }

        if (_count == 0) return;
        bool clicked = GameInput.PrimaryPointerWasPressedThisFrame && !GameInput.PrimaryPointerWasConsumed;
        bool canOpen = hoveredSlot >= 0 && _blockedSlot != hoveredSlot && !_waitForPointerExit;
        if (_slot < 0)
        {
            if (!canOpen) return;
            if (_input == SkillPickerInput.ClickThenScroll && !clicked)
            {
                PointerHint = PointerMode.Open;
                return;
            }
            Open(hoveredSlot);
            if (_input == SkillPickerInput.ClickThenScroll)
            {
                GameInput.TryConsumePrimaryPointerPress();
                _engaged = true;
            }
            else ReadWheel();
            return;
        }

        int pointedCard = PointedCard();
        bool overCards = pointedCard >= 0;
        bool overDetails = !overCards && Contains(TooltipRect) && GameInput.IsPointerOverUi(TooltipRect);
        bool overSlot = hoveredSlot == _slot;
        if (overSlot || overCards) PointerHint = PointerMode.Choose;
        else if (overDetails) PointerHint = PointerMode.Browse;
        if (overSlot || overCards || overDetails) _leaveAt = Time.unscaledTime + Style.PickerLeaveSeconds;
        if (clicked)
        {
            // 창을 닫는 클릭도 PlayerInputHandler 이전에 소비하여 사격/설치로 보낼 수 없습니다.
            GameInput.TryConsumePrimaryPointerPress();
            var chosen = overCards ? _candidates[pointedCard] : FocusedSkill;
            if ((overSlot || overCards) && owner.TryEquip(_slot, chosen))
            {
                Hud.Slot(_slot).ShowEquipConfirmation();
                GameAudioManager.Play(GameSound.SkillEquipUi, this);
            }
            Close();
            _blockedSlot = hoveredSlot;
            return;
        }
        if (overSlot || overCards || overDetails) ReadWheel();
        else if (!_engaged && Time.unscaledTime >= _leaveAt)
        {
            Close();
            if (canOpen && _input == SkillPickerInput.Scroll) Open(hoveredSlot);
        }
    }

    private int PointedCard()
    {
        if (Reveal < .15f || !Contains(PickerRect) || !GameInput.IsPointerOverUi(PickerRect)) return -1;
        // 겹친 부분에서는 실제 위에 그려진 카드를 선택합니다.
        int pointed = -1, top = -1;
        for (int i = 0; i < _count; i++)
        {
            var card = Cards[i].Rect;
            int order = card.GetSiblingIndex();
            if (order <= top || !Contains(card)) continue;
            pointed = i;
            top = order;
        }
        return pointed;
    }

    private void ReadWheel()
    {
        int step = -GameInput.ConsumeScrollStep();
        if (step == 0) return;
        _wheelAt = Time.unscaledTime;
        _focus = Mathf.Clamp(_focus + step, 0, _count - 1);
        _engaged = true;
    }

    private void Open(int slot)
    {
        _shownSlot = _slot = slot;
        PointerHint = PointerMode.Choose;
        var assigned = Assigned(slot);
        int index = Array.IndexOf(_candidates, assigned, 0, _count);
        _focus = Mathf.Max(0, index);
        _cardFocus.Snap(_focus);
        _described = PlayerSkillId.None;
        _leaveAt = Time.unscaledTime + Style.PickerLeaveSeconds;
        _reveal.Set(1, Style.HoverSeconds);
        PickerGroup.blocksRaycasts = TooltipGroup.blocksRaycasts = true;
    }

    private PlayerSkillId Assigned(int slot) => slot == 0 ? Hud.Owner.Loadout.Q : Hud.Owner.Loadout.E;

    internal bool TryPromptAssignment(int slot)
    {
        if ((uint)slot >= _promptUntil.Length || Hud == null || !Hud.AreCombatControlsVisible || !HasSpareCandidate(slot)) return false;
        _promptUntil[slot] = Time.unscaledTime + .8f;
        return true;
    }

    private void Present(int hoveredSlot, bool canEdit)
    {
        for (int slot = 0; slot < 2; slot++)
        {
            Hud.Slot(slot).ShowPickerFocus(canEdit && (slot == hoveredSlot || slot == _slot));
            var arrow = EmptySlotArrows[slot];
            var assigned = Assigned(slot);
            if (assigned != PlayerSkillId.None) _cleared[slot] = false;
            bool prompted = Time.unscaledTime < _promptUntil[slot];
            arrow.enabled = canEdit && !IsOpen && (!_cleared[slot] || prompted) && assigned == PlayerSkillId.None && HasSpareCandidate(slot);
            if (arrow.enabled)
            {
                var color = Style.Accent;
                float motion = .5f + .5f * Mathf.Sin(Time.unscaledTime * 5);
                color.a = prompted ? 1 : Mathf.Lerp(.55f, 1, motion);
                arrow.color = color;
                arrow.rectTransform.anchoredPosition = _hintSide * (12 + motion * 4);
            }
        }

        string placement = Hud.AreCombatControlsVisible ? Hud.Owner.PlacementHint : "";
        PlacementHint.enabled = placement.Length > 0;
        if (PlacementHint.enabled)
        {
            string failure = Hud.Owner.PlacementFailure;
            PlacementHint.text = failure.Length == 0 ? placement : failure;
            PlacementHint.color = failure.Length == 0 ? Style.Text : Style.Cancel;
        }

        float reveal = _reveal.Tick(Time.unscaledDeltaTime);
        TooltipGroup.alpha = PickerGroup.alpha = reveal;
        if (reveal <= .001f || _count == 0) return;
        PresentCards();
        PlaceCarousel(reveal);
        if (_described == FocusedSkill) return;
        _described = FocusedSkill;
        TooltipTitle.text = PlayerSkillDescriptions.Name(_described);
        TooltipBody.text = PlayerSkillDescriptions.Summary(_described, Hud.Owner);
    }

    private bool HasSpareCandidate(int slot)
    {
        var other = Assigned(1 - slot);
        for (int i = 0; i < _count; i++)
            if (_candidates[i] != other) return true;
        return false;
    }

    private void FitDetails()
    {
        // 기존 프리팹을 불러온 경우에도 마우스 안내 줄을 정리하고 설명 높이를 맞춥니다.
        var controls = TooltipRect.Find("Skill Controls");
        if (controls == null || !controls.gameObject.activeSelf) return;
        controls.gameObject.SetActive(false);
        TooltipRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 104);
        TooltipTitle.rectTransform.anchoredPosition = Vector2.up * 27;
        TooltipBody.rectTransform.anchoredPosition = Vector2.down * 15;
        if (TooltipRect.Find("Opaque Interior") is RectTransform interior)
            interior.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 102);
    }

    private void PlaceCarousel(float reveal)
    {
        var slot = Hud.SlotRect(_shownSlot);
        var origin = (Vector2)CanvasRect.InverseTransformPoint(slot.TransformPoint(slot.rect.center));
        float rowHalf = PickerRect.rect.width * .5f * PickerRect.localScale.x;
        float detailHalf = TooltipRect.rect.width * .5f * TooltipRect.localScale.x;
        const float padding = 22, gap = 12;
        Rect bounds = CanvasRect.rect;
        bool detailsOnRight = !_battleDock && _dock != SkillDockPosition.Right;
        float span = rowHalf + gap + detailHalf * 2;
        float min = bounds.xMin + padding + (detailsOnRight ? rowHalf : span);
        float max = bounds.xMax - padding - (detailsOnRight ? span : rowHalf);
        float targetX = origin.x;
        var slotHalf = CanvasRect.InverseTransformVector(slot.TransformVector(slot.rect.size * .5f));
        if (_dock != SkillDockPosition.Center)
            targetX += (detailsOnRight ? 1 : -1) * (slotHalf.x + gap + rowHalf);
        float rowCenter = min <= max ? Mathf.Clamp(targetX, min, max) : 0;
        float halfHeight = Mathf.Max(PickerRect.rect.height * PickerRect.localScale.y, TooltipRect.rect.height * TooltipRect.localScale.y) * .5f;
        float y = origin.y - 8 * (1 - reveal);
        if (_dock == SkillDockPosition.Center)
            y += slotHalf.y + halfHeight + gap;
        y = Mathf.Clamp(y, bounds.yMin + padding + halfHeight, bounds.yMax - padding - halfHeight);
        PickerRect.anchoredPosition = new Vector2(rowCenter, y);
        TooltipRect.anchoredPosition = new Vector2(rowCenter + (detailsOnRight ? 1 : -1) * (rowHalf + gap + detailHalf), y);
    }

    private void PresentCards()
    {
        _cardFocus.Set(_focus, Style.HoverSeconds);
        float center = _cardFocus.Tick(Time.unscaledDeltaTime);
        float left = float.PositiveInfinity, right = float.NegativeInfinity;
        for (int i = 0; i < Cards.Length; i++)
        {
            var card = Cards[i];
            bool active = i < _count;
            card.Rect.gameObject.SetActive(active);
            if (!active) continue;
            var skill = _candidates[i];
            float delta = i - center;
            float distance = Mathf.Abs(delta);
            card.Rect.anchoredPosition = new Vector2(66 * delta, -Mathf.Min(12, distance * 6));
            float size = Mathf.Lerp(1, .74f, Mathf.Clamp01(distance * .58f));
            card.Rect.localScale = Vector3.one * size;
            float x = card.Rect.anchoredPosition.x;
            left = Mathf.Min(left, x + card.Rect.rect.xMin * size);
            right = Mathf.Max(right, x + card.Rect.rect.xMax * size);
            card.Tone.alpha = 1 / (1 + .73f * distance * distance);
            card.Art.Show(skill);
            card.Face.color = i == _focus ? Color.white : new Color(.76f, .82f, .83f);
        }
        // 초점 양쪽의 빈 공간을 빼고 지금 보이는 카드의 양 끝으로 슬롯과 설명을 붙입니다.
        float middle = (left + right) * .5f;
        PickerRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, right - left);
        for (int i = 0; i < _count; i++)
            Cards[i].Rect.anchoredPosition -= Vector2.right * middle;
        if (Cards[_focus].Rect.GetSiblingIndex() != Cards.Length - 1) Cards[_focus].Rect.SetAsLastSibling();
    }

    private static bool Contains(RectTransform rect) =>
        RectTransformUtility.RectangleContainsScreenPoint(rect, GameInput.PointerPosition);

    private void ResetView()
    {
        Close();
        _reveal.Snap(0);
        _blockedSlot = -1;
        _dockPlaced = false;
        _waitForPointerExit = false;
        _count = _focus = 0;
        _wheelAt = float.NegativeInfinity;
        Array.Clear(_promptUntil, 0, _promptUntil.Length);
        if (PickerGroup != null) PickerGroup.alpha = 0;
        if (TooltipGroup != null) TooltipGroup.alpha = 0;
        if (EmptySlotArrows != null)
            foreach (var arrow in EmptySlotArrows) if (arrow != null) arrow.enabled = false;
        if (PlacementHint != null) PlacementHint.enabled = false;
    }

    private void OnApplicationFocus(bool focus) { if (!focus) Close(); }
    private void OnDisable() => ResetView();
}
