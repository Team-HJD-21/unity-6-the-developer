using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

// 장착 무기의 사거리·사선·탄약을 관측해 공격 가능 여부를 판단합니다.
internal sealed partial class AllyPlayerCombat
{
    internal readonly struct WeaponObservation
    {
        internal readonly WeaponType Weapon;
        internal readonly bool Available, CanEngage, CanFire;
        internal readonly bool HasAmmo, Reloading, CanReload;
        internal readonly float Range;
        /// <summary>무기의 사거리와 탄약·사격 가능 상태를 저장합니다.</summary>
        internal WeaponObservation(WeaponType weapon, bool available, bool hasAmmo, bool reloading,
            bool canReload, bool canFire, bool canEngage, float range)
        {
            (Weapon, Range) = (weapon, range);
            (Available, CanEngage, CanFire) = (available, canEngage, canFire);
            (HasAmmo, Reloading, CanReload) = (hasAmmo, reloading, canReload);
        }
    }

    private const float EngagementEntryMargin = 1f;
    private static readonly WeaponType[] CombatWeapons =
        { WeaponType.DefaultGun, WeaponType.CryoBlaster, WeaponType.Sniper, WeaponType.Spanner };
    private readonly WeaponObservation[] _observedWeapons = new WeaponObservation[CombatWeapons.Length];
    private readonly List<Collider2D> _meleeCandidates = new();

    /// <summary>무기 상태를 갱신합니다. 전투 실행 시에는 선택한 적에 대한 무기별 판정도 저장합니다.</summary>
    private void ObserveWeapons(Vector2 position, Transform enemy = null)
    {
        bool hasTarget = enemy != null;
        Vector2 target = hasTarget ? (Vector2)enemy.position : default;
        bool muzzleBlocked = hasTarget && IsMuzzleBlocked(target);
        for (int i = 0; i < CombatWeapons.Length; i++)
        {
            var weapon = CombatWeapons[i];
            PlayerWeaponStats stats = default;
            bool available = IsDebugWeaponAllowed(weapon) && _selection.IsWeaponAvailable(weapon) &&
                _attack.TryGetWeaponStats(weapon, 0, out stats) && stats.Range > .1f;

            // 실제 무기 사거리의 끝에 걸쳐 서지 않도록 총구·이동 여유를 둡니다.
            float range = available ? Mathf.Min(GetWeaponDistance(weapon), Mathf.Max(.1f, stats.Range - .35f)) : 0f;
            bool isMelee = weapon == WeaponType.Spanner;
            bool canEngage = hasTarget && available && (isMelee || !muzzleBlocked) &&
                CanAttackFrom(weapon, range, position, enemy, target);
            bool usesAmmo = !isMelee && _ammo != null;
            int rounds = usesAmmo ? _ammo.GetRounds(weapon) : 0;
            bool hasAmmo = !usesAmmo || rounds > 0;
            bool reloading = usesAmmo && _ammo.IsReloading && _selection.CurrentWeapon == weapon;
            bool canReload = usesAmmo && rounds < _ammo.GetCapacity(weapon) &&
                _ammo.GetReloadDuration(weapon) > 0f;
            // 교전 위치가 유효해도 탄약이 없거나 재장전 중이면 사격할 수 없습니다.
            bool canFire = canEngage && hasAmmo && !reloading;
            _observedWeapons[i] = new(weapon, available, hasAmmo, reloading, canReload, canFire, canEngage, range);
        }
    }

    /// <summary>후보 판단에는 교전 가능 여부와 즉시 공격 가능한 무기가 하나라도 있는지만 필요합니다.</summary>
    private (bool CanEngage, bool CanFire) CheckCandidateWeapons(Vector2 position, Transform enemy, Vector2 target)
    {
        bool holdingTarget = enemy == _target;
        bool muzzleBlocked = IsMuzzleBlocked(target);
        bool canEngage = false;
        foreach (var weapon in _observedWeapons)
        {
            if (!weapon.Available || (muzzleBlocked && weapon.Weapon != WeaponType.Spanner)) continue;
            float range = holdingTarget ? weapon.Range : Mathf.Max(.1f, weapon.Range - EngagementEntryMargin);
            if (!CanAttackFrom(weapon.Weapon, range, position, enemy, target)) continue;
            if (weapon.HasAmmo && !weapon.Reloading) return (true, true);
            canEngage = true;
        }
        return (canEngage, false);
    }

    // 접근 중에도 이미 향한 목표의 실제 총구가 가려져 있으면 계속 접근합니다.
    private bool IsMuzzleBlocked(Vector2 target) =>
        PlayerArmoryState.IsGun(_selection.CurrentWeapon) &&
        _input.HasAimTarget && Vector2.Distance(_input.MouseWorldPosition, target) <= .5f &&
        !_shots.CanAimFromMuzzle(_selection.CurrentWeapon, target);

    /// <summary>무기에 맞는 근접 타격 또는 총기 사선 검사를 수행합니다.</summary>
    private bool CanAttackFrom(WeaponType weapon, float range, Vector2 position, Transform enemy, Vector2 target) =>
        weapon == WeaponType.Spanner ? CanHitWithSpanner(position, enemy) : CanShootFrom(weapon, range, position, target);

    /// <summary>지정한 위치에서 목표가 사거리 안에 있고 사선이 확보되는지 확인합니다.</summary>
    private bool CanShootFrom(WeaponType weapon, float range, Vector2 position, Vector2 target) =>
        range > 0f && (target - position).sqrMagnitude <= range * range &&
        _shots.HasClearShotPath(weapon, position, target);

    /// <summary>적이 현재 속도를 유지할 때 기본총 탄환과 처음 만나는 지점을 구합니다.</summary>
    private bool TryGetDefaultGunLeadPoint(Transform enemy, out Vector2 leadPoint)
    {
        leadPoint = default;
        Vector2 velocity;
        if (enemy.TryGetComponent<NavMeshAgent>(out var agent) && agent.isActiveAndEnabled && agent.isOnNavMesh)
            velocity = agent.isStopped ? Vector2.zero : (Vector2)agent.velocity;
        else if (enemy.TryGetComponent<Rigidbody2D>(out var body) && body.simulated)
            velocity = body.linearVelocity;
        else
            return false;

        if (velocity.sqrMagnitude < .0001f || !_attack.TryGetWeaponStats(WeaponType.DefaultGun, 0, out var stats) ||
            stats.ProjectileSpeed <= 0f || !_attack.TryGetPrimaryShot(out var muzzle, out _)) return false;

        Vector2 origin = muzzle.position;
        Vector2 target = enemy.position;
        Vector2 offset = target - origin;
        float distance = offset.magnitude;
        if (distance <= .001f) return false;

        // 탄속 중 적의 횡이동을 따라가는 성분을 제외하고, 남은 속도로 거리를 좁히는 시간을 계산합니다.
        Vector2 direction = offset / distance;
        float lateralSpeed = Vector2.Dot(velocity, Vector2.Perpendicular(direction));
        float forwardSpeedSquared = stats.ProjectileSpeed * stats.ProjectileSpeed - lateralSpeed * lateralSpeed;
        if (forwardSpeedSquared < 0f) return false;
        float closingSpeed = Mathf.Sqrt(forwardSpeedSquared) - Vector2.Dot(velocity, direction);
        if (closingSpeed <= 0f) return false;

        leadPoint = target + velocity * (distance / closingSpeed);
        return AllyPlayerMath.IsFinite(leadPoint) &&
            CanShootFrom(WeaponType.DefaultGun, stats.Range, origin, leadPoint);
    }

    /// <summary>기존 스패너 타격과 같은 원점, 전방 경계와 EnemyHurtbox를 사용해 적중 가능성을 확인합니다.</summary>
    private bool CanHitWithSpanner(Vector2 position, Transform enemy)
    {
        var spanner = _selection.Spanner;
        if (spanner == null || !spanner.enabled || spanner.Owner == null) return false;
        Vector2 offset = position - (Vector2)spanner.Owner.position;
        var visual = spanner.WeaponVisual;
        Vector2 aimOrigin = visual != null && visual.UsesContinuousAim && visual.isActiveAndEnabled && visual.IsConfigured
            ? visual.ContinuousAimOrigin + offset : position;
        Vector2 direction = (Vector2)enemy.position - aimOrigin;
        if (!PlayerAimUtility.IsValidDirection(direction)) return false;
        direction.Normalize();
        spanner.GetStrikeGeometry(direction, out var origin, out float range, out float minimumForward);
        origin += offset;
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        _meleeCandidates.Clear();
        Physics2D.OverlapCircle(origin, range, filter, _meleeCandidates);
        foreach (var collider in _meleeCandidates)
        {
            if (collider.GetComponentInParent<EnemyHealth>()?.transform != enemy) continue;
            Vector2 point = collider.ClosestPoint(origin + direction * minimumForward);
            if (Vector2.Dot(point - origin, direction) >= minimumForward &&
                PlayerSpannerTargeting.CanReach(spanner.Owner, enemy, point, direction, range, spanner.AttackArc, origin))
                return true;
        }
        return false;
    }
}
