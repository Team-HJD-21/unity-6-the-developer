using System;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 서버가 일반 공격을 시작하기 전에 플레이어의 거리와 이동 방향, 직전 공격을 확인합니다.
/// 플레이어가 첫 타 뒤에 빠지면 이탈 방향에 맞춰 뿌리로 마무리합니다. 가까운 상대에게 1페이즈는 이동과 직전 연계에 따라 단타로 멈추거나 직선으로 대응하고 2·3페이즈는 내려찍습니다.
/// 2페이즈에서는 소환수의 접근을 지면 공격으로 돕고, 중거리에서 정지하거나 후퇴하는 플레이어에게 단독 내려찍기를 시도합니다.
/// 3페이즈에서는 첫 포효 후에도 추격 가시와 대침식을 차례로 사용하고, 각 공격이 끝나면 반격할 시간을 둡니다.
/// 예고 후에는 방향을 바꾸지 않으며, 도약과 연타는 처음 선택한 대상에게만 잇습니다.
/// 체력 경계에 도달하면 이전 공격과 탈진, 직접 소환수를 즉시 정리하고 새 페이즈의 첫 포효를 끝낼 때까지 추가 피해를 차단합니다.
/// 포효, 추격 가시, 뿌리 대침식과 휴식은 페이즈 배열에 지정된 순서를 유지합니다.
/// 마지막 트렌트가 죽으면 진행 중인 공격을 즉시 중단하고 탈진합니다. 각성 중 처치한 경우에만 각성 직후 탈진합니다.
/// </summary>
public sealed partial class Stage1BossController : BossEnemyController
{
    // 상수와 공통 식별자
    private static readonly int AttackState = Animator.StringToHash("Attack");
    private static readonly int StompState = Animator.StringToHash("Stomp");
    private static readonly int RoarState = Animator.StringToHash("Roar");

    /// <summary>페이즈별 기본 공격과 플레이어의 움직임에 관계없이 실행할 전용 패턴 및 대기를 구분합니다.</summary>
    private enum PatternStep
    {
        // 프리팹에 저장된 근접 패턴의 순번 1과 2는 유지합니다.
        Attack, Cleave, CleaveAndSlam, Stomp, DoubleStomp, Roar, Recovery, Rest,
        Charge, DoubleCharge, StompBarrage, RootRupture, RangedSlam
    }

    // Inspector 설정과 제작 참조
    [Header("능력")]
    [SerializeField] private BossCloseRangeAbility normalAttack;
    [SerializeField] private EnemySummonAbility summonAbility;
    [SerializeField] private BossStompAbility stompAbility;
    [SerializeField] private BossChargeAbility chargeAbility;
    [SerializeField] private BossApproachAbility approachAbility;

    [Header("참조")]
    [SerializeField] private EnemyHealth enemyHealth;
    [SerializeField] private BossDamageRule damageRule;
    [SerializeField] private BossSkillNetworkView skillView;

    [Header("페이즈별 포효 소환")]
    [SerializeField, Min(1)] private int phase2SummonCount = 2;
    [Tooltip("2페이즈에서 두 트렌트가 팔로 땅을 짚을 수 있도록 확보하는 중심 간격입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float phase2SummonSpacing = 6.5f;
    [SerializeField, Min(1)] private int phase3SummonCount = 4;
    [Tooltip("3페이즈에서 땅을 파기 시작할 때 플레이어 양쪽에 확보할 거리입니다. 앞뒤 줄은 이 거리의 절반씩 떨어집니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(1f)] private float phase3SummonSpacing = 6.5f;

    [Header("페이즈별 근접 공격")]
    [SerializeField, Min(0)] private int bonusDamagePerPhase = 5;

    [Tooltip("내려찍기 때만 몸통 표면에서 추가로 닿는 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float slamReachBonus = .8f;
    [Tooltip("3페이즈에서 내려찍기에 적용하는 추가 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float phase3SlamReachBonus = 1.2f;
    [Tooltip("2페이즈에서 내려찍기를 마친 뒤 반격할 수 있도록 보스가 정지하는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase2SlamRecoveryDuration = 1f;
    [Tooltip("3페이즈 내려찍기 이후 반격할 수 있도록 보스가 정지하는 최소 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float slamRecoveryDuration = 1f;

    [Header("플레이어 대응")]
    [Tooltip("1페이즈의 돌진 우선 거리와 2페이즈 소환수 지원 중 직선 파열의 최소 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float preferredChargeDistance = 9f;
    [Tooltip("플레이어 대상 돌진과 3페이즈 재돌진에 필요한 최소 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(.1f)] private float minimumChargeDistance = 6f;
    [Tooltip("플레이어가 보스와 거리를 벌리는 속도가 초당 이 값 이상이면 가시로 퇴로를 먼저 막습니다.")]
    [SerializeField, Min(.1f)] private float retreatSpeedThreshold = 2f;
    [Tooltip("1페이즈에서 직선 뿌리 파열로 견제하기 시작하는 발 사이의 거리입니다. 단위는 월드 유닛입니다.")]
    [SerializeField, Min(0f)] private float phase1RuptureDistance = 14f;
    [Tooltip("2·3페이즈에서 갈래 뿌리 파열을 시도하는 최소 거리입니다. 2페이즈 트렌트 지원 중에는 돌진 우선 거리를 사용합니다.")]
    [SerializeField, Min(0f)] private float ruptureDistance = 12f;
    [Tooltip("2페이즈 일반 가시 사이에 우선할 다른 공격 묶음 수입니다. 도약과 착지 후 근접 연계는 한 번으로 셉니다.")]
    [SerializeField, Min(0)] private int phase2AttacksBetweenSpikes = 2;

    [Header("페이즈별 원 예고 시간")]
    [SerializeField, Min(0.1f)] private float phase1WarningDuration = .8f;
    [Tooltip("1페이즈 일반 가시의 두 번째 중심을 보행 방향으로 앞당길 최대 거리입니다. 단위는 월드 유닛이며, 기본 간격보다 작으면 기본 간격을 유지합니다.")]
    [SerializeField, Range(0f, 28f)] private float phase1MaxSpikeLead = 10.5f;
    [SerializeField, Min(0.1f)] private float phase2WarningDuration = .65f;
    [Tooltip("2페이즈 첫 파동이 터진 후 플레이어가 다음 가로줄을 피할 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0.1f)] private float phase2FollowupWarningDuration = .55f;
    [Tooltip("2페이즈 일반 가시 두 파동의 전방 예측 상한입니다. 단위는 월드 유닛이며 좌우 간격에는 영향을 주지 않습니다.")]
    [UnityEngine.Serialization.FormerlySerializedAs("phase2MaxFollowupSpikeLead")]
    [SerializeField, Range(0f, 28f)] private float phase2MaxSpikeLead = 8f;
    [SerializeField, Min(0.1f)] private float phase3WarningDuration = .5f;

    [Header("3페이즈 연속 원")]
    [SerializeField, Min(1)] private int phase3StompCount = 2;

    [Header("페이즈별 행동 순서")]
    [Tooltip("플레이어가 대상이면 일반 근접·돌진·가시 단계에서 공격을 다시 고릅니다. 포효·연속 가시·후딜·휴식 순서는 유지합니다.")]
    [SerializeField] private PatternStep[] phase1Pattern =
    {
        PatternStep.Charge, PatternStep.Cleave, PatternStep.Recovery, PatternStep.Stomp,
        PatternStep.Charge, PatternStep.Cleave, PatternStep.Rest
    };
    [SerializeField] private PatternStep[] phase2Pattern =
    {
        PatternStep.Charge, PatternStep.CleaveAndSlam, PatternStep.Recovery, PatternStep.DoubleStomp,
        PatternStep.CleaveAndSlam, PatternStep.Recovery, PatternStep.Roar,
        PatternStep.Charge, PatternStep.CleaveAndSlam, PatternStep.DoubleStomp, PatternStep.Rest
    };
    [SerializeField] private PatternStep[] phase3Pattern =
    {
        // 첫 진입은 포효부터 시작합니다. 추적 가시와 대침식 앞에는 각각 일반 공격을 한 번씩 둡니다.
        PatternStep.DoubleCharge, PatternStep.CleaveAndSlam, PatternStep.Recovery,
        PatternStep.Roar, PatternStep.DoubleCharge, PatternStep.StompBarrage, PatternStep.Recovery,
        PatternStep.CleaveAndSlam, PatternStep.StompBarrage, PatternStep.Rest
    };

    [Header("행동 묶음 사이 짧은 후딜")]
    [Tooltip("1페이즈에서 일반 공격 한 묶음을 마친 뒤 다음 공격을 고르기 전까지 쉬는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase1RecoveryDuration = 1f;
    [Tooltip("2페이즈에서 일반 공격 한 묶음을 마친 뒤 쉬는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float recoveryDuration = .7f;
    [Tooltip("2페이즈 포효 모션이 끝난 뒤 플레이어가 소환수 위치를 파악할 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase2RoarRecoveryDuration = .8f;
    [Tooltip("3페이즈에서 일반 공격 한 묶음을 마친 뒤 쉬는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase3RecoveryDuration = 0.4f;
    [Tooltip("3페이즈 포효가 끝난 뒤 소환수와 보스의 위치를 확인할 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase3RoarRecoveryDuration = .8f;
    [Tooltip("추적 가시의 마지막 파동이 끝난 뒤 반격할 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float phase3TrackingRecoveryDuration = 1.2f;
    [Tooltip("대침식 종료 후 다음 사이클까지의 휴식 시간입니다. 소환수 전멸에 따른 탈진과 별개입니다.")]
    [SerializeField, Min(0f)] private float phase3InvasionRecoveryDuration = 2f;

    [Header("근접 공격 대기 상한")]
    [Tooltip("시설 근접 공격 또는 3페이즈 추적 가시 이후의 접근을 시도할 최대 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0.1f)] private float attackWaitTimeout = 1.8f;

    [Header("1페이즈 사이클 종료 대기 · 2/3페이즈 소환수 전멸 시 탈진")]
    [SerializeField, Min(0f)] private float phase1RestDuration = 2.2f;
    [SerializeField, Min(0f)] private float phase2RestDuration = 3f;
    [SerializeField, Min(0f)] private float phase3RestDuration = 4f;

    // 실행 중 참조와 상태
    private bool _skipInterruptedStep;
    private PatternStep[] _pattern;
    private NavMeshAgent _navigationAgent;
    // 공격이 실제로 시작된 뒤에만 기록합니다. 페이즈가 바뀌거나 보스가 비활성화되면 초기화합니다.
    private EnemyAbility _lastAttack;
    // 같은 발구르기 능력에서 뿌리 파열과 발밑 가시를 구분합니다. 시전에 성공한 뒤에만 갱신합니다.
    private bool _lastWasRupture;
    // 가시보다 우선할 다른 공격 묶음의 남은 횟수입니다. 반복 포효와 휴식은 세지 않고 페이즈 진입 시 초기화합니다.
    private int _attacksUntilSpikes;
    // 서버가 1페이즈 공격 묶음을 시작할 때 다음 선택에 쓸 값을 한 번만 뽑습니다.
    // 사거리나 쿨타임이 달라지면 후보만 갱신하고 같은 조건의 반복 조회는 같은 결과를 냅니다.
    private float _phaseOneAttackRoll;
    // 첫 휘두르기와 후속 내려찍기는 같은 공격으로 기록합니다. 직전 세 묶음만 유지해 오래된 이력은 자연스럽게 사라집니다.
    private enum OpeningAttack { None, Swing, SwingAndSlam, Spikes, Charge, Rupture, Leap, ShortLeap }
    private OpeningAttack _latestOpeningAttack, _previousOpeningAttack, _thirdOpeningAttack;
    private float _followupRoll;
    private bool _preferSpikesAfterSwing;
    // 근접만 계속 뽑히지 않도록 실제로 시작한 연속 근접 묶음만 셉니다. 도약과 후속타는 추가하지 않습니다.
    private int _consecutiveMeleeGroups;
    // 첫 타를 시작한 대상을 기억해 연타 도중 다른 플레이어에게 후속타가 넘어가지 않도록 합니다.
    private TargetableComponent _comboTarget;
    // 첫 타 뒤 사거리를 벗어났거나 돌진이 지형에 막히면 후딜 동안 원래 대상을 추격합니다. 다음 단계나 탈진 때 해제합니다.
    private TargetableComponent _pursuitTarget;
    private int _patternIndex;
    private int _phase = 1;
    // 페이즈 번호를 먼저 바꾸므로 첫 포효가 끝나기 전까지는 새 페이즈의 체력을 보호합니다.
    // 같은 페이즈에서 반복하는 소환에는 이 보호를 적용하지 않습니다.
    private bool _isPhaseEntryRoar;

    // 이번 각성에서 나온 트렌트를 전부 잡은 경우에만 마지막 자세가 끝날 때 한 번 탈진합니다.
    private bool _exhaustAfterAwakening;
    // 각성 진입 시에만 직전 방향과 실제 시작 시각을 기록합니다. 마지막으로 처리한 프레임은 서버 이벤트의 중복을 막습니다.
    private Vector2 _awakeningFacing;
    private double _awakeningStartedAt;
    private int _lastAwakeningFrame;
    private const int AwakeningFramesPerSecond = 20;
    private const int DirectionalEntryFrames = 21;
    private double _waitEndsAt;
    private double _attackWaitEndsAt;
    private bool _cycleStarted;
    private bool _configured;

    public int Phase => _phase;
    public bool IsResting => _cycleStarted && (damageRule.IsExposed || IsPatternPause);
    private bool IsPatternPause => CurrentStep == PatternStep.Recovery || CurrentStep == PatternStep.Rest;
    // 배열의 원본 순서는 유지하고 이번 단계에서 선택한 공격이나 추가 후딜만 기록합니다.
    private PatternStep CurrentStep { get; set; }
    // 거리로 선택한 근접 공격과 도약 후 연계는 시작한 페이즈의 타수를 따릅니다.
    private PatternStep MeleeComboStep => _phase == 1 ? PatternStep.Cleave : PatternStep.CleaveAndSlam;

    /// <summary>패턴 실행과 이동, 피해 처리에 필요한 참조를 준비한다.</summary>
    protected override void Awake()
    {
        // Unity 생명주기
        if (normalAttack == null) normalAttack = GetComponent<BossCloseRangeAbility>();
        if (summonAbility == null) summonAbility = GetComponent<EnemySummonAbility>();
        if (stompAbility == null) stompAbility = GetComponent<BossStompAbility>();
        if (chargeAbility == null) chargeAbility = GetComponent<BossChargeAbility>();
        if (approachAbility == null) approachAbility = GetComponent<BossApproachAbility>();
        if (enemyHealth == null) enemyHealth = GetComponent<EnemyHealth>();
        if (damageRule == null) damageRule = GetComponent<BossDamageRule>();
        if (skillView == null) skillView = GetComponent<BossSkillNetworkView>();
        enemyAbility = normalAttack;
        base.Awake();
        _navigationAgent = GetComponent<NavMeshAgent>();
        _movementAnimator = GetComponent<Animator>();
        _bodyVisual = GetComponent<EnemyHitDeathVisual>();
        _bodyRenderer = GetComponent<SpriteRenderer>();
        if (_bodyVisual != null && _bodyRenderer != null && deathFrames?.Length == 4 * DeathFramesPerDirection)
            _bodyVisual.DeathPoseDuration = DeathFramesPerDirection / DeathFramesPerSecond;
        _configured = normalAttack != null && summonAbility != null && stompAbility != null && chargeAbility != null &&
                      enemyMovement != null && enemyHealth != null && damageRule != null && skillView != null &&
                      IsValidPattern(phase1Pattern) && IsValidPattern(phase2Pattern) && IsValidPattern(phase3Pattern);
        if (!_configured)
            Debug.LogError("Stage1Boss의 참조와 행동 순서를 확인하세요. 각 순서는 능력을 포함하고 Rest로 끝나야 합니다.", this);
    }

    /// <summary>마지막 소환수의 사망 알림을 구독한다.</summary>
    protected override void OnEnable()
    {
        base.OnEnable();
        if (enemyHealth != null) enemyHealth.DamageApplied += OnBossDamaged;
        if (damageRule != null && damageRule.SummonGenerator != null)
            damageRule.SummonGenerator.LastSummonDied += OnLastSummonDied;
    }

    /// <summary>컨트롤러가 비활성화되면 소환수 사망 알림과 진행 중인 행동, 보스 연출을 정리합니다.</summary>
    protected override void OnDisable()
    {
        if (enemyHealth != null) enemyHealth.DamageApplied -= OnBossDamaged;
        _exhaustAfterAwakening = false;
        if (damageRule != null && damageRule.SummonGenerator != null)
            damageRule.SummonGenerator.LastSummonDied -= OnLastSummonDied;
        HideStatusVisuals();
        ResetMovementVisual();
        if (damageRule != null) damageRule.SetExposed(false);
        if (enemyMovement != null) enemyMovement.MoveSpeedOverride = null;
        if (normalAttack != null)
        {
            normalAttack.SlamOverride = null;
            normalAttack.BonusDamage = 0;
            normalAttack.ComboHitIndex = 0;
        }
        if (approachAbility != null) approachAbility.CancelMovement();
        if (summonAbility != null && (_isPhaseEntryRoar || summonAbility.HasPlannedSummons))
            summonAbility.FinishSummoning();
        if (skillView != null)
        {
            if (_isPhaseEntryRoar) skillView.EndAwakening();
            skillView.CancelTreantEmergence();
        }
        // 본체의 표시 갱신만 먼저 멈춰도 별도 컴포넌트가 보이지 않는 뿌리 피해를 주지 않게 합니다.
        if (stompAbility != null && stompAbility.UseRootRupture) stompAbility.CancelStomp();
        _lastAttack = null;
        _lastWasRupture = false;
        _phaseOneAttackRoll = 0f;
        _consecutiveMeleeGroups = 0;
        ResetOpeningHistory();
        _attacksUntilSpikes = 0;
        _comboTarget = null;
        _pursuitTarget = null;
        _cycleStarted = false;
        _phase = 1;
        _isPhaseEntryRoar = false;
        base.OnDisable();
    }

    /// <summary>서버가 체력을 차감한 시점에 기존 행동을 중단해 다음 행동 갱신 전에도 공격 판정과 탈진이 남지 않게 합니다.</summary>
    /// <param name="health">경계까지 피해를 받은 보스의 체력입니다.</param>
    /// <param name="damage">이번에 실제 차감된 체력입니다.</param>
    /// <param name="source">공격 주체입니다. 공격 종류와 관계없이 같은 경계를 적용합니다.</param>
    private void OnBossDamaged(EnemyHealth health, int damage, AttackSourceType source)
    {
        if (_configured && !health.IsDead && GetHealthPhase() > _phase) BeginCycle();
    }

    /// <summary>서버가 탈진과 휴식 시간을 처리하고, 연계 사거리 밖으로 빠진 상대는 짧은 후딜 동안 추격합니다.</summary>
    public override void ExecuteBehavior()
    {
        // 외부 호출과 상태 변경
        if (!_configured || enemyHealth.IsDead) { StopMoving(); return; }
        // 최초 배치와 피해 이벤트를 거치지 않는 체력 복원도 같은 기준으로 처리합니다.
        if (!_cycleStarted || GetHealthPhase() > _phase) BeginCycle();

        if (IsResting)
        {
            double now = FieldSimulationTime.Seconds(this);
            if (now < _waitEndsAt && CurrentStep == PatternStep.Recovery && _pursuitTarget != null &&
                _pursuitTarget.CanBeTargeted && _pursuitTarget == enemyTargeting.TargetComponent)
            {
                MoveToTarget(normalAttack.IsInRange(enemyTargeting.TargetColliders));
                return;
            }
            StopMoving();
            if (now < _waitEndsAt) return;
            if (damageRule.IsExposed)
            {
                damageRule.SetExposed(false);
                if (_skipInterruptedStep || IsPatternPause)
                {
                    // 탈진으로 취소한 공격의 후딜은 건너뛰고 다음 행동으로 넘어갑니다.
                    do AdvanceStep(); while (IsPatternPause);
                    return;
                }
                // 접근만 하던 중이면 같은 공격을 다시 시도할 시간을 줍니다.
                if (IsAttackStep(CurrentStep)) _attackWaitEndsAt = now + attackWaitTimeout;
                return;
            }
            AdvanceStep();
            return;
        }

        // 첫 각성은 일반 포효 클립을 재생하지 않으므로 서버가 방출과 종료 시점을 직접 처리합니다.
        if (_isPhaseEntryRoar && summonAbility.IsExecuting)
            AdvanceAwakening(FieldSimulationTime.Seconds(this) - _awakeningStartedAt);
        base.ExecuteBehavior();
    }

    /// <summary>사망하면 진행 중인 도약, 근접 타격과 뿌리 파열을 취소하고 탈진과 약점 표시를 해제합니다.</summary>
    public override void OnDeath()
    {
        if (approachAbility != null) approachAbility.CancelMovement();
        if (stompAbility != null && stompAbility.UseRootRupture) stompAbility.CancelStomp();
        _comboTarget = null;
        _pursuitTarget = null;
        if (normalAttack != null)
        {
            normalAttack.ComboHitIndex = 0;
            normalAttack.ResetAttack();
        }
        // 탈진 상태를 지우기 전에 무릎을 꿇은 방향을 보냅니다. 원격 화면도 같은 자세에서 무너집니다.
        if (damageRule != null && damageRule.IsExposed && skillView != null)
        {
            Vector2 facing = _showingExhaustion ? _exhaustionFacing : enemyAnimation.FacingDirection;
            skillView.SetExhaustedDeathFacing(facing);
        }
        HideStatusVisuals();
        if (damageRule != null) damageRule.SetExposed(false);
        base.OnDeath();
    }

    /// <summary>서버가 체력 경계를 먼저 처리한 뒤 첫 각성, 연타, 상황별 공격 중 다음 행동을 선택합니다.</summary>
    /// <returns>시도할 능력입니다. 탈진이나 후딜 중이면 null을 반환하며, 첫 각성은 이전 공격 클립을 기다리지 않습니다.</returns>
    protected override EnemyAbility SelectAbility()
    {
        // 파생 클래스 공통 처리
        if (IsResting) return null;

        // 첫 각성을 제외한 공격은 이전 클립이 끝나기 전에 추적을 시작하지 않습니다.
        if (!_isPhaseEntryRoar && _movementAnimator != null && _movementAnimator.isActiveAndEnabled && _movementAnimator.isInitialized)
        {
            int state = _movementAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (state == AttackState || state == StompState || state == RoarState)
                return null;
        }

        // 착지나 타격이 끝나면 원래 대상의 현재 거리를 다시 검사합니다. 파괴된 Unity 객체도
        // 여기서는 연계 중으로 구분해야 아래의 생존 검사에서 다른 대상에게 넘어가지 않고 취소됩니다.
        if (normalAttack.ComboHitIndex > 0 || _comboTarget is not null)
        {
            if (normalAttack.isActiveAndEnabled && _comboTarget != null && _comboTarget.CanBeTargeted &&
                _comboTarget == enemyTargeting.TargetComponent)
            {
                // 도약 후에는 먼저 휘두릅니다. 이 시점에 첫 타 이후의 거리 분기를 적용하지 않습니다.
                if (normalAttack.ComboHitIndex == 0) return normalAttack;

                if (_phase == 1 && _comboTarget.TargetType == TargetType.Player)
                    return SelectOpeningFollowup(_comboTarget);

                if (_comboTarget.TargetType == TargetType.Player &&
                    !normalAttack.IsInCloseFollowupRange(enemyTargeting.TargetColliders))
                {
                    if (normalAttack.TryPrepareFollowupSlam(_comboTarget.transform.position,
                            stompAbility.GetTargetVelocity(_comboTarget)))
                        return normalAttack;

                    var escapedPlayer = _comboTarget;
                    FinishMeleeCombo(completed: false);
                    if (CurrentStep == PatternStep.Recovery) _pursuitTarget = escapedPlayer;
                    return null;
                }

                if (_phase == 1)
                {
                    FinishMeleeCombo(completed: true);
                    return null;
                }
                return normalAttack;
            }

            FinishMeleeCombo(completed: false);
            return null;
        }

        // 전용 패턴과 휴식은 일반 공격이 대체하지 않습니다. 공격이 아직 시작되지 않았다면
        // 추적 중에 플레이어가 방향을 바꿔도 다음 갱신에서 다시 선택할 수 있습니다.
        var target = enemyTargeting.TargetComponent;
        PatternStep step = _pattern[_patternIndex];
        // 이전 틱에 고르기만 하고 시작하지 못한 단독 공격의 사거리가 근접·도약 선택에 남지 않게 합니다.
        normalAttack.SlamOverride = null;
        if (approachAbility != null) approachAbility.ClearLeapSelection();
        bool targetsPlayer = target != null && target.CanBeTargeted && target.TargetType == TargetType.Player;
        if (targetsPlayer && step != PatternStep.Roar && step != PatternStep.StompBarrage)
        {
            bool canReachWithStep = normalAttack.IsInRange(enemyTargeting.TargetColliders);
            // 1페이즈는 직전 휘두르기에서 멀리 벗어난 상대에게도 후딜이 끝나면 도약으로 접근할 수 있습니다.
            bool canOpenMelee = !canReachWithStep && normalAttack.isActiveAndEnabled &&
                                !normalAttack.IsOnCooldown && (_phase == 1 || _lastAttack != normalAttack);
            Vector2 offset = target.transform.position - transform.position;
            float distance = offset.magnitude;
            Vector2 velocity = stompAbility.GetTargetVelocity(target);
            float retreatSpeed = Vector2.Dot(velocity, offset.normalized);
            float lateralSpeed = Mathf.Abs(Vector2.Dot(velocity, Vector2.Perpendicular(offset.normalized)));
            bool canStomp = stompAbility.isActiveAndEnabled && !stompAbility.IsOnCooldown;

            bool afterCharge = _lastAttack == chargeAbility;
            bool canSpike = canStomp && _attacksUntilSpikes == 0;
            bool coverSummons = _phase == 2 && canStomp && _lastAttack != stompAbility && damageRule.IsProtectedBySummons;
            bool lateral = lateralSpeed >= retreatSpeedThreshold && lateralSpeed > Mathf.Abs(retreatSpeed);
            if (_phase == 1 && _lastAttack != null)
            {
                bool canLeap = approachAbility != null && !approachAbility.IsOnCooldown &&
                    (canReachWithStep ? approachAbility.TrySelectShortLeap() : canOpenMelee && approachAbility.CanStartLeap());
                step = ChoosePhaseOneAttack(canReachWithStep, canLeap, canStomp, canSpike, distance, retreatSpeed, lateralSpeed, out bool leap);
                if (leap) return approachAbility;
                if (canLeap) approachAbility.ClearLeapSelection();
            }
            else
            {
                bool preferLeap = _phase == 1
                    ? afterCharge && lateral || _lastAttack == stompAbility ||
                      (distance < preferredChargeDistance && lateralSpeed < retreatSpeedThreshold) ||
                      (!canStomp && chargeAbility.IsOnCooldown)
                    : lateral && (!coverSummons || !canSpike || afterCharge);

                // 제동과 후딜을 모두 마친 시점의 대상 위치를 사용합니다. 이미 시작한 연계나 정해진 포효는 바꾸지 않습니다.
                if (canOpenMelee && preferLeap && approachAbility != null && !approachAbility.IsOnCooldown &&
                    approachAbility.CanStartLeap())
                    return approachAbility;

                step = ChoosePlayerAttack(canReachWithStep, canStomp, canSpike, distance, retreatSpeed, lateralSpeed, coverSummons);
            }
            // 추적 가시 다음에는 진입을 먼저 시도합니다. 상대가 먼 곳에 머물러도 다음 전용 패턴을 무한히 미루지 않습니다.
            if (_phase == 3 && _attacksUntilSpikes > 0 && step == MeleeComboStep && !canReachWithStep &&
                FieldSimulationTime.Seconds(this) >= _attackWaitEndsAt)
            {
                AdvanceStep();
                return null;
            }
        }

        if (CurrentStep != step)
        {
            CurrentStep = step;
            ConfigureAbility(step);
        }

        // 시설 등은 기존 배열을 따릅니다. 접근에 실패해도 다음 포효나 가시를 건너뛰지 않습니다.
        if (!targetsPlayer)
        {
            if (IsAttackStep(CurrentStep) && FieldSimulationTime.Seconds(this) >= _attackWaitEndsAt)
                AdvanceStep();
            if ((CurrentStep == PatternStep.Charge || CurrentStep == PatternStep.DoubleCharge) && chargeAbility.IsInStoppingRange)
                AdvanceStep();
        }

        if (targetsPlayer && CurrentStep == PatternStep.RangedSlam)
            normalAttack.SlamOverride = BossSkill.RangedSlam;
        // 공통 컨트롤러가 능력 사용 직전에 타깃을 향하도록 바꾸기 전의 방향에서 쓰러집니다.
        if (_isPhaseEntryRoar && CurrentStep == PatternStep.Roar)
        {
            // 직전 기술이 Animator의 방향을 직접 갱신했을 수 있어 실제 화면과 캐시를 먼저 맞춥니다.
            if (_movementAnimator != null && _movementAnimator.isInitialized) enemyAnimation.RefreshStateCache();
            _awakeningFacing = enemyAnimation.FacingDirection;
        }
        return CurrentStep switch
        {
            PatternStep.Roar => summonAbility,
            PatternStep.Stomp or PatternStep.DoubleStomp or PatternStep.StompBarrage or PatternStep.RootRupture => stompAbility,
            PatternStep.Charge or PatternStep.DoubleCharge => chargeAbility,
            PatternStep.Attack or PatternStep.Cleave or PatternStep.CleaveAndSlam or PatternStep.RangedSlam => normalAttack,
            _ => null
        };
    }

    /// <summary>서버가 보스를 재사용하거나 페이즈가 바뀌면 이전 선택과 후속 가시 선호를 지웁니다.</summary>
    private void ResetOpeningHistory()
    {
        _latestOpeningAttack = _previousOpeningAttack = _thirdOpeningAttack = OpeningAttack.None;
        _preferSpikesAfterSwing = false;
        _followupRoll = 0f;
    }

    /// <summary>첫 타가 끝났을 때 실제 이탈과 이전 연계를 검사합니다. 가시와 추격은 후딜을 유지하고 다음 선택에서 거리와 경로를 다시 확인합니다.</summary>
    /// <param name="player">처음 휘두를 때부터 유지된 플레이어입니다.</param>
    /// <returns>지금 예고할 수 있는 내려찍기만 반환합니다. 그 외에는 연계를 끝내고 다음 공격 기회를 기다립니다.</returns>
    private EnemyAbility SelectOpeningFollowup(TargetableComponent player)
    {
        Vector2 position = player.transform.position;
        bool close = normalAttack.IsInCloseFollowupRange(enemyTargeting.TargetColliders);
        bool canSpike = _attacksUntilSpikes == 0 && stompAbility.isActiveAndEnabled && !stompAbility.IsOnCooldown;
        bool behind = normalAttack.IsBehindSwing(position);
        bool repeatedSlam = _previousOpeningAttack == OpeningAttack.SwingAndSlam;
        bool preferSpike = close && canSpike && !behind && _followupRoll < .4f;
        // 연속 내려찍기는 피하고, 한 묶음 전에 같은 연계를 했다면 빈도를 낮춥니다.
        float skipChance = _thirdOpeningAttack == OpeningAttack.SwingAndSlam ? .55f : .2f;
        Vector2 velocity = stompAbility.GetTargetVelocity(player);
        if (!behind && !preferSpike && !repeatedSlam && _followupRoll >= skipChance &&
            normalAttack.TryPrepareFollowupSlam(position, velocity))
        {
            if (close) normalAttack.SlamOverride = BossSkill.RetreatSlam;
            return normalAttack;
        }

        _preferSpikesAfterSwing = preferSpike || (close && canSpike && repeatedSlam && !behind);
        FinishMeleeCombo(completed: close);
        if ((!close || behind) && CurrentStep == PatternStep.Recovery) _pursuitTarget = player;
        return null;
    }

    /// <summary>가시가 최근 세 묶음에 있으면 재사용을 늦추고, 그렇지 않으면 횡이동에 한 묶음 일찍 대응합니다.</summary>
    /// <param name="player">가시를 예고한 시점의 대상입니다.</param>
    /// <returns>가시 다음에 다른 공격을 시작해야 하는 횟수입니다. 능력 자체의 대기는 별도로 지킵니다.</returns>
    private int GetOpeningSpikeInterval(TargetableComponent player)
    {
        if (_latestOpeningAttack == OpeningAttack.Spikes || _previousOpeningAttack == OpeningAttack.Spikes ||
            _thirdOpeningAttack == OpeningAttack.Spikes) return 3;
        var axis = ((Vector2)(player.transform.position - transform.position)).normalized;
        Vector2 velocity = stompAbility.GetTargetVelocity(player);
        float lateral = Mathf.Abs(Vector2.Dot(velocity, Vector2.Perpendicular(axis)));
        return lateral >= retreatSpeedThreshold && lateral > Mathf.Abs(Vector2.Dot(velocity, axis)) ? 1 : 2;
    }

    /// <summary>사거리와 대기를 통과한 공격끼리 비교할 때 최근에 사용한 공격의 비중을 낮춥니다.</summary>
    /// <param name="attack">선택 후보입니다. 첫 타를 고를 때는 단타와 연계를 모두 휘두르기로 셉니다.</param>
    /// <param name="weight">거리와 이동 방향에서 얻은 기본 가중치입니다.</param>
    /// <returns>최근에 자주 쓸수록 작은 값입니다. 사용 불가능한 공격은 계속 0입니다.</returns>
    private int WeightByHistory(OpeningAttack attack, int weight)
    {
        if (weight <= 0) return 0;
        bool Matches(OpeningAttack past) => past == attack ||
            (attack == OpeningAttack.Swing && past == OpeningAttack.SwingAndSlam);
        int penalty = (Matches(_latestOpeningAttack) ? 3 : 0) +
                      (Matches(_previousOpeningAttack) ? 2 : 0) + (Matches(_thirdOpeningAttack) ? 1 : 0);
        return Mathf.Max(1, weight * 3 / (3 + penalty));
    }

    /// <summary>
    /// 1페이즈 첫 공격 이후 서버가 사거리와 이동 방향에 맞는 공격만 비교합니다.
    /// 가시의 최소 간격은 직전 사용 시 정하며, 짧은 도약은 근접에서만 선택합니다.
    /// </summary>
    /// <param name="close">한 걸음 전진해 휘두를 수 있는 거리입니다.</param>
    /// <param name="canLeap">도약 경로와 착지 조건을 통과했는지 여부입니다.</param>
    /// <param name="canStomp">땅 구르기의 재사용 대기가 끝났는지 여부입니다.</param>
    /// <param name="canSpike">일반 가시의 최소 간격까지 충족했는지 여부입니다.</param>
    /// <param name="distance">플레이어 발까지의 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="retreatSpeed">초당 멀어지는 속도입니다. 접근하면 음수입니다.</param>
    /// <param name="lateralSpeed">시선에 수직인 초당 이동 속력입니다.</param>
    /// <param name="leap">일반 도약이나 짧은 도약을 선택하면 true입니다.</param>
    /// <returns>시도할 공격입니다. 유효한 공격이 없으면 근접 능력의 추적 경로를 사용합니다.</returns>
    private PatternStep ChoosePhaseOneAttack(bool close, bool canLeap, bool canStomp, bool canSpike,
        float distance, float retreatSpeed, float lateralSpeed, out bool leap)
    {
        leap = false;
        bool crossing = lateralSpeed >= retreatSpeedThreshold && lateralSpeed > Mathf.Abs(retreatSpeed);
        bool retreating = retreatSpeed >= retreatSpeedThreshold;
        bool far = distance >= phase1RuptureDistance;
        bool meleeReady = normalAttack.isActiveAndEnabled && !normalAttack.IsOnCooldown;
        if (close && meleeReady && _lastAttack == chargeAbility) return PatternStep.Cleave;

        int melee = close && meleeReady ? 70 : 0;
        int spike = canSpike ? (crossing ? 50 : retreating || close ? 30 : 20) : 0;
        if (_consecutiveMeleeGroups >= 3 && spike > 0) melee = 0;
        if (close && canSpike && _preferSpikesAfterSwing) spike += 65;
        int jump = canLeap ? (close ? (crossing ? 70 : 35) : retreating ? 40 : crossing ? 25 : 30) : 0;
        int charge = 0, rupture = 0;
        if (!close)
        {
            float reach = chargeAbility.ChargeDistance;
            float duration = chargeAbility.WindupDuration + reach / chargeAbility.ChargeSpeed;
            if (chargeAbility.isActiveAndEnabled && !chargeAbility.IsOnCooldown && !chargeAbility.IsInStoppingRange &&
                distance >= minimumChargeDistance && distance <= reach && (!retreating || distance + retreatSpeed * duration <= reach))
                charge = crossing ? 15 : retreating ? 30 : 50;
            if (far && canStomp && !_lastWasRupture && distance <= BossRootRupture.Range && skillView.HasRootSprites &&
                CanReachWithRupture(distance, retreatSpeed, lateralSpeed))
                rupture = 40;
        }

        // 돌진을 마친 뒤에는 다른 원거리 공격이 모두 막힌 경우에만 다시 돌진합니다.
        if (_lastAttack == chargeAbility && spike + rupture + jump > 0) charge = 0;
        melee = WeightByHistory(OpeningAttack.Swing, melee);
        spike = WeightByHistory(OpeningAttack.Spikes, spike);
        charge = WeightByHistory(OpeningAttack.Charge, charge);
        rupture = WeightByHistory(OpeningAttack.Rupture, rupture);
        jump = WeightByHistory(close ? OpeningAttack.ShortLeap : OpeningAttack.Leap, jump);
        int total = melee + spike + charge + rupture + jump;
        if (total == 0) return PatternStep.Cleave;
        int roll = Mathf.Min(total - 1, (int)(_phaseOneAttackRoll * total));
        if (roll < melee) return PatternStep.Cleave;
        if (roll < melee + spike) return PatternStep.Stomp;
        if (roll < melee + spike + charge) return PatternStep.Charge;
        if (roll < total - jump) return PatternStep.RootRupture;
        leap = true;
        return PatternStep.Cleave;
    }

    /// <summary>
    /// 서버가 후딜을 마치면 대상의 거리와 이동을 기준으로 이번 일반 공격을 선택합니다.
    /// 발구르기 쿨타임은 공유하되 일반 가시의 반복 제한은 뿌리 파열과 별도로 검사합니다.
    /// </summary>
    /// <param name="canReachWithStep">전진 휘두르기로 현재 대상에게 닿을 수 있으면 true입니다.</param>
    /// <param name="canStomp">발구르기 능력을 시전할 수 있으면 true입니다.</param>
    /// <param name="canSpike">일반 가시 사이에 필요한 공격 횟수까지 채웠으면 true입니다.</param>
    /// <param name="distance">두 발 피벗 사이의 월드 거리입니다.</param>
    /// <param name="retreatSpeed">보스에서 멀어지는 초당 이동량입니다. 접근 시 음수입니다.</param>
    /// <param name="lateralSpeed">시선에 수직인 초당 이동량의 크기입니다.</param>
    /// <param name="coverSummons">2페이즈 직속 소환수를 지원할 수 있으면 true입니다.</param>
    /// <returns>지금 시도할 공격입니다. 근접 공격이 닿지 않으면 공통 이동 처리에서 접근합니다.</returns>
    private PatternStep ChoosePlayerAttack(bool canReachWithStep, bool canStomp, bool canSpike, float distance,
        float retreatSpeed, float lateralSpeed, bool coverSummons)
    {
        bool afterCharge = _lastAttack == chargeAbility;
        bool meleeReady = normalAttack.isActiveAndEnabled && !normalAttack.IsOnCooldown;
        if (afterCharge && canReachWithStep && meleeReady) return MeleeComboStep;

        // 먼 상대가 제자리에 있거나 뿌리와 같은 축으로 움직일 때 타격할 칸이 있는지 검사합니다.
        float minimumDistance = coverSummons ? preferredChargeDistance :
            _phase == 1 ? phase1RuptureDistance : ruptureDistance;
        if (canStomp && !_lastWasRupture && (!canReachWithStep || coverSummons) && distance >= minimumDistance &&
            distance <= BossRootRupture.Range && skillView.HasRootSprites &&
            CanReachWithRupture(distance, retreatSpeed, lateralSpeed))
            return PatternStep.RootRupture;

        PatternStep spikes = _phase == 1 ? PatternStep.Stomp : PatternStep.DoubleStomp;
        bool retreating = retreatSpeed >= retreatSpeedThreshold;
        bool crossing = lateralSpeed >= retreatSpeedThreshold;
        bool canCharge = chargeAbility.isActiveAndEnabled && !chargeAbility.IsOnCooldown &&
                         distance >= minimumChargeDistance && distance <= chargeAbility.ChargeDistance;
        if (_phase == 2)
        {
            if (canSpike && (coverSummons || (_lastAttack == normalAttack && !canReachWithStep))) return spikes;
            bool stationary = Mathf.Abs(retreatSpeed) < retreatSpeedThreshold && !crossing;
            if (_lastAttack != normalAttack && meleeReady && distance >= minimumChargeDistance &&
                (retreating || (stationary && !canReachWithStep && (afterCharge || !canCharge))) &&
                normalAttack.CanReachWithRangedSlam(distance, retreatSpeed, lateralSpeed))
                return PatternStep.RangedSlam;
        }

        if (canReachWithStep)
        {
            if (canSpike && (_lastAttack == normalAttack || !meleeReady)) return spikes;
            return MeleeComboStep;
        }

        if (canSpike && (retreating || crossing) && (_phase != 1 || _lastAttack != stompAbility))
            return spikes;

        if (canCharge && (_lastAttack == stompAbility || !canSpike ||
                          (!afterCharge && (_phase >= 2 || distance >= preferredChargeDistance))))
        {
            float reach = chargeAbility.ChargeDistance;
            float timeToEnd = chargeAbility.WindupDuration + reach / chargeAbility.ChargeSpeed;
            if ((!retreating || distance + retreatSpeed * timeToEnd <= reach) && !chargeAbility.IsInStoppingRange)
                return _phase == 3 ? PatternStep.DoubleCharge : PatternStep.Charge;
        }

        // 2페이즈에서 전진, 도약, 돌진과 파열 모두 닿지 않는 순간에만 가시 간격을 완화합니다.
        if (canSpike || (_phase == 2 && canStomp)) return spikes;
        return MeleeComboStep;
    }

    /// <summary>현재 속도로 각 칸이 솟을 때의 발 위치를 예측합니다. 시전 후에는 이미 예고한 뿌리를 움직이지 않습니다.</summary>
    /// <param name="distance">시전 시작점에서 대상까지의 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="retreatSpeed">진행 방향으로 멀어지는 초당 이동량입니다.</param>
    /// <param name="lateralSpeed">진행 방향에 수직인 초당 이동량의 크기입니다.</param>
    /// <returns>한 칸이라도 중앙 경로에 발이 들어올 수 있으면 true입니다. 옆 갈래는 추가 회피 공간을 제한합니다.</returns>
    private bool CanReachWithRupture(float distance, float retreatSpeed, float lateralSpeed)
    {
        // 벽에 막혀 표시할 수 없는 칸을 예상 명중 위치로 선택하지 않습니다.
        var rupture = new BossRootRupture
        {
            Origin = transform.position,
            Direction = ((Vector2)(enemyTargeting.TargetComponent.transform.position - transform.position)).normalized
        };
        rupture.LimitToRoom(stompAbility.RoomBounds());
        for (int i = 0; i < rupture.CenterCount; i++)
        {
            float delay = (float)rupture.ImpactAt(i);
            if (lateralSpeed * delay > BossRootRupture.Width * .5f) return false;
            float forward = distance + retreatSpeed * delay - i * BossRootRupture.Width;
            if (forward >= 0f && forward <= BossRootRupture.Width) return true;
        }
        return false;
    }

    /// <summary>첫 타를 위해서만 접근합니다. 후속타 거리를 벗어나면 제자리에서 연타를 끝냅니다.</summary>
    /// <param name="ability">이번 행동에서 발동을 시도한 능력입니다.</param>
    /// <param name="isInTargetRange">대상이 능력의 발동 거리 안에 있으면 true입니다.</param>
    protected override void OnAbilityConditionFailed(EnemyAbility ability, bool isInTargetRange)
    {
        if (ability == normalAttack && !normalAttack.SlamOverride.HasValue && normalAttack.ComboHitIndex == 0 && _comboTarget == null)
        {
            MoveToTarget(isInTargetRange);
            return;
        }

        StopMoving();
        if (ability == normalAttack) FinishMeleeCombo(completed: false);
    }

    /// <summary>추적 경로는 남겨 두고 공격 대기 중의 관성 이동을 멈춘다.</summary>
    protected override void StopMoving()
    {
        base.StopMoving();
        // 추적 경로는 유지하되 스킬 대기에 들어가는 순간부터 관성 이동을 막는다.
        if (_navigationAgent != null && _navigationAgent.isActiveAndEnabled &&
            _navigationAgent.isOnNavMesh && _navigationAgent.velocity.sqrMagnitude > 0f)
            _navigationAgent.velocity = Vector3.zero;
    }

    /// <summary>능력 실행에 성공한 직후 서버가 이번 타격의 모션을 선택해 각 화면에 전달합니다.</summary>
    /// <param name="ability">실행을 시작한 보스 능력입니다.</param>
    protected override void PlaySelectedAbilityAnimation(EnemyAbility ability)
    {
        // 발동에 성공한 묶음의 첫 동작만 셉니다. 도약 직후 휘두르기와 후속 내려찍기에는 이미 대상이 지정돼 있습니다.
        if (ability != summonAbility && (ability != normalAttack || _comboTarget == null))
        {
            if (_phase == 1 && ability == stompAbility && CurrentStep == PatternStep.Stomp &&
                enemyTargeting.TargetComponent != null && enemyTargeting.TargetComponent.TargetType == TargetType.Player)
                _attacksUntilSpikes = GetOpeningSpikeInterval(enemyTargeting.TargetComponent);
            else if (_phase == 2 && ability == stompAbility && CurrentStep == PatternStep.DoubleStomp)
                _attacksUntilSpikes = phase2AttacksBetweenSpikes;
            else if (_phase == 3 && ability == stompAbility && stompAbility.TrackPlayer)
                _attacksUntilSpikes = 1;
            else if (_attacksUntilSpikes > 0)
                _attacksUntilSpikes--;

            if (_phase == 1)
            {
                _preferSpikesAfterSwing = false;
                _thirdOpeningAttack = _previousOpeningAttack;
                _previousOpeningAttack = _latestOpeningAttack;
                _latestOpeningAttack = ability == approachAbility
                    ? (approachAbility.IsShortLeap ? OpeningAttack.ShortLeap : OpeningAttack.Leap)
                    : ability == chargeAbility ? OpeningAttack.Charge
                    : ability == stompAbility ? (stompAbility.UseRootRupture ? OpeningAttack.Rupture : OpeningAttack.Spikes)
                    : OpeningAttack.Swing;
                _phaseOneAttackRoll = UnityEngine.Random.value;
                _consecutiveMeleeGroups = ability == normalAttack ? _consecutiveMeleeGroups + 1 : 0;
            }
            _lastAttack = ability;
            _lastWasRupture = ability == stompAbility && stompAbility.UseRootRupture;
        }

        if (ability == approachAbility)
        {
            // 짧은 도약은 착지 후 단독으로 끝냅니다. 일반 도약만 처음 선택한 대상에게 휘두르기를 예약합니다.
            CurrentStep = MeleeComboStep;
            _comboTarget = approachAbility.IsShortLeap ? null : enemyTargeting.TargetComponent;
            return;
        }

        if (_phase == 1 && ability == normalAttack)
        {
            if (normalAttack.ComboHitIndex == 0) _followupRoll = UnityEngine.Random.value;
            else if (normalAttack.ComboHitIndex == 1) _latestOpeningAttack = OpeningAttack.SwingAndSlam;
        }
        if (ability == normalAttack && _comboTarget == null)
            _comboTarget = enemyTargeting.TargetComponent;

        // 돌진은 능력이 준비와 이동 모션을 직접 처리합니다.
        if (ability == chargeAbility) return;
        if (ability == summonAbility)
        {
            if (_phase == 3) summonAbility.PrepareFlankingSummons(phase3SummonSpacing);
            if (_isPhaseEntryRoar)
            {
                summonAbility.UseServerTiming();
                _awakeningStartedAt = FieldSimulationTime.Seconds(this);
                _lastAwakeningFrame = 0;
                skillView.BeginAwakening(_phase, _awakeningFacing, _awakeningStartedAt);
            }
            else
            {
                PrepareTreantEmergence();
                skillView.PlaySkill(BossSkill.Roar);
            }
        }
        else if (ability == stompAbility) skillView.PlaySkill(BossSkill.Stomp);
        else if (ability == normalAttack)
        {
            var skill = normalAttack.MeleeSkill;
            // 4방향 모션과 별개로 균열은 서버가 한 번 확정한 실제 조준 방향을 전송합니다.
            Vector2 direction = normalAttack.PlayerAttackDirection != Vector2.zero
                ? normalAttack.PlayerAttackDirection : enemyAnimation.FacingDirection;
            if (skillView.IsSpawned) skillView.PlaySkill(skill, direction);
            else PlayMeleeAnimation(skill, direction, transform.position);
        }
        else base.PlaySelectedAbilityAnimation(ability);
    }

    /// <summary>첫 각성과 반복 포효 모두 실제 방출 1초 전에 트렌트가 흙을 파고 나올 자리를 예약합니다.</summary>
    private void PrepareTreantEmergence()
    {
        int count = _phase == 3 ? phase3SummonCount : phase2SummonCount;
        if (!skillView.CanShowTreantEmergence(count)) return;
        var positions = summonAbility.PlanSummons(_phase == 2 ? phase2SummonSpacing : null);
        if (positions != null) skillView.BeginTreantEmergence(positions, summonAbility);
    }

    /// <summary>서버의 실행 잠금과 각 화면의 마지막 자세가 같은 시점에 끝나도록 전체 길이를 공유합니다.</summary>
    /// <param name="phase">진입할 페이즈입니다.</param>
    /// <returns>초당 20장 기준으로 2페이즈는 4초, 3페이즈는 4.9초에 해당하는 프레임 수입니다.</returns>
    private static int AwakeningFrameCount(int phase) => phase == 3 ? 98 : 80;

    /// <summary>서버가 첫 각성 중 지나간 동작을 순서대로 한 번씩 처리하고 마지막에 소환 능력의 잠금을 해제합니다.</summary>
    /// <param name="elapsedSeconds">첫 포효를 시작한 뒤 흐른 필드 시간입니다. 단위는 초입니다.</param>
    private void AdvanceAwakening(double elapsedSeconds)
    {
        int frame = (int)(elapsedSeconds * AwakeningFramesPerSecond);
        if (frame <= _lastAwakeningFrame) return;

        // 먼지에 가려지는 순간 정면으로 이어집니다. 다음 행동 전까지 방향만 유지하고 전투 타깃은 바꾸지 않습니다.
        if (_lastAwakeningFrame < DirectionalEntryFrames && frame >= DirectionalEntryFrames)
            enemyAnimation.SetFacingDirection(Vector2.down);

        // 2페이즈는 손을 짚고 몸을 일으킬 때, 3페이즈는 두 번째 박동 뒤 포자가 터질 때 소환합니다.
        int releaseFrame = _phase == 3 ? 66 : 54;
        int previewFrame = releaseFrame - Mathf.RoundToInt(BossSkillNetworkView.TreantEmergenceDurationSeconds * AwakeningFramesPerSecond);
        // 복원 직후 같은 페이즈의 소환수가 이미 연결돼 있다면 기존 개체를 유지하고 추가 소환을 생략합니다.
        if (!damageRule.IsProtectedBySummons)
        {
            if (_lastAwakeningFrame < previewFrame && frame >= previewFrame)
                PrepareTreantEmergence();
            if (_lastAwakeningFrame < releaseFrame && frame >= releaseFrame)
                summonAbility.ReleaseSummons();
        }
        _lastAwakeningFrame = frame;
        if (frame >= AwakeningFrameCount(_phase))
            summonAbility.FinishSummoning();
    }

    /// <summary>공통 컨트롤러가 모션 종료를 확인하면 다음 타격을 준비하거나 다음 행동으로 넘어갑니다.</summary>
    /// <param name="ability">실행 잠금을 해제한 능력입니다.</param>
    protected override void OnAbilityCompleted(EnemyAbility ability)
    {
        if (ability == approachAbility)
        {
            // 착지 후에도 같은 대상이어야 첫 타를 시도합니다. 사거리는 공통 발동 검사에서 다시 확인합니다.
            if (_comboTarget == null || !ability.isActiveAndEnabled) FinishMeleeCombo(completed: false);
            return;
        }
        if (ability == normalAttack && normalAttack.isActiveAndEnabled)
        {
            // 첫 타 이후에만 선택 기회를 남깁니다. 회피 대응을 포함한 모든 내려찍기는 마지막 타격입니다.
            if (normalAttack.ComboHitIndex == 0 && CurrentStep is PatternStep.Cleave or PatternStep.CleaveAndSlam)
                normalAttack.ComboHitIndex = 1;
            else
                FinishMeleeCombo(completed: true);
            return;
        }
        // 도약과 후속 연타는 한 묶음입니다. 마지막 동작에서만 후딜을 시작합니다.
        if (_phase >= 2 && ability == summonAbility)
        {
            // 각성이 끝난 뒤에는 후딜 중에도 피해를 받습니다.
            if (_isPhaseEntryRoar) skillView.EndAwakening();
            _isPhaseEntryRoar = false;
            BeginPatternRecovery(_phase == 3 ? phase3RoarRecoveryDuration : phase2RoarRecoveryDuration);
            if (_exhaustAfterAwakening)
            {
                _exhaustAfterAwakening = false;
                OnLastSummonDied();
            }
        }
        else if (_phase == 3 && ability == stompAbility && stompAbility.FinishWithRootInvasion)
            BeginPatternRecovery(phase3InvasionRecoveryDuration);
        else if (_phase == 3 && ability == stompAbility && stompAbility.TrackPlayer)
            BeginPatternRecovery(phase3TrackingRecoveryDuration);
        else if (ability == chargeAbility || ability == stompAbility)
        {
            BeginPatternRecovery(ShortRecoveryDuration);
            // 벽에 부딪힌 경우에도 제동이 끝난 뒤에만 경로 탐색을 재개합니다. 예약된 휴식은 그대로 보장합니다.
            if (ability == chargeAbility && chargeAbility.BlockedByTerrain && CurrentStep == PatternStep.Recovery &&
                enemyTargeting.TargetComponent != null && enemyTargeting.TargetComponent.TargetType == TargetType.Player)
                _pursuitTarget = enemyTargeting.TargetComponent;
        }
        else
            AdvanceStep();
    }

    /// <summary>같은 대상에게 이어 가던 연타를 마치고 마지막 타격에 맞는 반격 시간을 확보합니다.</summary>
    /// <param name="completed">예정된 마지막 타격까지 끝냈으면 true이며, 대상이 이탈하면 false입니다.</param>
    private void FinishMeleeCombo(bool completed)
    {
        float duration = ShortRecoveryDuration;
        if (completed && CurrentStep is PatternStep.CleaveAndSlam or PatternStep.RangedSlam)
            duration = _phase == 2 ? phase2SlamRecoveryDuration : slamRecoveryDuration;
        _comboTarget = null;
        normalAttack.ComboHitIndex = 0;
        normalAttack.SlamOverride = null;
        BeginPatternRecovery(duration);
    }

    /// <summary>공격 종료 직후 같은 틱의 재공격을 막고, 이미 예정된 후딜이나 휴식과는 긴 쪽만 적용합니다.</summary>
    /// <param name="duration">완료한 공격에 필요한 최소 대기 시간입니다. 단위는 초입니다.</param>
    private void BeginPatternRecovery(float duration)
    {
        double endsAt = FieldSimulationTime.Seconds(this) + duration;
        // 모든 유효한 배열은 Rest로 끝나므로 공격 뒤에는 반드시 다음 단계가 있습니다.
        if (_pattern[_patternIndex + 1] is PatternStep.Recovery or PatternStep.Rest)
        {
            AdvanceStep();
            _waitEndsAt = Math.Max(_waitEndsAt, endsAt);
            return;
        }

        // 다음 행동을 미리 소비하지 않아 후딜이 끝나면 포효나 필살기도 정확히 한 번 실행됩니다.
        CurrentStep = PatternStep.Recovery;
        _waitEndsAt = endsAt;
    }

    /// <summary>
    /// 마지막 트렌트의 사망을 통지받으면 즉시 공격을 중단합니다. 각성 중이면 종료 시 탈진하도록 예약합니다.
    /// 새로 소환한 트렌트가 모두 처치되면 같은 공격 사이클에서도 다시 탈진할 수 있습니다.
    /// </summary>
    private void OnLastSummonDied()
    {
        // 탈진 중에 알림이 겹쳐도 반격 시간을 연장하거나 중단한 행동을 다시 정리하지 않습니다.
        if (!_cycleStarted || _phase < 2 || enemyHealth.IsDead || damageRule.IsExposed ||
            damageRule.IsProtectedBySummons) return;

        if (_isPhaseEntryRoar)
        {
            _exhaustAfterAwakening = true;
            return;
        }

        // 공격을 취소하기 전에 약점을 노출해 다음 물리 갱신 전에도 후속 공격을 막습니다.
        damageRule.SetExposed(true);
        _waitEndsAt = FieldSimulationTime.Seconds(this) + RestDuration;

        _skipInterruptedStep = CancelCurrentAction();
        skillView.SyncDamageStatus(damageRule, _waitEndsAt, RestDuration);
    }

    /// <summary>탈진이나 각성이 기존 행동을 대체할 때 이동, 타격, 예약된 방출과 화면 예고를 함께 취소합니다.</summary>
    /// <returns>진행 중인 행동이나 남은 연타가 있어 탈진 후 다음 단계로 넘어가야 하면 참입니다.</returns>
    private bool CancelCurrentAction()
    {
        var interrupted = ReleaseExecutingAbility();
        // 타격 사이의 대기 중에도 진행 중인 연타로 간주하고 탈진 후에는 다음 행동부터 시작합니다.
        bool skipStep = interrupted != null || normalAttack.ComboHitIndex > 0;
        normalAttack.ComboHitIndex = 0;
        _comboTarget = null;
        _pursuitTarget = null;
        normalAttack.SlamOverride = null;
        if (approachAbility != null) approachAbility.CancelMovement();
        if (interrupted == chargeAbility) chargeAbility.CancelCharge();
        else if (interrupted == stompAbility) stompAbility.CancelStomp();
        else if (interrupted == normalAttack) normalAttack.ResetAttack();
        else if (interrupted == summonAbility) summonAbility.FinishSummoning();

        StopMoving();
        skillView.ClearAttackVisuals();
        return skipStep;
    }

    /// <summary>체력에 맞춰 다음 사이클을 정하고 새 페이즈에 진입하면 포효부터 시작합니다.</summary>
    private void BeginCycle()
    {
        damageRule.SetExposed(false);
        int nextPhase = GetHealthPhase();
        bool phaseChanged = nextPhase > _phase;
        if (phaseChanged)
        {
            // 복원 직후 첫 갱신에서는 이미 복구된 직접 소환수를 제거하지 않습니다.
            if (_cycleStarted)
            {
                CancelCurrentAction();
                damageRule.SummonGenerator?.DespawnSummons();
                skillView.SyncDamageStatus(damageRule);
            }
            _waitEndsAt = 0d;
            _skipInterruptedStep = false;
            _exhaustAfterAwakening = false;
            _lastAttack = null;
            _lastWasRupture = false;
            _phaseOneAttackRoll = 0f;
            _consecutiveMeleeGroups = 0;
            ResetOpeningHistory();
            _attacksUntilSpikes = 0;
        }
        // 회복해도 이전 페이즈로 돌아가지 않는다.
        _phase = Mathf.Max(_phase, nextPhase);
        enemyMovement.MoveSpeedOverride = enemyMovement.BaseMoveSpeed + (_phase - 1);
        normalAttack.BonusDamage = (_phase - 1) * bonusDamagePerPhase;
        normalAttack.SlamReachBonus = _phase == 3 ? phase3SlamReachBonus : slamReachBonus;
        normalAttack.Phase = _phase;
        if (approachAbility != null) approachAbility.SetPhase(_phase);
        chargeAbility.SetPhase(_phase, minimumChargeDistance);
        _pattern = _phase == 3 ? phase3Pattern : _phase == 2 ? phase2Pattern : phase1Pattern;
        // 새 페이즈에 들어갈 때는 먼저 포효하고 이후 큰 사이클의 나머지 행동으로 진행한다.
        int roarIndex = phaseChanged && _phase >= 2 ? Array.IndexOf(_pattern, PatternStep.Roar) : -1;
        _isPhaseEntryRoar = roarIndex >= 0;
        // 전환 포효만 직전 소환의 재사용 대기를 건너뜁니다. 발동 후에는 일반 소환과 같은 대기를 적용합니다.
        if (_isPhaseEntryRoar) summonAbility.ResetCooldown();
        _patternIndex = _isPhaseEntryRoar ? roarIndex : 0;
        _cycleStarted = true;
        EnterStep();
    }

    /// <summary>한 행동 묶음이 끝나면 다음으로 넘어가며, 긴 후딜 종료 후 새 사이클을 시작한다.</summary>
    private void AdvanceStep()
    {
        if (++_patternIndex >= _pattern.Length) BeginCycle();
        else EnterStep();
    }

    /// <summary>새 행동 진입 시 연타 순서를 초기화하고 첫 타 접근 기한과 각 능력의 설정을 준비합니다.</summary>
    private void EnterStep()
    {
        // 각성 후에는 한 마리만 남아도 반복 포효와 그 후딜을 생략합니다. 배열의 마지막은 항상 Rest입니다.
        while (!_isPhaseEntryRoar && _pattern[_patternIndex] == PatternStep.Roar && damageRule.IsProtectedBySummons)
            _patternIndex++;
        CurrentStep = _pattern[_patternIndex];
        _comboTarget = null;
        _pursuitTarget = null;
        normalAttack.ComboHitIndex = 0;
        double now = FieldSimulationTime.Seconds(this);
        _attackWaitEndsAt = now + attackWaitTimeout;
        if (IsPatternPause)
        {
            float duration = CurrentStep == PatternStep.Rest && _phase == 1 ? phase1RestDuration : ShortRecoveryDuration;
            _waitEndsAt = now + duration;
            return;
        }

        // 정해진 연속 가시 차례에 들어온 순간에만 앞선 일반 가시의 대기를 해제합니다.
        // 이전 모션과 후딜은 이미 끝났고, 전용 공격을 사용하면 일반 가시에도 다시 재사용 대기가 적용됩니다.
        if (_phase == 3 && CurrentStep == PatternStep.StompBarrage)
            stompAbility.ResetCooldown();
        ConfigureAbility(CurrentStep);
    }

    /// <summary>단계 진입 시와 플레이어 대응으로 공격이 달라졌을 때 뿌리 파열의 갈래, 파동 수와 돌진 횟수를 설정합니다.</summary>
    /// <param name="step">실행을 준비할 공격입니다. 추격과 대침식은 지정된 연속 가시 단계에서만 허용합니다.</param>
    private void ConfigureAbility(PatternStep step)
    {
        stompAbility.UseRootRupture = step == PatternStep.RootRupture;
        stompAbility.UseEnhancedRupture = stompAbility.UseRootRupture && _phase == 3;
        stompAbility.UseBranchingRupture = stompAbility.UseRootRupture && _phase == 2;
        if (step == PatternStep.Roar)
            summonAbility.SetSummonCount(_phase == 3 ? phase3SummonCount : phase2SummonCount);
        else if (step == PatternStep.Charge || step == PatternStep.DoubleCharge)
            chargeAbility.SetChargeCount(step == PatternStep.DoubleCharge ? 2 : 1);
        else if (step is PatternStep.Stomp or PatternStep.DoubleStomp or PatternStep.StompBarrage or PatternStep.RootRupture)
        {
            // 1·2페이즈 일반 가시에만 이 상한을 적용합니다. 3페이즈 추격 마무리는 전용 예고 시간으로 거리를 구합니다.
            stompAbility.MaxSpikeLead = (_phase, step) switch
            {
                (1, PatternStep.Stomp) => phase1MaxSpikeLead,
                (2, PatternStep.DoubleStomp) => phase2MaxSpikeLead,
                _ => 0f
            };
            stompAbility.UseBarrage = step == PatternStep.StompBarrage;
            // 3페이즈에서 첫 연속 가시는 플레이어를 추적하고, 휴식 직전의 연속 가시에만 대침식을 잇습니다.
            stompAbility.FinishWithRootInvasion = _phase == 3 && stompAbility.UseBarrage &&
                                                   _patternIndex == _pattern.Length - 2;
            stompAbility.TrackPlayer = _phase == 3 && stompAbility.UseBarrage &&
                                       _patternIndex == Array.IndexOf(_pattern, PatternStep.StompBarrage) &&
                                       !stompAbility.FinishWithRootInvasion;
            stompAbility.SetWaveCount(step == PatternStep.StompBarrage ? phase3StompCount : step == PatternStep.DoubleStomp ? 2 : 1);
            if (_phase == 2)
                stompAbility.SetWarningDuration(phase2WarningDuration, phase2FollowupWarningDuration);
            else
                stompAbility.SetWarningDuration(_phase == 3 ? phase3WarningDuration : phase1WarningDuration);
        }
    }

    private float ShortRecoveryDuration =>
        _phase == 1 ? phase1RecoveryDuration : _phase == 3 ? phase3RecoveryDuration : recoveryDuration;
    private float RestDuration => _phase == 3 ? phase3RestDuration : _phase == 2 ? phase2RestDuration : phase1RestDuration;

    /// <summary>BossDamageRule이 배율을 적용한 후 현재 페이즈에서 잃을 수 있는 체력만 허용합니다.</summary>
    /// <param name="damage">보호와 탈진을 반영한 양수 피해량입니다.</param>
    /// <returns>경계에 도달했거나 전환 포효 중이면 0입니다. 초과분은 다음 페이즈로 넘기지 않습니다.</returns>
    internal int LimitPhaseDamage(int damage)
    {
        if (!_configured) return damage;
        // 체력 차감부터 마지막 각성 자세까지 추가 피해를 막고, 예약된 탈진은 그 뒤에 적용합니다.
        if (_isPhaseEntryRoar) return 0;
        if (_phase == 3) return damage;

        // 연타나 후딜이 남아도 같은 틱의 다음 공격은 이미 차감된 체력을 기준으로 제한합니다.
        int remaining = enemyHealth.CurrentHealth - PhaseHealthFloor(_phase);
        return Math.Min(damage, Math.Max(0, remaining));
    }

    /// <summary>피해 제한과 페이즈 선택에 같은 정수 경계를 사용합니다. 곱셈 시 오버플로를 피하도록 먼저 long으로 계산합니다.</summary>
    /// <param name="phase">현재 전투 페이즈입니다.</param>
    /// <returns>해당 페이즈에서 남겨 둘 최소 체력입니다. 소수점 이하는 버립니다.</returns>
    private int PhaseHealthFloor(int phase) => (int)((3L - phase) * enemyHealth.MaxHealth / 3);

    /// <summary>현재 체력으로 진입할 수 있는 가장 높은 페이즈를 구합니다.</summary>
    /// <returns>체력 경계에 정확히 도달한 경우에도 다음 페이즈를 반환합니다.</returns>
    private int GetHealthPhase()
    {
        int currentHealth = enemyHealth.CurrentHealth;
        if (currentHealth <= PhaseHealthFloor(2)) return 3;
        return currentHealth <= PhaseHealthFloor(1) ? 2 : 1;
    }

    /// <summary>기본 패턴에서 근접 능력으로 처리할 단계인지 확인합니다.</summary>
    private static bool IsAttackStep(PatternStep step) =>
        step is PatternStep.Attack or PatternStep.Cleave or PatternStep.CleaveAndSlam or PatternStep.RangedSlam;

    /// <summary>빈 순서나 후딜만 있는 사이클을 실행하지 않도록 제작 순서를 검사한다.</summary>
    private static bool IsValidPattern(PatternStep[] pattern)
    {
        if (pattern == null || pattern.Length == 0 || pattern[pattern.Length - 1] != PatternStep.Rest)
            return false;
        bool hasAbility = false;
        for (int index = 0; index < pattern.Length; index++)
        {
            PatternStep step = pattern[index];
            if (!Enum.IsDefined(typeof(PatternStep), step)) return false;
            if (step == PatternStep.Rest && index != pattern.Length - 1) return false;
            hasAbility |= step != PatternStep.Recovery && step != PatternStep.Rest;
        }
        return hasAbility;
    }
}
