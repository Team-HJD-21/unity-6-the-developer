using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>방향을 예고한 뒤 직진한다. 물리 지형과 NavMesh 경계를 넘지 않으며 종료 후 빈틈을 둔다.</summary>
public sealed class BossChargeAbility : EnemyAbility
{
    // 상수와 공통 식별자
    /// <summary>돌진의 준비와 이동, 제동 단계를 구분한다.</summary>
    internal enum ChargeState : byte { Idle, Windup, Charging, Recovery }

    // Stage1Boss 돌진 시트의 발 피벗 기준 월드 단위. 상하 판정에는 stoppingRange를 더하지 않는다.
    private const float HeadHeight = 4.65f;
    private const float HeadRadius = 1.45f;
    private const float ShoulderHeight = 2.65f;
    private const float ShoulderRadius = 2.2f;
    private const float FootHeight = .65f;
    private static readonly Vector2 FootContactSize = new(3.1f, 1.5f);

    // Inspector 설정과 제작 참조
    [Header("참조")]
    [SerializeField] private Rigidbody2D body;
    [SerializeField] private Collider2D footCollider;
    [SerializeField] private EnemyTargeting enemyTargeting;
    [SerializeField] private EnemyAnimation enemyAnimation;
    [SerializeField] private BossSkillNetworkView skillView;

    [Header("돌진")]
    [SerializeField, Min(0.1f)] private float chargeSpeed = 23f;
    [SerializeField, Min(0.1f)] private float maxDistance = 18f;
    [SerializeField, Min(0f)] private float stoppingRange = .8f;
    [SerializeField, Min(0.1f)] private float windupDuration = .65f;
    [SerializeField, Min(0.1f)] private float followupWindupDuration = .4f;
    [SerializeField, Min(0f)] private float recoveryDuration = .45f;
    [SerializeField] private LayerMask blockingLayers;

    // 실행 중 참조와 상태
    private readonly RaycastHit2D[] _castHits = new RaycastHit2D[8];
    private EnemyMovement _movement;
    private int _phase = 1;
    private NavMeshQueryFilter? _chargeNavigationFilter;
    private ContactFilter2D _blockingFilter;
    private ContactFilter2D _playerFilter;
    private EnemyContactDamage _contactDamage;
    private EnemySummonGenerator _summonGenerator;
    private readonly List<Collider2D> _ignoredSummonFeet = new(6);
    private readonly List<Collider2D> _playerHits = new(8);
    private readonly List<Collider2D> _shoulderHits = new(8);
    private readonly HashSet<PlayerInfo> _hitPlayers = new();
    private ChargeState _state;
    private Vector2 _direction;
    private Vector2 _origin;
    private double _stateEndsAt;
    private int _chargeCount = 1;
    private int _remainingCharges;
    private bool _isExecuting;

    /// <summary>돌진 준비부터 마지막 제동까지 다른 행동을 막는지 반환한다.</summary>
    public override bool IsExecuting => _isExecuting;
    private float ChargeSpeed => chargeSpeed + (_phase == 3 ? 5f : _phase == 2 ? 2f : 0f);
    private float ChargeDistance => maxDistance + (_phase - 1) * 2f;
    internal bool IsCharging => _isExecuting && _state == ChargeState.Charging;
    public override bool ControlsMovement => true;
    public bool IsInStoppingRange => CheckChargeContacts(applyDamage: false);

    // Unity 생명주기
    /// <summary>돌진에 사용할 물리 본체와 발 콜라이더, 충돌 필터를 준비한다.</summary>
    protected override void Awake()
    {
        base.Awake();
        if (body == null) body = GetComponent<Rigidbody2D>();
        _movement = GetComponent<EnemyMovement>();
        _contactDamage = GetComponentInChildren<EnemyContactDamage>(true);
        _summonGenerator = GetComponent<EnemySummonGenerator>();
        _playerFilter = new ContactFilter2D { useTriggers = true };
        _playerFilter.SetLayerMask(LayerMask.GetMask("PlayerHurtbox"));
        if (enemyTargeting == null) enemyTargeting = GetComponent<EnemyTargeting>();
        if (enemyAnimation == null) enemyAnimation = GetComponent<EnemyAnimation>();
        if (skillView == null) skillView = GetComponent<BossSkillNetworkView>();
        if (footCollider == null)
        {
            var foot = transform.Find("Foot");
            if (foot != null) footCollider = foot.GetComponent<Collider2D>();
        }
        _blockingFilter = new ContactFilter2D { useTriggers = false, useLayerMask = true, layerMask = blockingLayers };
    }

    /// <summary>공통 컨트롤러의 제동과 겹치지 않게 능력에서만 돌진 물리를 처리한다.</summary>
    private void FixedUpdate()
    {
        if (!_isExecuting || !CanAdvanceAbility) return;
        // 소환 직후 비활성인 발이 돌진 도중 켜질 수 있다.
        IgnoreSummonFeet();
        double now = FieldSimulationTime.Seconds(this);
        if (_state == ChargeState.Windup)
        {
            body.linearVelocity = Vector2.zero;
            if (now < _stateEndsAt) return;
            _state = ChargeState.Charging;
            _hitPlayers.Clear();
            skillView.SetChargeMotion(_state, body.position, _direction * ChargeDistance, ChargeDistance / ChargeSpeed);
            _origin = body.position;
            _stateEndsAt = now + ChargeDistance / ChargeSpeed;
        }
        if (_state == ChargeState.Charging)
        {
            // 직전 물리 스텝에서 실제로 도달한 위치를 제동 전에 검사한다.
            Vector2 traveled = body.position - _origin;
            bool reachedTarget = CheckChargeContacts(applyDamage: Vector2.Dot(traveled, _direction) > .001f);
            if (!IsCharging || !CanAdvanceAbility) return;
            float remaining = ChargeDistance - traveled.magnitude;
            float distance = Mathf.Min(ChargeSpeed * Time.fixedDeltaTime, remaining);
            if (distance <= .001f || now >= _stateEndsAt || reachedTarget)
            {
                BeginRecovery();
                return;
            }
            float clearance = distance + .05f;
            bool blocked = IsNavMeshBlocked(_direction * clearance) ||
                footCollider.Cast(_direction, _blockingFilter, _castHits, clearance) > 0;
            if (blocked)
            {
                BeginRecovery();
                return;
            }
            Vector2 desiredVelocity = _direction * (distance / Time.fixedDeltaTime);
            Vector2 delta = desiredVelocity * (1f + body.linearDamping * Time.fixedDeltaTime) - body.linearVelocity;
            body.AddForce(delta * (body.mass / Time.fixedDeltaTime), ForceMode2D.Force);
            enemyAnimation.SetFacingDirection(_direction);
            enemyAnimation.PlayMovementAnimation(ChargeSpeed, ChargeSpeed);
        }
        else if (_state == ChargeState.Recovery)
        {
            body.linearVelocity = Vector2.zero;
            if (now < _stateEndsAt) return;
            if (_remainingCharges > 0 && CheckCondition() && !IsInStoppingRange)
                BeginWindup(followupWindupDuration);
            else FinishCharge();
        }
    }

    // 돌진 접촉 판정
    /// <summary>상하 돌진은 같은 교차 결과로 플레이어 피해와 현재 타깃에 대한 제동을 결정한다.</summary>
    private bool CheckChargeContacts(bool applyDamage)
    {
        if (body == null || _bodyCollider == null || !_bodyCollider.isActiveAndEnabled) return false;
        var targets = enemyTargeting != null && enemyTargeting.Target != null ? enemyTargeting.TargetColliders : null;
        if (targets == null && !applyDamage) return false;

        // 다음 돌진을 고를 때만 다시 조준한다. 예고 후에는 표시된 방향을 유지한다.
        Vector2 direction = _state is ChargeState.Windup or ChargeState.Charging ? _direction : DirectionToTarget();
        Vector2 facing = EnemyAnimation.GetAnimationDirection(direction);
        bool stopOnPlayerContact = facing.y != 0f && targets != null && enemyTargeting.TargetComponent != null &&
                                   enemyTargeting.TargetComponent.TargetType == TargetType.Player;
        if (!applyDamage && !stopOnPlayerContact)
            return IsInRange(targets, stoppingRange);

        CollectChargeHits(facing);
        Vector2 center = _bodyCollider.bounds.center;
        bool reachedTarget = false;
        foreach (Collider2D hit in _playerHits)
        {
            if (hit == null || Vector2.Dot((Vector2)hit.bounds.center - center, direction) < 0f) continue;
            if (stopOnPlayerContact && System.Array.IndexOf(targets, hit) >= 0)
                reachedTarget = true;
            if (!applyDamage || !IsCharging || _contactDamage == null) continue;
            PlayerInfo player = hit.GetComponentInParent<PlayerInfo>();
            if (player != null && _hitPlayers.Add(player))
                _contactDamage.ApplyContactDamage(player);
        }
        return stopOnPlayerContact ? reachedTarget : IsInRange(targets, stoppingRange);
    }

    /// <summary>위쪽은 머리와 어깨, 아래쪽은 발, 좌우는 몸통에 닿은 플레이어를 찾는다.</summary>
    private void CollectChargeHits(Vector2 facing)
    {
        var scene = gameObject.scene.GetPhysicsScene2D();
        if (facing.y > 0f)
        {
            scene.OverlapCircle(body.position + Vector2.up * HeadHeight, HeadRadius, _playerFilter, _playerHits);
            scene.OverlapCircle(body.position + Vector2.up * ShoulderHeight, ShoulderRadius, _playerFilter, _shoulderHits);
            // 머리와 어깨에 함께 닿아도 _hitPlayers에서 돌진당 한 번만 피해를 적용한다.
            _playerHits.AddRange(_shoulderHits);
        }
        else if (facing.y < 0f)
        {
            scene.OverlapCapsule(body.position + Vector2.up * FootHeight, FootContactSize,
                CapsuleDirection2D.Horizontal, 0f, _playerFilter, _playerHits);
        }
        else
        {
            CollectBodyHits(stoppingRange, _playerFilter, _playerHits);
        }
    }

    // 돌진 경로 예고
    /// <summary>돌진 방향과 접촉 범위로 예고선의 양 끝점과 폭을 구한다.</summary>
    internal void GetWarningStrip(Vector2 origin, Vector2 travel, out Vector2 start, out Vector2 end, out float width)
    {
        // 위로 돌진할 때는 머리와 어깨를 모두 포함하도록 진행축에 수직인 방향으로 폭을 구한다.
        Vector2 direction = travel.normalized;
        Vector2 normal = Vector2.Perpendicular(direction);
        Vector2 facing = EnemyAnimation.GetAnimationDirection(direction);
        if (facing.y > 0f)
        {
            float head = normal.y * HeadHeight;
            float shoulders = normal.y * ShoulderHeight;
            float left = Mathf.Min(head - HeadRadius, shoulders - ShoulderRadius);
            float right = Mathf.Max(head + HeadRadius, shoulders + ShoulderRadius);
            width = right - left;
            start = origin + normal * ((left + right) * .5f);
            end = start + travel + direction * Mathf.Max(direction.y * HeadHeight + HeadRadius,
                direction.y * ShoulderHeight + ShoulderRadius);
        }
        else if (facing.y < 0f)
        {
            float span = FootContactSize.x - FootContactSize.y;
            width = FootContactSize.y + Mathf.Abs(normal.x) * span;
            start = origin + Vector2.up * FootHeight;
            end = start + travel + direction * ((FootContactSize.y + Mathf.Abs(direction.x) * span) * .5f);
        }
        else
        {
            var bounds = _bodyCollider.bounds;
            float diameter = bounds.size.x + 2f * stoppingRange;
            float span = Mathf.Max(0f, bounds.size.y - bounds.size.x);
            width = diameter + Mathf.Abs(normal.y) * span;
            start = origin + (Vector2)(bounds.center - transform.position);
            end = start + travel + direction * ((diameter + Mathf.Abs(direction.y) * span) * .5f);
        }
    }

    /// <summary>페이즈를 초기화하고 진행 중인 돌진을 취소한다.</summary>
    private void OnDisable()
    {
        _phase = 1;
        CancelCharge();
    }

    // 외부 호출과 상태 변경
    /// <summary>남은 연속 돌진을 취소하고 현재 이동을 멈춘다.</summary>
    internal void CancelCharge()
    {
        _remainingCharges = 0;
        if (_isExecuting && body != null) body.linearVelocity = Vector2.zero;
        FinishCharge();
    }

    /// <summary>돌진에 적용할 보스 페이즈를 지정한다.</summary>
    internal void SetPhase(int phase) => _phase = phase;

    /// <summary>돌진 중이 아닐 때 다음 연속 돌진 횟수를 지정한다.</summary>
    public void SetChargeCount(int count)
    {
        if (!_isExecuting) _chargeCount = Mathf.Clamp(count, 1, 2);
    }

    /// <summary>물리 이동과 대상 조준, 돌진 예고가 가능한지 확인한다.</summary>
    public override bool CheckCondition() => body != null && body.simulated &&
        (body.bodyType == RigidbodyType2D.Dynamic || _movement?.CanHandMovementToPhysics(body) == true) &&
        (body.constraints & RigidbodyConstraints2D.FreezePosition) == 0 && footCollider != null && footCollider.enabled &&
        enemyTargeting != null && enemyTargeting.TargetComponent != null && enemyTargeting.TargetComponent.CanBeTargeted &&
        enemyAnimation != null && skillView != null && skillView.IsSpawned && skillView.IsChargeConfigured;

    /// <summary>일반 공격 사거리와 관계없이 돌진 조건을 확인한다.</summary>
    public override bool CheckCondition(bool isInTargetRange) => CheckCondition();

    // 파생 클래스 공통 처리
    /// <summary>물리 이동으로 전환하고 소환수와의 충돌을 제외한 뒤 첫 돌진을 준비한다.</summary>
    protected override bool Activate()
    {
        if (!CheckCondition()) return false;
        _chargeNavigationFilter = _movement != null && _movement.UsesNavMeshAgent
            ? _movement.GetNavigationFilter(gameObject.scene)
            : null;
        _movement?.BeginPhysicsMovement(body);
        IgnoreSummonFeet();
        _isExecuting = true;
        _remainingCharges = _chargeCount;
        BeginWindup(windupDuration);
        return true;
    }

    // 내부 처리
    /// <summary>다음 돌진 구간이 이동 가능한 NavMesh 경계를 넘는지 확인한다.</summary>
    private bool IsNavMeshBlocked(Vector2 offset)
    {
        Vector3 position = body.position;
        if (_chargeNavigationFilter is NavMeshQueryFilter filter)
        {
            return !NavMesh.SamplePosition(position, out var origin, .3f, filter) ||
                   NavMesh.Raycast(origin.position, origin.position + (Vector3)offset, out _, filter);
        }

        return !NavMesh.SamplePosition(position, out var start, .3f, NavMesh.AllAreas) ||
               NavMesh.Raycast(start.position, start.position + (Vector3)offset, out _, NavMesh.AllAreas);
    }

    /// <summary>돌진 중에는 직접 소환한 적의 발에 보스가 막히지 않도록 한다.</summary>
    private void IgnoreSummonFeet()
    {
        if (_summonGenerator == null || footCollider == null || !footCollider.isActiveAndEnabled) return;
        foreach (var summon in _summonGenerator.AliveSummons)
        {
            var foot = summon != null ? summon.FootCollider : null;
            if (foot == null || !foot.isActiveAndEnabled || Physics2D.GetIgnoreCollision(footCollider, foot))
                continue;
            Physics2D.IgnoreCollision(footCollider, foot, true);
            if (!_ignoredSummonFeet.Contains(foot)) _ignoredSummonFeet.Add(foot);
        }
    }

    /// <summary>돌진 전의 이동 방식과 소환수 충돌 설정을 복구한다.</summary>
    private void FinishCharge()
    {
        _isExecuting = false;
        _hitPlayers.Clear();
        _state = ChargeState.Idle;
        if (skillView != null) skillView.ClearChargeMotion();
        _movement?.EndPhysicsMovement();
        // 겹쳐 있는 상태에서 보스가 튕기지 않도록 물리 이동을 끝낸 뒤 직접 해제한 쌍만 복구한다.
        if (footCollider != null)
            foreach (var foot in _ignoredSummonFeet)
                if (foot != null) Physics2D.IgnoreCollision(footCollider, foot, false);
        _ignoredSummonFeet.Clear();
    }

    /// <summary>보스에서 현재 대상까지의 방향을 구한다.</summary>
    private Vector2 DirectionToTarget()
    {
        Vector2 direction = ((Vector2)enemyTargeting.Target.position - body.position).normalized;
        return direction.sqrMagnitude < .0001f ? Vector2.down : direction;
    }

    /// <summary>이번 돌진 방향을 고정하고 준비 시간 동안 경로를 예고한다.</summary>
    private void BeginWindup(float duration)
    {
        body.linearVelocity = Vector2.zero;
        _direction = DirectionToTarget();
        _state = ChargeState.Windup;
        _stateEndsAt = FieldSimulationTime.Seconds(this) + duration;
        enemyAnimation.SetFacingDirection(_direction);
        enemyAnimation.StopMovementAnimation();
        skillView.SetChargeMotion(_state, body.position, _direction * ChargeDistance, duration);
    }

    /// <summary>돌진을 멈추고 다음 행동까지 제동 자세를 유지한다.</summary>
    private void BeginRecovery()
    {
        body.linearVelocity = Vector2.zero;
        _remainingCharges--;
        _state = ChargeState.Recovery;
        _stateEndsAt = FieldSimulationTime.Seconds(this) + recoveryDuration;
        enemyAnimation.StopMovementAnimation();
        skillView.SetChargeMotion(_state, body.position, _direction, recoveryDuration);
    }
}
