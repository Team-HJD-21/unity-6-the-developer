using System.Collections.Generic;
using UnityEngine;

// 공격 핑의 경로는 MoveToTarget이 관리합니다. 여기서는 추격 경로를 만들지 않고 사격 대상만 고릅니다.
internal sealed partial class AllyPlayerCombat
{
    private readonly List<(Transform Target, float DistanceSquared, int Order)> _movingTargets = new();
    private readonly List<(WeaponType Type, float Range, bool Loaded)> _movingWeapons = new(4);
    private double _refreshMovingTargetsAt = double.NegativeInfinity;
    private WeaponType? _emptyGunInRange;

    internal IReadOnlyList<AllyPlayerDecision.Candidate> ObserveMovingTargets(double now)
    {
        // 일반 교전으로 돌아가는 첫 판단에서는 이전 위치의 후보를 재사용하지 않습니다.
        _refreshCandidatesAt = double.NegativeInfinity;
        _candidates.Clear();
        _emptyGunInRange = null;
        if (_shots == null || _selection == null || _attack == null) return _candidates;

        Vector2 position = _owner.transform.position;
        RefreshMovingTargets(position, now);
        if (_movingTargets.Count == 0) return _candidates;
        ReadMovingWeapons();
        foreach (var enemy in _movingTargets)
        {
            if (!IsTargetValid(enemy.Target) || !CanFireWhileMoving(position, enemy.Target)) continue;
            _candidates.Add(new(AllyPlayerDecision.State.Combat, enemy.Target, true, false, canAttackNow: true));
            _emptyGunInRange = null;
            break;
        }
        return _candidates;
    }

    // 목록을 다시 수집하기 전에도 거리·사선·탄약은 계속 변합니다.
    private void RefreshMovingTargets(Vector2 position, double now)
    {
        if (now >= _refreshMovingTargetsAt || now < _refreshMovingTargetsAt - CandidateRefreshSeconds)
        {
            _refreshMovingTargetsAt = now + CandidateRefreshSeconds;
            _movingTargets.Clear();
            float distance = DefaultGunDistance;
            if (_farWeapon == WeaponType.Sniper && _selection.IsWeaponAvailable(WeaponType.Sniper) &&
                _attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var stats))
                distance = Mathf.Max(distance, stats.Range);
            foreach (var enemy in Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
            {
                if (enemy == null) continue;
                Vector2 point = enemy.transform.position;
                float squared = (point - position).sqrMagnitude;
                if (AllyPlayerMath.IsFinite(point) && squared <= distance * distance && IsTargetValid(enemy.transform))
                    _movingTargets.Add((enemy.transform, squared, _movingTargets.Count));
            }
        }
        else
        {
            for (int i = _movingTargets.Count - 1; i >= 0; i--)
            {
                var item = _movingTargets[i];
                if (item.Target == null || !AllyPlayerMath.IsFinite(item.Target.position))
                {
                    _movingTargets.RemoveAt(i);
                    continue;
                }
                _movingTargets[i] = (item.Target, ((Vector2)item.Target.position - position).sqrMagnitude, item.Order);
            }
        }
        _movingTargets.Sort(static (a, b) =>
        {
            int distance = a.DistanceSquared.CompareTo(b.DistanceSquared);
            return distance != 0 ? distance : a.Order.CompareTo(b.Order);
        });
    }

    private void ReadMovingWeapons()
    {
        _movingWeapons.Clear();
        foreach (var weapon in CombatWeapons)
        {
            if (!TryGetCombatStats(weapon, out var stats)) continue;
            float range = Mathf.Min(GetWeaponDistance(weapon), Mathf.Max(.1f, stats.Range - .35f));
            bool usesAmmo = weapon != WeaponType.Spanner && _ammo != null;
            if (usesAmmo && _ammo.IsReloading && _selection.CurrentWeapon == weapon) continue;
            bool loaded = !usesAmmo || _ammo.GetRounds(weapon) > 0;
            if (loaded || (_ammo.GetCapacity(weapon) > 0 && _ammo.GetReloadDuration(weapon) > 0f))
                _movingWeapons.Add((weapon, range, loaded));
        }
    }

    private bool CanFireWhileMoving(Vector2 position, Transform enemy)
    {
        Vector2 target = enemy.position;
        bool muzzleBlocked = PlayerArmoryState.IsGun(_selection.CurrentWeapon) &&
            _input.HasAimTarget && Vector2.Distance(_input.MouseWorldPosition, target) <= .5f &&
            !_shots.CanAimFromMuzzle(_selection.CurrentWeapon, target);
        foreach (var weapon in _movingWeapons)
        {
            if (muzzleBlocked && weapon.Type != WeaponType.Spanner) continue;
            float range = enemy == _target ? weapon.Range : Mathf.Max(.1f, weapon.Range - EngagementEntryMargin);
            if (!CanAttackFrom(weapon.Type, range, position, enemy, target)) continue;
            if (weapon.Loaded) return true;
            // 사격할 수 있는 적이 끝까지 없을 때만 가장 가까운 적에게 쓸 빈 총을 재장전합니다.
            _emptyGunInRange ??= weapon.Type;
        }
        return false;
    }

    private void ClearMovingTargets()
    {
        _movingTargets.Clear();
        _refreshMovingTargetsAt = double.NegativeInfinity;
        _emptyGunInRange = null;
    }
}
