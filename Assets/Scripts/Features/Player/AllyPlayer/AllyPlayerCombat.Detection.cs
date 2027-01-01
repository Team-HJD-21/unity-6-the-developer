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
    private readonly List<(float DistanceSquared, Transform Target)> _pingEnemies = new();
    private bool _observingAttackPing;
    private WeaponType? _emptyGunInRange;
    private double _refreshCandidatesAt = double.NegativeInfinity;

    /// <summary>같은 필드의 교전 가능한 적과 필요한 접근 위치를 Decision에 공급합니다.</summary>
    internal IReadOnlyList<AllyPlayerDecision.Candidate> ObserveCandidates(double now, bool attackPing = false)
    {
        if (_shots == null || _selection == null || _attack == null) return _candidates;
        // 공격 핑이 시작되거나 끝나면 탐지 목록을 현재 위치에서 다시 구성합니다.
        if (_observingAttackPing == attackPing && now < _refreshCandidatesAt &&
            now >= _refreshCandidatesAt - CandidateRefreshSeconds)
        {
            if (attackPing)
            {
                Vector2 current = _owner.transform.position;
                UpdatePingDistances(current);
                return ObserveMovingTarget(current);
            }
            _candidates.RemoveAll(candidate => !IsTargetValid(candidate.Target));
            return _candidates;
        }

        _refreshCandidatesAt = now + CandidateRefreshSeconds;
        _observingAttackPing = attackPing;
        _pingEnemies.Clear();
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
            float distanceSquared = (target - position).sqrMagnitude;
            if (!AllyPlayerMath.IsFinite(target) || distanceSquared > detectionDistance * detectionDistance) continue;

            if (attackPing)
            {
                _pingEnemies.Add((distanceSquared, enemy.transform));
                continue;
            }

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
        return attackPing ? ObserveMovingTarget(position) : _candidates;
    }

    // 탐지 목록만 재사용합니다. 이동 중 바뀌는 거리·사선·탄약은 현재 위치에서 가까운 적부터 확인합니다.
    private IReadOnlyList<AllyPlayerDecision.Candidate> ObserveMovingTarget(Vector2 position)
    {
        _candidates.Clear();
        _emptyGunInRange = null;
        _pingEnemies.Sort(static (a, b) => a.DistanceSquared.CompareTo(b.DistanceSquared));
        foreach (var enemy in _pingEnemies)
        {
            if (!IsTargetValid(enemy.Target)) continue;
            var (canEngage, canFire) = ObserveWeapons(position, enemy.Target, enemy.Target == _target);
            if (canFire)
            {
                _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.Target, true, false, canAttackNow: true));
                _emptyGunInRange = null;
                break;
            }
            // 발사 가능한 적이 끝까지 없으면 사거리 안의 빈 총으로 전환해 자동 재장전을 시작합니다.
            if (!canEngage || _emptyGunInRange.HasValue) continue;
            foreach (var weapon in _observedWeapons)
            {
                if (!weapon.CanEngage || weapon.HasAmmo || !weapon.CanReload) continue;
                _emptyGunInRange = weapon.Weapon;
                break;
            }
        }
        return _candidates;
    }

    private void UpdatePingDistances(Vector2 position)
    {
        for (int i = _pingEnemies.Count - 1; i >= 0; i--)
        {
            var enemy = _pingEnemies[i].Target;
            Vector2 target = enemy != null ? enemy.position : default;
            if (enemy == null || !AllyPlayerMath.IsFinite(target))
            {
                _pingEnemies.RemoveAt(i);
                continue;
            }
            _pingEnemies[i] = ((target - position).sqrMagnitude, enemy);
        }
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
