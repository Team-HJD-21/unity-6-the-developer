using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using Progress = AllyPlayerActionIntent.Progress;

/// <summary>선택된 적을 상대로 회피·재장전·공격 입력을 결정합니다.</summary>
internal sealed partial class AllyPlayerCombat
{
    internal enum Phase { Attack, Avoid, Reloading }

    // Player 참조
    private readonly GameObject _owner;
    private readonly AllyPlayerNavigation _navigation;
    private readonly AllyPlayerShotPlanner _shots;
    private readonly PlayerWeaponSelection _selection;
    private readonly PlayerWeaponAmmo _ammo;
    private readonly PlayerAttack _attack;
    private readonly PlayerInputHandler _input;
    private readonly PlayerDirectionalColliders _colliders;
    private readonly PlayerDash _dash;
    private readonly PlayerMovement _movement;
    private readonly IMatchTime _fieldTime;
    private readonly IRandomSource _random;

    private Transform _target;
    private bool _reloadRequested;
    private double _lastCryoShotAt = double.NegativeInfinity;
    internal Phase CurrentPhase { get; private set; }
    internal bool UseDefaultGunLead { get; set; }

    /// <summary>테스트 씬의 무기 고정과 이동 제한을 반영하고 교전 후보를 다시 평가합니다.</summary>
    internal void SetDebugOverrides(WeaponType? weapon, bool movementLocked)
    {
        if (_debugWeapon == weapon && _debugMovementLocked == movementLocked) return;
        _debugWeapon = weapon;
        _debugMovementLocked = movementLocked;
        ResetWeapon();
        _refreshCandidatesAt = double.NegativeInfinity;
    }

    /// <summary>Stage 교전에 필요한 Player 컴포넌트와 참조를 연결합니다.</summary>
    internal AllyPlayerCombat(GameObject owner, AllyPlayerNavigation navigation, AllyPlayerShotPlanner shots,
        IMatchTime fieldTime, IRandomSource random, WeaponBands weaponBands)
        : this(weaponBands)
    {
        _owner = owner;
        _navigation = navigation;
        _shots = shots;
        _fieldTime = fieldTime;
        _random = random;
        _selection = owner.GetComponent<PlayerWeaponSelection>();
        _ammo = owner.GetComponent<PlayerWeaponAmmo>();
        _attack = owner.GetComponent<PlayerAttack>();
        _input = owner.GetComponent<PlayerInputHandler>();
        _colliders = owner.GetComponent<PlayerDirectionalColliders>();
        _dash = owner.GetComponent<PlayerDash>();
        _movement = owner.GetComponent<PlayerMovement>();
        if (_attack != null) _attack.ShotFired += OnShotFired;
    }

    internal void Unbind()
    {
        if (_attack != null) _attack.ShotFired -= OnShotFired;
    }

    private void OnShotFired(WeaponType weapon)
    {
        if (weapon == WeaponType.CryoBlaster && _target != null)
            _lastCryoShotAt = FieldSimulationTime.Seconds(_attack);
    }

    /// <summary>현재 목표와 무기 상태를 읽어 교전 의도를 계산합니다.</summary>
    internal AllyPlayerActionIntent Tick(in AllyPlayerDecision.Result decision, Vector2 position, Vector2 feet, double now)
    {
        if (!IsTargetValid(decision.Target) || _shots == null || _selection == null || _attack == null)
            return AllyPlayerActionIntent.Stop(Progress.Failed);
        if (decision.NeedsApproach || decision.Action != AllyPlayerDecision.State.Combat ||
            !decision.Target.gameObject.activeInHierarchy ||
            !AllyPlayerMath.IsFinite(position) || !AllyPlayerMath.IsFinite(decision.Target.position) ||
            !double.IsFinite(now))
        {
            Cancel();
            _refreshCandidatesAt = now;
            return AllyPlayerActionIntent.Stop(Progress.Failed);
        }

        Vector2 target = decision.Target.position;
        ObserveWeapons(position, decision.Target, true);
        SetTarget(decision.Target);

        // 대시 중에는 조준을 유지하고 새 공격이나 이동 입력을 보내지 않습니다.
        if (_dash != null && _dash.IsDashing)
        {
            _lastCryoShotAt = double.NegativeInfinity;
            CurrentPhase = Phase.Avoid;
            return new(Progress.Running, aimPoint: target);
        }
        float distance = Vector2.Distance(position, target);
        if (decision.IsAtRisk && distance <= AvoidDistance && now >= _nextDashAt &&
            TryGetDashDestination(position, feet, target, out var dashDestination) &&
            AllyPlayerMath.IsFinite(dashDestination) &&
            (dashDestination - position).sqrMagnitude > 0f)
        {
            _lastCryoShotAt = double.NegativeInfinity;
            CurrentPhase = Phase.Avoid;
            _nextDashAt = now + DashInterval;
            return new(Progress.Running, aimPoint: target, dashDestination: dashDestination);
        }

        return TickAttack(position, feet, target, distance, now, movingAttack: false);
    }

    private void SetTarget(Transform target)
    {
        if (ReferenceEquals(_target, target)) return;
        ResetWeapon();
        _lastCryoShotAt = double.NegativeInfinity;
        _target = target;
    }

    /// <summary>공격 핑의 이동과 근접 대응에 사용할 조준·무기 전환·공격 입력만 요청합니다.</summary>
    internal AllyPlayerActionIntent TickMovingAttack(Transform enemy, Vector2 position, double now)
    {
        if (_shots == null || _selection == null || _attack == null || !IsTargetValid(enemy) ||
            !AllyPlayerMath.IsFinite(enemy.position))
        {
            SetTarget(null);
            if (enemy == null && _emptyGunInRange is WeaponType emptyGun && _selection != null &&
                _selection.CurrentWeapon != emptyGun && _ammo != null && !_ammo.IsReloading)
                return new(Progress.Running, weapon: emptyGun);
            return AllyPlayerActionIntent.Stop(Progress.Blocked);
        }

        SetTarget(enemy);
        Vector2 target = enemy.position;
        ObserveWeapons(position, enemy, true);
        return TickAttack(position, default, target, Vector2.Distance(position, target), now, movingAttack: true);
    }

    private AllyPlayerActionIntent TickAttack(Vector2 position, Vector2 feet, Vector2 target, float distance,
        double now, bool movingAttack)
    {
        // 예약 타격과 휘두르기 연출이 끝날 때까지 스패너를 유지합니다.
        if (_selection.CurrentWeapon == WeaponType.Spanner &&
            _selection.Spanner != null && _selection.Spanner.TryGetSwingDirection(out _))
        {
            CurrentPhase = Phase.Attack;
            return new(Progress.Running, aimPoint: target);
        }

        // 분사 중에는 무기를 유지하고, 일시적으로 사선이 막히면 발사 두 틱만큼 조준을 유지합니다.
        if (_selection.CurrentWeapon == WeaponType.CryoBlaster && now >= _lastCryoShotAt &&
            _attack.TryGetWeaponStats(WeaponType.CryoBlaster, 0, out var cryoStats) &&
            now - _lastCryoShotAt <= cryoStats.Interval * 2f)
        {
            foreach (var weapon in _observedWeapons)
                if (weapon.Weapon == WeaponType.CryoBlaster && weapon.Available &&
                    weapon.HasAmmo && !weapon.Reloading && distance <= weapon.Range)
                {
                    CurrentPhase = Phase.Attack;
                    Vector2 move = weapon.CanFire && !movingAttack ? GetOrbit(position, feet, target, now) : Vector2.zero;
                    return new(Progress.Running, move, aimPoint: target, attack: weapon.CanFire);
                }
        }
        _lastCryoShotAt = double.NegativeInfinity;

        // 근접 접근이 필요하면 스패너 장착을 확인한 뒤 이동합니다.
        Vector2 seek = movingAttack ? Vector2.zero : GetMeleeSeek(position, feet, _target);
        if (seek != Vector2.zero)
        {
            CurrentPhase = Phase.Attack;
            if (_chosenWeapon != WeaponType.Spanner)
            {
                _chosenWeapon = WeaponType.Spanner;
                _lastWeaponAt = now;
                _reloadRequested = false;
            }
            if (_selection.CurrentWeapon != WeaponType.Spanner)
                return new(Progress.Running, aimPoint: target, weapon: WeaponType.Spanner);
            return new(Progress.Running, seek, aimPoint: target);
        }

        var intent = ResolveAttackIntent(_observedWeapons, _selection.CurrentWeapon, distance, target, now, movingAttack);
        if (!movingAttack && (intent.Status == Progress.Blocked || intent.Status == Progress.Failed))
            _refreshCandidatesAt = now;
        if (!intent.Attack || _selection.CurrentWeapon == WeaponType.Spanner) return intent;

        Vector2 aimPoint = target;
        if (UseDefaultGunLead && _selection.CurrentWeapon == WeaponType.DefaultGun &&
            TryGetDefaultGunLeadPoint(_target, out var leadPoint))
            aimPoint = leadPoint;

        Vector2 orbit = movingAttack ? Vector2.zero : GetOrbit(position, feet, target, now);
        return new(intent.Status, orbit, aimPoint: aimPoint, attack: true);
    }

    /// <summary>회피가 끝났거나 필요 없을 때 무기 교체, 재장전 또는 공격을 요청합니다.</summary>
    private AllyPlayerActionIntent ResolveAttackIntent(IReadOnlyList<WeaponObservation> weapons,
        WeaponType currentWeapon, float distance, Vector2 aim, double now, bool movingAttack)
    {
        if (!TryChooseWeapon(weapons, distance, now, out var weapon, movingAttack))
            return AllyPlayerActionIntent.Stop(Progress.Blocked);

        if (_chosenWeapon != weapon.Weapon)
        {
            _chosenWeapon = weapon.Weapon;
            _lastWeaponAt = now;
            _reloadRequested = false;
        }

        CurrentPhase = Phase.Attack;
        if (currentWeapon != weapon.Weapon)
            return new(Progress.Running, aimPoint: aim, weapon: weapon.Weapon);

        if (weapon.Reloading || !weapon.HasAmmo)
        {
            CurrentPhase = Phase.Reloading;
            // 재장전이 실제로 시작되기 전까지 같은 요청을 반복하지 않습니다.
            bool request = !weapon.Reloading && weapon.CanReload && !_reloadRequested;
            if (weapon.Reloading) _reloadRequested = false;
            else if (request) _reloadRequested = true;
            return new(weapon.Reloading || weapon.CanReload ? Progress.Running : Progress.Blocked,
                aimPoint: aim, reload: request);
        }

        _reloadRequested = false;
        // CanFire=false면 사격 위치를 재계산하도록 호출 측에 알립니다.
        return new(weapon.CanFire ? Progress.Running : Progress.Blocked, aimPoint: aim, attack: weapon.CanFire);
    }

    /// <summary>교전을 중단하고 다음 판단에서 적 후보를 다시 수집하도록 합니다.</summary>
    internal void Cancel()
    {
        if (_dash != null && _dash.IsDashing) _movement?.StopImmediately();
        _target = null;
        _lastCryoShotAt = double.NegativeInfinity;
        ResetWeapon();
        _refreshCandidatesAt = double.NegativeInfinity;
    }

    /// <summary>무기 선택과 재장전·이동 사격 상태를 초기화합니다.</summary>
    private void ResetWeapon()
    {
        _chosenWeapon = null;
        _reloadRequested = false;
        CurrentPhase = Phase.Attack;
        _orbitUntil = _nextOrbitAt = 0d;
    }
}
