using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>게스트 입력과 호스트가 실제 수행한 전투를 구분합니다. 복제본은 확정된 결과만 표시합니다.</summary>
public sealed partial class PlayerControlState : IFieldCombatBinding
{
    public event Action<FieldCombatAction> Requested;
    public event Action<FieldCombatAction> Performed;
    internal bool IsCombatReplica { get; private set; }
    internal bool HasCombatStatus => IsCombatReplica && CombatStatus.Weapon != 0;
    internal FieldCombatStatus CombatStatus { get; private set; }
    internal Bounds? PartnerBodyBounds => _partnerView?.VisibleBodyBounds;
    internal bool IsRemoteCombat => _remoteFieldAuthority;
    internal bool CanPrepareRemoteCombat => _remoteFieldAuthority && CanOperateCombat &&
        (!_wasBound || IsPreparing || _allowSelectionDuringCombat && IsRunning);
    // 호스트의 키보드·전술 UI 권한은 원격 캐릭터에 열지 않습니다.
    internal bool CanOperateCombat => !_remoteFieldAuthority ? CanAct :
        _fieldInput != null && _fieldInput.ActiveController is RemotePlayerInputController &&
        !TacticalInputBlocked && CanIssueTurretCommands && (_fieldHealth == null || _fieldHealth.curHp > 0);

    private PlayerWeaponSelection _combatWeapon;
    private PlayerAttack _combatAttack;
    private PlayerWeaponAmmo _combatAmmo;
    private PlayerSkillController _combatSkills;
    private PlayerPortalSkill _combatPortal;
    private PlayerBarrierSkill _combatBarrier;
    private PlayerTurretSkill _combatTurret;
    private PlayerExperience _combatExperience;
    // 전장 표시를 다시 연결해도 같은 매치에서 이미 처리한 복귀는 다시 적용하지 않습니다.
    private (Guid Descriptor, PlayerId Player) _recoveryOwner;
    private uint _lastAppliedRecoveryCount;
    private PlayerActorIdentity _combatIdentity;
    private PlayerPartnerView _partnerView;
    private bool _fireSent;
    private int _skillSlotsAwaitingRelease;

    private void BindCombatParts()
    {
        _fieldInput = GetComponent<PlayerInputHandler>();
        _fieldHealth = GetComponent<PlayerInfo>();
        _fieldEffects = GetComponent<PlayerSlowEffects>();
        _combatWeapon = GetComponent<PlayerWeaponSelection>();
        _combatAttack = GetComponent<PlayerAttack>();
        _combatAmmo = GetComponent<PlayerWeaponAmmo>();
        _combatSkills = GetComponent<PlayerSkillController>();
        _combatPortal = GetComponent<PlayerPortalSkill>();
        _combatBarrier = GetComponent<PlayerBarrierSkill>();
        _combatTurret = GetComponent<PlayerTurretSkill>();
        _combatIdentity = GetComponent<PlayerActorIdentity>();
        _combatExperience = GetComponent<PlayerExperience>();
    }

    private RemotePlayerInputController Remote => _remoteFieldAuthority
        ? _fieldInput?.ActiveController as RemotePlayerInputController : null;

    void IFieldCombatBinding.QueueRemoteRequest(FieldCombatAction action)
    {
        if (CanOperateCombat) Remote?.Enqueue(action);
    }

    void IFieldCombatBinding.ApplyRemoteAim(float x, float y) => Remote?.SetAim(new Vector2(x, y));

    void IFieldCombatBinding.CancelRemoteActions()
    {
        Remote?.CancelActions();
        _combatSkills?.CancelRemoteCast();
    }

    private bool Request(FieldCombatKind kind, byte slot = 0, Vector2? point = null)
    {
        if (!IsCombatReplica || Requested == null) return false;
        Vector2 target = point ?? (_fieldInput.HasAimTarget ? _fieldInput.MouseWorldPosition : (Vector2)transform.position);
        var action = new FieldCombatAction(kind, target.x, target.y, slot);
        if (!action.IsRequest) return false;
        Requested.Invoke(action);
        return true;
    }

    internal bool RequestEquip(WeaponType weapon) =>
        Request(FieldCombatKind.Equip, (byte)PlayerWeaponSlotMapping.GetSlot(weapon));
    internal bool RequestAdjacentWeapon(int direction) =>
        Request(direction > 0 ? FieldCombatKind.NextWeapon : FieldCombatKind.PreviousWeapon);
    internal void RequestReload() => Request(FieldCombatKind.Reload);
    internal bool RequestPortalTravel() => Request(FieldCombatKind.TravelPortal);
    internal bool RequestDeviceRecovery() => Request(FieldCombatKind.RecoverDevice);
    internal bool RequestLoadout(int slot, PlayerSkillId id) =>
        Request(slot == 0 ? FieldCombatKind.EquipQ : FieldCombatKind.EquipE, (byte)id);

    internal bool RequestSkill(int slot, PlayerSkillId skill)
    {
        var kind = slot == 0 ? FieldCombatKind.SkillQ : FieldCombatKind.SkillE;
        if (!Request(kind, (byte)skill)) return false;
        if (skill == PlayerSkillId.CryoBurst)
            _skillSlotsAwaitingRelease |= 1 << slot;
        return true;
    }

    internal bool RequestPlacement(PlayerSkillId skill, Vector2 point, int turret = -1, Vector3? anchor = null)
    {
        if (_combatSkills == null || !_combatSkills.Loadout.Contains(skill)) return false;
        int slot = _combatSkills.Loadout.Q == skill ? 0 : 1;
        if (anchor.HasValue && !Request(slot == 0 ? FieldCombatKind.AnchorQ : FieldCombatKind.AnchorE,
            point: anchor.Value)) return false;
        if (turret >= 0)
            return Request(slot == 0 ? FieldCombatKind.DeployTurretQ : FieldCombatKind.DeployTurretE, (byte)turret, point);
        return Request(slot == 0 ? FieldCombatKind.PlaceSkillQ : FieldCombatKind.PlaceSkillE, (byte)skill, point);
    }

    private void ReleaseGuestSkillSlots(LocalPlayerInputController local)
    {
        for (int slot = 0; slot < 2 && _skillSlotsAwaitingRelease != 0; slot++)
        {
            int slotBit = 1 << slot;
            if ((_skillSlotsAwaitingRelease & slotBit) == 0 || local?.IsSkillHeld(slot) == true) continue;
            if (Request(slot == 0 ? FieldCombatKind.ReleaseQ : FieldCombatKind.ReleaseE))
                _skillSlotsAwaitingRelease &= ~slotBit;
        }
    }

    internal void ReadGuestAttack(bool held, bool canAttack)
    {
        var local = _fieldInput.ActiveController as LocalPlayerInputController;
        ReleaseGuestSkillSlots(local);
        if (CombatStatus.PrecisionRounds > 0)
        {
            if (_fireSent) Request(FieldCombatKind.CancelFire);
            _fireSent = false;
            if (CanAct && _fieldInput.TryConsumePrimaryAttackPress(out var point))
                Request(FieldCombatKind.PrecisionFire, point: point);
            return;
        }
        if (!held && !_fireSent && canAttack && local?.TappedPrimary == true && _fieldInput.HasAimTarget)
        {
            if (Request(FieldCombatKind.Fire)) Request(FieldCombatKind.ReleaseFire);
            return;
        }
        if (held && !_fireSent && _fieldInput.HasAimTarget)
            _fireSent = Request(FieldCombatKind.Fire);
        if (!held && _fireSent)
        {
            Request(local?.ReleasedPrimary == true ? FieldCombatKind.ReleaseFire : FieldCombatKind.CancelFire);
            _fireSent = false;
        }
    }

    internal void ConfirmEquip(WeaponType weapon) =>
        Performed?.Invoke(new FieldCombatAction(FieldCombatKind.Equip, 0, 0, (byte)PlayerWeaponSlotMapping.GetSlot(weapon)));
    internal void ConfirmReload() => Performed?.Invoke(new FieldCombatAction(FieldCombatKind.Reload, 0, 0));

    internal void ConfirmTurretFire(int slot, Vector2 target)
    {
        if (IsRemoteCombat)
            Performed?.Invoke(new FieldCombatAction(FieldCombatKind.TurretFire, target.x, target.y, (byte)slot));
    }

    internal void ConfirmFire()
    {
        if (Performed == null) return;
        if (_fieldInput == null) BindCombatParts();
        Vector2 target = _fieldInput.MouseWorldPosition;
        Performed.Invoke(new FieldCombatAction(FieldCombatKind.Fire, target.x, target.y));
    }

    internal void ConfirmSkill(int slot, PlayerSkillId id, Vector2 target) =>
        Performed?.Invoke(new FieldCombatAction(slot == 0 ? FieldCombatKind.SkillQ : FieldCombatKind.SkillE,
            target.x, target.y, (byte)id));

    FieldActorPose IFieldCombatBinding.CapturePose()
    {
        if (_combatWeapon == null) BindCombatParts();
        Vector2 direction = _fieldInput != null ? _fieldInput.AimDirection : Vector2.down;
        byte weapon = (byte)PlayerWeaponSlotMapping.GetSlot(_combatWeapon != null ? _combatWeapon.DisplayedWeapon : WeaponType.DefaultGun);
        return new FieldActorPose(direction.x, direction.y, weapon, FieldSpeedMultiplier, IsFieldMovementRooted,
            _combatBarrier != null ? _combatBarrier.CaptureBarriersInScene() : default,
            _combatTurret != null ? _combatTurret.CapturePlacedTurrets() : default);
    }

    FieldCombatStatus IFieldCombatBinding.CaptureCombatStatus()
    {
        if (_combatWeapon == null || _combatAmmo == null || _combatSkills == null) return default;
        return new FieldCombatStatus((byte)PlayerWeaponSlotMapping.GetSlot(_combatWeapon.CurrentWeapon),
            _combatAmmo.CurrentRounds, _combatAmmo.CurrentCapacity, _combatAmmo.IsReloading ? _combatAmmo.ReloadProgress : -1,
            ReadSkill(_combatSkills.Loadout.Q), ReadSkill(_combatSkills.Loadout.E),
            (byte)_combatSkills.PrecisionRounds, _combatExperience?.RecoveryCount ?? 0,
            _combatSkills.IsCryoCharging ? FieldSkillPose.CryoCharge :
            _combatSkills.IsBarragePosing ? FieldSkillPose.Barrage : FieldSkillPose.Normal,
            _combatTurret != null ? _combatTurret.CaptureTurretSlots() : default,
            _combatPortal != null ? _combatPortal.CapturePortalState() : default,
            _combatBarrier != null ? _combatBarrier.CaptureBarriersInScene() : default);
    }

    private FieldSkillStatus ReadSkill(PlayerSkillId id)
    {
        var skill = _combatSkills.FindSkill(id);
        return skill == null ? default : new FieldSkillStatus((byte)id, skill.AvailableCount,
            Mathf.Max(0, skill.RemainingCooldown), Mathf.Max(0, skill.CooldownDuration), skill.IsReady);
    }

    void IFieldCombatBinding.ApplyCombatStatus(FieldCombatStatus status)
    {
        if (!IsCombatReplica || !status.IsValid || !PlayerWeaponSlotMapping.TryGetWeapon(status.Weapon, out var weapon)) return;
        if (_combatExperience != null && status.RecoveryCount > _lastAppliedRecoveryCount)
        {
            _lastAppliedRecoveryCount = status.RecoveryCount;
            _combatExperience.ResetLevelProgress();
        }
        CombatStatus = status;
        if (_combatTurret != null) _combatTurret.ApplyReplicaTurrets(status.Turrets);
        if (_combatPortal != null) _combatPortal.ApplyReplicaPortals(status.Portals);
        if (_combatBarrier != null) _combatBarrier.ApplyReplicaBarriers(status.Barriers, partner: false);
        _combatWeapon?.DisplayConfirmedWeapon(weapon);
        if (_combatSkills != null)
        {
            var loadout = _combatSkills.Loadout;
            if ((byte)loadout.Q != status.Q.Id || (byte)loadout.E != status.E.Id)
                loadout.Restore((PlayerSkillId)status.Q.Id, (PlayerSkillId)status.E.Id);
            _combatWeapon?.SetPrecisionStance(status.PrecisionRounds > 0);
            _combatWeapon?.SetCryoStance(status.Pose == FieldSkillPose.CryoCharge);
            _combatWeapon?.SetBarrageStance(status.Pose == FieldSkillPose.Barrage);
        }
    }

    void IFieldCombatBinding.PresentConfirmed(PlayerId actor, FieldCombatAction action)
    {
        if (!IsCombatReplica || !action.IsValid) return;
        bool own = _combatIdentity != null && actor == _combatIdentity.PlayerId;
        if (action.Kind == FieldCombatKind.TurretFire)
        {
            if (own || _partnerView?.IsShowing(actor) == true)
                _combatTurret?.PresentTurretFire(action.Slot, new Vector2(action.TargetX, action.TargetY), partner: !own);
            return;
        }
        if (action.Kind is FieldCombatKind.SkillQ or FieldCombatKind.SkillE)
            _combatSkills?.PresentConfirmedCast((PlayerSkillId)action.Slot, own,
                new Vector3(action.TargetX, action.TargetY, transform.position.z));
        if (!own)
        {
            _partnerView?.Present(actor, action);
            return;
        }
        if (action.Kind == FieldCombatKind.Equip && PlayerWeaponSlotMapping.TryGetWeapon(action.Slot, out var weapon))
            _combatWeapon?.DisplayConfirmedWeapon(weapon);
        else if (action.Kind == FieldCombatKind.Fire)
            _combatAttack?.PresentConfirmedShot(new Vector2(action.TargetX, action.TargetY));
    }

    void IFieldCombatBinding.ShowPartner(FieldPartnerState? partner, FieldActorPose pose)
    {
        if (!IsCombatReplica || !partner.HasValue || !pose.IsValid)
        {
            _partnerView?.Hide();
            if (IsCombatReplica && _combatTurret != null) _combatTurret.ApplyReplicaTurrets(default, partner: true);
            if (IsCombatReplica && _combatBarrier != null) _combatBarrier.ApplyReplicaBarriers(default, partner: true);
            return;
        }
        _partnerView ??= new PlayerPartnerView(gameObject);
        _partnerView.Refresh(partner.Value, pose);
        if (_combatTurret != null) _combatTurret.ApplyReplicaTurrets(pose.PlacedTurrets, partner: true);
        if (_combatBarrier != null) _combatBarrier.ApplyReplicaBarriers(pose.Barriers, partner: true);
    }

    void IFieldCombatBinding.UnbindFieldCombat()
    {
        Remote?.CancelActions();
        _partnerView?.Dispose();
        _partnerView = null;
        if (IsCombatReplica && _combatTurret != null) _combatTurret.ClearReplicaTurrets();
        if (IsCombatReplica && _combatPortal != null) _combatPortal.ApplyReplicaPortals(default);
        if (IsCombatReplica && _combatBarrier != null) _combatBarrier.ClearReplicaBarriers();
        if (IsCombatReplica && _combatWeapon != null)
        {
            _combatWeapon.SetPrecisionStance(false);
            _combatWeapon.SetCryoStance(false);
            _combatWeapon.SetBarrageStance(false);
        }
        CombatStatus = default;
        IsCombatReplica = _fireSent = false;
        _skillSlotsAwaitingRelease = 0;
    }

    private void OnDestroy() => _partnerView?.Dispose();
}
