using System;
using UnityEngine;

// 교전 위치, 대시 목적지와 Seek·Orbit 이동 방향을 계산합니다.
internal sealed partial class AllyPlayerCombat
{
    private const float AvoidDistance = 6f;
    private const double DashInterval = 1.2d;
    private static readonly Vector2[] ApproachDirections =
        { Vector2.up, Vector2.right, Vector2.down, Vector2.left,
          new(.7071f, .7071f), new(.7071f, -.7071f), new(-.7071f, -.7071f), new(-.7071f, .7071f) };
    private static readonly float[] ApproachFractions = { .75f, .45f };
    private double _nextDashAt;
    private double _orbitUntil, _nextOrbitAt;
    private int _orbitSide = 1;
    private bool _debugMovementLocked;

    /// <summary>목표를 공격할 수 있고 실제로 도달 가능한 위치를 찾습니다.</summary>
    private bool TryFindApproach(Vector2 position, Vector2 feet, Transform enemy, out Vector2 approach)
    {
        approach = default;
        if (_debugMovementLocked) return false;
        Vector2 target = enemy.position;
        float maxRange = 0f;
        foreach (var weapon in _observedWeapons)
            if (weapon.Available) maxRange = Mathf.Max(maxRange, weapon.Range);
        if (maxRange <= 0f) return false;

        // 이미 사거리 안이면 먼저 현재 위치의 양옆에서 사선을 확보합니다.
        Vector2 away = (position - target).normalized;
        if (away != Vector2.zero && Vector2.Distance(position, target) <= maxRange)
        {
            Vector2 side = Vector2.Perpendicular(away) * 3.2f;
            if (TryApproachPoint(position + side, out approach) ||
                TryApproachPoint(position - side, out approach)) return true;
        }

        // 현재 방향을 유지하면서 사거리 안으로 접근합니다.
        if (away != Vector2.zero)
            foreach (float fraction in ApproachFractions)
                if (TryApproachPoint(target + away * maxRange * fraction, out approach)) return true;

        // 위 경로로 접근할 수 없으면 적 주변의 후보 중 가장 가까운 지점을 선택합니다.
        float nearestDistanceSquared = float.PositiveInfinity;
        foreach (float fraction in ApproachFractions)
            foreach (var direction in ApproachDirections)
            {
                if (!TryApproachPoint(target + direction * maxRange * fraction, out var reachable)) continue;
                float distanceSquared = (reachable - position).sqrMagnitude;
                if (distanceSquared >= nearestDistanceSquared) continue;
                nearestDistanceSquared = distanceSquared;
                approach = reachable;
            }
        return float.IsFinite(nearestDistanceSquared);

        // 후보 위치에 도달할 수 있고 그곳에서 사격할 수 있는지 확인합니다.
        bool TryApproachPoint(Vector2 requested, out Vector2 reachable)
        {
            if (!_navigation.TryGetReachableDestination(position, feet, requested, out reachable)) return false;
            foreach (var weapon in _observedWeapons)
                if (weapon.Available && CanAttackFrom(weapon.Weapon, weapon.Range, reachable, enemy, target)) return true;
            return false;
        }
    }

    /// <summary>적 반대편이나 양옆에서 안전한 대시 목적지를 찾습니다.</summary>
    private bool TryGetDashDestination(Vector2 position, Vector2 feet, Vector2 target, out Vector2 destination)
    {
        destination = default;
        if (_debugMovementLocked || _dash == null || !_dash.TryGetTravelDistance(out float distance)) return false;
        Vector2 away = (position - target).normalized;
        if (away == Vector2.zero) return false;
        destination = position + away * distance;
        if (_navigation.CanStepDirectly(position, feet, destination)) return true;
        Vector2 side = Vector2.Perpendicular(away) * distance;
        destination = position + side;
        if (_navigation.CanStepDirectly(position, feet, destination)) return true;
        destination = position - side;
        return _navigation.CanStepDirectly(position, feet, destination);
    }

    /// <summary>스패너 타격이 닿기 직전에는 적 방향으로 짧게 접근합니다.</summary>
    private Vector2 GetMeleeSeek(Vector2 position, Vector2 feet, Transform enemy)
    {
        if (_debugMovementLocked || _movement == null || !_movement.CanMove ||
            !IsDebugWeaponAllowed(WeaponType.Spanner) ||
            (!_debugWeapon.HasValue && !HasSpanner) ||
            !_selection.IsWeaponAvailable(WeaponType.Spanner))
            return Vector2.zero;

        Vector2 toward = (Vector2)enemy.position - position;
        float distance = toward.magnitude;
        if (distance <= .01f || distance > SpannerDistance || CanHitWithSpanner(position, enemy))
            return Vector2.zero;

        Vector2 direction = toward / distance;
        const float previewSeconds = .08f;
        float maxTravel = _movement.MoveSpeed * previewSeconds;
        float travel = Mathf.Min(distance * .5f, Mathf.Min(.25f, maxTravel * .35f));
        return travel > 0f && _navigation.CanStepDirectly(position, feet, position + direction * travel)
            ? direction * (travel / maxTravel) : Vector2.zero;
    }

    /// <summary>적 위치를 매번 기준으로 삼아 사선을 유지하는 짧은 원호 이동을 계산합니다.</summary>
    private Vector2 GetOrbit(Vector2 position, Vector2 feet, Vector2 target, double now)
    {
        if (_debugMovementLocked || _movement == null || !_movement.CanMove) return Vector2.zero;
        Vector2 radial = position - target;
        float radius = radial.magnitude;
        float speed = _movement.MoveSpeed;
        if (radius <= .01f || speed <= 0f) return Vector2.zero;

        bool isDefaultGun = _selection.CurrentWeapon == WeaponType.DefaultGun;

        if (now >= _orbitUntil)
        {
            if (now < _nextOrbitAt) return Vector2.zero;
            if (_random?.IsAvailable == true) _orbitSide = _random.NextInt(0, 2) == 0 ? -1 : 1;
            else _orbitSide = -_orbitSide;
            double orbitDuration = isDefaultGun
                ? Mathf.Lerp(.6f, .3f, Mathf.InverseLerp(0f, DefaultGunDistance, radius))
                : .36d;
            _orbitUntil = now + orbitDuration;
            _nextOrbitAt = _orbitUntil + .35d;
        }

        // 적에서 Ally까지의 반경을 회전해 같은 거리의 다음 위치를 구합니다.
        const float previewSeconds = .12f;
        float angleMultiplier = isDefaultGun ? 1.5f : 1f;
        float angle = Mathf.Min(20f, speed * .3f * previewSeconds / radius * Mathf.Rad2Deg) * angleMultiplier;
        foreach (var weapon in _observedWeapons)
        {
            if (weapon.Weapon != _selection.CurrentWeapon) continue;
            // 진행하던 방향이 막히면 반대쪽의 사선과 이동 경로를 확인합니다.
            if (TryOrbitSide(_orbitSide, weapon.Range, out var move)) return move;
            if (!TryOrbitSide(-_orbitSide, weapon.Range, out move)) break;
            _orbitSide = -_orbitSide;
            return move;
        }
        return Vector2.zero;

        bool TryOrbitSide(int side, float range, out Vector2 move)
        {
            Vector2 end = target + (Vector2)(Quaternion.Euler(0f, 0f, angle * side) * radial);
            move = (end - position) / (speed * previewSeconds);
            return CanShootFrom(_selection.CurrentWeapon, range, end, target) &&
                _navigation.CanStepDirectly(position, feet, end);
        }
    }
}
