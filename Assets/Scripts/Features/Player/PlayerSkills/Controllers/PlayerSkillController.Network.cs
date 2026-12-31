using TeamHJD.Game.Contracts;
using UnityEngine;

/// <summary>호스트에서 원격 슬롯·시전 요청을 검증하고 게스트의 슬롯 표시를 확정 상태와 연결합니다.</summary>
public sealed partial class PlayerSkillController
{
    private bool IsReplica => _control != null && _control.IsCombatReplica;

    // 슬롯별 사용 가능 여부만 보냅니다. 실제 체력·재건 시간과 최종 설치 판정은 호스트 인벤토리가 관리합니다.
    internal byte UnavailableTurrets
    {
        get
        {
            if (_turret == null || !Loadout.Contains(PlayerSkillId.PlayerTurret)) return 0;
            byte unavailable = 0;
            for (int i = 0; i < Mathf.Min(_turret.MaxTurretCount, 8); i++)
                if (_turret.GetSlot(i).Status != PlayerTurretInventory.SlotStatus.Available)
                    unavailable |= (byte)(1 << i);
            return unavailable;
        }
    }

    internal bool IsCryoCharging => IsReplica ? _control.CombatStatus.Pose == FieldSkillPose.CryoCharge :
        _cryoBurst != null && _cryoBurst.IsCharging;
    internal bool IsBarragePosing => IsReplica ? _control.CombatStatus.Pose == FieldSkillPose.Barrage :
        _barrage != null && _barrage.IsPosing;

    private FieldSkillStatus? ReplicaSkill(PlayerSkillId id)
    {
        if (!IsReplica || !_control.HasCombatStatus || id == PlayerSkillId.None) return null;
        var status = _control.CombatStatus;
        if (status.Q.Id == (byte)id) return status.Q;
        if (status.E.Id == (byte)id) return status.E;
        return null;
    }

    internal void CancelRemoteCast()
    {
        if (_control == null || !_control.IsRemoteCombat) return;
        _cryoBurst?.CancelCharge();
        _precision?.Cancel();
        CancelPlacements();
    }

    private void UpdateRemoteCombat(FieldCombatAction command)
    {
        PortalConsumesR = false;
        if (!CanUse) { CancelRemoteCast(); return; }
        if (IsCryoCharging)
        {
            _cryoBurst.TickCharge();
            return;
        }

        switch (command.Kind)
        {
            case FieldCombatKind.TravelPortal:
                TryConsumePortalTravel();
                return;
            case FieldCombatKind.RecoverDevice:
                TryRecoverNearest();
                return;
            case FieldCombatKind.EquipQ:
            case FieldCombatKind.EquipE:
                if (IsPrecisionAiming || IsExclusiveSkillActive || !_control.CanPrepareRemoteCombat) return;
                int slot = command.Kind == FieldCombatKind.EquipQ ? 0 : 1;
                var id = (PlayerSkillId)command.Slot;
                if (id != PlayerSkillId.None && (!IsAvailable(id) || !IsCandidate(id))) return;
                CancelPlacements();
                if (id == PlayerSkillId.None) Loadout.TryUnequip(slot);
                else Loadout.TryEquip(slot, id);
                return;
            case FieldCombatKind.SkillQ:
            case FieldCombatKind.SkillE:
                int selected = command.Kind == FieldCombatKind.SkillQ ? 0 : 1;
                var skill = selected == 0 ? Loadout.Q : Loadout.E;
                if (skill == PlayerSkillId.PlayerTurret) return;
                if (skill == PlayerSkillId.EnergyBarrier && !_barrier.HasRemoteAnchor) return;
                TryUseSlot(selected);
                return;
            case FieldCombatKind.AnchorQ:
            case FieldCombatKind.AnchorE:
                int anchor = command.Kind == FieldCombatKind.AnchorQ ? 0 : 1;
                if ((anchor == 0 ? Loadout.Q : Loadout.E) != PlayerSkillId.EnergyBarrier) return;
                _barrier.CancelPlacement();
                TryUseSlot(anchor);
                return;
            case FieldCombatKind.DeployTurretQ:
            case FieldCombatKind.DeployTurretE:
                int chosen = command.Kind == FieldCombatKind.DeployTurretQ ? 0 : 1;
                if ((chosen == 0 ? Loadout.Q : Loadout.E) == PlayerSkillId.PlayerTurret) TryUseSlot(chosen);
                return;
        }
    }

    internal void PresentConfirmedCast(PlayerSkillId id, bool own, Vector3 target)
    {
        if (own && id != PlayerSkillId.None) CastPerformed?.Invoke(id, target);
        if (id == PlayerSkillId.Bomb) _bomb?.PresentReplica(target);
    }
}
