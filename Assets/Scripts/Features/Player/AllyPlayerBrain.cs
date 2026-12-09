using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation.Scene;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>Behavior 그래프가 고른 아군 행동의 타깃 판정과 플레이어 입력을 처리합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler), typeof(PlayerWeaponSelection), typeof(PlayerControlState))]
[RequireComponent(typeof(BehaviorGraphAgent))]
public sealed class AllyPlayerBrain : MonoBehaviour
{
    public enum Goal { Guard, DefendControlUnit, RepairTurret, Patrol, Retreat, HuntEnemy, Retaliate }

    private struct AttackCandidate
    {
        public bool Evaluated;
        public EnemyHealth Enemy;
        public Vector2 FiringPosition;
    }

    private const float DefenseRadius = 12f;
    private const float FireDistance = 6f;
    private const float ArrivalDistance = .18f;
    private const float EngagementDistance = 18f;
    private const float EnemyReactionDelay = .5f;
    private const float ChaseMovementScale = .75f;
    private const float StrafeMovement = .26f;
    private const float RepositionStep = 3.2f;
    private const float PatrolProgressTimeout = 1.35f;
    private static readonly Vector2[] Directions = { Vector2.up, Vector2.right, Vector2.down, Vector2.left };
    private static readonly float[] RepairApproachDistances = { 2.25f, 3.1f, 3.9f };
    private static readonly float[] FiringPositionFractions = { .45f, .8f };
    private static readonly Vector2[] PatrolOffsets =
    {
        Vector2.zero, new(0f, .38f), new(.38f, .38f), new(.38f, 0f), new(.38f, -.38f),
        new(0f, -.38f), new(-.38f, -.38f), new(-.38f, 0f), new(-.38f, .38f)
    };
    private AllyPlayerInputController _inputController;
    private AllyPlayerShotPlanner _shotPlanner;
    private PlayerWeaponSelection _weapons;
    private PlayerMovement _movement;
    private PlayerControlState _controls;
    private PlayerInfo _health;
    private PlayerDirectionalColliders _colliders;
    private Rigidbody2D _body;
    private Tilemap _ground;
    private float _stageFireDistance;
    private ContactFilter2D _patrolFilter;
    private readonly List<RaycastHit2D> _patrolObstacles = new();
    private readonly ContactPoint2D[] _movementContacts = new ContactPoint2D[12];
    private Vector2 _slideDirection;
    private float _slideUntil;
    private ControlUnitHealth _arenaControlUnit;
    private Transform _stageControlUnit;
    private EnemyHealth[] _arenaThreats;
    private FieldTurretBase _turret;
    private Transform _repairPosition;
    private Transform _guardPosition;
    private NavMeshPath _stagePath;
    private IRegionGridSource _regions;
    private RegionGridSnapshot _lastRegionSnapshot;
    private Vector2 _stageRepairPoint;
    private Vector2 _patrolPoint;
    private int _patrolIndex;
    private int _nextRegionPatrolIndex;
    private int _nextPatrolRegionId;
    private int _guardIndex;
    private bool _hasPatrolPoint;
    private bool _patrollingRegion;
    private bool _preferNextPatrolRegion = true;
    private float _nextPatrolSearchAt;
    private float _bestPatrolDistance;
    private float _patrolProgressDeadline;
    private bool _retreating;
    private Vector2 _pathDestination;
    private Vector3[] _pathCorners;
    private int _pathCorner;
    private float _refreshPathAt;
    private float _refreshTargetsAt;
    private int _lastIntentFrame = -1;
    private EnemyHealth[] _stageEnemies;
    private AttackCandidate _retaliationCandidate, _nearCandidate, _distantCandidate;
    private bool _evaluatedRepair;
    private EnemyHealth _stageThreat;
    private EnemyHealth _retaliationTarget;
    private Vector2 _stageFirePosition;
    private bool _stageShotBlocked;
    private double _stageReactAt;
    private IRandomSource _combatRandom;
    private Vector2 _strafeInput;
    private float _strafeSide = 1f;
    private double _strafeUntil;
    private double _nextStrafeAt;

    /// <summary>선택한 행동입니다. 테스트 HUD와 순찰 진행 판단에서 읽습니다.</summary>
    public Goal CurrentGoal { get; private set; }

    // 아군은 생성될 때 자신의 컨트롤러에 조작권을 연결합니다.
    private void Awake()
    {
        var input = GetComponent<PlayerInputHandler>();
        _weapons = GetComponent<PlayerWeaponSelection>();
        var attack = GetComponent<PlayerAttack>();
        if (attack != null) _shotPlanner = new AllyPlayerShotPlanner(attack, _weapons, input);
        _inputController = new AllyPlayerInputController(input, attack, _shotPlanner);
        input.Possess(_inputController);
    }

    // 작은 테스트 씬에서는 미리 배치한 적과 수리·경계 지점을 사용합니다.
    internal void Bind(ControlUnitHealth controlUnit, EnemyHealth[] threats, FieldTurretBase turret,
        Transform repairPosition, Transform guardPosition)
    {
        BindPlayer(guardPosition);
        _arenaControlUnit = controlUnit;
        _arenaThreats = threats;
        _turret = turret;
        _repairPosition = repairPosition;
    }

    private void BindPlayer(Transform guardPosition)
    {
        if (_health != null) _health.DamagedByEnemy -= OnStageDamaged;
        _controls = GetComponent<PlayerControlState>();
        _health = GetComponent<PlayerInfo>();
        _colliders = GetComponent<PlayerDirectionalColliders>();
        _guardPosition = guardPosition;
    }

    internal void BindStage(IRegionGridSource regions, Transform controlUnit, Transform guardPosition, IRandomSource combatRandom)
    {
        BindPlayer(guardPosition);
        _regions = regions;
        _stageControlUnit = controlUnit;
        _combatRandom = combatRandom;
        _stagePath = new NavMeshPath();
        _body = GetComponent<Rigidbody2D>();
        _movement = GetComponent<PlayerMovement>();
        _ground = PlayerTurretPlacementRules.FindGround(gameObject.scene);
        _patrolFilter.SetLayerMask(Physics2D.GetLayerCollisionMask(gameObject.layer));
        var attack = GetComponent<PlayerAttack>();
        _stageFireDistance = attack != null && attack.TryGetWeaponStats(WeaponType.DefaultGun, 0, out var stats)
            ? Mathf.Min(stats.Range, EngagementDistance)
            : FireDistance;
        if (_health != null) _health.DamagedByEnemy += OnStageDamaged;
    }

    // 행동 우선순위는 그래프의 Try In Order에서 왼쪽부터 정합니다.
    internal bool TryBeginDecision()
    {
        if (!isActiveAndEnabled || _controls == null) return false;
        if (!_controls.CanAct || !FieldSimulationTime.CanAdvance(this))
        {
            if (_health != null && _health.IsDestroyed) _retaliationTarget = null;
            ApplyIntent(Vector2.zero, transform.position, false);
            return false;
        }

        if (_stagePath == null) return true;
        RefreshPatrolRegions();
        if (Time.time >= _refreshTargetsAt || (_stageThreat != null && !IsStageThreat(_stageThreat)))
        {
            _refreshTargetsAt = Time.time + .35f;
            _stageEnemies = null;
            _retaliationCandidate = _nearCandidate = _distantCandidate = default;
            _evaluatedRepair = false;
        }
        return true;
    }

    private void RefreshPatrolRegions()
    {
        RegionGridSnapshot regions = _regions?.Snapshot;
        if (ReferenceEquals(regions, _lastRegionSnapshot)) return;
        _lastRegionSnapshot = regions;
        _nextPatrolSearchAt = 0f;
        int nextRegionId = FindNextPatrolRegion(regions);
        if (!_patrollingRegion || nextRegionId != _nextPatrolRegionId) _hasPatrolPoint = false;
        if (nextRegionId == _nextPatrolRegionId) return;

        _nextPatrolRegionId = nextRegionId;
        _nextRegionPatrolIndex = 0;
        _preferNextPatrolRegion = true;
    }

    internal bool TryRetaliate()
    {
        if (_stagePath == null) return false;
        if (!_retaliationCandidate.Evaluated)
        {
            _retaliationCandidate.Evaluated = true;
            if (IsStageThreat(_retaliationTarget) &&
                TryGetStageAttackPosition(_retaliationTarget, out _retaliationCandidate.FiringPosition))
                _retaliationCandidate.Enemy = _retaliationTarget;
        }
        return TryFightStageTarget(_retaliationCandidate, Goal.Retaliate);
    }

    internal bool TryEngageEnemy(bool withinFireRange)
    {
        if (_stagePath != null)
        {
            ref AttackCandidate candidate = ref (withinFireRange ? ref _nearCandidate : ref _distantCandidate);
            if (!candidate.Evaluated)
            {
                // 선택기가 이 분기에 도달한 경우에만 탐색하고, 두 거리 분기가 같은 적 목록을 사용합니다.
                _stageEnemies ??= FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None);
                candidate.Enemy = FindStageThreat(_stageEnemies, withinFireRange, out candidate.FiringPosition);
                candidate.Evaluated = true;
            }
            return TryFightStageTarget(candidate, Goal.HuntEnemy);
        }

        if (!withinFireRange) return false;
        var enemy = FindArenaThreat();
        if (enemy == null) return false;
        CurrentGoal = Goal.DefendControlUnit;
        Vector2 aim = enemy.transform.position;
        Vector2 toEnemy = aim - (Vector2)transform.position;
        bool inRange = toEnemy.sqrMagnitude <= FireDistance * FireDistance;
        bool armed = _weapons.TrySelectWeapon(WeaponType.DefaultGun);
        ApplyIntent(inRange ? Vector2.zero : MoveToward(aim), aim, inRange && armed);
        return true;
    }

    internal bool TryRepairTurret()
    {
        bool inStage = _stagePath != null;
        if (inStage && !_evaluatedRepair)
        {
            RefreshStageRepairTarget();
            _evaluatedRepair = true;
        }
        if (!(inStage ? CanServiceStageTurret(_turret) : _turret != null && _turret.CanRepair)) return false;

        SetStageThreat(null);
        CurrentGoal = Goal.RepairTurret;
        Vector2 repairPoint = inStage ? _stageRepairPoint : _repairPosition.position;
        bool armed = _weapons.TrySelectWeapon(WeaponType.Spanner);
        Vector2 aim = _turret.transform.position;
        bool inReach = inStage ? armed && AllyPlayerRepairPlanner.CanRepairWithNextSwing(_weapons.Spanner, _turret.transform, aim) :
            (repairPoint - (Vector2)transform.position).sqrMagnitude <= ArrivalDistance * ArrivalDistance;
        // 접근 중에는 포탑을 조준하고, 스패너가 닿으면 기본 공격 입력으로 수리합니다.
        ApplyIntent(inReach ? Vector2.zero : MoveToward(repairPoint), aim, inReach && armed);
        return true;
    }

    internal bool PatrolOrGuard()
    {
        SetStageThreat(null);
        if (_stagePath != null)
        {
            PatrolStageArea(_lastRegionSnapshot);
            return true;
        }
        CurrentGoal = Goal.Guard;
        _weapons.TrySelectWeapon(WeaponType.DefaultGun);
        Vector2 guard = _guardPosition.position;
        ApplyIntent(MoveToward(guard), _arenaControlUnit != null ? _arenaControlUnit.transform.position : guard, false);
        return true;
    }

    private EnemyHealth FindArenaThreat()
    {
        if (_arenaControlUnit == null || _arenaControlUnit.IsDestroyed) return null;
        Vector2 defendedPosition = _arenaControlUnit.transform.position;
        float closestDistance = DefenseRadius * DefenseRadius;
        EnemyHealth closest = null;
        foreach (EnemyHealth threat in _arenaThreats)
        {
            if (threat == null || threat.gameObject.scene != gameObject.scene || !threat.isActiveAndEnabled || threat.IsDead)
                continue;
            float distance = ((Vector2)threat.transform.position - defendedPosition).sqrMagnitude;
            if (distance >= closestDistance) continue;
            closest = threat;
            closestDistance = distance;
        }
        return closest;
    }

    private void OnStageDamaged(EnemyHealth attacker)
    {
        if (!isActiveAndEnabled || _health.IsDestroyed || attacker == null || attacker.IsDead ||
            attacker.gameObject.scene != gameObject.scene) return;
        // 체력 피해를 준 몬스터를 기억하고 다음 그래프 판단에서 액션들을 다시 평가합니다.
        _retaliationTarget = attacker;
        _refreshTargetsAt = 0f;
    }

    private bool TryFightStageTarget(AttackCandidate candidate, Goal goal)
    {
        if (!IsStageThreat(candidate.Enemy)) return false;
        SetStageThreat(candidate.Enemy);
        _stageFirePosition = candidate.FiringPosition;
        CurrentGoal = goal;
        HuntStageEnemy(candidate.Enemy.transform.position);
        return true;
    }

    private void SetStageThreat(EnemyHealth next)
    {
        if (next != _stageThreat)
        {
            // 표적이 바뀔 때만 조준 반응 시간과 옆걸음 대기를 새로 시작합니다.
            _stageReactAt = FieldSimulationTime.Seconds(this) + EnemyReactionDelay;
            _strafeUntil = 0d;
            _nextStrafeAt = _stageReactAt + .25;
            _stageShotBlocked = false;
        }
        _stageThreat = next;
    }

    private bool CanServiceStageTurret(FieldTurretBase turret) =>
        turret != null && turret.gameObject.scene == gameObject.scene && turret.HasStateAuthority &&
        (turret.CanRepair || PlayerTurretRestoreProgress.CanRestore(turret));

    private void RefreshStageRepairTarget()
    {
        var spanner = _weapons.Spanner;
        // 수리가 가능한 동안에는 이미 고른 포탑의 작업을 이어갑니다.
        if (spanner != null && CanServiceStageTurret(_turret) &&
            TryGetRepairApproach(spanner, _turret, out _stageRepairPoint)) return;
        _turret = null;
        if (spanner == null) return;

        Vector2 origin = transform.position;
        float nearest = float.PositiveInfinity;
        foreach (var turret in FieldTurretInstanceRegistry.RegisteredInstances.Values)
        {
            if (!CanServiceStageTurret(turret) || !TryGetRepairApproach(spanner, turret, out var approach)) continue;
            float distance = (approach - origin).sqrMagnitude;
            if (distance >= nearest) continue;
            _turret = turret;
            _stageRepairPoint = approach;
            nearest = distance;
        }
    }

    private bool TryGetRepairApproach(PlayerSpannerWeapon spanner, FieldTurretBase turret, out Vector2 destination)
    {
        Vector2 origin = transform.position;
        Vector2 aim = turret.transform.position;
        destination = origin;
        if (AllyPlayerRepairPlanner.CanRepairWithNextSwing(spanner, turret.transform, aim)) return true;

        float nearest = float.PositiveInfinity;
        foreach (float offset in RepairApproachDistances)
        foreach (Vector2 direction in Directions)
        {
            Vector2 candidate = aim + direction * offset;
            if (!TryGetStageRoute(candidate, .55f, out var approach, checkGround: true)) continue;
            float distance = (approach - origin).sqrMagnitude;
            if (distance >= nearest || !AllyPlayerRepairPlanner.CanRepairWithNextSwing(spanner, turret.transform, aim, approach)) continue;
            destination = approach;
            nearest = distance;
        }
        return !float.IsPositiveInfinity(nearest);
    }

    private void HuntStageEnemy(Vector2 target)
    {
        double now = FieldSimulationTime.Seconds(this);
        bool armed = _weapons.TrySelectWeapon(WeaponType.DefaultGun);
        if (now < _stageReactAt)
        {
            ApplyIntent(Vector2.zero, target, false);
            return;
        }

        Vector2 toEnemy = target - (Vector2)transform.position;
        _stageShotBlocked = false;
        if (armed && _shotPlanner != null && InStageFireRange(toEnemy))
        {
            Vector2 movement = GetCombatStrafe(target, toEnemy, now);
            // 이동과 조준을 먼저 적용해야 그 자세의 총구를 기준으로 사선을 검사할 수 있습니다.
            ApplyIntent(movement, target, false);
            if (_shotPlanner.CanFireDefaultGun())
            {
                // PlayerAttack의 LateUpdate에서 공격 유지 입력을 읽어 기본총 발사를 시도합니다.
                ApplyIntent(movement, target, true);
                return;
            }

            if (movement != Vector2.zero)
            {
                // 이동 자세의 총구만 가려졌다면 이번 스텝을 멈추고 정지 자세로 조준합니다.
                _strafeUntil = now;
                ApplyIntent(Vector2.zero, target, false);
                if (_shotPlanner.CanFireDefaultGun())
                {
                    ApplyIntent(Vector2.zero, target, true);
                    return;
                }
            }
            _stageShotBlocked = true;
        }

        _strafeUntil = now;
        _nextStrafeAt = now + .25;
        ApplyIntent(MoveToward(_stageFirePosition) * ChaseMovementScale, target, false);
    }

    private Vector2 GetCombatStrafe(Vector2 target, Vector2 toEnemy, double now)
    {
        if (now < _strafeUntil) return _strafeInput;
        if (now < _nextStrafeAt || _movement == null) return Vector2.zero;

        bool randomAvailable = _combatRandom?.IsAvailable == true;
        _strafeSide = randomAvailable ? (_combatRandom.NextInt(0, 2) == 0 ? -1f : 1f) : -_strafeSide;
        float duration = randomAvailable ? _combatRandom.NextFloat(.22f, .36f) : .29f;
        float pause = randomAvailable ? _combatRandom.NextFloat(.35f, .65f) : .5f;
        _nextStrafeAt = now + duration + pause;

        Vector2 step = Vector2.Perpendicular(toEnemy.normalized) * (_strafeSide * StrafeMovement);
        Vector2 travel = step * (_movement.MoveSpeed * duration);
        if (!CanStepWithClearShot(travel, target))
        {
            if (!CanStepWithClearShot(-travel, target)) return Vector2.zero;
            step = -step;
        }
        _strafeInput = step;
        _strafeUntil = now + duration;
        return step;
    }

    // 일반 교전에서는 공격하거나 접근할 수 있는 적 중 제어장치에 가장 가까운 적을 고릅니다.
    private EnemyHealth FindStageThreat(EnemyHealth[] enemies, bool withinFireRange, out Vector2 destination)
    {
        destination = default;
        if (_stageControlUnit == null) return null;
        Vector2 position = transform.position;
        Vector2 defendedPosition = _stageControlUnit.position;
        float nearestToControlUnit = float.PositiveInfinity;
        EnemyHealth best = null;
        foreach (var enemy in enemies)
        {
            if (!IsStageThreat(enemy)) continue;
            Vector2 target = enemy.transform.position;
            if (InStageFireRange(target - position) != withinFireRange) continue;
            float distance = (target - defendedPosition).sqrMagnitude;
            if (!float.IsFinite(distance) || distance >= nearestToControlUnit) continue;
            if (!TryGetStageAttackPosition(enemy, out var firingPosition)) continue;
            best = enemy;
            nearestToControlUnit = distance;
            destination = firingPosition;
        }
        return best;
    }

    private bool TryGetStageAttackPosition(EnemyHealth enemy, out Vector2 destination)
    {
        Vector2 position = transform.position;
        Vector2 target = enemy.transform.position;
        destination = position;
        return (CanShootFrom(position, target) && (enemy != _stageThreat || !_stageShotBlocked)) ||
            TryGetFiringPosition(position, target, out destination) ||
            TryGetStageRoute(target, 1.4f, out destination, checkGround: true);
    }

    private bool IsStageThreat(EnemyHealth enemy) =>
        enemy != null && enemy.gameObject.scene == gameObject.scene && enemy.CanBeAttackedBy(AttackSourceType.Player);

    private bool TryGetFiringPosition(Vector2 position, Vector2 target, out Vector2 destination)
    {
        destination = position;
        Vector2 toEnemy = target - position;
        if (InStageFireRange(toEnemy))
        {
            // 사거리 안에서 가려졌다면 먼 우회 경로를 찾기 전에 가까운 양옆 사선을 확인합니다.
            Vector2 side = Vector2.Perpendicular(toEnemy.normalized) * RepositionStep;
            if (CanStepWithClearShot(side, target))
            {
                destination = position + side;
                return true;
            }
            if (CanStepWithClearShot(-side, target))
            {
                destination = position - side;
                return true;
            }
        }
        // 적의 몸통까지 달려가기 전에 장애물을 피해 사격할 수 있는 위치를 찾습니다.
        float nearest = float.PositiveInfinity;
        foreach (float fraction in FiringPositionFractions)
        foreach (Vector2 direction in Directions)
        {
            Vector2 candidate = target + direction * (_stageFireDistance * fraction);
            if (!TryGetStageRoute(candidate, 1.4f, out var approach, checkGround: true)) continue;
            float distance = (approach - position).sqrMagnitude;
            if (distance <= ArrivalDistance * ArrivalDistance || distance >= nearest || !CanShootFrom(approach, target)) continue;
            destination = approach;
            nearest = distance;
        }
        return !float.IsPositiveInfinity(nearest);
    }

    private bool InStageFireRange(Vector2 offset) =>
        PlayerAimUtility.IsValidDirection(offset) && offset.sqrMagnitude <= _stageFireDistance * _stageFireDistance;

    private bool CanShootFrom(Vector2 origin, Vector2 target) =>
        InStageFireRange(target - origin) && _shotPlanner != null && _shotPlanner.HasClearShotPath(origin, target);

    private bool CanStepWithClearShot(Vector2 travel, Vector2 target)
    {
        if (_colliders == null || !CanShootFrom((Vector2)transform.position + travel, target)) return false;
        Bounds feet = _colliders.GroundBounds;
        Vector2 allowed = PlayerGroundMovement.ConstrainVelocity(_ground, feet, travel, 1f);
        return (allowed - travel).sqrMagnitude < .0001f &&
            IsFootPathClear(feet.center, travel, (Vector2)feet.size + Vector2.one * .1f);
    }

    // 체력이 28% 이하가 되면 후퇴하고, 40%를 넘기면 다시 다른 행동을 고릅니다.
    internal bool TryRetreat()
    {
        if (_stagePath == null || _health == null || _health.MaxHealth <= 0) return false;
        float health = (float)_health.CurrentHealth / _health.MaxHealth;
        if (health > (_retreating ? .40f : .28f))
        {
            _retreating = false;
            return false;
        }

        // 체력은 기존 PlayerInfo의 비전투 회복이 처리합니다.
        _retreating = true;
        CurrentGoal = Goal.Retreat;
        Vector2 fallback = _guardPosition.position;
        ApplyIntent(MoveToward(fallback), fallback, false);
        return true;
    }

    private void PatrolStageArea(RegionGridSnapshot regions)
    {
        _weapons.TrySelectWeapon(WeaponType.DefaultGun);
        if (_hasPatrolPoint)
        {
            float distance = Vector2.Distance(transform.position, _patrolPoint);
            if ((CurrentGoal != Goal.Patrol && CurrentGoal != Goal.Guard) || distance <= _bestPatrolDistance - .4f)
            {
                _bestPatrolDistance = distance;
                _patrolProgressDeadline = Time.time + PatrolProgressTimeout;
            }
            if ((_patrollingRegion && !IsValidPatrolPoint(regions, _patrolPoint)) ||
                distance <= .45f || Time.time >= _patrolProgressDeadline)
                _hasPatrolPoint = false;
        }
        if (!_hasPatrolPoint && Time.time >= _nextPatrolSearchAt)
        {
            _patrollingRegion = TryFindPatrolPoint(regions, out _patrolPoint);
            _hasPatrolPoint = _patrollingRegion || TryFindGuardPoint(out _patrolPoint);
            _nextPatrolSearchAt = _hasPatrolPoint ? 0f : Time.time + 1f;
            if (_hasPatrolPoint)
            {
                // 이전 순찰점의 경로와 회피 방향을 새 순찰점으로 가져가지 않습니다.
                _bestPatrolDistance = Vector2.Distance(transform.position, _patrolPoint);
                _patrolProgressDeadline = Time.time + PatrolProgressTimeout;
                _refreshPathAt = _slideUntil = 0f;
            }
        }

        CurrentGoal = _hasPatrolPoint && _patrollingRegion ? Goal.Patrol : Goal.Guard;
        Vector2 destination = _hasPatrolPoint ? _patrolPoint : (Vector2)_guardPosition.position;
        ApplyIntent(MoveToward(destination), destination, false);
    }

    private bool TryFindPatrolPoint(RegionGridSnapshot regions, out Vector2 point)
    {
        // 열린 다음 확보 구역을 먼저 방문하고, 갈 수 있으면 기존 점유 구역도 번갈아 순찰합니다.
        point = default;
        if (regions == null) return false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            bool visitNext = attempt == 0 ? _preferNextPatrolRegion : !_preferNextPatrolRegion;
            bool found = visitNext
                ? _nextPatrolRegionId != 0 && TryFindPatrolPointInArea(regions, _nextPatrolRegionId, ref _nextRegionPatrolIndex, out point)
                : regions.CapturedCellCount > 0 && TryFindPatrolPointInArea(regions, 0, ref _patrolIndex, out point);
            if (!found) continue;
            _preferNextPatrolRegion = !visitNext;
            return true;
        }
        return false;
    }

    private bool TryFindPatrolPointInArea(RegionGridSnapshot regions, int nextRegionId, ref int waypointIndex, out Vector2 point)
    {
        point = default;
        var geometry = regions.Definition.Geometry;
        int cellCount = regions.CapturedCells.Count;
        int waypointCount = cellCount * PatrolOffsets.Length;
        for (int i = 0; i < waypointCount; i++)
        {
            int waypoint = waypointIndex % waypointCount;
            waypointIndex = (waypoint + 1) % waypointCount;
            int index = waypoint % cellCount;
            if (!IsPatrolCell(regions, index, nextRegionId)) continue;

            Vector2 offset = PatrolOffsets[waypoint / cellCount];
            int x = index % geometry.CellsX;
            int y = index / geometry.CellsX;
            var candidate = new Vector2(
                (float)(geometry.MinimumX + (x + .5 + offset.x) * geometry.CellWidth),
                (float)(geometry.MinimumY + (y + .5 + offset.y) * geometry.CellHeight));
            if (!TryGetPatrolWaypoint(candidate, out var approach) ||
                !regions.Definition.TryGetCellIndex(new BattlefieldPoint(approach.x, approach.y), out int approachCell) ||
                !IsPatrolCell(regions, approachCell, nextRegionId)) continue;
            point = approach;
            return true;
        }
        return false;
    }

    private static int FindNextPatrolRegion(RegionGridSnapshot regions)
    {
        if (regions?.Mode != RegionPolicyMode.Static) return 0;
        foreach (int regionId in regions.UnlockedRegionIds)
            for (int i = 0; i < regions.CapturedCells.Count; i++)
                if (IsPatrolCell(regions, i, regionId)) return regionId;
        return 0;
    }

    private bool IsValidPatrolPoint(RegionGridSnapshot regions, Vector2 point) =>
        regions != null && regions.Definition.TryGetCellIndex(new BattlefieldPoint(point.x, point.y), out int cell) &&
        (regions.CapturedCells[cell] || (_nextPatrolRegionId != 0 && IsPatrolCell(regions, cell, _nextPatrolRegionId)));

    private static bool IsPatrolCell(RegionGridSnapshot regions, int cell, int nextRegionId) =>
        nextRegionId == 0 ? regions.CapturedCells[cell] :
            regions.Definition.CapturableCells[cell] && regions.Definition.RegionIds[cell] == nextRegionId && !regions.CapturedCells[cell];

    private bool TryFindGuardPoint(out Vector2 point)
    {
        // 순찰 구역까지 막혀 있으면 출발 지점 부근의 열린 길을 경계합니다.
        Vector2 center = _guardPosition.position;
        for (int i = 0; i < PatrolOffsets.Length; i++)
        {
            Vector2 candidate = center + PatrolOffsets[_guardIndex] * 12f;
            _guardIndex = (_guardIndex + 1) % PatrolOffsets.Length;
            if (TryGetPatrolWaypoint(candidate, out point)) return true;
        }
        point = default;
        return false;
    }

    private bool TryGetPatrolWaypoint(Vector2 candidate, out Vector2 point)
    {
        if (!TryGetStageRoute(candidate, 1.4f, out point, checkGround: true) ||
            Vector2.Distance(transform.position, point) <= .9f) return false;
        if (_colliders == null) return true;

        Bounds footprint = _colliders.GroundBounds;
        footprint.center += (Vector3)(point - (Vector2)transform.position);
        if (_ground != null &&
            PlayerTurretPlacementRules.EvaluateFootprint(footprint, gameObject, _ground) != PlayerTurretPlacementResult.Allowed)
            return false;

        // NavMesh에 빠져 있는 고정 충돌체도 실제 플레이어 발 크기로 경로 전체를 확인합니다.
        var corners = _stagePath.corners;
        Vector2 size = (Vector2)footprint.size + Vector2.one * .1f;
        for (int i = 1; i < corners.Length; i++)
            if (!IsFootPathClear(corners[i - 1], corners[i] - corners[i - 1], size)) return false;
        return true;
    }

    private bool IsFootPathClear(Vector2 origin, Vector2 offset, Vector2 size)
    {
        float length = offset.magnitude;
        if (length < .01f) return true;
        gameObject.scene.GetPhysicsScene2D().BoxCast(origin, size, 0f, offset / length, length, _patrolFilter, _patrolObstacles);
        foreach (var hit in _patrolObstacles)
        {
            var obstacle = hit.collider;
            if (obstacle == null || obstacle.gameObject.scene != gameObject.scene ||
                obstacle.transform.IsChildOf(transform) || obstacle.CompareTag("Ground") ||
                (_ground != null && obstacle.gameObject == _ground.gameObject) ||
                obstacle.attachedRigidbody?.bodyType == RigidbodyType2D.Dynamic ||
                obstacle.GetComponentInParent<PlayerInfo>() != null || obstacle.GetComponentInParent<EnemyHealth>() != null) continue;
            return false;
        }
        return true;
    }

    private bool TryGetStageRoute(Vector2 destination, float sampleRadius, out Vector2 point, bool checkGround = false)
    {
        point = destination;
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : transform.position;
        Vector2 offset = feet - (Vector2)transform.position;
        if (!NavMesh.SamplePosition(feet, out var start, 1.2f, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(destination + offset, out var end, sampleRadius, NavMesh.AllAreas) ||
            !NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, _stagePath) ||
            _stagePath.status != NavMeshPathStatus.PathComplete || (checkGround && !RouteHasGround())) return false;
        point = (Vector2)end.position - offset;
        return true;
    }

    private bool RouteHasGround()
    {
        if (_ground == null || _colliders == null) return true;
        Bounds footprint = _colliders.GroundBounds;
        var corners = _stagePath.corners;
        for (int i = 1; i < corners.Length; i++)
        {
            Vector3 offset = corners[i] - corners[i - 1];
            int steps = Mathf.Max(1, Mathf.CeilToInt(offset.magnitude * 2f));
            for (int step = 1; step <= steps; step++)
            {
                footprint.center = corners[i - 1] + offset * (step / (float)steps);
                if (!PlayerTurretPlacementRules.IsOnGround(_ground, footprint)) return false;
            }
        }
        return true;
    }

    private Vector2 MoveToward(Vector2 destination)
    {
        Vector2 position = transform.position;
        if (_stagePath == null) return Walk(destination - position);
        if ((destination - position).sqrMagnitude <= ArrivalDistance * ArrivalDistance) return Vector2.zero;

        // NavMesh는 경로만 계산하고 Rigidbody2D 이동은 기존 PlayerMovement가 담당합니다.
        if (Time.time >= _refreshPathAt || (_pathDestination - destination).sqrMagnitude > 1f)
        {
            _refreshPathAt = Time.time + .4f;
            _pathDestination = destination;
            _pathCorner = 1;
            _pathCorners = TryGetStageRoute(destination, 1.5f, out _) ? _stagePath.corners : System.Array.Empty<Vector3>();
        }

        // 발 콜라이더 기준으로 모퉁이를 돌아야 몸통 피벗이 장애물을 앞질러 가지 않습니다.
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : position;
        while (_pathCorner < _pathCorners.Length - 1 &&
               ((Vector2)_pathCorners[_pathCorner] - feet).sqrMagnitude <= .09f)
            _pathCorner++;
        if (_pathCorner >= _pathCorners.Length) return Vector2.zero;
        return SlideAlongObstacle(Walk((Vector2)_pathCorners[_pathCorner] - feet), destination - position);
    }

    private Vector2 SlideAlongObstacle(Vector2 movement, Vector2 toDestination)
    {
        if (movement == Vector2.zero || _body == null) return movement;
        Vector2 requested = Time.time < _slideUntil ? _slideDirection : movement;
        int count = _body.GetContacts(_movementContacts);
        Vector2 normal = FindBlockingNormal(requested, count);
        if (normal == Vector2.zero) return requested;

        Vector2 tangent = Vector2.Perpendicular(normal);
        if (Vector2.Dot(tangent, toDestination) < 0f) tangent = -tangent;
        Vector2 slide = tangent + normal * .22f;
        // 코너에서는 한 면을 따라 비킬 방향이 다른 면에 막힐 수 있습니다.
        Vector2 secondNormal = FindBlockingNormal(slide, count);
        if (secondNormal != Vector2.zero && (normal + secondNormal).sqrMagnitude > .1f)
            slide = normal + secondNormal;

        _slideDirection = slide.normalized * .6f;
        _slideUntil = Time.time + .65f;
        return _slideDirection;
    }

    private Vector2 FindBlockingNormal(Vector2 movement, int contactCount)
    {
        Vector2 blocker = Vector2.zero;
        float mostOpposed = -.05f;
        for (int i = 0; i < contactCount; i++)
        {
            var contact = _movementContacts[i];
            Vector2 normal = contact.otherCollider != null && contact.otherCollider.attachedRigidbody == _body
                ? contact.normal : -contact.normal;
            float opposition = Vector2.Dot(movement, normal);
            if (opposition >= mostOpposed) continue;
            mostOpposed = opposition;
            blocker = normal;
        }
        return blocker;
    }

    private static Vector2 Walk(Vector2 offset) => offset.sqrMagnitude <= ArrivalDistance * ArrivalDistance
        ? Vector2.zero : Vector2.ClampMagnitude(offset * .65f, .6f);

    private void ApplyIntent(Vector2 move, Vector2 aim, bool attackHeld)
    {
        _lastIntentFrame = Time.frameCount;
        _inputController.SetIntent(move, aim, attackHeld);
    }

    private void LateUpdate()
    {
        // 그래프가 꺼지거나 이번 프레임에 행동을 선택하지 못하면 이전 사격과 이동을 풀어줍니다.
        if (_controls != null && _lastIntentFrame != Time.frameCount)
            ApplyIntent(Vector2.zero, transform.position, false);
    }

    private void OnDisable()
    {
        _retaliationTarget = null;
        _refreshTargetsAt = 0f;
        _inputController?.SetIntent(Vector2.zero, transform.position, false);
    }

    private void OnDestroy()
    {
        if (_health != null) _health.DamagedByEnemy -= OnStageDamaged;
    }
}
