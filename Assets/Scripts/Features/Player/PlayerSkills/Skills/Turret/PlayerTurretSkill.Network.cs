using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>소유자별 터렛 상태를 전달하고 게스트의 슬롯 카드와 회수 안내를 같은 값으로 갱신합니다.</summary>
public sealed partial class PlayerTurretSkill
{
    // 게스트 표시물과 슬롯은 호스트의 체크포인트 및 실제 생성물 목록에 들어가지 않습니다.
    private readonly PlayerTurret[] _replicaTurrets = new PlayerTurret[FieldTurretSlots.Count];
    // 슬롯 번호가 같아도 동료의 터렛은 내 회수 후보와 슬롯 카드에 포함하지 않습니다.
    private readonly PlayerTurret[] _partnerTurrets = new PlayerTurret[FieldTurretSlots.Count];
    private PlayerTurretInventory _replicaInventory;
    private PlayerMatchPresence _replicaPresence;
    private bool IsReplica => ControlState != null && ControlState.IsCombatReplica;

    internal FieldTurretSlots CaptureTurretSlots()
    {
        if (IsReplica || _inventory == null) return default;
        float maximum = EffectHealth;
        return new FieldTurretSlots(CaptureSlot(0, maximum), CaptureSlot(1, maximum), CaptureSlot(2, maximum));
    }

    private FieldTurretSlot CaptureSlot(int index, float maximum)
    {
        if (index >= _inventory.Capacity || maximum <= 0) return default;
        var slot = _inventory.GetSlot(index);
        if (slot.Status == PlayerTurretInventory.SlotStatus.Available)
            return new FieldTurretSlot(FieldTurretPhase.Available, slot.HealthRatio * maximum, maximum);
        if (slot.Status == PlayerTurretInventory.SlotStatus.Rebuilding)
            return new FieldTurretSlot(FieldTurretPhase.Rebuilding, remaining: slot.Remaining);

        return CapturePlacedSlot(index, forOwner: true);
    }

    internal FieldTurretSlots CapturePlacedTurrets() => IsReplica || _deployed.Count == 0
        ? default : new FieldTurretSlots(CapturePlacedSlot(0), CapturePlacedSlot(1), CapturePlacedSlot(2));

    private FieldTurretSlot CapturePlacedSlot(int index, bool forOwner = false)
    {
        foreach (var turret in _deployed)
        {
            if (turret == null || turret.SlotIndex != index || !turret.Health.IsAlive) continue;
            // 입장 확정 전에는 원복될 수 있으므로 기존 씬의 터렛을 다른 씬에 그리지 않습니다.
            if (turret.gameObject.scene != gameObject.scene)
                return forOwner ? new FieldTurretSlot(FieldTurretPhase.DeployedElsewhere,
                    turret.Health.Health, turret.Health.MaxHealth) : default;
            var position = turret.transform.position;
            return new FieldTurretSlot(FieldTurretPhase.Deployed, turret.Health.Health, turret.Health.MaxHealth,
                x: position.x, y: position.y, heading: turret.Heading);
        }
        return default;
    }

    internal void ApplyReplicaTurrets(FieldTurretSlots slots, bool partner = false)
    {
        if (!IsReplica || !isActiveAndEnabled || turretPrefab == null) return;
        if (!partner && _replicaInventory == null)
        {
            _replicaInventory = new PlayerTurretInventory(MaxTurretCount, _maximumRepairSeconds);
            _replicaPresence = GetComponent<PlayerMatchPresence>();
            if (_replicaPresence != null) _replicaPresence.LeftField += ClearReplicaTurrets;
        }
        var views = partner ? _partnerTurrets : _replicaTurrets;
        for (int i = 0; i < views.Length && i < MaxTurretCount; i++)
        {
            var slot = slots[i];
            if (!partner) _replicaInventory.SetReplicaSlot(i, ToInventorySlot(slot));
            if (slot.Phase != FieldTurretPhase.Deployed)
            {
                RemoveReplica(views, i);
                continue;
            }

            var position = new Vector3(slot.X, slot.Y, transform.position.z);
            var view = views[i];
            if (view != null && (view.gameObject.scene != gameObject.scene || (Vector2)view.transform.position != (Vector2)position))
            {
                // 회수 패킷이 유실된 사이 같은 번호를 다른 칸에 재설치할 수 있습니다.
                RemoveReplica(views, i);
                view = null;
            }
            if (view == null)
            {
                view = Instantiate(turretPrefab, position, Quaternion.identity).GetComponent<PlayerTurret>();
                FieldSimulationTime.BindSpawned(view.gameObject, this);
                view.InitializeReplica(transform, i);
                views[i] = view;
                view.GetComponent<PlayerPlacementPresentation>()?.Play();
            }
            view.ApplyReplicaState(slot);
        }
    }

    private static PlayerTurretInventory.Slot ToInventorySlot(FieldTurretSlot slot)
    {
        if (slot.Phase == FieldTurretPhase.Rebuilding)
            return new PlayerTurretInventory.Slot(PlayerTurretInventory.SlotStatus.Rebuilding, 0, slot.Remaining);
        var status = slot.Phase is FieldTurretPhase.Deployed or FieldTurretPhase.DeployedElsewhere
            ? PlayerTurretInventory.SlotStatus.Deployed : PlayerTurretInventory.SlotStatus.Available;
        return new PlayerTurretInventory.Slot(status, slot.MaxHealth > 0 ? slot.Health / slot.MaxHealth : 1);
    }

    internal void ConfirmTurretFire(int slot, Vector2 target) => ControlState?.ConfirmTurretFire(slot, target);

    internal void PresentTurretFire(int slot, Vector2 target, bool partner = false)
    {
        var turret = (partner ? _partnerTurrets : _replicaTurrets)[slot];
        if (turret != null) turret.PresentReplicaShot(target);
    }

    internal void ClearReplicaTurrets()
    {
        if (_replicaPresence != null) _replicaPresence.LeftField -= ClearReplicaTurrets;
        _replicaPresence = null;
        _replicaInventory = null;
        for (int i = 0; i < _replicaTurrets.Length; i++)
        {
            RemoveReplica(_replicaTurrets, i);
            RemoveReplica(_partnerTurrets, i);
        }
    }

    private static void RemoveReplica(PlayerTurret[] views, int index)
    {
        var view = views[index];
        views[index] = null;
        if (view == null) return;
        view.gameObject.SetActive(false);
        PlayerFieldDevice.Dispose(view.gameObject);
    }
}
