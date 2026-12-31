// 스킬 준비 상태와 Q/E 입력을 연결합니다. Scene이 전투/준비 가능 여부를 명시적으로 전달합니다.
using System;
using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler), typeof(PlayerBomb), typeof(PlayerTurretSkill))]
[RequireComponent(typeof(PlayerBarrierSkill), typeof(PlayerBeaconSkill))]
[DefaultExecutionOrder(100)]
public sealed partial class PlayerSkillController : MonoBehaviour
{
    private PlayerInputHandler _input;
    private PlayerBomb _bomb;
    private PlayerTurretSkill _turret;
    private PlayerBarrierSkill _barrier;
    private PlayerBeaconSkill _beacon;
    private PlayerPortalSkill _portal;
    private PlayerPrecisionShotSkill _precision;
    private PlayerFocusedBarrageSkill _barrage;
    private PlayerCryoBurstSkill _cryoBurst;
    public bool IsPrecisionAiming => IsReplica ? _control.CombatStatus.PrecisionRounds > 0 : _precision != null && _precision.IsAiming;
    internal float BarrageRecoil => !IsReplica && IsBarragePosing ? _barrage.WeaponRecoil : 0f;
    internal Vector2 BarrageAimDirection => IsReplica ? _input.AimDirection : _barrage.WeaponDirection;
    internal bool IsExclusiveSkillActive => IsCryoCharging || IsBarragePosing;
    public int PrecisionRounds => IsReplica ? _control.CombatStatus.PrecisionRounds : IsPrecisionAiming ? _precision.RoundsRemaining : 0;
    internal Sprite PrecisionIcon => _precision != null ? _precision.Icon : null;
    public bool PortalConsumesR { get; private set; }
    private Func<bool> _canPrepare;
    private Func<bool> _canUse;
    private PlayerSkillHud _hud;
    private PlayerControlState _control;
    private PlayerSkillResearch _research;
    public PlayerSkillResearch Research => _research != null ? _research : (_research = GetComponent<PlayerSkillResearch>());
    public PlayerSkillId Candidate(int slot) => Research != null ? Research.Candidate(slot) : slot >= 0 && slot < 4 ? (PlayerSkillId)(slot + 1) : PlayerSkillId.None;
    public bool IsCandidate(PlayerSkillId id) => Research != null ? Research.Contains(id) : id >= PlayerSkillId.Bomb && id <= PlayerSkillId.LureBeacon;
    public string UpgradeStatName(PlayerSkillId id) => id switch
    {
        PlayerSkillId.Bomb or PlayerSkillId.PlayerTurret => "피해량",
        PlayerSkillId.Hologram => "복제 피해",
        PlayerSkillId.AttackDrone => "추가 피해",
        PlayerSkillId.OrbitalStrike => "최종 폭발 피해",
        PlayerSkillId.FocusedBarrage => "탄환 피해량",
        PlayerSkillId.CryoBurst => "최대 피해량",
        PlayerSkillId.DualWield => "양손 피해 배율",
        PlayerSkillId.PrecisionShot => "마지막 발 추가 피해",
        PlayerSkillId.EnergyBarrier => "최대 연결 거리",
        PlayerSkillId.LureBeacon => "유인 범위",
        PlayerSkillId.Portal => "설치 범위",
        _ => ""
    };
    public float UpgradeStatValue(PlayerSkillId id) => id switch
    {
        PlayerSkillId.Bomb => _bomb != null ? _bomb.EffectDamage : 0,
        PlayerSkillId.Hologram => FindSkill(id) is PlayerHologramSkill echo ? echo.Power * 100f : 0,
        PlayerSkillId.AttackDrone => FindSkill(id) is PlayerAttackDroneSkill drone ? drone.Damage : 0,
        PlayerSkillId.OrbitalStrike => FindSkill(id) is PlayerOrbitalStrikeSkill strike ? strike.Damage : 0,
        PlayerSkillId.PlayerTurret => _turret != null ? _turret.EffectDamage : 0,
        PlayerSkillId.EnergyBarrier => _barrier != null ? _barrier.ConnectionRange : 0,
        PlayerSkillId.LureBeacon => _beacon != null ? _beacon.EffectRadius : 0,
        PlayerSkillId.Portal => _portal != null ? _portal.PlacementRadius : 0,
        PlayerSkillId.DualWield => 100f * (Research?.Multiplier(id) ?? 1),
        PlayerSkillId.PrecisionShot => _precision != null ? 100f * _precision.FinisherBonus : 0,
        PlayerSkillId.FocusedBarrage => _barrage != null ? _barrage.EffectDamage : 0,
        PlayerSkillId.CryoBurst => _cryoBurst != null ? _cryoBurst.EffectDamage : 0,
        _ => 0
    };
    public float UpgradeHealthValue(PlayerSkillId id) => id switch
    {
        PlayerSkillId.PlayerTurret => _turret != null ? _turret.EffectHealth : 0,
        PlayerSkillId.EnergyBarrier => _barrier != null ? _barrier.EffectHealth : 0,
        PlayerSkillId.LureBeacon => _beacon != null ? _beacon.EffectHealth : 0,
        _ => 0
    };
    public float UpgradeDurationValue(PlayerSkillId id) => id switch
    {
        PlayerSkillId.EnergyBarrier => _barrier != null ? _barrier.EffectDuration : 0,
        PlayerSkillId.LureBeacon => _beacon != null ? _beacon.EffectDuration : 0,
        PlayerSkillId.DualWield => FindSkill(id) is PlayerDualWieldSkill dual ? dual.EffectDuration : 0,
        PlayerSkillId.Portal => _portal != null ? _portal.ShieldDuration : 0,
        _ => 0
    };
    public float PortalShieldCapacity => _portal != null ? _portal.ShieldCapacity : 0;
    public float PortalShieldCooldown => _portal != null ? _portal.ShieldCooldown : 0;
    internal void OnCandidatesChanged()
    {
        CancelPlacements();
        Loadout.Restore(IsCandidate(Loadout.Q) ? Loadout.Q : PlayerSkillId.None,
            IsCandidate(Loadout.E) ? Loadout.E : PlayerSkillId.None);
    }
    private PlayerInfo _info;
    private readonly System.Collections.Generic.Dictionary<PlayerSkillId, PlayerSkillBase> _skills = new();

    public PlayerSkillLoadout Loadout { get; } = new PlayerSkillLoadout();
    public event Action<int, PlayerSkillId, bool> SlotUseAttempted;
    public event Action<string> PlacementRejected;
    /// <summary>설치 지점 확정 또는 즉시 스킬 성공 뒤에만 발생하는 로컬 연출 이벤트입니다.</summary>
    public event Action<PlayerSkillId, Vector3> CastPerformed;
    internal void NotifyCastPerformed(PlayerSkillId id, Vector3 target)
    {
        CastPerformed?.Invoke(id, target);
        if (Loadout.Contains(id)) _control?.ConfirmSkill(Loadout.Q == id ? 0 : 1, id, target);
    }
    internal void NotifyPlacementRejected(string reason)
    { PlacementRejected?.Invoke(string.IsNullOrEmpty(reason) ? "이 위치에 설치할 수 없습니다." : reason); }
    public bool IsSelectionOpen => _hud != null && _hud.AcceptsSelectionInput;
    public bool CanPrepare => isActiveAndEnabled && (_control == null || _control.CanPrepare) && (_control != null && _control.HasMatchBinding || _canPrepare == null || _canPrepare());
    public bool CanUse => isActiveAndEnabled && !IsSelectionOpen && (_control == null || _control.CanOperateCombat) && (_control != null && _control.HasMatchBinding || _canUse == null || _canUse());
    public bool CanRecover => isActiveAndEnabled && !IsSelectionOpen && !IsPlacingSkill && !IsPrecisionAiming && !IsCryoCharging && (_info==null || !_info.HasRescueTarget) && (CanPrepare || CanUse);
    public bool IsPlacingTurret => _turret != null && _turret.IsPlacing;
    public bool IsSelectingTurret => _turret != null && _turret.IsSelecting;
    public bool IsPlacingSkill => (_turret != null && _turret.IsPending) || ActivePlacement != null;
    private PlayerPlacementSkillBase ActivePlacement
    {
        get
        {
            foreach (var skill in _skills.Values)
                if (skill is PlayerPlacementSkillBase placement && placement.IsPlacing) return placement;
            return null;
        }
    }

    private void Awake()
    {
        _info=GetComponent<PlayerInfo>();
        _control = GetComponent<PlayerControlState>();
        if (_control == null) _control = gameObject.AddComponent<PlayerControlState>();
        // 기존 플레이어 프리팹과 씬에서도 공통 스킬을 제공하도록 등록합니다.
        _barrage = GetComponent<PlayerFocusedBarrageSkill>();
        if (_barrage == null && GetComponent<PlayerAttack>() != null)
            _barrage = gameObject.AddComponent<PlayerFocusedBarrageSkill>();
        _cryoBurst = GetComponent<PlayerCryoBurstSkill>();
        if (_cryoBurst == null && GetComponent<PlayerCryoSpray>() != null)
            _cryoBurst = gameObject.AddComponent<PlayerCryoBurstSkill>();
        if (GetComponent<PlayerAttack>() != null)
        {
            if (!TryGetComponent<PlayerHologramSkill>(out _)) gameObject.AddComponent<PlayerHologramSkill>();
            if (!TryGetComponent<PlayerAttackDroneSkill>(out _)) gameObject.AddComponent<PlayerAttackDroneSkill>();
            if (!TryGetComponent<PlayerOrbitalStrikeSkill>(out _)) gameObject.AddComponent<PlayerOrbitalStrikeSkill>();
        }
        foreach (var skill in GetComponents<PlayerSkillBase>()) _skills[skill.Id] = skill;
        _input = GetComponent<PlayerInputHandler>();
        _bomb = GetComponent<PlayerBomb>();
        _turret = GetComponent<PlayerTurretSkill>();
        _barrier = GetComponent<PlayerBarrierSkill>();
        _beacon = GetComponent<PlayerBeaconSkill>();
        _portal = GetComponent<PlayerPortalSkill>();
        _precision = GetComponent<PlayerPrecisionShotSkill>();
    }

    /// <summary>씬에 미리 배치한 HUD를 연결합니다. 로컬 플레이어 선택은 씬 바인더가 담당합니다.</summary>
    public bool BindHud(PlayerSkillHud hud)
        => BindHud(hud, false);
    /// <summary>기존 로컬 actor를 additive 보스룸으로 이동한 뒤 표시 소유자가 명시 연결합니다.</summary>
    public bool BindBattleHud(PlayerSkillHud hud)
        => BindHud(hud, true);
    private bool BindHud(PlayerSkillHud hud, bool additiveBattle)
    {
        if (!isActiveAndEnabled || hud == null || !hud.isActiveAndEnabled
            || (hud.gameObject.scene != gameObject.scene && !(additiveBattle && hud.gameObject.scene.isLoaded && gameObject.scene.isLoaded)) || !hud.IsConfigured) return false;
        if (_hud != null && _hud != hud) _hud.Unbind();
        if (!hud.Bind(this, additiveBattle)) return false;
        _hud = hud;
        return true;
    }

    public void DetachHud(PlayerSkillHud hud)
    {
        if (_hud == hud) _hud = null;
    }

    public void BindSceneState(Func<bool> canPrepare, Func<bool> canUse)
    {
        _canPrepare = canPrepare;
        _canUse = canUse;
    }

    public void CloseSelection() { if (_hud != null) _hud.Close(); }

    public bool TrySelect(PlayerSkillId skill) => IsReplica
        ? !Loadout.Contains(skill) && TryEquip(Loadout.Q == PlayerSkillId.None ? 0 : Loadout.E == PlayerSkillId.None ? 1 : -1, skill)
        : CanPrepare && IsAvailable(skill) && IsCandidate(skill) && Loadout.TrySelect(skill);
    /// <summary>HUD의 슬롯 확정 요청을 검증하고 장착합니다. 다른 칸에 있던 스킬은 서로 교환합니다.</summary>
    public bool TryEquip(int slot, PlayerSkillId skill)
    {
        if (!CanPrepare || !IsAvailable(skill) || !IsCandidate(skill) || slot < 0 || slot > 1 ||
            (slot == 0 ? Loadout.Q : Loadout.E) == skill) return false;
        CancelPlacements();
        if (IsReplica) return _control.RequestLoadout(slot, skill);
        return Loadout.TryEquip(slot, skill);
    }

    /// <summary>설치·정밀 조준 중인 우클릭은 해당 스킬이 처리하도록 먼저 양보합니다.</summary>
    public bool TryUnequip(int slot) =>
        CanPrepare && !IsPlacingSkill && !IsPrecisionAiming && slot is 0 or 1 &&
        (IsReplica ? _control.RequestLoadout(slot, PlayerSkillId.None) : Loadout.TryUnequip(slot));

    public void ClearSelection()
    {
        if (!CanPrepare) return;
        CancelPlacements();
        if (IsReplica) { TryUnequip(0); TryUnequip(1); return; }
        Loadout.Clear();
    }
    internal PlayerSkillBase FindSkill(PlayerSkillId id) => _skills.TryGetValue(id, out var skill) ? skill : null;
    public bool IsConfiguredSkill(PlayerSkillId id) => FindSkill(id) is PlayerSkillBase skill && skill.HasPrefab;
    public bool IsAvailable(PlayerSkillId id) => IsConfiguredSkill(id) && (Research == null || Research.IsUnlocked(id));
    public int SkillCount(PlayerSkillId id) => ReplicaSkill(id)?.Count ?? FindSkill(id)?.AvailableCount ?? 0;
    public bool IsSkillReady(PlayerSkillId id) => ReplicaSkill(id) is { } status
        ? status.Count > 0 && status.Cooldown <= 0 : FindSkill(id)?.IsReady ?? false;
    public string BarrierPlacementHint => _barrier != null ? _barrier.PlacementHint : "";
    public string PlacementHint => IsPlacingTurret ? _turret.PlacementHint : ActivePlacement?.PlacementHint ?? "";
    public PlayerTurretPlacementResult TurretPlacementFeedback =>
        _turret != null ? _turret.PlacementFeedback : PlayerTurretPlacementResult.Allowed;
    public string PlacementFailure
    {
        get
        {
            if (IsPlacingTurret) return PlayerSkillDescriptions.TurretPlacementFailure(TurretPlacementFeedback);
            if (ActivePlacement != null) return ActivePlacement.PlacementFailure;
            if (IsPlacingSkill || _bomb == null || !Loadout.Contains(PlayerSkillId.Bomb)) return "";
            return PlayerSkillDescriptions.BombPlacementFailure(_bomb.PlacementFeedback);
        }
    }
    public int BombCount => SkillCount(PlayerSkillId.Bomb);
    public int TurretCount => SkillCount(PlayerSkillId.PlayerTurret);
    public Transform RecoverableTurret
    {
        get
        {
            FindRecoveryTarget(out var turret, out _);
            return turret != null ? turret.transform : null;
        }
    }
    public PlayerPortalEndpoint RecoverablePortal
    {
        get { FindRecoveryTarget(out _, out var portal); return portal; }
    }

    // F 안내와 실행은 같은 후보를 사용합니다. 겹친 범위에서도 한 번에 하나만 회수합니다.
    private void FindRecoveryTarget(out PlayerTurret turret, out PlayerPortalEndpoint portal)
    {
        turret = null; portal = null;
        if (!CanRecover) return;
        turret = _turret != null ? _turret.RecoverableTurret : null;
        portal = _portal != null ? _portal.NearestInteractable : null;
        if (turret == null || portal == null) return;
        var feet = GetComponent<PlayerDirectionalColliders>();
        Vector2 origin = feet != null && feet.isActiveAndEnabled ? feet.GroundPosition : (Vector2)transform.position;
        float turretDistance = (turret.Health.ApproachPoint(origin) - origin).sqrMagnitude;
        float portalDistance = ((Vector2)portal.FootprintAt(portal.transform.position).ClosestPoint(origin) - origin).sqrMagnitude;
        if (portalDistance <= turretDistance) turret = null;
        else portal = null;
    }

    public bool TryRecoverNearest()
    {
        // 게스트는 설치물이나 좌표를 지정하지 않습니다. 실제 회수 대상은 호스트가 다시 고릅니다.
        if (IsReplica) return CanRecover && _control.RequestDeviceRecovery();
        FindRecoveryTarget(out var turret, out var portal);
        return portal != null ? _portal.TryRecoverNearest() : turret != null && turret.TryRecover(_turret);
    }

    private bool TryConsumePortalTravel()
    {
        if (!CanRecover || _portal == null || _portal.NearestInteractable == null) return false;
        // 도착지가 막혔거나 반대편이 없어도 이 R 입력이 재장전으로 이어지지 않게 합니다.
        PortalConsumesR = true;
        if (IsReplica) _control.RequestPortalTravel();
        else if (!_portal.TryTravel()) NotifyPlacementRejected(_portal.InteractionFailure);
        return true;
    }
    public float RemainingCooldown(PlayerSkillId id) => ReplicaSkill(id)?.Cooldown ?? FindSkill(id)?.RemainingCooldown ?? 0;
    public float CooldownProgress(PlayerSkillId id)
    {
        if (ReplicaSkill(id) is { } status) return status.Duration > 0 ? Mathf.Clamp01(status.Cooldown / status.Duration) : 0;
        var skill = FindSkill(id);
        return skill != null && skill.CooldownDuration > 0 ? Mathf.Clamp01(skill.RemainingCooldown / skill.CooldownDuration) : 0;
    }
    public bool TryUse(PlayerSkillId id)
    {
        if (!CanUse || IsPrecisionAiming || IsExclusiveSkillActive || !Loadout.Contains(id) || !IsAvailable(id) || !IsCandidate(id)) return false;
        var skill = FindSkill(id);
        if (skill == null || !IsSkillReady(id)) return false;
        CancelPlacements(id);
        if (IsReplica && skill is not (PlayerPlacementSkillBase or PlayerTurretSkill))
            return _control.RequestSkill(Loadout.Q == id ? 0 : 1);
        bool accepted = skill.TryUseSkill();
        if (accepted && skill is PlayerPrecisionShotSkill or PlayerFocusedBarrageSkill or PlayerCryoBurstSkill)
            _control?.ConfirmSkill(Loadout.Q == id ? 0 : 1, id, _input.MouseWorldPosition);
        return accepted;
    }

    /// <summary>Q/E 입력 경로. 비전투/메뉴 잠금은 사용 요청으로 송출하지 않습니다.</summary>
    public bool TryUseSlot(int slot)
    {
        if (slot < 0 || slot > 1 || !CanUse) return false;
        PlayerSkillId id = slot == 0 ? Loadout.Q : Loadout.E;
        bool accepted = TryUse(id);
        SlotUseAttempted?.Invoke(slot, id, accepted);
        return accepted;
    }

    private void CancelPlacements(PlayerSkillId except = PlayerSkillId.None)
    {
        if (_turret != null && except != _turret.Id) _turret.CancelPlacement();
        foreach (var skill in _skills.Values)
            if (skill.Id != except && skill is PlayerPlacementSkillBase placement) placement.CancelPlacement();
    }

    /// <summary>설치 UI에서 취소한 프레임에는 같은 클릭이나 스킬 키로 새 행동을 시작하지 않습니다.</summary>
    internal void CancelPlacementFromHud()
    {
        CancelPlacements();
        GameInput.ReservePrimaryPointerForPlacement();
        GameInput.ConsumeSkillSlotPresses();
    }

    private void Update()
    {
        if (_input == null) return;
        if (_input.ActiveController is RemotePlayerInputController remote)
        {
            UpdateRemoteCombat(remote.Command);
            return;
        }
        if (!GameInput.IsPressed(GameKey.R)) PortalConsumesR = false;
        if (IsCryoCharging)
        {
            _cryoBurst.TickCharge();
            return;
        }
        bool portalInput = _input.WasReloadPressed && TryConsumePortalTravel();
        if (!portalInput && _input.WasRecoverPressed && CanRecover) TryRecoverNearest();
        if (!CanUse || GameInput.SkillSlotPressesWereConsumed) return;
        if (_input.WasSkillQPressed) TryUseSlot(0);
        if (_input.WasBombPressed) TryUseSlot(1);
    }

    private void OnDisable()
    {
        ReleaseSessionSubscriptions();
        CancelPlacements();
        _precision?.Cancel();
        _barrage?.Cancel();
        _cryoBurst?.CancelCharge();
        foreach (var skill in _skills.Values)
            if (skill is PlayerSupportSkill support) support.StopEffect();
        if (_hud != null) _hud.Unbind();
    }
}
