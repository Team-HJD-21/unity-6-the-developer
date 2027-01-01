using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

// 같은 필드의 적을 탐지하고 즉시 교전 또는 접근 후보로 분류합니다.
internal sealed partial class AllyPlayerCombat
{
    private const double CandidateRefreshSeconds = .3d;
    private readonly List<AllyPlayerDecision.Candidate> _candidates = new();
    private double _refreshCandidatesAt = double.NegativeInfinity;

    /// <summary>같은 필드의 교전 가능한 적과 필요한 접근 위치를 Decision에 공급합니다.</summary>
    internal IReadOnlyList<AllyPlayerDecision.Candidate> ObserveCandidates(double now)
    {
        if (_shots == null || _selection == null || _attack == null) return _candidates;
        // 갱신 간격 중에는 기존 후보에서 무효가 된 적만 제거합니다.
        if (now < _refreshCandidatesAt && now >= _refreshCandidatesAt - CandidateRefreshSeconds)
        {
            _candidates.RemoveAll(candidate => !IsTargetValid(candidate.Target));
            return _candidates;
        }

        _refreshCandidatesAt = now + CandidateRefreshSeconds;
        _candidates.Clear();
        Vector2 position = _owner.transform.position;
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : position;
        float detectionDistance = DefaultGunDistance;
        if (_farWeapon == WeaponType.Sniper && _selection.IsWeaponAvailable(WeaponType.Sniper) &&
            _attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var sniperStats))
            detectionDistance = Mathf.Max(detectionDistance, sniperStats.Range);

        foreach (var enemy in UnityEngine.Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
        {
            if (enemy == null || !IsTargetValid(enemy.transform)) continue;
            Vector2 target = enemy.transform.position;
            if (!AllyPlayerMath.IsFinite(target) ||
                (target - position).sqrMagnitude > detectionDistance * detectionDistance) continue;

            var (canEngage, canFire) = ObserveWeapons(position, enemy.transform, enemy.transform == _target);
            bool canAvoid = Vector2.Distance(position, target) <= AvoidDistance &&
                TryGetDashDestination(position, feet, target, out _);
            // 짧은 Seek로 닿을 수 있는 적은 경로 접근 없이 Combat에서 처리합니다.
            if (canEngage || GetMeleeSeek(position, feet, enemy.transform) != Vector2.zero)
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.transform, true, false,
                    canAttackNow: canFire, canAvoid: canAvoid));
            else if (TryFindApproach(position, feet, enemy.transform, out var approach))
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.transform, true, true,
                    canAvoid: canAvoid, approachPosition: approach));
        }
        return _candidates;
    }

    /// <summary>적이 같은 매치의 필드에서 공격 가능한지 확인합니다.</summary>
    internal bool IsTargetValid(Transform target)
    {
        if (target == null || target.gameObject.scene != _owner.scene ||
            !target.TryGetComponent<EnemyHealth>(out var health) ||
            !health.CanBeAttackedBy(AttackSourceType.Player) || !FieldSimulationTime.CanAdvance(health)) return false;
        var enemyTime = health.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
        return _fieldTime != null && enemyTime != null && enemyTime.IsAvailable && _fieldTime.IsAvailable &&
            enemyTime.Snapshot.MatchId == _fieldTime.Snapshot.MatchId && enemyTime.Snapshot.Epoch == _fieldTime.Snapshot.Epoch;
    }
}
