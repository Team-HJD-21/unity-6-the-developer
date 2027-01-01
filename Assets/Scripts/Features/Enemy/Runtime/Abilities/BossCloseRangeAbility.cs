using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 보스가 공격을 시작하면 이동을 잠그고 타격 애니메이션 이벤트에서 근접 또는 지면 공격을 실행합니다.
/// 첫 휘두르기 뒤에는 서버가 플레이어의 이탈 방향에 맞춰 다음 균열을 고르고, 각 화면과 같은 배치로 판정합니다.
/// 근접 공격은 휘두르는 각도와 거리를 확인하고, 지면 공격은 공통 규칙으로 발 위치와 필드 참여도 확인합니다.
/// 여러 콜라이더로 감지된 대상에는 같은 타격의 피해를 한 번만 전달합니다.
/// </summary>
public class BossCloseRangeAbility : EnemyCloseRangeAbility
{
    // Inspector 설정과 제작 참조
    [Header("지면 공격 반경 / 근접 공격 각도")]
    [SerializeField, Min(0.1f)] private float sweepRadius = 3f;
    [SerializeField, Range(1f, 360f)] private float sweepAngle = 180f;
    [SerializeField] private LayerMask damageLayers;
    [SerializeField] private BossSkillNetworkView groundAttackView;

    [Header("최종보스 전진과 내려찍기")]
    [SerializeField] private BossApproachAbility approachAbility;
    [Tooltip("발 위치에서 시작하는 내려찍기 균열의 기본 길이와 폭입니다. 근접 연계의 2·3페이즈에서는 길이만 바뀝니다. 단위는 월드 유닛입니다.")]
    [SerializeField] private Vector2 slamSize = new(8f, 2.6f);
    [Tooltip("1페이즈에서 첫 휘두르기를 사용한 뒤의 기본 재사용 간격입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float openingComboInterval = 1.15f;

    [Tooltip("2페이즈의 일반 연타 간격입니다. 휘두르기에서 회피 대응으로 전환하면 별도 예고 시간을 사용합니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase2ComboInterval = 1.25f;
    [Tooltip("2페이즈에서 플레이어를 향한 내려찍기를 시작한 후 지면이 갈라져 피해를 주기까지의 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.2f)] private float phase2SlamWindup = .55f;
    [Tooltip("2페이즈에서 플레이어에게 내려찍기를 시도하고 피해를 판정하는 전방 균열의 길이입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase2SlamLength = 12f;

    [Tooltip("2페이즈 단독 내려찍기의 정면 길이와 전체 폭입니다. 단위는 월드 유닛입니다.")]
    [SerializeField] private Vector2 phase2RangedSlamSize = new(18f, 4f);
    [Tooltip("단독 내려찍기의 방향을 고정하고 지면을 타격할 때까지의 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.2f)] private float phase2RangedSlamWindup = .65f;

    [Header("첫 휘두르기 이후 회피 대응")]
    [Tooltip("플레이어의 현재 위치와 타격 예상 위치까지 허용하는 직선 및 부채꼴 각 갈래의 길이입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float followupSlamLength = 28f;
    [Tooltip("부채꼴의 중앙과 각 옆 갈래 사이의 각도입니다. 단위는 도입니다.")]
    [SerializeField, Range(1f, 90f)] private float fanSlamAngle = 20f;
    [Tooltip("1페이즈에서 회피 대응 균열을 고정한 뒤 피해를 주기까지의 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.2f)] private float phase1FollowupWindup = .7f;

    [Header("3페이즈 근접 연타와 세 갈래 균열")]
    [Tooltip("3페이즈의 일반 연타 간격입니다. 휘두르기에서 회피 대응으로 전환하면 별도 예고 시간을 사용합니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase3ComboInterval = 1.15f;
    [Tooltip("내려찍기 시작부터 세 갈래 균열이 동시에 타격할 때까지의 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.2f)] private float phase3SlamWindup = .5f;
    [Tooltip("내려찍기 발동 거리와 중앙 균열의 길이입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase3SlamLength = 14f;
    [Tooltip("3페이즈 직선 균열의 크기입니다. 후퇴 대응 시에는 이 폭과 별도의 회피 대응 길이를 사용합니다.")]
    [SerializeField] private Vector2 phase3RangedSlamSize = new(26f, 4f);
    [Tooltip("중앙 균열 양옆에 펼칠 각 균열의 길이입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float phase3SideSlamLength = 9f;
    [Tooltip("중앙 균열에서 좌우로 각각 벌어지는 각도입니다. 단위는 도입니다.")]
    [SerializeField, Range(0f, 90f)] private float phase3SideSlamAngle = 35f;

    // 컨트롤러가 페이즈 진입 시 지정합니다. 진행 중인 연타가 끝나기 전에는 다음 페이즈의 수치를 적용하지 않습니다.
    internal int Phase { get; set; }

    // Attack 상태 배속 0.9, 클립의 2/12초에 있는 피해 이벤트를 기준으로 전진 시작과 준비 시간을 맞춥니다.
    private const float BaseHitDelay = (2f / 12f) / .9f;
    // 서버가 일반 연타 순서와 다른 내려찍기를 선택할 때만 설정하고, 공격이 끝나거나 취소되면 비웁니다.
    internal BossSkill? SlamOverride { get; set; }
    internal BossSkill MeleeSkill => SlamOverride ?? (ComboHitIndex switch
    {
        1 when PlayerAttackDirection != Vector2.zero => BossSkill.FissureSlam,
        1 => BossSkill.Slam,
        _ => BossSkill.Cleave
    });
    private bool IsSlam => ComboHitIndex == 1 || SlamOverride.HasValue;
    private float HitDelay => BaseHitDelay / GetWindupSpeed(Phase, MeleeSkill);
    private Vector2 SlamSize => GetSlamSize(Phase);

    // 보스도 첫 타에 앞으로 움직이므로 플레이어의 실제 변위만 비교할 수 있게 시전 때 발 위치를 기록합니다.
    private Vector2 _cleaveTargetPosition;
    private Vector2 _followupDirection;

    /// <summary>서버와 원격 화면이 같은 공격 클립의 피해 이벤트까지 적용할 배속을 구합니다.</summary>
    /// <param name="phase">서버가 공격을 시작한 페이즈입니다.</param>
    /// <param name="skill">서버에서 확정한 근접 모션과 균열 종류입니다.</param>
    /// <returns>공격 상태에만 적용할 배속입니다. 2·3페이즈의 시설 공격은 원래 속도를 사용합니다.</returns>
    internal float GetWindupSpeed(int phase, BossSkill skill)
    {
        float windup = skill switch
        {
            BossSkill.RetreatSlam or BossSkill.FanSlam => FollowupWindup(phase),
            BossSkill.RangedSlam => phase == 3 ? phase3SlamWindup : phase2RangedSlamWindup,
            BossSkill.FissureSlam => phase == 3 ? phase3SlamWindup : phase2SlamWindup,
            _ => 0f
        };
        if (windup > 0f) return BaseHitDelay / Mathf.Max(BaseHitDelay, windup);
        return phase == 1 ? .6f : 1f;
    }

    private float FollowupWindup(int phase) => phase switch
    {
        1 => phase1FollowupWindup,
        2 => phase2RangedSlamWindup,
        _ => phase3SlamWindup
    };

    /// <summary>첫 타 이후 플레이어가 보스 뒤로 넘어갔는지 처음 고정한 축으로 확인합니다.</summary>
    /// <param name="position">후속 공격을 고를 때의 플레이어 발 위치입니다.</param>
    /// <returns>처음 휘두른 방향의 반대쪽으로 넘어갔으면 true입니다.</returns>
    internal bool IsBehindSwing(Vector2 position) =>
        Vector2.Dot(position - (Vector2)transform.position, PlayerAttackDirection) < 0f;

    /// <summary>
    /// 서버가 첫 휘두르기를 끝내고 같은 플레이어의 회피에 내려찍기로 대응할 때 호출합니다.
    /// 첫 타의 축에서 이동 방향을 구분하고 타격 예상 지점을 한 번만 조준합니다. 예고 중에는 다시 추적하지 않습니다.
    /// </summary>
    /// <param name="position">플레이어 발의 현재 월드 좌표입니다.</param>
    /// <param name="velocity">필드 시간 초당 보행 속도입니다. 대시 중이거나 표본이 없으면 영벡터입니다.</param>
    /// <returns>다음 공격을 내려찍기로 확정하면 true입니다. 닿지 않거나 뒤로 넘어간 대상은 연계를 종료합니다.</returns>
    internal bool TryPrepareFollowupSlam(Vector2 position, Vector2 velocity)
    {
        if (ComboHitIndex != 1 || PlayerAttackDirection == Vector2.zero) return false;
        Vector2 offset = position - (Vector2)transform.position;
        Vector2 predicted = offset + velocity * FollowupWindup(Phase);
        float rangeSquared = followupSlamLength * followupSlamLength;
        if (offset.sqrMagnitude > rangeSquared || predicted.sqrMagnitude > rangeSquared ||
            Vector2.Dot(offset, predicted) <= 0f) return false;

        // 옆으로 피한 뒤의 새 시선으로 비교하면 측면 이동도 후퇴로 잘못 분류됩니다.
        Vector2 travel = position - _cleaveTargetPosition;
        float forward = Vector2.Dot(travel, PlayerAttackDirection);
        float lateral = Mathf.Abs(Vector2.Dot(travel, Vector2.Perpendicular(PlayerAttackDirection)));
        bool sidestepped = lateral > Mathf.Abs(forward);
        if (!sidestepped && forward <= 0f) return false;

        _followupDirection = predicted.normalized;
        SlamOverride = sidestepped ? BossSkill.FanSlam : BossSkill.RetreatSlam;
        // 첫 타의 남은 대기만 회피 대응 예고로 대체합니다. 이번 내려찍기가 끝나면 연계를 종료합니다.
        ResetCooldown();
        return true;
    }

    /// <summary>서버의 발동 거리와 피해 판정, 각 화면의 균열 크기에 같은 설정을 사용합니다.</summary>
    /// <param name="phase">공격을 시작한 페이즈입니다. 원격 화면에서는 동기화된 포효 정보로 결정합니다.</param>
    /// <returns>전방 길이와 좌우 전체 폭입니다. 단위는 월드 유닛입니다.</returns>
    internal Vector2 GetSlamSize(int phase) => phase switch
    {
        2 => new Vector2(phase2SlamLength, slamSize.y),
        3 => new Vector2(phase3SlamLength, slamSize.y),
        _ => slamSize
    };

    private Vector2 RangedSlamSize(int phase) => phase == 3 ? phase3RangedSlamSize : phase2RangedSlamSize;

    /// <summary>서버가 긴 내려찍기를 선택하기 전에 현재 속도로 계속 이동해도 타격 순간에 정면 균열 안에 있을지 검사합니다.</summary>
    /// <param name="distance">현재 두 발 사이의 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="retreatSpeed">멀어지는 쪽을 양수로 하는 초당 전후 이동량입니다.</param>
    /// <param name="lateralSpeed">공격 축을 가로지르는 초당 이동량의 절댓값입니다.</param>
    /// <returns>현재 사거리와 예측 범위를 모두 만족하면 true입니다. 시전 후에는 방향을 갱신하지 않습니다.</returns>
    internal bool CanReachWithRangedSlam(float distance, float retreatSpeed, float lateralSpeed)
    {
        Vector2 size = RangedSlamSize(Phase);
        float windup = Phase == 3 ? phase3SlamWindup : phase2RangedSlamWindup;
        float forward = distance + retreatSpeed * windup;
        return distance <= size.x && forward >= 0f && forward <= size.x && lateralSpeed * windup <= size.y * .5f;
    }

    /// <summary>지면 예고와 발 위치 판정에 함께 쓰는 단일 균열의 월드 영역입니다. 방향이 없으면 표시와 피해를 생략합니다.</summary>
    internal readonly struct SlamFissure
    {
        public readonly Vector2 Center;
        public readonly Vector2 Direction;
        public readonly Vector2 Size;
        public readonly float Angle;

        public SlamFissure(Vector2 origin, Vector2 direction, Vector2 size)
        {
            Center = origin + direction * (size.x * .5f);
            Direction = direction;
            Size = size;
            Angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        }
    }

    /// <summary>서버와 각 화면이 공격 시작 시 고정한 축을 기준으로 같은 균열을 배치합니다.</summary>
    /// <param name="phase">내려찍기를 시작한 페이즈입니다.</param>
    /// <param name="origin">서버에서 공격을 시작한 보스의 발 위치입니다.</param>
    /// <param name="direction">공격 시작 시 플레이어를 향한 방향입니다. 시설 공격에는 방향이 없습니다.</param>
    /// <param name="skill">서버가 선택한 직선, 부채꼴 또는 근거리 마무리 모션입니다.</param>
    /// <returns>정면과 좌우 균열입니다. 없는 갈래는 기본값으로 두어 표시와 판정을 모두 생략합니다.</returns>
    internal (SlamFissure Center, SlamFissure Left, SlamFissure Right) GetSlamFissures(
        int phase, Vector2 origin, Vector2 direction, BossSkill skill)
    {
        if (direction == Vector2.zero) return default;
        direction.Normalize();
        var size = skill switch
        {
            BossSkill.RetreatSlam => new Vector2(followupSlamLength, RangedSlamSize(phase).y),
            BossSkill.FanSlam => new Vector2(followupSlamLength, slamSize.y),
            BossSkill.RangedSlam => RangedSlamSize(phase),
            _ => GetSlamSize(phase)
        };
        var room = TryGetComponent<BossStompAbility>(out var stomp) ? stomp.RoomBounds() : null;
        var center = MakeLane(direction, size);
        if (center.Direction == Vector2.zero) return default;
        bool fan = skill == BossSkill.FanSlam;
        if (!fan && (phase != 3 || skill != BossSkill.FissureSlam)) return (center, default, default);

        Vector2 sideSize = fan ? size : new Vector2(phase3SideSlamLength, slamSize.y);
        float angle = (fan ? fanSlamAngle : phase3SideSlamAngle) * Mathf.Deg2Rad;
        Vector2 forward = direction * Mathf.Cos(angle);
        Vector2 lateral = Vector2.Perpendicular(direction) * Mathf.Sin(angle);
        return (center, MakeLane(forward + lateral, sideSize), MakeLane(forward - lateral, sideSize));

        // 양옆 폭까지 내벽 안에 들어오는 구간만 남깁니다. 예고와 피해, 솟는 뿌리가 같은 길이를 사용합니다.
        SlamFissure MakeLane(Vector2 axis, Vector2 dimensions)
        {
            if (!room.HasValue) return new SlamFissure(origin, axis, dimensions);
            Vector2 halfWidth = new Vector2(Mathf.Abs(axis.y), Mathf.Abs(axis.x)) * (dimensions.y * .5f);
            Vector2 min = (Vector2)room.Value.min + halfWidth;
            Vector2 max = (Vector2)room.Value.max - halfWidth;
            float start = 0f, end = dimensions.x;
            for (int i = 0; i < 2; i++)
            {
                if (Mathf.Abs(axis[i]) < .00001f)
                {
                    if (origin[i] < min[i] || origin[i] > max[i]) return default;
                    continue;
                }
                float near = (min[i] - origin[i]) / axis[i];
                float far = (max[i] - origin[i]) / axis[i];
                start = Mathf.Max(start, Mathf.Min(near, far));
                end = Mathf.Min(end, Mathf.Max(near, far));
            }
            if (end <= start) return default;
            dimensions.x = end - start;
            return new SlamFissure(origin + axis * start, axis, dimensions);
        }
    }

    // 플레이어에게 휘두를 때만 페이즈별 간격을 적용합니다. 시설 공격과 내려찍기는 기본 간격을 유지합니다.
    protected override float AttackCooldown => !IsSlam && PlayerAttackDirection != Vector2.zero
        ? Phase switch
        {
            1 => Mathf.Min(openingComboInterval, base.AttackCooldown),
            2 => Mathf.Min(phase2ComboInterval, base.AttackCooldown),
            3 => Mathf.Min(phase3ComboInterval, base.AttackCooldown),
            _ => base.AttackCooldown
        }
        : base.AttackCooldown;

    /// <summary>서버가 시전할 때 고정한 조준 방향입니다. 첫 휘두르기의 방향은 다음 타격을 선택할 때까지 보존합니다.</summary>
    internal Vector2 PlayerAttackDirection { get; private set; }
    private Vector2 _slamOrigin;

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _hits = new(32);
    private readonly HashSet<TargetableComponent> _damaged = new();
    private ContactFilter2D _filter;
    // 초기화 시 지면 타격용으로만 상체 레이어를 발 레이어로 교체합니다. 근접 공격은 기존 필터를 유지합니다.
    private ContactFilter2D _areaFilter;
    // 시설과 일반 몸통 공격에만 기존 콜라이더 중심 기준의 방향을 사용합니다.
    private Vector2 _attackDirection;
    private Vector2 _groundAttackCenter;
    private int _groundAttackCount;
    private int _groundAttackSeed;
    private bool _isExecuting;
    private bool _hitPending;
    private bool _hitDeferred;
    private bool _finishDeferred;

    /// <summary>근접 공격이 진행 중인지 반환한다.</summary>
    public override bool IsExecuting => _isExecuting;
    /// <summary>
    /// 첫 휘두르기는 0, 이후 내려찍기는 1입니다. 종료나 취소 시 0으로 돌아옵니다.
    /// </summary>
    internal int ComboHitIndex { get; set; }

    /// <summary>최종보스가 페이즈 진입 시 지정하는 내려찍기의 추가 사거리입니다. 단위는 월드 유닛입니다.</summary>
    internal float SlamReachBonus { get; set; }
    private float MeleeRange => ComboHitIndex == 1 ? activationRange + SlamReachBonus : activationRange;

    /// <summary>첫 타 이후 대상이 가까이 남았는지 확인합니다. 보스의 키 때문에 몸통은 가까워도 발이 균열 끝을 넘을 수 있습니다.</summary>
    /// <param name="targetColliders">처음 휘두르기를 시작한 플레이어의 콜라이더입니다.</param>
    /// <returns>몸통 간격이 근접 기준 이내이고, 후속타가 있는 페이즈라면 내려찍기도 닿을 때 true입니다.</returns>
    internal bool IsInCloseFollowupRange(Collider2D[] targetColliders)
    {
        float closeRange = activationRange + (approachAbility != null ? approachAbility.FollowupRangeBonus : 0f);
        return IsInRange(targetColliders, closeRange) && (Phase == 1 || IsInRange(targetColliders));
    }

    /// <summary>플레이어에게 전진할 수 있는 거리와 내려찍기 균열의 길이를 발동 판단에만 포함합니다.</summary>
    /// <param name="targetColliders">배정 대상의 콜라이더 목록입니다.</param>
    /// <returns>기존 근접 범위 또는 해당 타격으로 접근 가능한 범위 안에 있으면 true입니다.</returns>
    public override bool IsInRange(Collider2D[] targetColliders)
    {
        if (approachAbility == null || !TryGetTarget(out var target) || target.TargetType != TargetType.Player)
            return IsInRange(targetColliders, MeleeRange);

        if (SlamOverride.HasValue)
        {
            float reach = SlamOverride == BossSkill.RangedSlam ? RangedSlamSize(Phase).x : followupSlamLength;
            return ((Vector2)(target.transform.position - transform.position)).sqrMagnitude <= reach * reach;
        }
        if (ComboHitIndex == 1)
            return ((Vector2)(target.transform.position - transform.position)).sqrMagnitude <= SlamSize.x * SlamSize.x ||
                   IsInRange(targetColliders, MeleeRange);
        return IsInRange(targetColliders, activationRange + approachAbility.CleaveStepDistance);
    }

    // 페이즈가 바뀌면 최종보스 컨트롤러가 현재 단계의 추가 피해를 덮어씁니다.
    internal int BonusDamage { get; set; }
    protected override int AttackDamage => base.AttackDamage + BonusDamage;
    protected BossSkillNetworkView GroundAttackView => groundAttackView;
    protected float SweepRadius => sweepRadius;
    protected virtual bool UsesGroundAttack => groundAttackView != null;

    // 파생 클래스 공통 처리
    /// <summary>파생 능력에서 공격 종료 후 필요한 상태를 정리한다.</summary>
    protected virtual void OnAttackFinished() { }

    /// <summary>기본 지면 공격은 자신의 위치를 중심으로 예고한다.</summary>
    protected virtual void BeginGroundAttack() => ShowGroundWarning(transform.position);

    /// <summary>타격에 사용할 중심과 가시 배치를 저장하고 같은 위치를 예고한다.</summary>
    protected void ShowGroundWarning(Vector2 center, int count = 1, int layout = 0)
    {
        if (!_hitPending) return;
        _groundAttackCenter = center;
        _groundAttackCount = count;
        _groundAttackSeed = layout;
        groundAttackView.ShowWarning(center, sweepRadius, count, layout);
    }

    // Unity 생명주기
    /// <summary>능력이 초기화될 때 같은 피해 레이어에서 근접 공격과 지면 공격에 사용할 필터를 각각 준비합니다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _filter = new ContactFilter2D { useTriggers = true, useLayerMask = true, layerMask = damageLayers };
        _areaFilter = EnemyAreaTargetRules.CreateGroundAttackFilter(damageLayers);
    }

    /// <summary>필드 정지 중 보류한 타격과 종료를 재개 시 순서대로 처리한다.</summary>
    protected virtual void Update()
    {
        if (!CanAdvanceAbility)
            return;

        if (_hitDeferred)
            OnBossMeleeHit();
        if (_finishDeferred)
            OnBossMeleeAttackFinished();
    }

    /// <summary>비활성화할 때 연타 순서와 타격 상태를 지워 뒤늦은 모션 이벤트의 피해를 막습니다.</summary>
    protected virtual void OnDisable()
    {
        ComboHitIndex = 0;
        ResetAttack();
    }

    // 근접 타격과 범위 피해
    /// <summary>공격을 시작한 서버만 정면 범위의 유효 대상을 한 번씩 타격한다.</summary>
    public void OnBossMeleeHit()
    {
        if (!isActiveAndEnabled || !HasAbilityAuthority || !_isExecuting || !_hitPending)
            return;

        if (!CanAdvanceAbility)
        {
            _hitDeferred = true;
            return;
        }

        _hitDeferred = false;
        _hitPending = false;

        // 지면 공격은 예고한 위치를 그대로 타격한다. 휘두르기는 현재 몸통 위치에서 시작한다.
        _damaged.Clear();
        _filter.layerMask = damageLayers;
        if (UsesGroundAttack)
        {
            // 예고 전에 대상이 사라지거나 타격 이벤트가 먼저 도착하면 피해도 생략한다.
            if (_groundAttackCount == 0) return;
            groundAttackView.HideWarning();
            groundAttackView.PlayGroundRupture(_groundAttackCenter, sweepRadius, _groundAttackCount, _groundAttackSeed);
            for (int i = 0; i < _groundAttackCount && CanAdvanceAbility && _isExecuting; i++)
                ApplySweepAt(GroundStrikeLayout.GetGroundStrikeCenter(
                    _groundAttackCenter, sweepRadius, _groundAttackCount, _groundAttackSeed, i), sweepRadius);
        }
        else
        {
            // 타격 전에 벽에 막혔거나 플레이어가 회피했다면 전진하지 못한 거리를 피해 범위에 더하지 않습니다.
            if (approachAbility != null) approachAbility.StopTravel();
            ApplySweepAt(AttackOrigin);
            if (IsSlam && PlayerAttackDirection != Vector2.zero && CanAdvanceAbility && _isExecuting)
            {
                // 몸통과 세 갈래 균열에 걸친 대상도 한 타격에 한 번만 맞도록 _damaged를 비우지 않습니다.
                var fissures = GetSlamFissures(Phase, _slamOrigin, PlayerAttackDirection, MeleeSkill);
                ApplySlamFissure(fissures.Center);
                ApplySlamFissure(fissures.Left);
                ApplySlamFissure(fissures.Right);
            }
        }
    }

    /// <summary>후속 가시가 솟는 위치에 파열 연출과 피해를 함께 적용한다.</summary>
    protected void ApplyFollowUpStrike(Vector2 center)
    {
        groundAttackView.PlayGroundRupture(center, sweepRadius);
        ApplyAreaDamage(center, sweepRadius);
    }

    /// <summary>새 범위 공격의 피격 목록을 비우고 원 안의 대상을 판정한다.</summary>
    protected void ApplyAreaDamage(Vector2 center, float radius)
    {
        _damaged.Clear();
        ApplySweepAt(center, radius);
    }

    /// <summary>추가 타격 대상이 이번 공격에서 처음 맞았는지 반환한다.</summary>
    protected bool MarkAdditionalHit(TargetableComponent target) => _damaged.Add(target);

    /// <summary>예고한 균열 하나에 발이 들어온 플레이어를 검사합니다. 앞선 타격으로 공격이 중단되면 남은 판정을 생략합니다.</summary>
    /// <param name="fissure">내려찍기 시작 위치와 방향에서 계산한 지면 영역입니다.</param>
    private void ApplySlamFissure(SlamFissure fissure)
    {
        if (fissure.Direction == Vector2.zero || !CanAdvanceAbility || !_isExecuting) return;
        _hits.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapBox(fissure.Center, fissure.Size, fissure.Angle,
            EnemyAreaTargetRules.PlayerFeetFilter, _hits);
        foreach (var hit in _hits)
        {
            if (!CanAdvanceAbility || !_isExecuting) break;
            if (!TryGetFieldPlayer(hit, out var target) || _damaged.Contains(target)) continue;

            // 가장자리에 발 콜라이더만 걸친 경우를 제외하고 발 피벗이 표시 안에 있는지 확인합니다.
            if (!EnemyAreaTargetRules.IsInsideGroundBox(target.transform.position,
                    fissure.Center, fissure.Direction, fissure.Size)) continue;
            _damaged.Add(target);
            ApplyDamage(target);
        }
    }

    /// <summary>전진을 마친 몸통 표면에서 실제 타격 거리만큼만 후보를 수집합니다.</summary>
    protected virtual void CollectMeleeHits(Vector2 origin, ContactFilter2D filter, List<Collider2D> hits) =>
        CollectBodyHits(MeleeRange, filter, hits);

    /// <summary>타격 시 공격 범위와 각도에 들어온 대상 중 이번 공격에서 아직 맞지 않은 대상에게 피해를 전달합니다.</summary>
    /// <param name="origin">근접 공격의 기준점 또는 지면 공격 중심의 월드 좌표입니다.</param>
    /// <param name="areaRadius">월드 유닛 단위의 지면 공격 반경입니다. 0이면 근접 공격으로 판정합니다.</param>
    private void ApplySweepAt(Vector2 origin, float areaRadius = 0f)
    {
        _hits.Clear();
        float radiusSquared = areaRadius * areaRadius;
        if (areaRadius > 0f)
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(origin, areaRadius, _areaFilter, _hits);
        else
            CollectMeleeHits(origin, _filter, _hits);
        float minimumDot = Mathf.Cos(sweepAngle * .5f * Mathf.Deg2Rad);
        bool isPlayerSwing = areaRadius <= 0f && !IsSlam && PlayerAttackDirection != Vector2.zero;
        foreach (var hit in _hits)
        {
            if (!CanAdvanceAbility || !IsExecuting) break;
            if (hit == null) continue;
            var target = hit.GetComponentInParent<TargetableComponent>();
            if (target == null || !target.CanBeTargeted || _damaged.Contains(target)) continue;
            if (areaRadius > 0f &&
                (!EnemyAreaTargetRules.IsHitByGroundCircle(target, hit, origin, radiusSquared) ||
                 !IsEligibleFieldTarget(target))) continue;

            // 도약 직후 플레이어가 보스 발과 높은 몸통 중심 사이에 있으면 두 기준이 서로 반대 방향을 가리킵니다.
            // 휘두르기는 몸통 사거리를 통과한 플레이어에 한해 모션과 같은 발 기준으로 각도를 검사합니다.
            // 전진 후 발이 겹치면 방향을 구할 수 없으므로 적중을 허용합니다. 시설과 지면 공격은 기존 기준을 유지합니다.
            bool useFeet = isPlayerSwing && target.TargetType == TargetType.Player;
            Vector2 direction = useFeet ? PlayerAttackDirection : _attackDirection;
            Vector2 offset = useFeet
                ? (Vector2)(target.transform.position - transform.position)
                : hit.ClosestPoint(origin) - origin;
            if (offset.sqrMagnitude > .0001f && Vector2.Dot(offset.normalized, direction) < minimumDot) continue;
            _damaged.Add(target);
            ApplyDamage(target);
        }
    }

    // 공격 종료와 초기화
    /// <summary>공격 모션 종료 시 잠금을 해제하고 다음 이동과 능력 선택을 허용한다.</summary>
    public void OnBossMeleeAttackFinished()
    {
        if (!isActiveAndEnabled || !HasAbilityAuthority || !_isExecuting)
            return;

        if (!CanAdvanceAbility)
        {
            _finishDeferred = true;
            return;
        }

        // 정지 중 두 이벤트를 모두 받았다면 타격을 먼저 처리한다.
        if (_hitDeferred)
            OnBossMeleeHit();

        ResetAttack();
        OnAttackFinished();
    }

    /// <summary>각 타격을 시작할 때 방향을 고정하고 실제 범위 판정은 모션 이벤트까지 보류합니다.</summary>
    /// <returns>현재 타격을 시작할 수 있으면 true이며, 대상이 사라지거나 공격할 수 없으면 false입니다.</returns>
    protected override bool Activate()
    {
        if (!TryGetTarget(out TargetableComponent target) || !target.CanBeTargeted) return false;
        _attackDirection = ((Vector2)target.transform.position - AttackOrigin).normalized;
        if (_attackDirection.sqrMagnitude < .0001f) _attackDirection = Vector2.down;

        PlayerAttackDirection = Vector2.zero;
        if (approachAbility != null && target.TargetType == TargetType.Player)
        {
            _slamOrigin = transform.position;
            Vector2 position = target.transform.position;
            if (ComboHitIndex == 0 && !IsSlam) _cleaveTargetPosition = position;
            PlayerAttackDirection = SlamOverride is BossSkill.RetreatSlam or BossSkill.FanSlam
                ? _followupDirection : (position - _slamOrigin).normalized;
            if (PlayerAttackDirection == Vector2.zero) PlayerAttackDirection = _attackDirection;
            if (!IsSlam) approachAbility.BeginStep(HitDelay - BaseHitDelay);
        }

        _isExecuting = true;
        _hitPending = true;
        _hitDeferred = false;
        _finishDeferred = false;
        if (UsesGroundAttack)
        {
            _groundAttackCount = 0;
            BeginGroundAttack();
        }
        return true;
    }

    /// <summary>몸통 콜라이더가 없으면 루트 위치를 휘두르기의 기준점으로 사용한다.</summary>
    private Vector2 AttackOrigin =>
        _bodyCollider != null ? (Vector2)_bodyCollider.bounds.center : (Vector2)transform.position;

    /// <summary>한 타격의 미처리 이벤트만 비웁니다. 후속타를 위해 타격 순서와 직전 방향은 유지합니다.</summary>
    internal void ResetAttack()
    {
        if (_isExecuting && approachAbility != null) approachAbility.CancelMovement();
        if (_isExecuting && UsesGroundAttack)
            groundAttackView.HideWarning();
        SlamOverride = null;
        _followupDirection = Vector2.zero;
        _isExecuting = false;
        _hitPending = false;
        _hitDeferred = false;
        _finishDeferred = false;
    }
}
