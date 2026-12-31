using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>아군이 장애물에 낭비하지 않도록 후보 위치와 실제 발사 시점의 사선을 검사합니다.</summary>
internal sealed class AllyPlayerShotPlanner
{
    private const float ShotRadius = .12f;
    private readonly PlayerAttack _attack;
    private readonly PlayerWeaponSelection _weapons;
    private readonly PlayerInputHandler _input;
    private readonly List<RaycastHit2D> _hits = new(8);
    private GameObject _bulletPrefab;
    private ContactFilter2D _flightFilter;

    internal AllyPlayerShotPlanner(PlayerAttack attack, PlayerWeaponSelection weapons, PlayerInputHandler input)
    {
        _attack = attack;
        _weapons = weapons;
        _input = input;
    }

    internal bool CanFireDefaultGun() =>
        _weapons.CurrentWeapon == WeaponType.DefaultGun &&
        _attack.TryGetPrimaryShot(out var muzzle, out var direction) &&
        IsShotClear(WeaponType.DefaultGun, muzzle.position, direction);

    // 이동 후보에서는 현재 총구 자세에 의존하지 않고 그 지점에서 표적까지 검사합니다.
    internal bool HasClearShotPath(Vector2 origin, Vector2 target) =>
        HasClearShotPath(WeaponType.DefaultGun, origin, target);

    internal bool HasClearShotPath(WeaponType weapon, Vector2 origin, Vector2 target)
    {
        Vector2 offset = target - origin;
        if (!PlayerAimUtility.IsValidDirection(offset) || !TryCacheFlightFilter(weapon)) return false;
        float distance = offset.magnitude;
        return IsFlightClear(origin, offset / distance, distance);
    }

    internal bool AllowsPrimaryShot(WeaponType weapon, Vector2 muzzle, Vector2 direction) =>
        !PlayerArmoryState.IsGun(weapon) || IsShotClear(weapon, muzzle, direction);

    internal bool CanAimFromMuzzle(WeaponType weapon, Vector2 target)
    {
        if (_weapons.CurrentWeapon != weapon || !_attack.TryGetPrimaryShot(out var muzzle, out _) ||
            !TryCacheFlightFilter(weapon) || IsMuzzleBlocked(muzzle.position)) return false;
        return HasClearShotPath(weapon, muzzle.position, target);
    }

    private bool IsShotClear(WeaponType weapon, Vector2 muzzle, Vector2 direction)
    {
        if (!_input.HasAimTarget || !TryCacheFlightFilter(weapon)) return false;
        float shotDistance = Vector2.Dot(_input.MouseWorldPosition - muzzle, direction);
        if (shotDistance <= .001f || IsMuzzleBlocked(muzzle)) return false;

        return IsFlightClear(muzzle, direction, shotDistance);
    }

    private bool IsMuzzleBlocked(Vector2 muzzle) =>
        PlayerBulletFlightFilter.RaycastToMuzzle(_input.transform, muzzle, _flightFilter, _hits) > 0 &&
        HasWorldObstacle();

    private bool TryCacheFlightFilter(WeaponType weapon)
    {
        GameObject prefab = _weapons.ResolveBulletPrefab(weapon);
        if (prefab == null) return false;
        if (prefab == _bulletPrefab) return true;
        if (!prefab.TryGetComponent(out PlayerBullet _) || !prefab.TryGetComponent(out Rigidbody2D body)) return false;
        _flightFilter = PlayerBulletFlightFilter.ReadPrefab(body);
        _bulletPrefab = prefab;
        return true;
    }

    private bool IsFlightClear(Vector2 origin, Vector2 direction, float distance)
    {
        // 탄환의 폭과 모서리 여유를 포함해 벽을 스치는 조준도 피합니다.
        _input.gameObject.scene.GetPhysicsScene2D().CircleCast(origin, ShotRadius, direction, distance, _flightFilter, _hits);
        return !HasWorldObstacle();
    }

    private bool HasWorldObstacle()
    {
        foreach (var hit in _hits)
            if (PlayerBullet.IsWorldObstacle(hit.collider, _input.gameObject)) return true;
        return false;
    }
}
