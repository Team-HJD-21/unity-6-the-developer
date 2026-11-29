// 렌치가 Host의 같은 Match 안에서 도달 가능한 실제 터렛에 수리를 적용합니다.
// 수리 수치·타격 시점은 기존 Player 무기 원본을 사용하고 HUD 관리 명령과 구분합니다.
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation.Scene;
using System.Collections.Generic;
using UnityEngine;

/// <summary>스패너가 실제로 닿는 필드·플레이어 터렛 하나를 공통 수리 API로 회복합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerSpannerRepair : MonoBehaviour
{
    [SerializeField, Min(1)] private int _repairAmount = 10;
    [SerializeField, Min(.1f)] private float _repairRange = 3f;
    [SerializeField, Range(1f, 180f)] private float _repairArc = 100f;
    private readonly List<Collider2D> _colliders = new(8);
    private readonly List<SpriteRenderer> _renderers = new(4);

    public bool TryRepair(Transform owner, Vector2 direction)
        => TryRepair(owner, direction, out _);

    public bool CanRepair(Transform owner, Vector2 direction) => owner != null &&
        FindTarget(owner, direction, owner.position, _repairRange, _repairArc, 0, false, out _).Exists;

    public bool TryRepair(Transform owner, Vector2 direction, out Vector3 position)
    {
        position = default;
        if (owner == null) return false;
        var target = FindTarget(owner, direction, owner.position, _repairRange, _repairArc, 0, false, out position);
        return target.Exists && target.Repair(_repairAmount, 1) == FieldTurretRepairResult.Repaired;
    }

    internal bool TryRepairStrike(Transform owner, Vector2 direction, Vector2 origin, float range,
        float arc, float minimumForward, float attackInterval, out Vector3 position, out Transform repairedTarget,
        out bool completedRestoration)
    {
        position = default;
        repairedTarget = null;
        completedRestoration = false;
        if (!float.IsFinite(attackInterval) || attackInterval <= 0) return false;
        var target = FindTarget(owner, direction, origin, range, arc, minimumForward, true, out position, allowDestroyed: true);
        if (!target.Exists) return false;
        var repair = owner.GetComponent<PlayerTurretRepair>();
        // 기존 초당 회복량을 실제 휘두르기 간격만큼 적용합니다. 이동/밀림은 타격을 취소하지 않습니다.
        float fraction = repair != null ? repair.RepairFractionPerSecond : .1f;
        float multiplier = owner.GetComponent<PlayerArmory>()?.RepairMultiplier() ?? 1f;
        fraction *= multiplier;
        float rate = repair != null ? target.MaxHealth * fraction : _repairAmount / attackInterval * multiplier;
        bool repaired;
        if (target.IsDestroyed)
        {
            repaired = PlayerTurretRestoreProgress.TryAdvance(target.Field, fraction, attackInterval);
            completedRestoration = repaired && !target.IsDestroyed;
        }
        else
        {
            var result = target.Repair(rate, attackInterval);
            repaired = result is FieldTurretRepairResult.Repaired or FieldTurretRepairResult.Accumulating;
        }
        if (repaired) repairedTarget = target.Transform;
        return repaired;
    }

    internal Transform FindSortingTarget(Transform owner, Vector2 direction, Vector2 origin,
        float range, float arc, float minimumForward) =>
        FindTarget(owner, direction, origin, range, arc, minimumForward, true, out _,
            allowDestroyed: true, forSorting: true).Transform;

    private PlayerTurretRepairTarget FindTarget(Transform owner, Vector2 direction, Vector2 origin,
        float range, float arc, float minimumForward, bool requireCollider, out Vector3 point,
        bool allowDestroyed = false, bool forSorting = false)
    {
        point = default;
        if (!isActiveAndEnabled || owner == null || _repairAmount <= 0 ||
            !PlayerAimUtility.IsValidDirection(direction) || !float.IsFinite(origin.x) || !float.IsFinite(origin.y) ||
            !float.IsFinite(range) || range <= 0 || !float.IsFinite(minimumForward) || minimumForward < 0 ||
            !FieldSimulationTime.CanAdvance(owner) ||
            (owner.TryGetComponent<PlayerControlState>(out var controls) && !controls.CanAct)) return default;
        var presence = owner.GetComponentInParent<PlayerMatchPresence>();
        if (presence != null && ((!forSorting && !presence.CanReport) || !presence.CanSimulateField)) return default;
        var ownerTime = presence?.TimeSource ?? owner.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
        PlayerTurretRepairTarget nearest = default;
        Vector3 nearestPoint = default;
        float nearestDistance = float.PositiveInfinity;
        foreach (FieldTurretBase turret in FieldTurretInstanceRegistry.RegisteredInstances.Values)
            Consider(new PlayerTurretRepairTarget(turret));
        foreach (var turret in PlayerTurretHealth.ActiveInstances)
            Consider(new PlayerTurretRepairTarget(turret));
        point = nearestPoint;
        return nearest;

        void Consider(PlayerTurretRepairTarget target)
        {
            if (!target.Exists || !target.Source.isActiveAndEnabled ||
                target.Source.gameObject.scene != owner.gameObject.scene || !FieldSimulationTime.CanAdvance(target.Source)) return;
            bool restoring = allowDestroyed && target.Field != null && target.IsDestroyed;
            if (!forSorting && !restoring && !target.CanRepair) return;
            if (target.IsDestroyed && !restoring) return;
            if (!forSorting && target.Field != null && (!target.Field.IsInitialized || !target.Field.HasStateAuthority ||
                target.Field.IsLocked || target.Field.IsManualOperationBlocked)) return;
            if (!forSorting && target.Player != null && !target.Player.HasStateAuthority) return;
            if (!PlayerSpannerTargeting.SharesMatchExecution(ownerTime,
                target.Source.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) return;
            _colliders.Clear();
            target.Source.GetComponentsInChildren(false, _colliders);
            bool hasBody = false;
            foreach (var body in _colliders)
            {
                if (body == null || !body.enabled || !body.gameObject.activeInHierarchy || body.isTrigger) continue;
                hasBody = true;
                ConsiderPoint(body.ClosestPoint(origin + direction.normalized * minimumForward));
            }
            if (!hasBody && restoring)
            {
                // 파괴 시 물리 본체가 꺼진 포탑은 남은 폐허 그림에 타격할 수 있습니다.
                _renderers.Clear();
                target.Source.GetComponentsInChildren(false, _renderers);
                foreach (var display in _renderers)
                    if (display != null && display.enabled && display.sprite != null)
                        ConsiderPoint(display.bounds.ClosestPoint(origin + direction.normalized * minimumForward));
            }
            else if (!hasBody && !requireCollider) ConsiderPoint(target.Transform.position);

            void ConsiderPoint(Vector2 contact)
            {
                float distance = (contact - origin).sqrMagnitude;
                if (distance >= nearestDistance || Vector2.Dot(contact - origin, direction.normalized) + .005f < minimumForward ||
                    !PlayerSpannerTargeting.CanReach(owner, target.Transform, contact, direction, range, arc, origin)) return;
                nearest = target; nearestPoint = contact; nearestDistance = distance;
            }
        }
    }
}
