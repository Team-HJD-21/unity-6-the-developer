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
    private enum TargetSearch { DirectRepair, Strike, Sorting }

    [SerializeField, Min(1)] private int _repairAmount = 10;
    [SerializeField, Min(.1f)] private float _repairRange = 3f;
    [SerializeField, Range(1f, 180f)] private float _repairArc = 100f;
    private readonly List<Collider2D> _colliders = new(8);
    private readonly List<SpriteRenderer> _renderers = new(4);

    public bool TryRepair(Transform owner, Vector2 direction)
        => TryRepair(owner, direction, out _);

    public bool CanRepair(Transform owner, Vector2 direction) => owner != null &&
        FindTarget(owner, direction, owner.position, _repairRange, _repairArc, 0, TargetSearch.DirectRepair, out _).Exists;

    internal bool HasRepairStrikeTarget(Transform owner, Vector2 direction, Vector2 origin, float range, float arc, float minimumForward) =>
        FindTarget(owner, direction, origin, range, arc, minimumForward, TargetSearch.Strike, out _).Exists;

    public bool TryRepair(Transform owner, Vector2 direction, out Vector3 position)
    {
        position = default;
        if (owner == null) return false;
        var target = FindTarget(owner, direction, owner.position, _repairRange, _repairArc, 0, TargetSearch.DirectRepair, out position);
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
        var target = FindStrikeTarget(owner, direction, origin, range, arc, minimumForward, out position);
        if (!target.Exists) return false;
        var repair = owner.GetComponent<PlayerTurretRepair>();
        // 기존 초당 회복량을 실제 휘두르기 간격만큼 적용합니다. 이동/밀림은 타격을 취소하지 않습니다.
        float fraction = repair != null ? repair.RepairFractionPerSecond : .1f;
        float multiplier = owner.GetComponent<PlayerArmory>()?.RepairMultiplier() ?? 1f;
        if (owner.TryGetComponent<PlayerSkillResearch>(out var research))
            multiplier *= 1 + research.SpannerRepairBonusAtRank(research.PassiveRank(PlayerPassiveSkill.SpannerRepair));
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
        if (repaired)
        {
            repairedTarget = target.Transform;
            if (target.Field != null) research?.GrantRepairShield();
        }
        return repaired;
    }

    internal Transform FindSortingTarget(Transform owner, Vector2 direction, Vector2 origin,
        float range, float arc, float minimumForward) =>
        FindTarget(owner, direction, origin, range, arc, minimumForward, TargetSearch.Sorting, out _).Transform;

    /// <summary>스패너 타격과 같은 기준으로 수리 대상을 조회합니다. 포탑 상태는 바꾸지 않습니다.</summary>
    internal PlayerTurretRepairTarget FindStrikeTarget(Transform owner, Vector2 direction, Vector2 origin,
        float range, float arc, float minimumForward, out Vector3 point, bool requireActiveObject = true) =>
        FindTarget(owner, direction, origin, range, arc, minimumForward, TargetSearch.Strike, out point, requireActiveObject);

    private PlayerTurretRepairTarget FindTarget(Transform owner, Vector2 direction, Vector2 origin,
        float range, float arc, float minimumForward, TargetSearch search, out Vector3 point, bool requireActiveObject = true)
    {
        point = default;
        if (!(requireActiveObject ? isActiveAndEnabled : enabled) || owner == null || _repairAmount <= 0 ||
            !PlayerAimUtility.IsValidDirection(direction) || !float.IsFinite(origin.x) || !float.IsFinite(origin.y) ||
            !float.IsFinite(range) || range <= 0 || !float.IsFinite(minimumForward) || minimumForward < 0 ||
            !FieldSimulationTime.CanAdvance(owner) ||
            (owner.TryGetComponent<PlayerControlState>(out var controls) && !controls.CanOperateCombat)) return default;
        var presence = owner.GetComponentInParent<PlayerMatchPresence>();
        bool forSorting = search == TargetSearch.Sorting;
        if (presence != null && ((!forSorting && !presence.CanReport) || !presence.CanSimulateField)) return default;
        var ownerTime = presence?.TimeSource ?? owner.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
        Vector2 forward = direction.normalized;
        Vector2 probe = origin + forward * minimumForward;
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
            bool restoring = search != TargetSearch.DirectRepair && target.Field != null && target.IsDestroyed;
            if (!CanSelectTarget(target, forSorting, restoring)) return;
            if (!PlayerSpannerTargeting.SharesMatchExecution(ownerTime,
                target.Source.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) return;
            target.Source.GetComponentsInChildren(false, _colliders);
            bool hasBody = false;
            foreach (var body in _colliders)
            {
                if (body == null || !body.enabled || !body.gameObject.activeInHierarchy || body.isTrigger) continue;
                hasBody = true;
                ConsiderPoint(target, body.ClosestPoint(probe));
            }
            if (hasBody) return;
            if (restoring)
            {
                // 본체 콜라이더가 꺼진 폐허에는 남은 스프라이트의 경계로 타격을 판정합니다.
                target.Source.GetComponentsInChildren(false, _renderers);
                foreach (var display in _renderers)
                    if (display != null && display.enabled && display.sprite != null)
                        ConsiderPoint(target, display.bounds.ClosestPoint(probe));
            }
            else if (search == TargetSearch.DirectRepair) ConsiderPoint(target, target.Transform.position);
        }

        void ConsiderPoint(PlayerTurretRepairTarget target, Vector2 contact)
        {
            Vector2 delta = contact - origin;
            float distance = delta.sqrMagnitude;
            if (distance >= nearestDistance || Vector2.Dot(delta, forward) + .005f < minimumForward ||
                !PlayerSpannerTargeting.CanReach(owner, target.Transform, contact, direction, range, arc, origin)) return;
            nearest = target;
            nearestPoint = contact;
            nearestDistance = distance;
        }
    }

    private static bool CanSelectTarget(PlayerTurretRepairTarget target, bool forSorting, bool restoring)
    {
        // 정렬 대상에는 최대 체력인 포탑도 포함합니다. 실제 수리와 복구는 권한과 상태를 검사합니다.
        var field = target.Field;
        if (target.IsDestroyed)
            return restoring && (forSorting || PlayerTurretRestoreProgress.CanRestore(field));
        return forSorting || target.CanRepair && (field == null || field.HasStateAuthority);
    }
}
