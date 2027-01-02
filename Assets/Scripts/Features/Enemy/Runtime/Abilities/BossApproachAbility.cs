using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// 최종보스 컨트롤러가 선택한 도약과 근접 공격의 전진을 서버에서 처리합니다.
/// 1. 도약 전 지형을 확인하고 2·3페이즈에는 예상 발 위치가 착지 반경 안에 들어오는지 검사합니다.
///    도약이 시작되면 모든 화면에 고정된 경로와 시간을 전달합니다.
/// 2. 실제 착지 시 예고 범위에 발이 들어온 필드 플레이어에게 한 번씩만 피해를 줍니다.
/// 3. 근접 전진은 이동만 담당합니다. 두 동작 모두 별도의 몸통 접촉 피해를 차단합니다.
/// </summary>
[DisallowMultipleComponent]
public sealed class BossApproachAbility : EnemyAbility
{
    [Header("도약 거리와 체공")]
    [Tooltip("발 사이의 도약 최소 거리입니다. 1페이즈의 최대 거리는 공통 사거리 설정을 사용합니다.")]
    [SerializeField, Min(0f)] private float minimumDistance = 6f;
    [Tooltip("2페이즈에서 도약을 선택할 수 있는 최대 거리이자 실제 이동의 상한입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase2MaxDistance = 22f;
    [Tooltip("3페이즈에서 도약을 선택할 수 있는 최대 거리이자 실제 이동의 상한입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase3MaxDistance = 26f;
    [Tooltip("이 거리까지는 기본 체공 시간과 높이를 유지합니다. 발동 거리 대신 확정한 이동 거리로 계산합니다.")]
    [SerializeField, Min(0f)] private float baseLeapDistance = 12f;
    [Tooltip("기본 거리를 초과한 1유닛당 체공 시간에 더하는 초입니다. 준비와 착지 후 대기는 유지합니다.")]
    [SerializeField, Min(0f)] private float extraFlightSecondsPerUnit = .02f;
    [Tooltip("기본 거리를 초과한 1유닛당 시각적 정점에 더하는 높이입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float extraHeightPerUnit = .18f;
    [Tooltip("기본 거리에서 발을 뗀 뒤 땅에 닿을 때까지의 시간입니다. 준비와 착지 후 대기는 제외하며 단위는 초입니다.")]
    [SerializeField, Min(.01f)] private float baseFlightSeconds = .44f;
    [Tooltip("1페이즈에서 착지 원을 표시한 뒤 발을 뗄 때까지의 준비 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.01f)] private float phase1LeapAnticipation = .35f;
    [Tooltip("2페이즈에서 착지 원을 표시한 뒤 발을 뗄 때까지의 준비 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.01f)] private float phase2LeapAnticipation = .30f;
    [Tooltip("3페이즈에서 착지 원을 표시한 뒤 발을 뗄 때까지의 준비 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.01f)] private float phase3LeapAnticipation = .25f;
    [Tooltip("1페이즈 도약의 예고와 착지 피해에 사용하는 반경입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase1LandingRadius = 6f;
    [Tooltip("2페이즈 도약의 선택, 예고와 착지 피해에 사용하는 반경입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase2LandingRadius = 6.5f;
    [Tooltip("3페이즈 도약의 선택, 예고와 착지 피해에 사용하는 반경입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float landingRadius = 7f;
    [Tooltip("도약을 마친 순간 착지 범위 안의 플레이어에게 한 번씩 주는 피해량입니다.")]
    [SerializeField, Min(0)] private int landingDamage = 30;
    [Tooltip("1페이즈 도약 후 발을 딛고 다음 공격을 준비하는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase1LandingRecovery = .47f;
    [Tooltip("2페이즈 도약 후 접촉 피해를 막고 다음 공격까지 기다리는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase2LandingRecovery = .32f;
    [Tooltip("3페이즈 도약 후 접촉 피해를 막고 다음 공격까지 기다리는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase3LandingRecovery = .27f;
    [Tooltip("기본 거리 안에서 본체가 도달하는 높이입니다. 발 위치와 피해 반경에는 영향을 주지 않습니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float leapHeight = 3.2f;

    [Header("1페이즈 짧은 도약")]
    [Tooltip("근접에서 짧은 도약을 선택할 수 있는 발 사이의 최소·최대 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField] private Vector2 shortLeapRange = new(3f, 7f);
    [Tooltip("착지 원을 표시한 뒤 이륙까지 기다리는 초입니다.")]
    [SerializeField, Min(.01f)] private float shortLeapAnticipation = .65f;
    [Tooltip("짧은 도약의 체공 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.01f)] private float shortLeapFlight = .5f;
    [Tooltip("짧은 도약의 예고와 착지 타격에 공통으로 사용하는 반경입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float shortLeapRadius = 4f;
    [Tooltip("짧은 도약을 시작한 뒤 다시 짧게 뛸 수 있게 되기까지의 초입니다. 일반 도약과 기본 대기도 공유합니다.")]
    [SerializeField, Min(0f)] private float shortLeapCooldown = 7f;

    [Header("근접 공격 전진")]
    [SerializeField, Min(0f)] private float cleaveDistance = 3f;
    [Tooltip("첫 휘두르기 이후 가까운 대상과 이탈한 대상을 구분할 때 기본 공격 거리에 더할 값입니다. 실제 전진에는 사용하지 않습니다.")]
    [UnityEngine.Serialization.FormerlySerializedAs("backswingDistance")]
    [SerializeField, Min(0f)] private float followupRangeBonus = 4f;
    // 느린 준비 동작 중에는 발을 고정하고 타격 직전의 전진 시간만 일정하게 유지합니다.
    private const float StepDuration = .15f;

    // 착지마다 목록을 비워 재사용하고 발 콜라이더가 여럿인 플레이어도 한 번만 타격합니다.
    private readonly List<Collider2D> _landingHits = new(8);
    private readonly HashSet<TargetableComponent> _damagedPlayers = new();
    private EnemyHealth _health;
    private EnemyMovement _movement;
    private EnemyTargeting _targeting;
    private BossChargeAbility _charge;
    private BossStompAbility _stomp;
    private BossSkillNetworkView _view;
    private EnemyContactDamage _contact;
    private Rigidbody2D _body;
    private TargetableComponent _target;
    private NavMeshQueryFilter _filter;
    private Vector2 _origin;
    private Vector2 _travel;
    private double _startedAt;
    private bool _moving;
    private bool _leaping;
    private int _phase = 1;
    // 서버가 후보를 검사할 때 선택하고 발동하면 착지까지 유지합니다. 화면에는 도약 종류를 함께 보냅니다.
    internal bool IsShortLeap { get; private set; }
    private double _nextShortLeapTime;
    internal float ShortLeapRadius => shortLeapRadius;
    internal (float Takeoff, float Landing, float Duration, float Height) ShortLeapMotion =>
        (shortLeapAnticipation, shortLeapAnticipation + shortLeapFlight,
         shortLeapAnticipation + shortLeapFlight + phase1LandingRecovery, leapHeight * .6f);

    // 도약만 별도 능력으로 잠급니다. 한 걸음 전진할 때는 근접 능력이 모션과 타격을 관리합니다.
    public override bool IsExecuting => _leaping;
    public override bool ControlsMovement => true;
    internal override bool UsesAttackTrigger => false;
    private float MaxLeapDistance => _phase switch
    {
        2 => phase2MaxDistance,
        3 => phase3MaxDistance,
        _ => activationRange
    };

    // 서버는 도약 시작 시 확정한 이동 거리로 시간표를 한 번 정합니다. 착지 후 이동을 멈춰도 복귀가 끝날 때까지 유지합니다.
    private (float Takeoff, float Landing, float Duration, float Height) _leapMotion;

    /// <summary>서버의 발 위치 판정과 각 화면의 착지 예고가 같은 반경을 사용하도록 합니다.</summary>
    /// <param name="phase">서버는 행동 주기의 페이즈를, 원격 화면은 동기화된 연출 페이즈를 전달합니다.</param>
    /// <returns>해당 페이즈의 착지 반경입니다. 단위는 월드 유닛입니다.</returns>
    internal float GetLandingRadius(int phase) => phase switch
    {
        1 => phase1LandingRadius,
        2 => phase2LandingRadius,
        _ => landingRadius
    };

    /// <summary>
    /// 서버의 조준과 물리 이동, 각 화면의 도약 모션이 같은 시간표를 사용합니다.
    /// 기본 거리를 넘는 구간만 체공 시간과 높이에 반영해 준비와 복귀 자세의 길이는 유지합니다.
    /// </summary>
    /// <param name="phase">서버는 현재 행동의 페이즈를, 원격 화면은 동기화한 페이즈를 전달합니다.</param>
    /// <param name="distance">출발점부터 착지점까지의 수평 이동 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <returns>예고 시작부터 이륙·착지·동작 종료까지의 시간(초)과 본체의 최고 높이(월드 유닛)입니다.</returns>
    internal (float Takeoff, float Landing, float Duration, float Height) GetLeapMotion(int phase, float distance)
    {
        var (anticipation, recovery) = phase switch
        {
            1 => (phase1LeapAnticipation, phase1LandingRecovery),
            2 => (phase2LeapAnticipation, phase2LandingRecovery),
            _ => (phase3LeapAnticipation, phase3LandingRecovery)
        };
        float extraDistance = Mathf.Max(0f, distance - baseLeapDistance);
        // 준비와 복귀는 페이즈별로 고정하고 실제 이동 거리에 따라 두 시점 사이의 체공 시간만 늘립니다.
        float landingTime = anticipation + baseFlightSeconds + extraDistance * extraFlightSecondsPerUnit;
        return (anticipation, landingTime, landingTime + recovery, leapHeight + extraDistance * extraHeightPerUnit);
    }

    /// <summary>최종보스 컨트롤러가 행동 주기를 시작할 때 도약의 최대 거리, 착지 반경과 대기 시간을 정합니다.</summary>
    /// <param name="phase">다음 도약에 적용할 보스의 전투 페이즈입니다.</param>
    internal void SetPhase(int phase)
    {
        if (_phase != phase) IsShortLeap = false;
        _phase = phase;
    }

    /// <summary>서버가 근접 후보를 비교할 때만 짧은 도약을 검사합니다. 경로가 막히면 일반 도약 설정으로 돌아갑니다.</summary>
    /// <returns>1페이즈에서 짧은 도약을 시작할 수 있으면 true입니다.</returns>
    internal bool TrySelectShortLeap()
    {
        if (_phase != 1 || IsExecuting || IsOnCooldown || FieldSimulationTime.Seconds(this) < _nextShortLeapTime)
            return false;
        IsShortLeap = true;
        if (CanStartLeap()) return true;
        IsShortLeap = false;
        return false;
    }

    /// <summary>이번 선택에서 채택하지 않은 짧은 도약이 다음 원거리 도약에 남지 않게 합니다.</summary>
    internal void ClearLeapSelection()
    {
        if (!IsExecuting) IsShortLeap = false;
    }

    /// <summary>보스 본체의 이동과 지형 검사, 대상 관측 및 연출에 필요한 참조를 준비합니다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _health = GetComponentInParent<EnemyHealth>();
        _movement = GetComponent<EnemyMovement>();
        _targeting = GetComponent<EnemyTargeting>();
        _charge = GetComponent<BossChargeAbility>();
        _stomp = GetComponent<BossStompAbility>();
        _view = GetComponent<BossSkillNetworkView>();
        _contact = GetComponentInChildren<EnemyContactDamage>(true);
        _body = GetComponent<Rigidbody2D>();
    }

    /// <summary>도약과 전진은 보스의 이동 권한을 넘겨받을 수 있을 때만 시작합니다.</summary>
    private bool CanMove => isActiveAndEnabled && !_moving && !_leaping && _body != null && _body.simulated &&
        _targeting != null && _stomp != null &&
        (_body.constraints & RigidbodyConstraints2D.FreezePosition) == 0 &&
        _movement != null && _movement.CanHandMovementToPhysics(_body) &&
        _charge != null && _charge.isActiveAndEnabled && !_charge.IsExecuting;

    /// <summary>도약 거리는 몸통 크기의 영향을 받지 않도록 발 위치로 판단합니다.</summary>
    /// <param name="targetColliders">공통 컨트롤러가 전달하며 도약에서는 사용하지 않습니다.</param>
    /// <returns>공격 가능한 플레이어가 최소 거리와 최대 거리 사이에 있으면 true입니다.</returns>
    public override bool IsInRange(Collider2D[] targetColliders)
    {
        var player = _targeting != null ? _targeting.TargetComponent : null;
        if (player == null || !player.CanBeTargeted || player.TargetType != TargetType.Player || _body == null)
            return false;

        float squaredDistance = ((Vector2)player.transform.position - _body.position).sqrMagnitude;
        if (IsShortLeap)
            return _phase == 1 && squaredDistance >= shortLeapRange.x * shortLeapRange.x &&
                   squaredDistance <= shortLeapRange.y * shortLeapRange.y;
        return squaredDistance >= minimumDistance * minimumDistance && squaredDistance <= MaxLeapDistance * MaxLeapDistance;
    }

    /// <summary>컨트롤러가 도약을 선택하기 전에 예측한 착지점까지의 전체 경로를 검사합니다.</summary>
    /// <returns>유효한 착지점까지 지형과 보행면 경계에 막히지 않고 이동할 수 있으면 true입니다.</returns>
    internal bool CanStartLeap()
    {
        if (!CheckCondition(IsInRange(_targeting?.TargetColliders))) return false;
        Vector2 travel = CalculateTravel(_targeting.TargetComponent);
        return travel != Vector2.zero && !_charge.IsPathBlocked(travel, _movement.GetNavigationFilter(gameObject.scene));
    }

    /// <summary>
    /// 보스 주위를 도는 플레이어는 접선 방향으로 계속 멀어지지 않으므로 현재 회전 속도로 착지 방향을 예측합니다.
    /// 직선 이동은 발 위치를 앞질러 조준합니다. 출발 후에는 어느 경우에도 착지점을 갱신하지 않습니다.
    /// </summary>
    /// <param name="offset">보스에서 플레이어 발까지의 월드 변위입니다.</param>
    /// <param name="velocity">예고 직전의 초당 보행 속도입니다.</param>
    /// <returns>이동 가능한 3~5유닛의 변위입니다. 보스 뒤로 지나가거나 멀리 벗어나는 대상은 영벡터로 제외합니다.</returns>
    private Vector2 PredictShortLeap(Vector2 offset, Vector2 velocity)
    {
        float distance = offset.magnitude;
        if (distance < .01f) return Vector2.zero;
        var axis = offset / distance;
        float across = Vector2.Dot(velocity, Vector2.Perpendicular(axis));
        float away = Vector2.Dot(velocity, axis);
        float time = ShortLeapMotion.Landing;
        Vector2 aim = offset + velocity * time;
        if (Mathf.Abs(across) > Mathf.Abs(away))
        {
            float angle = across * time / distance;
            aim = (axis * Mathf.Cos(angle) + Vector2.Perpendicular(axis) * Mathf.Sin(angle)) * distance;
        }
        else if (Vector2.Dot(aim, axis) <= 0f) return Vector2.zero;

        var travel = aim.normalized * Mathf.Clamp(aim.magnitude, 3f, 5f);
        return (aim - travel).sqrMagnitude <= shortLeapRadius * shortLeapRadius ? travel : Vector2.zero;
    }

    /// <summary>능력을 직접 사용할 때에도 도약 선택과 같은 조건으로 착지점까지 검사합니다.</summary>
    /// <returns>도약 이동과 모션 동기화를 시작할 수 있으면 true입니다.</returns>
    public override bool CheckCondition() => CanStartLeap();

    /// <summary>컨트롤러가 구한 거리를 재사용합니다. 실제 구간별 지형 검사는 이동 직전에 수행합니다.</summary>
    /// <param name="isInTargetRange">발 위치가 도약 거리 안에 있는지 나타냅니다.</param>
    /// <returns>거리와 이동 및 표시 조건을 모두 만족하면 true입니다.</returns>
    public override bool CheckCondition(bool isInTargetRange) =>
        isInTargetRange && CanMove && _health != null && !_health.IsDead && _view != null && _view.IsSpawned;

    /// <summary>플레이어의 최근 보행 속도를 반영하되 지나치게 먼 지점으로 도약하지 않도록 제한합니다.</summary>
    /// <param name="player">도약을 시작할 때 관측한 전투 대상입니다.</param>
    /// <returns>출발점에서 착지점까지의 월드 변위입니다. 이동이 없거나 2·3페이즈에서 빗나갈 것으로 예상되면 영벡터입니다.</returns>
    private Vector2 CalculateTravel(TargetableComponent player)
    {
        Vector2 offset = (Vector2)player.transform.position - _body.position;
        Vector2 velocity = _stomp.GetTargetVelocity(player);
        if (IsShortLeap) return PredictShortLeap(offset, velocity);
        float baseLandingTime = GetLeapMotion(_phase, 0f).Landing;
        // 기본 도약은 기존처럼 최대 7유닛까지 내다보고 예상 발 위치보다 1유닛 앞에 멈춥니다.
        Vector2 aim = offset + Vector2.ClampMagnitude(velocity * baseLandingTime, 7f);
        Vector2 travel = LimitTravel(aim);
        // 장거리 도약은 체공이 늘어난 동안의 보행만 한 번 더 반영합니다. 예고 이후에는 대상을 따라가지 않습니다.
        float extraFlight = GetLeapMotion(_phase, travel.magnitude).Landing - baseLandingTime;
        if (extraFlight > 0f) travel = LimitTravel(aim + velocity * extraFlight);

        if (_phase is 2 or 3)
        {
            // 플레이어의 예상 발 위치에는 보스의 이동 제한을 적용하지 않습니다. 지금 속도로 계속 걸어도
            // 반경 밖이라면 도약을 건너뛰고 컨트롤러가 이번 행동에서 다른 공격을 고르게 합니다.
            float radius = GetLandingRadius(_phase);
            Vector2 displacement = velocity * GetLeapMotion(_phase, travel.magnitude).Landing;
            if ((offset + displacement - travel).sqrMagnitude > radius * radius) return Vector2.zero;
        }
        return travel;

        Vector2 LimitTravel(Vector2 target) =>
            Vector2.ClampMagnitude(Vector2.MoveTowards(target, Vector2.zero, 1f), MaxLeapDistance);
    }

    /// <summary>도약 시작 시 관측한 보행 방향으로 착지점을 약간 앞당기고 이후에는 추적하지 않습니다.</summary>
    /// <returns>지면 이동과 도약 동기화를 시작했으면 true입니다. 대상이나 착지점이 사라지면 재사용 대기 없이 취소합니다.</returns>
    protected override bool Activate()
    {
        var player = _targeting.TargetComponent;
        if (player == null) return false;
        Vector2 travel = CalculateTravel(player);
        if (travel == Vector2.zero) return false;

        BeginMovement(player, travel, true);
        if (IsShortLeap) _nextShortLeapTime = _startedAt + shortLeapCooldown;
        var state = IsShortLeap ? BossChargeAbility.ChargeState.ShortLeap : BossChargeAbility.ChargeState.Leap;
        _view.SetChargeMotion(state, _origin, _travel, _leapMotion.Duration);
        return true;
    }

    /// <summary>근접 능력이 첫 공격 이후의 분기를 정할 때 사용하는 추가 표면 거리입니다.</summary>
    internal float FollowupRangeBonus => followupRangeBonus;

    /// <summary>첫 휘두르기를 위해 플레이어에게 전진할 수 있는 최대 거리입니다. 이동할 수 없거나 시설을 공격하면 0입니다.</summary>
    internal float CleaveStepDistance => CanMove && _targeting.TargetComponent != null &&
        _targeting.TargetComponent.TargetType == TargetType.Player ? cleaveDistance : 0f;

    /// <summary>서버가 휘두르기를 시작할 때 전진 방향을 고정하고 접촉 피해를 막습니다. 내려찍기에는 전진하지 않습니다.</summary>
    /// <param name="preparationDelay">전진하기 전에 발을 고정할 시간입니다. 단위는 초입니다.</param>
    internal void BeginStep(float preparationDelay)
    {
        float range = CleaveStepDistance;
        if (range <= 0f || !CanAdvanceAbility) return;
        var player = _targeting.TargetComponent;
        Vector2 offset = (Vector2)player.transform.position - _body.position;
        BeginMovement(player, Vector2.ClampMagnitude(offset, range), false);
        _startedAt += preparationDelay;
    }

    /// <summary>서버가 선택한 지면 경로를 고정하고 내비게이션에서 물리 이동으로 제어권을 넘깁니다.</summary>
    /// <param name="player">이동 중 유효성을 계속 확인할 원래 대상입니다.</param>
    /// <param name="travel">시작 위치에서 목표 지점까지의 월드 변위입니다.</param>
    /// <param name="leap">도약이면 true이며 일반 전진과 달리 착지까지 행동을 잠급니다.</param>
    private void BeginMovement(TargetableComponent player, Vector2 travel, bool leap)
    {
        _target = player;
        _origin = _body.position;
        _travel = travel;
        _startedAt = FieldSimulationTime.Seconds(this);
        _leaping = leap;
        if (leap) _leapMotion = IsShortLeap ? ShortLeapMotion : GetLeapMotion(_phase, travel.magnitude);
        _moving = true;
        _filter = _movement.GetNavigationFilter(gameObject.scene);
        _movement.BeginPhysicsMovement(_body, RigidbodyType2D.Kinematic);
        if (_contact != null) _contact.SuppressContactDamage = true;
    }

    /// <summary>서버가 도약 모션의 착지 시각과 같은 필드 시각으로 발 위치를 갱신합니다.</summary>
    private void FixedUpdate()
    {
        if ((!_moving && !_leaping) || !CanAdvanceAbility) return;
        if (_leaping && (_health == null || _health.IsDead))
        {
            CancelMovement();
            return;
        }

        float elapsed = (float)(FieldSimulationTime.Seconds(this) - _startedAt);
        float fraction = _leaping
            ? Mathf.InverseLerp(_leapMotion.Takeoff, _leapMotion.Landing, elapsed)
            : Mathf.Clamp01(elapsed / StepDuration);
        if (_moving && fraction > 0f)
        {
            Vector2 point = _origin + _travel * fraction;
            // 근접 전진만 몸통 앞에서 멈춥니다. 도약은 발이 예고한 지점까지 도달해야 피해를 줍니다.
            // 출발 후 지형이 막히거나 대상이 사라지면 멀리 남은 예고와 타격을 함께 취소합니다.
            if (_target == null || !_target.CanBeTargeted || _target != _targeting.TargetComponent ||
                (!_leaping && IsInRange(_targeting.TargetColliders, .45f)) ||
                _charge.IsPathBlocked(point - _body.position, _filter))
            {
                if (_leaping) CancelMovement();
                else StopTravel();
                return;
            }

            _body.position = point;
            transform.position = new Vector3(point.x, point.y, transform.position.z);
            if (fraction >= 1f) CompleteTravel();
        }

        // 착지 자세를 끝낼 때까지 도약의 대상과 접촉 피해 억제를 유지합니다.
        // 잠금을 해제한 뒤 컨트롤러가 원래 대상의 위치를 다시 읽고 후속타를 결정합니다.
        if (_leaping && elapsed >= _leapMotion.Duration) CancelMovement();
    }

    /// <summary>
    /// 서버가 이동 마지막 프레임에서 호출합니다. 이동을 먼저 종료해 피해 처리 도중 같은 착지를 반복하지 않습니다.
    /// 근접 전진은 타격을 근접 능력에 맡기고, 도약은 예고한 위치에 도착한 경우에만 발 위치를 검사합니다.
    /// </summary>
    private void CompleteTravel()
    {
        if (!_moving) return;
        StopTravel();
        if (!_leaping) return;

        Vector2 center = _origin + _travel;
        if (!CanAdvanceAbility || _health == null || _health.IsDead || _travel == Vector2.zero || _body.position != center)
        {
            CancelMovement();
            return;
        }

        if (landingDamage <= 0) return;
        _landingHits.Clear();
        _damagedPlayers.Clear();
        float radius = IsShortLeap ? shortLeapRadius : GetLandingRadius(_phase);
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(
            center, radius, EnemyAreaTargetRules.PlayerFeetFilter, _landingHits);
        float radiusSquared = radius * radius;
        foreach (var hit in _landingHits)
        {
            // 앞선 피해로 전투가 끝나거나 도약이 취소되면 나머지 대상에게 피해를 전달하지 않습니다.
            if (!_leaping || !CanAdvanceAbility || _health == null || _health.IsDead) return;
            if (!TryGetFieldPlayer(hit, out var player) ||
                !EnemyAreaTargetRules.IsHitByGroundCircle(player, hit, center, radiusSquared) ||
                !_damagedPlayers.Add(player)) continue;
            player.TryApplyDamage(landingDamage, _health);
        }
    }

    /// <summary>타격 이벤트가 먼저 도착해도 실제 발이 도달한 위치에서 멈춥니다.</summary>
    internal void StopTravel()
    {
        if (!_moving) return;
        _moving = false;
        _movement.EndPhysicsMovement();
    }

    /// <summary>연타 종료, 도약 완료, 탈진 및 비활성화 시 남은 이동과 접촉 억제를 해제합니다.</summary>
    internal void CancelMovement()
    {
        StopTravel();
        if (_leaping && _view != null) _view.ClearChargeMotion();
        _leaping = false;
        IsShortLeap = false;
        _target = null;
        if (_contact != null) _contact.SuppressContactDamage = false;
    }

    private void OnDisable()
    {
        CancelMovement();
        _nextShortLeapTime = 0d;
    }
}
