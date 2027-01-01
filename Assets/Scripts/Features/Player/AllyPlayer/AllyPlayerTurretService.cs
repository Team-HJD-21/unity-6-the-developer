using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using Progress = AllyPlayerActionIntent.Progress;

/// <summary>Repair와 Restore의 후보 및 스패너 타격 의도를 공급합니다.</summary>
internal sealed class AllyPlayerTurretService
{
    internal const float RepairStartHealthRatio = .5f;
    private const float DetectionDistance = 15f;
    private const double CandidateRefreshSeconds = .3d;
    private static readonly float[] ApproachDistances = { 2.25f, 3.1f, 3.9f };
    private static readonly Vector2[] ApproachDirections = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };

    private readonly GameObject _owner;
    private readonly AllyPlayerNavigation _navigation;
    private readonly AllyPlayerCombat _combat;
    private readonly PlayerWeaponSelection _selection;
    private readonly PlayerMovement _movement;
    private readonly PlayerDirectionalColliders _colliders;
    private readonly IMatchTime _fieldTime;
    private readonly List<AllyPlayerDecision.Candidate> _candidates = new();
    private double _refreshAt = double.NegativeInfinity;
    private AllyPlayerDecision.Result _lastAction;
    private bool _lastCanMove;
    private FieldTurretBase _resumeRestoreTarget;

    internal AllyPlayerTurretService(GameObject owner, AllyPlayerNavigation navigation, AllyPlayerCombat combat, IMatchTime fieldTime)
    {
        _owner = owner;
        _navigation = navigation;
        _combat = combat;
        _fieldTime = fieldTime;
        _selection = owner.GetComponent<PlayerWeaponSelection>();
        _movement = owner.GetComponent<PlayerMovement>();
        _colliders = owner.GetComponent<PlayerDirectionalColliders>();
    }

    /// <summary>같은 필드의 수리·복구 후보를 기존 Decision 후보 목록에 추가합니다.</summary>
    internal void ObserveCandidates(List<AllyPlayerDecision.Candidate> candidates,
        in AllyPlayerDecision.Result current, double now)
    {
        if (!CanUseSpanner())
        {
            _candidates.Clear();
            InvalidateCandidates();
            return;
        }
        if (_resumeRestoreTarget != null && !_resumeRestoreTarget.IsDestroyed)
            _resumeRestoreTarget = null;

        bool canMove = CanMove();
        if (now >= _refreshAt || now < _refreshAt - CandidateRefreshSeconds ||
            _lastAction.Action != current.Action || _lastAction.Target != current.Target || _lastCanMove != canMove)
        {
            _refreshAt = now + CandidateRefreshSeconds;
            _lastAction = current;
            _lastCanMove = canMove;
            RefreshCandidates(current, canMove);
        }

        // 캐시를 재사용하는 동안에도 터렛의 현재 체력과 복구 자격을 확인합니다.
        foreach (var candidate in _candidates)
        {
            if (!IsTargetValid(candidate.Action, candidate.Target)) continue;
            var turret = candidate.Target.GetComponent<FieldTurretBase>();
            float ratio = (float)turret.CurrentHealth / turret.MaxHealth;
            if (candidate.Action == AllyPlayerDecision.State.Repair && !CanStartRepair(turret, current)) continue;
            candidates.Add(new(candidate.Action, candidate.Target, true, candidate.NeedsApproach,
                turretHealthRatio: ratio, approachPosition: candidate.ApproachPosition,
                resumeRestore: candidate.Action == AllyPlayerDecision.State.Restore && turret == _resumeRestoreTarget));
        }
    }

    private void RefreshCandidates(in AllyPlayerDecision.Result current, bool canMove)
    {
        _candidates.Clear();
        Vector2 position = _owner.transform.position;
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : position;
        foreach (var turret in FieldTurretInstanceRegistry.RegisteredInstances.Values)
        {
            if (turret == null || turret.MaxHealth <= 0) continue;
            var action = turret.IsDestroyed ? AllyPlayerDecision.State.Restore : AllyPlayerDecision.State.Repair;
            if (!IsTargetValid(action, turret.transform) ||
                (action == AllyPlayerDecision.State.Repair && !CanStartRepair(turret, current))) continue;
            Vector2 target = turret.transform.position;
            if ((target - position).sqrMagnitude > DetectionDistance * DetectionDistance) continue;

            if (AllyPlayerRepairPlanner.CanRepairWithNextSwing(_selection.Spanner, turret.transform, target))
                _candidates.Add(new(action, turret.transform, true, false));
            else if (canMove && TryFindApproach(position, feet, turret, out var approach))
                _candidates.Add(new(action, turret.transform, true, true, approachPosition: approach));
        }
    }

    /// <summary>기존 NavMesh와 스패너 판정을 사용해 수리할 수 있는 가까운 접근 위치를 찾습니다.</summary>
    private bool TryFindApproach(Vector2 position, Vector2 feet, FieldTurretBase turret, out Vector2 approach)
    {
        approach = default;
        Vector2 target = turret.transform.position;
        float nearest = float.PositiveInfinity;
        foreach (float distance in ApproachDistances)
        foreach (Vector2 direction in ApproachDirections)
        {
            if (!_navigation.TryGetReachableDestination(position, feet, target + direction * distance, out var reachable)) continue;
            float distanceSquared = (reachable - position).sqrMagnitude;
            if (distanceSquared >= nearest ||
                !AllyPlayerRepairPlanner.CanRepairWithNextSwing(_selection.Spanner, turret.transform, target, reachable)) continue;
            nearest = distanceSquared;
            approach = reachable;
        }
        return float.IsFinite(nearest);
    }

    /// <summary>체력·복구 진행도는 기존 Spanner 타격 시스템에서 처리합니다.</summary>
    internal AllyPlayerActionIntent Tick(in AllyPlayerDecision.Result decision)
    {
        bool repair = decision.Action == AllyPlayerDecision.State.Repair;
        bool restore = decision.Action == AllyPlayerDecision.State.Restore;
        if ((!repair && !restore) || decision.NeedsApproach || decision.Target == null ||
            !decision.Target.TryGetComponent<FieldTurretBase>(out var turret))
        {
            InvalidateCandidates();
            return AllyPlayerActionIntent.Stop(Progress.Failed);
        }
        if (!turret.IsDestroyed && (restore || (turret.MaxHealth > 0 && turret.CurrentHealth >= turret.MaxHealth)))
        {
            InvalidateCandidates();
            return AllyPlayerActionIntent.Stop(Progress.Completed);
        }
        if (!IsTargetValid(decision.Action.Value, decision.Target))
        {
            InvalidateCandidates();
            return AllyPlayerActionIntent.Stop(Progress.Failed);
        }
        Vector2 aim = turret.transform.position;
        if (!AllyPlayerRepairPlanner.CanRepairWithNextSwing(_selection.Spanner, turret.transform, aim))
        {
            InvalidateCandidates();
            return AllyPlayerActionIntent.Stop(Progress.Blocked);
        }

        bool spannerSelected = _selection.CurrentWeapon == WeaponType.Spanner;
        if (restore && spannerSelected)
            _resumeRestoreTarget = turret;
        return new(Progress.Running, aimPoint: aim, weapon: WeaponType.Spanner, attack: spannerSelected);
    }

    /// <summary>수리 가능 여부는 기존 터렛 권한·파괴 상태 API를 따릅니다.</summary>
    internal bool IsTargetValid(AllyPlayerDecision.State action, Transform target)
    {
        if (!CanUseSpanner() || target == null || target.gameObject.scene != _owner.scene ||
            !target.TryGetComponent<FieldTurretBase>(out var turret) || turret.MaxHealth <= 0 || !turret.HasStateAuthority ||
            !FieldSimulationTime.CanAdvance(turret) ||
            !PlayerSpannerTargeting.SharesMatchExecution(_fieldTime, turret.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) return false;

        return action switch
        {
            AllyPlayerDecision.State.Repair => turret.CanRepair,
            AllyPlayerDecision.State.Restore => turret.IsDestroyed && turret.CurrentHealth == 0 && PlayerTurretRestoreProgress.CanRestore(turret),
            _ => false
        };
    }

    internal void InvalidateCandidates() => _refreshAt = double.NegativeInfinity;

    private static bool CanStartRepair(FieldTurretBase turret, in AllyPlayerDecision.Result current) =>
        (current.Action == AllyPlayerDecision.State.Repair && current.Target == turret.transform) ||
        (float)turret.CurrentHealth / turret.MaxHealth <= RepairStartHealthRatio;

    private bool CanUseSpanner() => _combat.HasSpanner && _combat.IsDebugWeaponAllowed(WeaponType.Spanner) &&
        _selection != null && _selection.IsWeaponAvailable(WeaponType.Spanner);

    private bool CanMove() => _movement != null && _movement.CanMove;
}
