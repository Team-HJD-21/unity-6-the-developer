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
    private readonly List<(Transform Target, Vector2 Position, float DistanceSquared, int Order)> _nearbyEnemies = new();
    private double _refreshCandidatesAt = double.NegativeInfinity;
    private bool _observedAtRisk;

    internal void InvalidateCandidates() => _refreshCandidatesAt = double.NegativeInfinity;

    private bool CanReuseCandidates(double now, bool atRisk)
    {
        if (_observedAtRisk != atRisk || now >= _refreshCandidatesAt || now < _refreshCandidatesAt - CandidateRefreshSeconds)
            return false;
        // 첫 공격 가능 적 뒤의 후보는 생략했으므로, 무효화되면 같은 판단에서 다시 탐색합니다.
        foreach (var candidate in _candidates)
            if (!IsTargetValid(candidate.Target)) return false;
        return true;
    }

    /// <summary>가장 가까운 공격 가능 적을 찾고, 없으면 교전·접근 후보를 모두 전달합니다.</summary>
    internal IReadOnlyList<AllyPlayerDecision.Candidate> ObserveCandidates(double now, bool atRisk)
    {
        if (_shots == null || _selection == null || _attack == null) return _candidates;
        if (CanReuseCandidates(now, atRisk)) return _candidates;

        _refreshCandidatesAt = now + CandidateRefreshSeconds;
        _observedAtRisk = atRisk;
        _candidates.Clear();
        Vector2 position = _owner.transform.position;
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : position;
        CollectNearbyEnemies(position);
        bool weaponsObserved = false;
        foreach (var enemy in _nearbyEnemies)
        {
            if (!IsTargetValid(enemy.Target)) continue;
            // 후보가 있는 갱신에서만 장착·사거리·탄약을 한 번 읽고, 사선과 적중 여부는 적마다 확인합니다.
            if (!weaponsObserved)
            {
                ObserveWeapons(position);
                weaponsObserved = true;
            }
            var (canEngage, canFire) = CheckCandidateWeapons(position, enemy.Target, enemy.Position);
            bool canAvoid = enemy.DistanceSquared <= AvoidDistance * AvoidDistance &&
                TryGetDashDestination(position, feet, enemy.Position, out _);
            if (canFire)
            {
                // 가까운 회피 후보는 위험할 때만 공격 후보와 함께 평가합니다.
                if (atRisk) _candidates.RemoveAll(static candidate => !candidate.CanAvoid);
                else _candidates.Clear();
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.Target, true, false,
                    canAttackNow: true, canAvoid: canAvoid));
                break;
            }

            // 짧은 Seek로 닿을 수 있는 적은 경로 접근 없이 Combat에서 처리합니다.
            if (canEngage || GetMeleeSeek(position, feet, enemy.Target) != Vector2.zero)
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.Target, true, false, canAvoid: canAvoid));
            else if (TryFindApproach(position, feet, enemy.Target, out var approach))
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.Target, true, true,
                    canAvoid: canAvoid, approachPosition: approach));
        }
        _nearbyEnemies.Clear();
        return _candidates;
    }

    private void CollectNearbyEnemies(Vector2 position)
    {
        float detectionDistance = DefaultGunDistance;
        if (_farWeapon == WeaponType.Sniper && _selection.IsWeaponAvailable(WeaponType.Sniper) &&
            _attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var sniperStats))
            detectionDistance = Mathf.Max(detectionDistance, sniperStats.Range);

        foreach (var enemy in UnityEngine.Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
        {
            if (enemy == null) continue;
            Transform target = enemy.transform;
            Vector2 point = target.position;
            float distanceSquared = (point - position).sqrMagnitude;
            if (!AllyPlayerMath.IsFinite(point) || distanceSquared > detectionDistance * detectionDistance) continue;
            _nearbyEnemies.Add((target, point, distanceSquared, _nearbyEnemies.Count));
        }

        // 같은 거리에서는 기존 수집 순서로 동점을 처리합니다.
        _nearbyEnemies.Sort(static (a, b) =>
        {
            int distance = a.DistanceSquared.CompareTo(b.DistanceSquared);
            return distance != 0 ? distance : a.Order.CompareTo(b.Order);
        });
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
