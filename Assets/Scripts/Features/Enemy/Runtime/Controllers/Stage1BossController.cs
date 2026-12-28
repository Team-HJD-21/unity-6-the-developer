using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;

/// <summary>페이즈별 행동 순서와 탈진 시간을 관리한다. 효과 실행은 각 능력에 맡긴다.</summary>
public sealed partial class Stage1BossController : BossEnemyController
{
    // 상수와 공통 식별자
    private static readonly int AttackState = Animator.StringToHash("Attack");
    private static readonly int StompState = Animator.StringToHash("Stomp");
    private static readonly int RoarState = Animator.StringToHash("Roar");

    /// <summary>페이즈별 행동 순서에 배치할 공격과 대기 단계를 구분한다.</summary>
    private enum PatternStep
    {
        Attack, DoubleAttack, TripleAttack, Stomp, DoubleStomp, Roar, Recovery, Rest,
        Charge, DoubleCharge, StompBarrage
    }

    // Inspector 설정과 제작 참조
    [Header("능력")]
    [SerializeField] private BossCloseRangeAbility normalAttack;
    [SerializeField] private EnemySummonAbility summonAbility;
    [SerializeField] private BossStompAbility stompAbility;
    [SerializeField] private BossChargeAbility chargeAbility;

    [Header("참조")]
    [SerializeField] private EnemyHealth enemyHealth;
    [SerializeField] private BossDamageRule damageRule;
    [SerializeField] private BossSkillNetworkView skillView;

    [Header("페이즈별 포효 소환")]
    [SerializeField, Min(1)] private int phase2SummonCount = 2;
    [SerializeField, Min(1)] private int phase3SummonCount = 4;

    [Header("페이즈별 근접 공격")]
    [SerializeField, Min(0)] private int bonusDamagePerPhase = 5;

    [Header("페이즈별 원 예고 시간")]
    [SerializeField, Min(0.1f)] private float phase1WarningDuration = .5f;
    [SerializeField, Min(0.1f)] private float phase2WarningDuration = .45f;
    [SerializeField, Min(0.1f)] private float phase3WarningDuration = .5f;

    [Header("3페이즈 연속 원")]
    [SerializeField, Min(1)] private int phase3StompCount = 2;

    [Header("페이즈별 행동 순서")]
    [Tooltip("근접 공격은 첫 타에만 접근하고 사거리 이탈 시 남은 연타를 취소한다. Recovery는 짧은 후딜, 마지막 Rest는 사이클 종료 대기다.")]
    [SerializeField] private PatternStep[] phase1Pattern =
    {
        PatternStep.Charge, PatternStep.DoubleAttack, PatternStep.Recovery, PatternStep.Stomp,
        PatternStep.Charge, PatternStep.Attack, PatternStep.Rest
    };
    [SerializeField] private PatternStep[] phase2Pattern =
    {
        PatternStep.Charge, PatternStep.DoubleAttack, PatternStep.Recovery, PatternStep.DoubleStomp,
        PatternStep.Attack, PatternStep.Recovery, PatternStep.Roar,
        PatternStep.Charge, PatternStep.DoubleAttack, PatternStep.DoubleStomp, PatternStep.Rest
    };
    [SerializeField] private PatternStep[] phase3Pattern =
    {
        PatternStep.DoubleCharge, PatternStep.TripleAttack, PatternStep.Recovery, PatternStep.StompBarrage,
        PatternStep.Roar, PatternStep.DoubleCharge, PatternStep.DoubleAttack,
        PatternStep.StompBarrage, PatternStep.Rest
    };

    [Header("행동 묶음 사이 짧은 후딜")]
    [SerializeField, Min(0f)] private float recoveryDuration = 0.4f;
    [SerializeField, Min(0f)] private float phase3RecoveryDuration = 0.4f;

    [Header("근접 공격 대기 상한")]
    [Tooltip("각 근접 공격을 시작하지 못한 채 기다릴 수 있는 시간이다. 실행 중인 모션은 끊지 않는다.")]
    [SerializeField, Min(0.1f)] private float attackWaitTimeout = 1.8f;

    [Header("1페이즈 사이클 종료 대기 · 2/3페이즈 소환수 전멸 시 탈진")]
    [SerializeField, Min(0f)] private float phase1RestDuration = 1.4f;
    [SerializeField, Min(0f)] private float phase2RestDuration = 3f;
    [SerializeField, Min(0f)] private float phase3RestDuration = 4f;

    // 실행 중 참조와 상태
    /// <summary>이번 사이클에서 소환수 전멸로 탈진할 수 있는지 구분한다.</summary>
    private enum ExhaustionState { Available, Active, Spent }
    private ExhaustionState _exhaustionState;
    private bool _skipInterruptedStep;
    private PatternStep[] _pattern;
    private NavMeshAgent _navigationAgent;
    private int _patternIndex;
    private int _phase = 1;
    private int _remainingAttacks;
    private double _waitEndsAt;
    private double _attackWaitEndsAt;
    private bool _cycleStarted;
    private bool _configured;

    public int Phase => _phase;
    public bool IsResting => _cycleStarted && (_exhaustionState == ExhaustionState.Active || IsPatternPause);
    private bool IsPatternPause => CurrentStep == PatternStep.Recovery || CurrentStep == PatternStep.Rest;
    private PatternStep CurrentStep => _pattern[_patternIndex];

    /// <summary>패턴 실행과 이동, 피해 처리에 필요한 참조를 준비한다.</summary>
    protected override void Awake()
    {
        // Unity 생명주기
        if (normalAttack == null) normalAttack = GetComponent<BossCloseRangeAbility>();
        if (summonAbility == null) summonAbility = GetComponent<EnemySummonAbility>();
        if (stompAbility == null) stompAbility = GetComponent<BossStompAbility>();
        if (chargeAbility == null) chargeAbility = GetComponent<BossChargeAbility>();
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
        if (damageRule != null && damageRule.SummonGenerator != null)
            damageRule.SummonGenerator.LastSummonDied += OnLastSummonDied;
    }

    /// <summary>소환수 사망 알림과 진행 중인 행동, 보스 연출을 정리한다.</summary>
    protected override void OnDisable()
    {
        if (damageRule != null && damageRule.SummonGenerator != null)
            damageRule.SummonGenerator.LastSummonDied -= OnLastSummonDied;
        _exhaustionState = ExhaustionState.Available;
        HideStatusVisuals();
        ResetMovementVisual();
        if (damageRule != null) damageRule.SetExposed(false);
        if (enemyMovement != null) enemyMovement.MoveSpeedOverride = null;
        if (normalAttack != null) normalAttack.BonusDamage = 0;
        _cycleStarted = false;
        _phase = 1;
        base.OnDisable();
    }

    /// <summary>탈진과 휴식 시간을 먼저 처리한 뒤 현재 패턴에 맞춰 행동한다.</summary>
    public override void ExecuteBehavior()
    {
        // 외부 호출과 상태 변경
        if (!_configured || enemyHealth.IsDead) { StopMoving(); return; }
        if (!_cycleStarted) BeginCycle();

        if (IsResting)
        {
            StopMoving();
            double now = FieldSimulationTime.Seconds(this);
            if (now < _waitEndsAt) return;
            if (_exhaustionState == ExhaustionState.Active)
            {
                _exhaustionState = ExhaustionState.Spent;
                damageRule.SetExposed(false);
                if (GetHealthPhase() > _phase)
                {
                    BeginCycle();
                    return;
                }
                if (_skipInterruptedStep || IsPatternPause)
                {
                    // 탈진이 취소한 공격의 후딜을 대신한다. 다음 실제 행동까지 진행한다.
                    do AdvanceStep(); while (IsPatternPause);
                    return;
                }
                // 접근만 하던 중이면 같은 공격을 다시 시도할 시간을 준다.
                if (IsAttackStep(CurrentStep)) _attackWaitEndsAt = now + attackWaitTimeout;
                return;
            }
            AdvanceStep();
            return;
        }
        // 휘두르는 중 잠깐 벗어났다 돌아와도 현재 타격까지만 마친다.
        if (_remainingAttacks > 1 && normalAttack.IsExecuting &&
            !normalAttack.IsInRange(enemyTargeting.TargetColliders))
            _remainingAttacks = 1;

        base.ExecuteBehavior();
    }

    /// <summary>사망할 때 탈진과 약점 노출, 상태 연출을 해제한다.</summary>
    public override void OnDeath()
    {
        _exhaustionState = ExhaustionState.Available;
        HideStatusVisuals();
        if (damageRule != null) damageRule.SetExposed(false);
        base.OnDeath();
    }

    /// <summary>이전 행동이 끝난 뒤 현재 패턴 단계에 사용할 능력을 선택한다.</summary>
    protected override EnemyAbility SelectAbility()
    {
        // 파생 클래스 공통 처리
        if (IsResting) return null;

        // 종료 이벤트와 Idle 복귀 사이에 다음 공격을 위해 추적을 시작하지 않는다.
        if (_movementAnimator != null && _movementAnimator.isActiveAndEnabled && _movementAnimator.isInitialized)
        {
            int state = _movementAnimator.GetCurrentAnimatorStateInfo(0).shortNameHash;
            if (state == AttackState || state == StompState || state == RoarState)
                return null;
        }

        // 공통 컨트롤러가 이전 능력의 완료를 처리한 뒤에만 새 페이즈를 선택한다.
        // 완료 알림이 새 포효 단계를 건너뛰는 것을 막는다.
        if (GetHealthPhase() > _phase)
            BeginCycle();

        // 타깃을 계속 쫓기만 해도 원 공격·포효까지 진행할 수 있게 한다.
        if (IsAttackStep(CurrentStep) && FieldSimulationTime.Seconds(this) >= _attackWaitEndsAt)
            AdvanceStep();
        if ((CurrentStep == PatternStep.Charge || CurrentStep == PatternStep.DoubleCharge) && chargeAbility.IsInStoppingRange)
            AdvanceStep();

        return CurrentStep switch
        {
            PatternStep.Roar => summonAbility,
            PatternStep.Stomp or PatternStep.DoubleStomp or PatternStep.StompBarrage => stompAbility,
            PatternStep.Charge or PatternStep.DoubleCharge => chargeAbility,
            PatternStep.Attack or PatternStep.DoubleAttack or PatternStep.TripleAttack => normalAttack,
            _ => null
        };
    }

    /// <summary>첫 근접 공격 전에는 추적하고 연타 도중 사거리를 벗어나면 다음 단계로 넘어간다.</summary>
    protected override void OnAbilityConditionFailed(EnemyAbility ability, bool isInTargetRange)
    {
        if (ability == normalAttack && _remainingAttacks == AttackCount(CurrentStep))
        {
            MoveToTarget(isInTargetRange);
            return;
        }

        StopMoving();
        if (ability == normalAttack && !isInTargetRange)
            AdvanceStep();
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

    /// <summary>돌진을 제외한 공격의 시작 모션을 재생한다.</summary>
    protected override void PlaySelectedAbilityAnimation(EnemyAbility ability)
    {
        // 돌진은 능력이 준비·이동 모션을 직접 처리한다.
        if (ability == chargeAbility) return;
        if (ability == summonAbility) skillView.PlayPhaseRoar(_phase);
        else if (ability == stompAbility) skillView.PlaySkill(BossSkill.Stomp);
        else base.PlaySelectedAbilityAnimation(ability);
    }

    /// <summary>실제 능력이 끝난 후에만 다음 단계로 진행한다.</summary>
    protected override void OnAbilityCompleted(EnemyAbility ability)
    {
        if (ability == normalAttack && --_remainingAttacks > 0)
        {
            _attackWaitEndsAt = FieldSimulationTime.Seconds(this) + attackWaitTimeout;
            return;
        }
        AdvanceStep();
    }

    /// <summary>마지막 소환수가 죽으면 진행 중인 공격을 즉시 중단하고 탈진에 들어간다.</summary>
    private void OnLastSummonDied()
    {
        // 내부 처리
        if (!_cycleStarted || _phase < 2 || enemyHealth.IsDead || damageRule.IsProtectedBySummons ||
            _exhaustionState != ExhaustionState.Available) return;
        // 사망 콜백에서 즉시 잠근다. 다음 FixedUpdate 전에 오는 애니메이션 이벤트도 무효화한다.
        _exhaustionState = ExhaustionState.Active;
        damageRule.SetExposed(true);
        _waitEndsAt = FieldSimulationTime.Seconds(this) + RestDuration;

        var interrupted = ReleaseExecutingAbility();
        // 연타 사이에는 실행 중인 능력이 없어도 이미 타격을 시작했다면 탈진 후 해당 연타를 건너뛴다.
        _skipInterruptedStep = interrupted != null ||
            (IsAttackStep(CurrentStep) && _remainingAttacks < AttackCount(CurrentStep));
        if (interrupted == chargeAbility) chargeAbility.CancelCharge();
        else if (interrupted == stompAbility) stompAbility.CancelStomp();
        else if (interrupted == normalAttack) normalAttack.ResetAttack();
        else if (interrupted == summonAbility) summonAbility.OnSummonAnimationFinished();

        StopMoving();
        skillView.ClearAttackVisuals();
        skillView.SyncDamageStatus(damageRule, _waitEndsAt, RestDuration);
    }

    /// <summary>체력에 맞춰 다음 사이클을 정하고 새 페이즈에 진입하면 포효부터 시작한다.</summary>
    private void BeginCycle()
    {
        // 소환수 전멸로 발생하는 탈진은 한 사이클에 한 번만 허용한다.
        _exhaustionState = ExhaustionState.Available;
        damageRule.SetExposed(false);
        int nextPhase = GetHealthPhase();
        bool phaseChanged = nextPhase > _phase;
        // 회복해도 이전 페이즈로 돌아가지 않는다.
        _phase = Mathf.Max(_phase, nextPhase);
        enemyMovement.MoveSpeedOverride = enemyMovement.BaseMoveSpeed + (_phase - 1);
        normalAttack.BonusDamage = (_phase - 1) * bonusDamagePerPhase;
        chargeAbility.SetPhase(_phase);
        _pattern = _phase == 3 ? phase3Pattern : _phase == 2 ? phase2Pattern : phase1Pattern;
        // 새 페이즈에 들어갈 때는 먼저 포효하고 이후 큰 사이클의 나머지 행동으로 진행한다.
        int roarIndex = phaseChanged && _phase >= 2 ? Array.IndexOf(_pattern, PatternStep.Roar) : -1;
        _patternIndex = roarIndex >= 0 ? roarIndex : 0;
        _cycleStarted = true;
        EnterStep();
    }

    /// <summary>한 행동 묶음이 끝나면 다음으로 넘어가며, 긴 후딜 종료 후 새 사이클을 시작한다.</summary>
    private void AdvanceStep()
    {
        if (++_patternIndex >= _pattern.Length) BeginCycle();
        else EnterStep();
    }

    /// <summary>연속 공격 수·원 파동 수·소환 수·후딜을 이번 행동에 맞게 설정한다.</summary>
    private void EnterStep()
    {
        PatternStep step = CurrentStep;
        _remainingAttacks = AttackCount(step);
        if (IsAttackStep(step))
            _attackWaitEndsAt = FieldSimulationTime.Seconds(this) + attackWaitTimeout;

        if (step == PatternStep.Roar)
            summonAbility.SetSummonCount(_phase == 3 ? phase3SummonCount : phase2SummonCount);
        else if (step == PatternStep.Charge || step == PatternStep.DoubleCharge)
            chargeAbility.SetChargeCount(step == PatternStep.DoubleCharge ? 2 : 1);
        else if (step == PatternStep.Stomp || step == PatternStep.DoubleStomp || step == PatternStep.StompBarrage)
        {
            stompAbility.UseBarrage = step == PatternStep.StompBarrage;
            // 3페이즈의 마지막 연속 가시에만 필살기를 잇는다.
            stompAbility.FinishWithRootInvasion = _phase == 3 && stompAbility.UseBarrage &&
                                                   _patternIndex == _pattern.Length - 2;
            stompAbility.TrackPlayer = _phase == 3 && stompAbility.UseBarrage &&
                                       _patternIndex == Array.IndexOf(_pattern, PatternStep.StompBarrage) &&
                                       !stompAbility.FinishWithRootInvasion;
            stompAbility.SetWaveCount(step == PatternStep.StompBarrage ? phase3StompCount : step == PatternStep.DoubleStomp ? 2 : 1);
            stompAbility.SetWarningDuration(_phase == 3 ? phase3WarningDuration : _phase == 2 ? phase2WarningDuration : phase1WarningDuration);
        }

        // Rest 자체는 약점을 열지 않는다.
        if (!IsPatternPause) return;
        float duration = step == PatternStep.Rest && _phase == 1
            ? phase1RestDuration
            : _phase == 3 ? phase3RecoveryDuration : recoveryDuration;
        _waitEndsAt = FieldSimulationTime.Seconds(this) + duration;
    }

    private float RestDuration => _phase == 3 ? phase3RestDuration : _phase == 2 ? phase2RestDuration : phase1RestDuration;

    /// <summary>최대 체력의 3분의 2와 3분의 1을 경계로 현재 체력에 해당하는 페이즈를 구한다.</summary>
    private int GetHealthPhase()
    {
        int currentHealth = enemyHealth.CurrentHealth;
        int maxHealth = enemyHealth.MaxHealth;
        if (currentHealth <= maxHealth / 3) return 3;
        return currentHealth <= 2L * maxHealth / 3 ? 2 : 1;
    }

    /// <summary>현재 단계에서 근접 공격을 반복할 횟수를 구한다.</summary>
    private static int AttackCount(PatternStep step) => step switch
    {
        PatternStep.Attack => 1,
        PatternStep.DoubleAttack => 2,
        PatternStep.TripleAttack => 3,
        _ => 0
    };

    /// <summary>현재 단계가 근접 공격인지 확인한다.</summary>
    private static bool IsAttackStep(PatternStep step) => AttackCount(step) > 0;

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
