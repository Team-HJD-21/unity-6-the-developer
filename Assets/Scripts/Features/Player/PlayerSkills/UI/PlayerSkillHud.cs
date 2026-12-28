using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Application;
using TeamHJD.Game.Presentation;

/// <summary>씬이 소유한 스킬 UI에 연결된 플레이어의 상태를 표시합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster))]
public sealed class PlayerSkillHud : MonoBehaviour
{
    [Header("Authored Views")]
    [SerializeField] private PlayerSkillSlotView _qSlot;
    [SerializeField] private PlayerSkillSlotView _eSlot;
    [SerializeField] private PlayerSkillSelectionPanelView _panel;
    [SerializeField] private PlayerSkillTooltipView _tooltip;
    [SerializeField] private PlayerTurretRecoveryPromptView _recovery;
    [SerializeField] private TMP_Text _placementHint;
    [SerializeField] private TMP_Text _placementFailure;
    [Header("Skill Icons")]
    [SerializeField] private Sprite _bombIcon;
    [SerializeField] private Sprite _turretIcon;
    [SerializeField] private Sprite _barrierIcon;
    [SerializeField] private Sprite _beaconIcon;
    [SerializeField] private Sprite _dualWieldIcon;
    [SerializeField] private Sprite _portalIcon;
    [SerializeField] private TMP_Text _portalPrompt;
    [Header("Approved combat presentation")]
    [SerializeField] private CombatSkillPicker _combatPicker;
    private Canvas _canvas;
    private GraphicRaycaster _raycaster;
    private CombatHudScaleBinding _scaleBinding;
    public float DisplayScale => _scaleBinding != null ? _scaleBinding.CurrentScale : 1;
    internal UiDisplaySettings DisplaySettings => _scaleBinding != null ? _scaleBinding.Settings : null;
    public PlayerSkillController Owner { get; private set; }
    public bool IsFieldVisible => CombatHudContext.IsFieldActor(Owner);
    private TacticalCommandController _tactical;
    private float _nextTacticalLookup;
    public bool AreCombatControlsVisible
    {
        get
        {
            if(!IsFieldVisible || HudPresentationVisibility.IsSuppressed)return false;
            if(_tactical==null && (Time.unscaledTime>=_nextTacticalLookup || Owner.GetComponent<PlayerControlState>()?.IsInTacticalView==true))
            {
                _nextTacticalLookup=Time.unscaledTime+.5f;
                foreach(var t in FindObjectsByType<TacticalCommandController>(FindObjectsSortMode.None))
                    if(t.Source!=null && t.Source.LocalPlayer!=null && t.Source.LocalPlayer.gameObject==Owner.gameObject){_tactical=t;break;}
            }
            return _tactical!=null?!_tactical.IsMapPresented:Owner.GetComponent<PlayerControlState>()?.IsInTacticalView!=true;
        }
    }
    public bool IsOpen => Owner != null && (_combatPicker != null ? _combatPicker.IsOpen : _panel != null && _panel.IsOpen);
    public bool AcceptsSelectionInput => Owner != null &&
        (_combatPicker != null ? _combatPicker.AcceptsSelectionInput : _panel != null && _panel.IsOpen);
    public CombatSkillPicker CombatPicker => _combatPicker;
    internal bool IsBattleLayout { get; private set; }
    internal void SetBattleLayout(bool active)
    {
        if (IsBattleLayout == active) return;
        Close();
        IsBattleLayout = active;
    }
    internal PlayerSkillSlotView Slot(int slot) => slot == 0 ? _qSlot : _eSlot;
    public RectTransform SlotRect(int slot) => (RectTransform)Slot(slot).transform;
    public bool IsConfigured => _qSlot != null && _qSlot.IsConfigured
        && _eSlot != null && _eSlot.IsConfigured && _panel != null && _panel.IsConfigured;
    public bool IsFullyConfigured => IsConfigured && HasTooltip && _recovery != null
        && _placementHint != null && _placementFailure != null
        && _bombIcon != null && _turretIcon != null && _barrierIcon != null && _beaconIcon != null;
    private bool HasTooltip => _tooltip != null && _tooltip.IsConfigured;

    private void Awake()
    {
        _scaleBinding = GetComponent<CombatHudScaleBinding>();
        SetVisible(false);
        if (_portalPrompt != null) _portalPrompt.gameObject.SetActive(false);
        if (!IsConfigured) Debug.LogError("Player Skill HUD needs configured Q/E slots and a selection panel.", this);
        else WarnAboutOptionalReferences();
    }

    private void WarnAboutOptionalReferences()
    {
        if (IsFullyConfigured) return;
        var missing = new List<string>();
        if (!HasTooltip) missing.Add(nameof(_tooltip));
        if (_recovery == null) missing.Add(nameof(_recovery));
        if (_placementHint == null) missing.Add(nameof(_placementHint));
        if (_placementFailure == null) missing.Add(nameof(_placementFailure));
        if (_bombIcon == null) missing.Add(nameof(_bombIcon));
        if (_turretIcon == null) missing.Add(nameof(_turretIcon));
        if (_barrierIcon == null) missing.Add(nameof(_barrierIcon));
        if (_beaconIcon == null) missing.Add(nameof(_beaconIcon));
        Debug.LogWarning($"Player Skill HUD: unavailable optional references: {string.Join(", ", missing)}. Skill selection remains available.", this);
    }

    // PlayerSkillController.BindHud가 양방향 참조를 연결합니다.
    internal bool Bind(PlayerSkillController owner, bool additiveBattle = false)
    {
        if (!IsConfigured || !isActiveAndEnabled || owner == null || !owner.isActiveAndEnabled
            || (owner.gameObject.scene != gameObject.scene && !(additiveBattle && owner.gameObject.scene.isLoaded && gameObject.scene.isLoaded))) return false;
        if (Owner == owner) return true;
        Unbind();
        Owner = owner;
        _qSlot.Bind(this);
        _eSlot.Bind(this);
        _panel.Bind(this);
        if (_combatPicker != null) _combatPicker.Bind(this);
        if (_tooltip != null) _tooltip.Bind(HasTooltip ? this : null);
        if (_recovery != null) _recovery.Bind(this);
        Owner.Loadout.Changed += OnLoadoutChanged;
        Owner.SlotUseAttempted += OnSlotUseAttempted;
        Owner.PlacementRejected += OnPlacementRejected;
        SetVisible(IsFieldVisible);
        OnLoadoutChanged();
        RefreshPlacementFeedback();
        return true;
    }

    public void Unbind()
    {
        var previousOwner = Owner;
        if (previousOwner != null)
        {
            previousOwner.Loadout.Changed -= OnLoadoutChanged;
            previousOwner.SlotUseAttempted -= OnSlotUseAttempted;
            previousOwner.PlacementRejected -= OnPlacementRejected;
        }
        Owner = null;
        if (_qSlot != null) _qSlot.Unbind();
        if (_eSlot != null) _eSlot.Unbind();
        if (_panel != null) _panel.Unbind();
        if (_combatPicker != null) _combatPicker.Unbind();
        if (_tooltip != null) _tooltip.Bind(null);
        if (_recovery != null) _recovery.Bind(null);
        if (_placementHint != null) _placementHint.gameObject.SetActive(false);
        if (_placementFailure != null) _placementFailure.gameObject.SetActive(false);
        if (_portalPrompt != null) _portalPrompt.gameObject.SetActive(false);
        SetVisible(false);
        if (previousOwner != null) previousOwner.DetachHud(this);
    }

    public void Open()
    {
        if (Owner == null || !IsFieldVisible || !Owner.CanPrepare) return;
        if (_tooltip != null) _tooltip.Hide();
        if (_combatPicker != null) return;
        _panel.SetOpen(true);
        OnLoadoutChanged();
        RefreshPlacementFeedback();
        if (_recovery != null) _recovery.Refresh();
    }

    public void Close()
    {
        if (_tooltip != null) _tooltip.Hide();
        if (_panel != null) _panel.SetOpen(false);
        if (_combatPicker != null) _combatPicker.Close();
    }

    public void Select(PlayerSkillId skill)
    {
        if (Owner == null || !Owner.TrySelect(skill)) return;
        if (Owner.Loadout.E != PlayerSkillId.None) Close();
    }

    public Sprite Icon(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.Bomb => _bombIcon,
        PlayerSkillId.PlayerTurret => _turretIcon,
        PlayerSkillId.EnergyBarrier => _barrierIcon,
        PlayerSkillId.LureBeacon => _beaconIcon,
        PlayerSkillId.DualWield => _dualWieldIcon,
        PlayerSkillId.PrecisionShot => _combatPicker != null && _combatPicker.Style != null ? _combatPicker.Style.Get("weapon_sniper") : null,
        PlayerSkillId.FocusedBarrage => PlayerFocusedBarrageSkill.Icon,
        PlayerSkillId.CryoBurst => PlayerCryoBurstSkill.Icon,
        PlayerSkillId.Hologram or PlayerSkillId.AttackDrone or PlayerSkillId.OrbitalStrike => PlayerSupportArt.Icon(skill),
        PlayerSkillId.Portal => _portalIcon,
        _ => null
    };
    public void ShowTooltip(Object source, PlayerSkillId skill)
    {
        if (HasTooltip) _tooltip.Show(source, skill);
    }

    public void HideTooltip(Object source)
    {
        if (_tooltip != null) _tooltip.Hide(source);
    }

    private void LateUpdate()
    {
        if (Owner == null || !Owner.isActiveAndEnabled)
        {
            if (Owner != null) Unbind();
            return;
        }
        SetVisible(IsFieldVisible);
        if (_recovery != null) _recovery.Refresh();
        if (!AreCombatControlsVisible)
        {
            if (IsOpen) Close();
            if (_tooltip != null) _tooltip.Hide();
            return;
        }
        if (_combatPicker == null && IsOpen && (!Owner.CanPrepare || GameInput.WasPressedThisFrame(GameKey.Escape))) Close();
        RefreshSlots();
        if (_combatPicker == null && IsOpen) _panel.RefreshCooldowns();
        if (_tooltip != null)
        {
            if (HasTooltip) _tooltip.Refresh();
            else _tooltip.Hide();
        }
        RefreshPlacementFeedback();
        RefreshPortalPrompt();
    }

    private void RefreshPortalPrompt()
    {
        if (_portalPrompt == null) return;
        var portal = Owner != null ? Owner.GetComponent<PlayerPortalSkill>() : null;
        bool visible = IsFieldVisible && portal != null && portal.NearestInteractable != null;
        _portalPrompt.gameObject.SetActive(visible);
        if (visible)
        {
            string action = portal.IsLinked ? "R  포털 이동" : "반대편 포털 설치 필요";
            _portalPrompt.text = Owner.RecoverablePortal != null ? action + "   /   F  회수" : action;
        }
    }

    private void OnLoadoutChanged()
    {
        if (Owner == null) return;
        RefreshSlots();
        if (_combatPicker != null || !IsOpen) return;
        _panel.RefreshSelection();
        _panel.RefreshCooldowns();
    }

    private void RefreshSlots()
    {
        if (Owner == null) return;
        _qSlot.Refresh();
        _eSlot.Refresh();
    }

    private void OnSlotUseAttempted(int slot, PlayerSkillId skill, bool accepted)
    {
        if (!IsFieldVisible || skill != PlayerSkillId.None) return;
        if (_combatPicker != null) _combatPicker.TryPromptAssignment(slot);
        else
            GameAlerts.Show($"{(slot == 0 ? "Q" : "E")} 슬롯에 스킬이 없습니다.", key: "skill/unassigned/" + slot);
    }
    private void OnPlacementRejected(string reason)
    { if (IsFieldVisible) GameAlerts.Show(reason, key: "skill/placement-rejected"); }

    private void RefreshPlacementFeedback()
    {
        if (Owner == null) return;
        string failure = Owner.PlacementFailure;
        bool showsFailure = _placementFailure != null && failure.Length > 0;
        if (_placementFailure != null)
        {
            _placementFailure.text = failure;
            // Preview validity belongs to the world preview. Only a rejected confirmation emits an Alert.
            _placementFailure.gameObject.SetActive(false);
        }
        if (_placementHint != null)
        {
            _placementHint.text = Owner.PlacementHint;
            _placementHint.gameObject.SetActive(_combatPicker == null && !IsOpen && !showsFailure && _placementHint.text.Length > 0);
        }
    }

    private void SetVisible(bool visible)
    {
        visible &= !HudPresentationVisibility.IsSuppressed;
        if (_canvas == null) _canvas = GetComponent<Canvas>();
        if (_raycaster == null) _raycaster = GetComponent<GraphicRaycaster>();
        _canvas.enabled = visible;
        _raycaster.enabled = visible;
    }
    private void OnDisable() => Unbind();
}
