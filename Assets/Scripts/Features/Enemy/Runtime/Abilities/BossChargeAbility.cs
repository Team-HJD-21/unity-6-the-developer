using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// 최종보스 컨트롤러가 돌진을 선택하면 서버에서 경로를 예고하고 지형과 접촉을 검사하며 직진합니다.
/// 2페이즈에는 횡이동만, 3페이즈에는 예고 시간 동안의 보행 방향과 속도를 반영한 뒤 돌진 방향을 고정합니다.
/// 3페이즈에서 플레이어를 놓치면 제동이 끝난 뒤 같은 대상의 보행 속도를 다시 읽고 재돌진 가능 여부를 검사합니다.
/// 각 단계의 방향과 지속 시간은 BossSkillNetworkView를 통해 모든 화면에 전달합니다.
/// </summary>
public sealed class BossChargeAbility : EnemyAbility
{
    // 상수와 공통 식별자
    /// <summary>원격 화면이 돌진 단계와 일반·짧은 도약을 구분합니다. 기존 전송 값을 유지하기 위해 새 상태는 끝에 추가합니다.</summary>
    internal enum ChargeState : byte { Idle, Windup, Charging, Recovery, Leap, ShortLeap }

    // [플레이어 돌진 판정]
    // 발 피벗에서 본 높이와 진행축을 기준으로 한 길이·폭입니다. 단위는 월드 유닛입니다.
    // 좌우 정면은 기존 몸통의 전방 끝 3.425를 유지하고, 상하 끝은 머리 6.1과 발 -0.1을 유지합니다.
    private const float ShoulderHeight = 2.65f;
    private const float HeadOffset = 2f;
    private const float HeadRadius = 1.45f;
    private const float FootHeight = .65f;
    private const float SideHeight = 2.5f;
    private static readonly Vector2 ShoulderSize = new(4.4f, 4.4f);
    private static readonly Vector2 FootSize = new(1.5f, 3.1f);
    private static readonly Vector2 SideSize = new(6.85f, 5.2f);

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
    [Tooltip("2페이즈 돌진 속도입니다. 단위는 초당 월드 유닛입니다.")]
    [SerializeField, Min(0.1f)] private float phase2ChargeSpeed = 27f;
    [Tooltip("2페이즈에서 돌진할 수 있는 최대 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0.1f)] private float phase2MaxDistance = 22f;
    [Tooltip("2페이즈 돌진 예고를 시작할 때 플레이어의 횡이동을 앞서 조준하는 최대 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float phase2MaxLateralLead = 4f;
    [Tooltip("3페이즈 첫 돌진과 재돌진의 속도입니다. 단위는 초당 월드 유닛입니다.")]
    [SerializeField, Min(0.1f)] private float phase3ChargeSpeed = 32f;
    [Tooltip("3페이즈 돌진 한 번에 이동할 수 있는 최대 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0.1f)] private float phase3MaxDistance = 26f;
    [Tooltip("3페이즈 각 돌진을 예고할 때 플레이어의 보행 방향으로 앞서 조준하는 최대 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float phase3MaxLead = 10f;
    [SerializeField, Min(0f)] private float stoppingRange = .8f;
    [Tooltip("1페이즈에서 돌진 방향을 고정하고 경로를 보여 주는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0.1f)] private float phase1WindupDuration = .9f;
    [Tooltip("2·3페이즈 첫 돌진의 예고 시간입니다. 2페이즈에는 이 시간 동안의 횡이동을 예측합니다. 단위는 초입니다.")]
    [SerializeField, Min(0.1f)] private float windupDuration = .65f;
    [SerializeField, Min(0.1f)] private float followupWindupDuration = .4f;
    [Tooltip("3페이즈에서 플레이어를 놓친 뒤 다시 조준한 경로를 보여 주는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0.1f)] private float phase3PlayerFollowupWindup = .5f;
    [SerializeField, Min(0f)] private float recoveryDuration = .45f;
    [Tooltip("플레이어를 향한 돌진이 아무에게도 닿지 않았을 때 추가하는 제동 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float missedChargeRecoveryBonus = .45f;
    [SerializeField] private LayerMask blockingLayers;

    // 실행 중 참조와 상태
    private readonly RaycastHit2D[] _castHits = new RaycastHit2D[8];
    private EnemyMovement _movement;
    // 도약과 돌진, 가시가 같은 보행 표본을 사용하도록 초기화할 때 연결합니다.
    private BossStompAbility _stomp;
    private int _phase = 1;
    private NavMeshQueryFilter? _chargeNavigationFilter;
    private ContactFilter2D _blockingFilter;
    private ContactFilter2D _playerFilter;
    private EnemyContactDamage _contactDamage;
    private EnemySummonGenerator _summonGenerator;
    private readonly List<Collider2D> _ignoredSummonFeet = new(6);
    private readonly List<Collider2D> _playerHits = new(8);
    private readonly List<Collider2D> _headHits = new(8);
    private readonly HashSet<PlayerInfo> _hitPlayers = new();
    private ChargeState _state;
    private Vector2 _direction;
    private Vector2 _origin;
    private double _stateEndsAt;
    private int _chargeCount = 1;
    private int _remainingCharges;
    // 첫 돌진과 같은 최소 거리를 적용하고 제동 중 다른 플레이어로 조준이 넘어가지 않도록 합니다.
    private float _minimumChargeDistance;
    private TargetableComponent _chargeTarget;
    // 플레이어를 조준할 때 설정하고, 3페이즈에서는 다른 플레이어와 접촉해도 해제합니다.
    private bool _missedPlayer;
    private bool _isExecuting;

    /// <summary>돌진 준비부터 마지막 제동까지 다른 행동을 막는지 반환합니다.</summary>
    public override bool IsExecuting => _isExecuting;

    /// <summary>마지막 돌진이 벽이나 보행 경계에 막혔을 때만 제동 후 접근을 허용합니다. 새 돌진과 취소 시 초기화합니다.</summary>
    internal bool BlockedByTerrain { get; private set; }

    /// <summary>컨트롤러의 추격 가능 여부 계산과 실제 돌진에 함께 쓰는 초당 월드 이동 거리입니다.</summary>
    internal float ChargeSpeed => _phase switch
    {
        3 => phase3ChargeSpeed,
        2 => phase2ChargeSpeed,
        _ => chargeSpeed
    };

    /// <summary>현재 페이즈의 이동과 경로 예고에 쓰는 최대 거리입니다. 단위는 월드 유닛입니다.</summary>
    internal float ChargeDistance => _phase switch
    {
        3 => phase3MaxDistance,
        2 => phase2MaxDistance,
        _ => maxDistance
    };

    /// <summary>첫 돌진의 조준과 실제 출발 사이에 플레이어가 움직일 수 있는 시간입니다. 단위는 초입니다.</summary>
    internal float WindupDuration => _phase == 1 ? phase1WindupDuration : windupDuration;

    /// <summary>재돌진의 경로 검사와 예고에 공통으로 쓰는 준비 시간입니다. 단위는 초입니다.</summary>
    private float FollowupWindupDuration => _phase == 3 && _missedPlayer ? phase3PlayerFollowupWindup : followupWindupDuration;

    internal bool IsCharging => _isExecuting && _state == ChargeState.Charging;
    public override bool ControlsMovement => true;
    public bool IsInStoppingRange => CheckChargeContacts(applyDamage: false);

    // Unity 생명주기
    /// <summary>돌진에 사용할 물리 본체와 발 콜라이더, 보행 표본을 제공하는 가시 능력과 충돌 필터를 준비합니다.</summary>
    protected override void Awake()
    {
        base.Awake();
        if (body == null) body = GetComponent<Rigidbody2D>();
        _movement = GetComponent<EnemyMovement>();
        _stomp = GetComponent<BossStompAbility>();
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
            // 예고가 끝나는 순간 대상이 이미 닿아 있으면 피해 없이 제동해도 헛돌진으로 계산하지 않습니다.
            if (reachedTarget && enemyTargeting.TargetComponent?.TargetType == TargetType.Player)
                _missedPlayer = false;
            float remaining = ChargeDistance - traveled.magnitude;
            float distance = Mathf.Min(ChargeSpeed * Time.fixedDeltaTime, remaining);
            if (distance <= .001f || now >= _stateEndsAt || reachedTarget)
            {
                BeginRecovery();
                return;
            }
            float clearance = distance + .05f;
            if (IsPathBlocked(_direction * clearance, _chargeNavigationFilter))
            {
                BlockedByTerrain = true;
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
            if (_remainingCharges > 0 && CheckCondition() && CanFollowUp())
                BeginWindup(FollowupWindupDuration);
            else FinishCharge();
        }
    }

    /// <summary>
    /// 서버가 제동을 마친 뒤 최초 대상이 여전히 유효하고 다시 돌진할 여유가 있는지 확인합니다.
    /// 플레이어가 가까이 붙거나 사거리를 벗어나면 재조준을 취소해 다음 행동을 선택하게 합니다.
    /// </summary>
    /// <returns>새 방향으로 후속 돌진을 예고할 수 있으면 true입니다.</returns>
    private bool CanFollowUp()
    {
        if (BlockedByTerrain) return false;
        if (_phase != 3) return !IsInStoppingRange;
        if (_chargeTarget == null || _chargeTarget != enemyTargeting.TargetComponent || !_chargeTarget.CanBeTargeted)
            return false;
        if (_chargeTarget.TargetType != TargetType.Player) return !IsInStoppingRange;

        Vector2 offset = (Vector2)_chargeTarget.transform.position - body.position;
        float distance = offset.magnitude;
        if (!_missedPlayer || distance < _minimumChargeDistance || distance > ChargeDistance || IsInStoppingRange)
            return false;

        // 이동을 예측한 방향으로 첫걸음부터 벽에 막히면 재돌진을 예고하지 않습니다.
        float clearance = ChargeSpeed * Time.fixedDeltaTime + .05f;
        return !IsPathBlocked(DirectionToTarget(FollowupWindupDuration) * clearance, _chargeNavigationFilter);
    }

    // 돌진 접촉 판정
    /// <summary>예고한 방향의 접촉 결과로 플레이어 피해와 제동을 함께 결정합니다. 시설은 기존 몸통 거리를 사용합니다.</summary>
    /// <param name="applyDamage">돌진으로 실제 이동한 뒤에만 true입니다. 준비 중에는 접촉 여부만 검사합니다.</param>
    /// <returns>현재 대상에게 도달했거나 3페이즈의 재조준 경로에 다른 플레이어가 이미 닿아 있으면 true입니다.</returns>
    private bool CheckChargeContacts(bool applyDamage)
    {
        if (body == null || _bodyCollider == null || !_bodyCollider.isActiveAndEnabled) return false;
        var targets = enemyTargeting != null && enemyTargeting.Target != null ? enemyTargeting.TargetColliders : null;
        if (targets == null && !applyDamage) return false;

        // 제동 범위를 미리 검사할 때만 새 방향을 구합니다. 예고와 돌진 중에는 처음 알린 방향을 유지합니다.
        Vector2 direction = _state switch
        {
            ChargeState.Windup or ChargeState.Charging => _direction,
            ChargeState.Recovery => DirectionToTarget(FollowupWindupDuration),
            _ => DirectionToTarget(WindupDuration)
        };
        bool stopOnPlayerContact = targets != null && enemyTargeting.TargetComponent != null &&
                                   enemyTargeting.TargetComponent.TargetType == TargetType.Player;
        if (!applyDamage && !stopOnPlayerContact)
            return IsInRange(targets, stoppingRange);

        // 예고의 시작점과 같은 중심에서 전방을 구분해 대각선에서도 뒤로 빠진 플레이어를 제외합니다.
        Vector2 center = CollectChargeHits(direction);
        // 3페이즈 재조준 때에는 동료가 출발점에 서 있어도 추가 돌진을 예고하지 않습니다.
        // 실제 이동 중에는 처음 조준한 대상이 아닌 동료와 접촉해도 현재 돌진은 계속합니다.
        bool checkingFollowup = _phase == 3 && _state == ChargeState.Recovery;
        bool reachedTarget = false;
        foreach (Collider2D hit in _playerHits)
        {
            if (hit == null || Vector2.Dot((Vector2)hit.bounds.center - center, direction) < 0f) continue;
            // 협동 플레이에서는 다른 플레이어가 경로에 들어와도 재돌진을 취소합니다.
            // 피해 무적이나 예고 종료 직후의 접촉도 포함하므로 피해 적용보다 먼저 기록합니다.
            if (_phase == 3 && IsCharging) _missedPlayer = false;
            if (stopOnPlayerContact && (checkingFollowup || System.Array.IndexOf(targets, hit) >= 0))
                reachedTarget = true;
            if (!applyDamage || !IsCharging || _contactDamage == null) continue;
            PlayerInfo player = hit.GetComponentInParent<PlayerInfo>();
            if (player != null && _hitPlayers.Add(player))
                _contactDamage.ApplyContactDamage(player);
        }
        return stopOnPlayerContact ? reachedTarget : IsInRange(targets, stoppingRange);
    }

    /// <summary>
    /// 서버의 피격 검사와 각 화면의 예고에 같은 도형을 제공합니다. 네 방향 스프라이트가 바뀌는
    /// 45도에서도 판정이 갑자기 넓어지지 않도록 가로 방향 성분의 제곱으로 양쪽 자세를 보간합니다.
    /// </summary>
    /// <param name="direction">예고를 시작할 때 고정한 단위 방향입니다.</param>
    /// <param name="height">발에서 주 판정 중심까지의 수직 거리입니다.</param>
    /// <param name="size">진행 방향의 전체 길이와 진행 방향에 수직인 전체 폭입니다.</param>
    /// <param name="headOffset">위쪽 돌진에서 머리가 어깨보다 앞서는 거리입니다. 별도 판정이 필요 없으면 0입니다.</param>
    private static void GetChargeShape(Vector2 direction, out float height, out Vector2 size, out float headOffset)
    {
        float lateralWeight = direction.x * direction.x;
        bool upward = direction.y > 0f;
        height = Mathf.Lerp(upward ? ShoulderHeight : FootHeight, SideHeight, lateralWeight);
        size = Vector2.Lerp(upward ? ShoulderSize : FootSize, SideSize, lateralWeight);
        headOffset = upward ? HeadOffset * (1f - lateralWeight) : 0f;
        if (headOffset + HeadRadius <= size.x * .5f) headOffset = 0f;
    }

    /// <summary>예고 띠의 진행축에 맞춰 캡슐을 회전하고 어깨 밖으로 나온 머리만 추가로 검사합니다.</summary>
    /// <param name="direction">이번 돌진의 고정 방향입니다. 발동 전에는 조준할 방향을 사용합니다.</param>
    /// <returns>수집한 대상이 전방에 있는지 판단하는 현재 판정 중심입니다.</returns>
    private Vector2 CollectChargeHits(Vector2 direction)
    {
        GetChargeShape(direction, out float height, out Vector2 size, out float headOffset);
        Vector2 center = body.position + Vector2.up * height;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        var axis = size.x >= size.y ? CapsuleDirection2D.Horizontal : CapsuleDirection2D.Vertical;
        var scene = gameObject.scene.GetPhysicsScene2D();
        scene.OverlapCapsule(center, size, axis, angle, _playerFilter, _playerHits);
        if (headOffset > 0f)
        {
            // 머리와 어깨에 동시에 닿아도 _hitPlayers에서 돌진당 한 번만 피해를 전달합니다.
            scene.OverlapCircle(center + direction * headOffset, HeadRadius, _playerFilter, _headHits);
            _playerHits.AddRange(_headHits);
        }
        return center;
    }

    // [돌진 경로 예고]
    /// <summary>실제 접촉 판정의 폭과 전방 끝을 사용해 돌진 준비 중 표시할 최대 경로를 구합니다.</summary>
    /// <param name="origin">서버가 전달한 출발 시점의 발 위치입니다.</param>
    /// <param name="travel">해당 페이즈에서 이동할 최대 월드 변위입니다.</param>
    /// <param name="start">띠가 시작하는 판정 중심입니다.</param>
    /// <param name="end">최대로 이동했을 때 가장 앞쪽의 접촉 지점입니다.</param>
    /// <param name="width">플레이어와 교차를 검사하는 캡슐의 전체 폭입니다.</param>
    internal void GetWarningStrip(Vector2 origin, Vector2 travel, out Vector2 start, out Vector2 end, out float width)
    {
        Vector2 direction = travel.normalized;
        GetChargeShape(direction, out float height, out Vector2 size, out float headOffset);
        float reach = headOffset > 0f ? headOffset + HeadRadius : size.x * .5f;
        start = origin + Vector2.up * height;
        end = start + travel + direction * reach;
        width = size.y;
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
        BlockedByTerrain = false;
        if (_isExecuting && body != null) body.linearVelocity = Vector2.zero;
        FinishCharge();
    }

    /// <summary>컨트롤러가 행동 주기를 시작할 때 페이즈와 재조준에 사용할 거리 기준을 전달합니다.</summary>
    /// <param name="phase">다음 돌진에 적용할 전투 페이즈입니다.</param>
    /// <param name="minimumChargeDistance">첫 돌진을 선택하는 데 필요한 발 사이의 최소 거리입니다. 단위는 월드 유닛입니다.</param>
    internal void SetPhase(int phase, float minimumChargeDistance)
    {
        _phase = phase;
        _minimumChargeDistance = minimumChargeDistance;
    }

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
    /// <summary>물리 이동으로 전환하고 소환수와의 충돌을 제외한 뒤 첫 돌진을 준비합니다.</summary>
    /// <returns>조준과 이동 조건을 충족해 예고를 시작했으면 true입니다.</returns>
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
        BeginWindup(WindupDuration);
        return true;
    }

    // 내부 처리
    /// <summary>돌진과 근접 전진, 단거리 도약이 같은 보행면 경계와 발 충돌 규칙을 따르도록 검사합니다.</summary>
    /// <param name="offset">이번 물리 단계에서 검사할 월드 이동 벡터입니다.</param>
    /// <param name="filter">이동을 시작한 보스의 보행면 필터입니다. 없으면 전체 영역을 검사합니다.</param>
    /// <returns>보행면을 벗어나거나 발이 장애물에 닿을 때 true입니다.</returns>
    internal bool IsPathBlocked(Vector2 offset, NavMeshQueryFilter? filter)
    {
        if (body == null || footCollider == null || !footCollider.isActiveAndEnabled) return true;
        Vector2 position = body.position;
        if (filter is NavMeshQueryFilter navigation)
        {
            if (!NavMesh.SamplePosition(position, out var origin, .3f, navigation) ||
                NavMesh.Raycast(origin.position, origin.position + (Vector3)offset, out _, navigation)) return true;
        }
        else if (!NavMesh.SamplePosition(position, out var start, .3f, NavMesh.AllAreas) ||
                 NavMesh.Raycast(start.position, start.position + (Vector3)offset, out _, NavMesh.AllAreas))
            return true;

        return footCollider.Cast(offset.normalized, _blockingFilter, _castHits, offset.magnitude) > 0;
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
        _chargeTarget = null;
        _remainingCharges = 0;
        _missedPlayer = false;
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

    /// <summary>서버가 출발 지점의 접촉과 경로를 검사하거나 돌진을 예고할 때 대상의 보행 속도로 조준 방향을 정합니다.</summary>
    /// <param name="windupSeconds">이번 경로를 예고한 뒤 실제 돌진까지 걸리는 시간입니다. 단위는 초입니다.</param>
    /// <returns>현재 위치에서 조준점으로 향하는 단위 방향입니다. 대상의 발이 겹치면 아래쪽을 사용합니다.</returns>
    private Vector2 DirectionToTarget(float windupSeconds)
    {
        Vector2 offset = (Vector2)enemyTargeting.Target.position - body.position;
        Vector2 direction = offset.normalized;
        if (direction == Vector2.zero) return Vector2.down;
        var target = enemyTargeting.TargetComponent;
        if (_phase == 1 || target == null || target.TargetType != TargetType.Player || _stomp == null)
            return direction;

        // 보행 표본이 없거나 대시 중이면 속도가 0이므로 현재 발 위치를 조준합니다.
        Vector2 velocity = _stomp.GetTargetVelocity(target);
        if (_phase == 3)
        {
            // 가까운 플레이어가 보스를 향해 접근할 때 예상 지점이 보스 뒤로 넘어가면 현재 방향을 유지합니다.
            Vector2 predictedOffset = offset + Vector2.ClampMagnitude(velocity * windupSeconds, phase3MaxLead);
            return Vector2.Dot(predictedOffset, direction) > .001f ? predictedOffset.normalized : direction;
        }

        // 2페이즈는 접근과 후퇴를 제외하고 시선에 수직인 이동만 반영합니다.
        Vector2 lateral = Vector2.Perpendicular(direction);
        float lateralSpeed = Vector2.Dot(velocity, lateral);
        float lead = Mathf.Clamp(lateralSpeed * WindupDuration, -phase2MaxLateralLead, phase2MaxLateralLead);
        return (offset + lateral * lead).normalized;
    }

    /// <summary>서버가 돌진 방향을 고정하고 이동과 접촉 판정에 쓸 경로를 각 화면에 예고합니다.</summary>
    /// <param name="duration">돌진을 시작하기 전 경로를 보여 줄 시간입니다. 단위는 초입니다.</param>
    private void BeginWindup(float duration)
    {
        BlockedByTerrain = false;
        body.linearVelocity = Vector2.zero;
        _direction = DirectionToTarget(duration);
        _chargeTarget = enemyTargeting.TargetComponent;
        _missedPlayer = _chargeTarget.TargetType == TargetType.Player;
        _state = ChargeState.Windup;
        _stateEndsAt = FieldSimulationTime.Seconds(this) + duration;
        enemyAnimation.SetFacingDirection(_direction);
        enemyAnimation.StopMovementAnimation();
        skillView.SetChargeMotion(_state, body.position, _direction * ChargeDistance, duration);
    }

    /// <summary>각 돌진이 끝나면 접촉 여부에 따라 서버 대기 시간과 각 화면의 제동 시간을 함께 정합니다.</summary>
    private void BeginRecovery()
    {
        body.linearVelocity = Vector2.zero;
        _remainingCharges--;
        _state = ChargeState.Recovery;
        // 피격 무적이나 시험 보호로 피해만 막힌 경우에는 접촉으로 인정합니다.
        float duration = recoveryDuration;
        if (_missedPlayer && _hitPlayers.Count == 0) duration += missedChargeRecoveryBonus;
        else if (_phase == 3 && _chargeTarget != null && _chargeTarget.TargetType == TargetType.Player)
            _remainingCharges = 0;
        _stateEndsAt = FieldSimulationTime.Seconds(this) + duration;
        enemyAnimation.StopMovementAnimation();
        skillView.SetChargeMotion(_state, body.position, _direction, duration);
    }
}
