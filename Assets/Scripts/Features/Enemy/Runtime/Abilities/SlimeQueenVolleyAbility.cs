using System.IO;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>일반 상태는 1발, 예측 3발, 5발, 분열탄 순으로 쏜다. 광폭화하면 분열탄 뒤에 교차 탄막을 쏜다.</summary>
public sealed partial class SlimeQueenVolleyAbility : EnemyProjectileAbility
{
    // 상수와 공통 식별자
    private const int PredictionStep = 1;
    private const int FirstChargedStep = 2;
    private const int LastStep = 3;
    internal const float MuzzleHeight = 0.48f;
    private static readonly Vector2 MuzzleReach = new(0.55f, 0.38f);
    private const float ChargeStartTime = 0.10f;
    private const float SingleShotReleaseTime = 0.34f;
    private const float VolleyReleaseTime = 0.56f;
    private static readonly int SingleShotStateHash = Animator.StringToHash("Attack");
    private static readonly int VolleyStateHash = Animator.StringToHash("SingleShot");
    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");

    // Inspector 설정과 제작 참조
    [Header("일반 탄막 및 예측")]
    [SerializeField, Range(1f, 45f)] private float spreadAngle = 17f;
    [SerializeField, Range(3, 32)] private int splitCount = 4;
    [SerializeField, Min(0f)] private float predictionSeconds = .8f;
    [SerializeField, Min(0f)] private float maxLeadDistance = 4f;
    [SerializeField, Min(.1f)] private float singleShotSpeed = 18f;
    [SerializeField, Min(.1f)] private float predictionShotSpeed = 15f;
    [SerializeField, Min(.1f)] private float volleySpeed = 12f;
    [SerializeField, Min(.1f)] private float splitSpeed = 10f;

    [Header("점액 충전 및 발사 효과")]
    [SerializeField] private Transform chargePrefab;
    [SerializeField, Min(0f)] private float singleShotBurstScale = .5f;
    [SerializeField, Min(0f)] private float volleyBurstScale = 1.05f;
    [SerializeField, Min(0f)] private float followUpBurstScale = .85f;
    [SerializeField, Min(0f)] private float splitBurstScale = 1f;
    [SerializeField, Min(0f)] private float enragedSplitBurstScale = 1.35f;

    [Header("광폭화")]
    [SerializeField] private float enragedRange = 18f;
    [SerializeField] private float enragedCooldown = 1.8f;
    [SerializeField] private int enragedDamage = 8;
    [SerializeField, Range(1f, 45f)] private float enragedVolleyAngle = 11f;
    [SerializeField, Range(3, 32)] private int enragedSplitCount = 12;
    [SerializeField, Min(.1f)] private float enragedSingleShotSpeed = 22f;
    [SerializeField, Min(.1f)] private float enragedPredictionShotSpeed = 18f;
    [SerializeField, Min(.1f)] private float enragedVolleySpeed = 15f;
    [SerializeField, Min(.1f)] private float enragedSplitSpeed = 13f;
    private const double DefaultFollowUpDelay = .55d;
    private const double DefaultSplitFollowUpDelay = .42d;
    [SerializeField, Min(.01f)] private double followUpDelay = DefaultFollowUpDelay;
    [SerializeField, Min(.01f)] private double splitFollowUpDelay = DefaultSplitFollowUpDelay;

    // 실행 중 참조와 상태
    private SlimeMidbossEnrage _enrage;
    private SlimeQueenSplitGel _splitGel;
    private bool _enragedShot;
    private SpriteRenderer _bodyRenderer;
    private Animator _animator;
    private EnemyHitDeathVisual _bodyVisual;
    private SlimeMidbossVisual _slimeVisual;
    private SpriteRenderer[] _chargeSprites;
    private int _patternStep;
    private bool _isVolley;
    private GroundAttackPrediction _prediction;
    private double? _followUpTime;
    private Vector3 _volleyOrigin;
    private Vector2 _volleyDirection;

    internal override bool UsesSingleShotAnimation => _isVolley;
    public override bool IsExecuting => _dodging || base.IsExecuting || _followUpTime.HasValue ||
        (_splitGel != null && _splitGel.Active) ||
        (_enrage != null && _enrage.IsTransitioning);
    protected override float AttackCooldown => _enragedShot ? enragedCooldown : base.AttackCooldown;

    // 공격 사거리와 초기화
    /// <summary>광폭화 상태에 맞는 사거리 안에 대상이 있는지 확인한다.</summary>
    public override bool IsInRange(Collider2D[] targetColliders) =>
        IsInRange(targetColliders, IsEnraged ? enragedRange : activationRange);

    /// <summary>광폭화와 분열탄, 공격 자세에 사용할 컴포넌트를 찾는다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _enrage = GetComponent<SlimeMidbossEnrage>();
        _splitGel = GetComponent<SlimeQueenSplitGel>();
        _bodyRenderer = GetComponent<SpriteRenderer>();
        _animator = GetComponent<Animator>();
        _bodyVisual = GetComponent<EnemyHitDeathVisual>();
        _slimeVisual = GetComponent<SlimeMidbossVisual>();
    }

    // 분열탄과 후속 발사
    /// <summary>필드 시각을 기준으로 분열탄과 예약한 후속 발사를 처리한다.</summary>
    protected override void Update()
    {
        base.Update();
        if (!CanAdvanceAbility) return;

        double now = FieldSimulationTime.Seconds(this);
        if (!IsExecuting) TryStartDodge(now);
        AdvanceSplitGel(now);
        if (_followUpTime is double due && now >= due)
        {
            _followUpTime = null;
            if (GetComponent<EnemyHealth>().IsDead) return;
            FireFollowUp();
        }

        if (_patternStep == PredictionStep || _patternStep == SplitStep)
            _prediction.Observe(TryGetTarget(out var player) ? player : null, now);
    }

    /// <summary>분열 지점에 탄막과 점액 지대를 만들고 후속탄이나 킹의 협동 도약을 요청한다.</summary>
    private void AdvanceSplitGel(double now)
    {
        if (_splitGel == null || !_splitGel.Active ||
            !_splitGel.TryBurst(now, out Vector3 center, out Vector2 direction)) return;

        int count = _enragedShot ? enragedSplitCount : splitCount;
        if (GetComponent<EnemyHealth>().IsDead || !FireSpread(center, direction, count, 360f / count, radial: true))
            return;

        _splitGel.PlayBurst(center);
        _splitGel.AddPool(center, _enragedShot);
        if (_enragedShot)
            ScheduleFollowUp(center, direction, now + splitFollowUpDelay);
        else if (_enrage != null && _enrage.Partner != null &&
            _enrage.Partner.TryGetComponent<SlimeKingSpikeAbility>(out var king) &&
            TryGetTarget(out var player) && player.TargetType == TargetType.Player)
            king.RequestPairLeap(player, center, now);
    }

    /// <summary>분열탄과 교차 탄막은 후속탄을 다시 조준하지 않는다. 저장 복원 시에도 같은 발사 위치와 방향을 쓴다.</summary>
    private void ScheduleFollowUp(Vector3 origin, Vector2 direction, double dueTime)
    {
        _volleyOrigin = origin;
        _volleyDirection = direction;
        _followUpTime = dueTime;
    }

    /// <summary>저장한 위치와 방향을 기준으로 분열 후속탄이나 교차 탄막을 발사한다.</summary>
    private void FireFollowUp()
    {
        // 분열 뒤에는 마지막 패턴이, 교차 탄막 뒤에는 첫 패턴이 예약돼 있다.
        if (_patternStep == LastStep)
        {
            float splitAngle = 360f / enragedSplitCount;
            Vector2 between = Quaternion.Euler(0f, 0f, splitAngle * .5f) * _volleyDirection;
            if (FireSpread(_volleyOrigin, between, enragedSplitCount, splitAngle, radial: true))
                _splitGel.PlayBurst(_volleyOrigin);
        }
        else if (FireSpread(_volleyOrigin, _volleyDirection, 8, enragedVolleyAngle))
            ProjectileSpawner.PlayLaunchEffect(_volleyOrigin, followUpBurstScale);
    }

    private bool IsEnraged => _enrage != null && _enrage.IsEnraged;
    private int SplitStep => IsEnraged ? FirstChargedStep : LastStep;

    // 조준과 발사
    /// <summary>발사 준비 시점에 공격 단계와 광폭화 여부를 확정하고 조준 방향을 정한다.</summary>
    protected override Vector2 PrepareQueuedDirection(Vector2 direction, Vector2 targetPosition)
    {
        // 이번 공격의 탄 수와 속도는 발사 준비 시점의 광폭화 상태를 기준으로 정한다.
        _enragedShot = IsEnraged;
        _isVolley = (_enragedShot && _enrage.OpeningPending) || _patternStep >= FirstChargedStep;
        if (!_enragedShot && _patternStep != PredictionStep) return direction;

        if (!_isVolley && _patternStep == PredictionStep &&
            TryGetTarget(out var target) && target.TargetType == TargetType.Player)
        {
            Vector2 velocity = _prediction.Velocity(target, FieldSimulationTime.Seconds(this));
            targetPosition += Vector2.ClampMagnitude(velocity * predictionSeconds, maxLeadDistance);
        }

        // 몸통 중심과 실제 발사점의 높이 차이만큼 예측 위치가 빗나가지 않도록 한다.
        Vector2 aim = targetPosition - (Vector2)GetMuzzlePosition(GetCastFacing(direction));
        return aim == Vector2.zero ? direction : aim.normalized;
    }

    /// <summary>발사 이벤트에서 현재 단계에 맞는 점액탄을 쏘고 다음 패턴을 준비한다.</summary>
    protected override void ReleaseQueuedShot(Vector2 direction)
    {
        Vector3 origin = GetMuzzlePosition(_isVolley || _enragedShot || _patternStep == PredictionStep
            ? GetCastFacing(direction) : direction);
        bool opening = _enragedShot && _enrage.OpeningPending;
        if (!opening && _patternStep == SplitStep)
        {
            if (_splitGel == null || !TryGetTarget(out var target) || !target.CanBeTargeted) return;
            Vector2 offset = target.transform.position - origin;
            Vector2 velocity = _prediction.Velocity(target, FieldSimulationTime.Seconds(this));
            // 발사할 때 한 번만 조준한다. 가까운 대상에게는 비행 시간에 비례해 앞선다.
            float leadSeconds = SlimeQueenSplitGel.Duration(offset) * .5f;
            offset += Vector2.ClampMagnitude(velocity * leadSeconds, _enragedShot ? 6f : 4.5f);
            offset = Vector2.ClampMagnitude(offset, SlimeQueenSplitGel.MaxDistance);
            if (offset == Vector2.zero) offset = direction * .1f;
            _splitGel.Launch(origin, offset, SlimeQueenSplitGel.Duration(offset), _enragedShot);
            _patternStep = _enragedShot ? LastStep : 0;
            ProjectileSpawner.PlayLaunchEffect(origin, _enragedShot ? enragedSplitBurstScale : splitBurstScale);
            return;
        }
        int count = _isVolley ? (_enragedShot ? 9 : 5) : (_enragedShot || _patternStep == PredictionStep ? 3 : 1);
        float angle = _isVolley ? (_enragedShot ? enragedVolleyAngle : spreadAngle) : 15f;
        if (!FireSpread(origin, direction, count, angle)) return;
        if (_enragedShot && _isVolley)
        {
            _enrage.ConsumeOpening();
            ScheduleFollowUp(origin, direction, FieldSimulationTime.Seconds(this) + followUpDelay);
        }
        _patternStep = opening || _patternStep == LastStep ? 0 : _patternStep + 1;
        ProjectileSpawner.PlayLaunchEffect(origin, _isVolley ? volleyBurstScale : singleShotBurstScale);
    }

    /// <summary>지정한 탄 수와 간격에 따라 부채꼴이나 방사형으로 점액탄을 발사한다.</summary>
    private bool FireSpread(Vector3 origin, Vector2 direction, int count, float angle, bool radial = false)
    {
        // 홀수 탄막의 중앙은 조준선에, 짝수 탄막의 중앙 간격은 조준선 양옆에 둔다.
        float speed = radial ? (_enragedShot ? enragedSplitSpeed : splitSpeed)
            : count >= 5 ? (_enragedShot ? enragedVolleySpeed : volleySpeed)
            : _patternStep == PredictionStep ? (_enragedShot ? enragedPredictionShotSpeed : predictionShotSpeed)
            : _enragedShot ? enragedSingleShotSpeed : singleShotSpeed;
        float multiplier = speed / Mathf.Max(.01f, CheckpointProjectilePrefab.BaseProjectileSpeed);
        float middle = radial ? 0f : (count - 1) * .5f;
        bool fired = false;
        for (int i = 0; i < count; i++)
        {
            Vector2 shot = Quaternion.Euler(0f, 0f, angle * (i - middle)) * direction;
            fired |= _enragedShot
                ? TryFireProjectile(origin, shot, enragedDamage, speedMultiplier: multiplier)
                : TryFireCenterShot(origin, shot, multiplier);
        }
        return fired;
    }

    // 공격 자세와 충전 연출
    /// <summary>공격 모션의 진행도에 맞춰 몸통 움직임과 충전 효과를 갱신한다.</summary>
    private void LateUpdate()
    {
        if (_enrage != null && _enrage.IsTransitioning)
        {
            HideCharge();
            return;
        }
        if (_animator == null || !_animator.isActiveAndEnabled || _animator.runtimeAnimatorController == null ||
            _bodyRenderer == null || !_bodyRenderer.enabled)
        {
            _bodyVisual?.SetAttackBodyPose(Vector2.zero, 0f);
            HideCharge();
            return;
        }

        AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
        float clipTime = state.normalizedTime * state.length;
        bool isVolley = state.shortNameHash == VolleyStateHash;
        Vector2 facing = GetCastFacing(Vector2.down);
        if (isVolley || state.shortNameHash == SingleShotStateHash)
            ApplyAttackPose(clipTime, isVolley, facing.x);
        // 대기 전환 중에는 SlimeMidbossVisual이 남은 점프 높이를 부드럽게 내린다.
        else if (_slimeVisual == null || !_slimeVisual.isActiveAndEnabled)
            _bodyVisual?.SetAttackBodyPose(Vector2.zero, 0f);

        if (!isVolley || clipTime < ChargeStartTime || clipTime >= VolleyReleaseTime)
        {
            HideCharge();
            return;
        }

        if (_chargeSprites == null)
        {
            if (chargePrefab == null) return;
            var charge = Instantiate(chargePrefab, transform, false);
            _chargeSprites = charge.GetComponentsInChildren<SpriteRenderer>(true);
        }
        if (_chargeSprites.Length == 0) return;

        float progress = Mathf.InverseLerp(ChargeStartTime, VolleyReleaseTime, clipTime);
        Vector3 origin = GetMuzzlePosition(facing);
        _slimeVisual?.ShowChargeBubble(origin, progress);
        float radius = Mathf.Lerp(0.32f, 0.05f, progress);
        SpriteRenderer core = _chargeSprites[0];
        core.transform.position = origin;
        core.transform.localScale = Vector3.one * Mathf.Lerp(0.05f, 0.23f, progress);
        core.enabled = true;

        for (int i = 1; i < _chargeSprites.Length; i++)
        {
            SpriteRenderer droplet = _chargeSprites[i];
            float angle = ((i - 1f) / (_chargeSprites.Length - 1) + progress * 0.4f) * Mathf.PI * 2f;
            droplet.transform.position = origin + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
            droplet.transform.localScale = Vector3.one * Mathf.Lerp(0.075f, 0.035f, progress);
            droplet.enabled = true;
        }
    }

    /// <summary>충전과 발사 시점에 맞춰 퀸이 몸을 모았다 펴는 자세를 적용한다.</summary>
    private void ApplyAttackPose(float clipTime, bool isVolley, float facingX)
    {
        if (_bodyVisual == null)
            return;

        float releaseTime = isVolley ? VolleyReleaseTime : SingleShotReleaseTime;
        float recoilStart = releaseTime - 0.05f;
        float recoveryEnd = releaseTime + (isVolley ? 0.19f : 0.12f);
        Vector2 compressed = isVolley ? new Vector2(0.20f, -0.26f) : new Vector2(0.10f, -0.13f);
        Vector2 extended = isVolley ? new Vector2(-0.10f, 0.19f) : new Vector2(-0.05f, 0.09f);
        float forwardLean = isVolley ? 0.20f : 0.11f;

        Vector2 squash;
        float lean;
        if (clipTime < recoilStart)
        {
            float windup = Mathf.InverseLerp(isVolley ? ChargeStartTime : 0.12f, recoilStart, clipTime);
            squash = compressed * windup;
            lean = -forwardLean * 0.45f * windup;
        }
        else if (clipTime < releaseTime)
        {
            float release = Mathf.InverseLerp(recoilStart, releaseTime, clipTime);
            squash = Vector2.Lerp(compressed, extended, release);
            lean = Mathf.Lerp(-forwardLean * 0.45f, forwardLean, release);
        }
        else
        {
            float recovery = Mathf.InverseLerp(releaseTime, recoveryEnd, clipTime);
            float remaining = 1f - Mathf.SmoothStep(0f, 1f, recovery);
            float recoil = Mathf.Sin(recovery * Mathf.PI) * remaining;
            squash = extended * remaining + compressed * (.35f * recoil);
            lean = forwardLean * (remaining - 1.75f * recoil);
        }

        _bodyVisual.SetAttackBodyPose(squash, lean * facingX,
            _slimeVisual != null ? _slimeVisual.LandingOffset : Vector2.zero);
    }

    /// <summary>공격 모션에서 퀸이 바라보는 방향을 구한다.</summary>
    private Vector2 GetCastFacing(Vector2 fallback)
    {
        if (_animator == null || _animator.runtimeAnimatorController == null)
            return fallback;

        Vector2 facing = new(_animator.GetFloat(MoveXHash), _animator.GetFloat(MoveYHash));
        return facing == Vector2.zero ? fallback : facing.normalized;
    }

    /// <summary>회피와 분열탄, 예약된 공격과 충전 연출을 정리한다.</summary>
    protected override void OnDisable()
    {
        StopDodge();
        _dodgeReadyAt = 0;
        base.OnDisable();
        if (_splitGel != null) { _splitGel.Cancel(); _splitGel.ClearPools(); }
        _followUpTime = null;
        _prediction = default;
        _bodyVisual?.SetAttackBodyPose(Vector2.zero, 0f);
        HideCharge();
    }

    /// <summary>발사점에 표시한 충전 스프라이트를 숨긴다.</summary>
    private void HideCharge()
    {
        if (_chargeSprites == null || _chargeSprites.Length == 0 || !_chargeSprites[0].enabled)
            return;

        foreach (SpriteRenderer spriteRenderer in _chargeSprites)
            spriteRenderer.enabled = false;
    }

    /// <summary>몸통 크기와 조준 방향을 기준으로 점액탄의 발사 위치를 구한다.</summary>
    private Vector3 GetMuzzlePosition(Vector2 direction)
    {
        if (direction == Vector2.zero)
            return GetShotOrigin(direction);

        Vector2 localDirection = transform.InverseTransformDirection((Vector3)direction).normalized;
        // 공격 프레임의 외부 점액이 발사 위치를 밀어내지 않도록 몸통 기준점을 사용한다.
        Vector2 localOffset = Vector2.Scale(localDirection, MuzzleReach);
        return transform.TransformPoint(localOffset.x, MuzzleHeight + localOffset.y, 0f);
    }

    /// <summary>발사 모션이 끝나면 탄막 자세를 해제한다.</summary>
    protected override void OnQueuedShotFinished() => _isVolley = false;

    // 체크포인트 저장과 복원
    /// <summary>다음 공격 순서와 분열탄 또는 후속탄의 진행 상태를 저장한다.</summary>
    internal override AttackState CaptureAttackState()
    {
        ProjectileVolleyState? followUp = _followUpTime is double due
            ? new ProjectileVolleyState(ProjectileVolleyPhase.FollowUpWindup, _volleyOrigin, _volleyDirection,
                System.Math.Max(0d, due - FieldSimulationTime.Seconds(this)))
            : null;
        if (_splitGel != null && _splitGel.Active) followUp = _splitGel.Capture();
        return CaptureAttackState(_patternStep, _isVolley, followUp);
    }

    /// <summary>저장된 분열탄과 후속탄이 광폭화 여부와 패턴 순서에 맞는지 확인한다.</summary>
    internal static bool AllowsSavedVolley(AttackState state, bool enraged)
    {
        if (state.Volley is not { } volley) return true;
        if (volley.Phase == ProjectileVolleyPhase.SplitGelFlight)
            return state.CompletedSingleShots == (enraged ? LastStep : 0);
        return enraged && volley.Phase == ProjectileVolleyPhase.FollowUpWindup;
    }

    /// <summary>저장된 공격 단계와 남은 발사 시간이 퀸의 패턴에 맞는지 검사한다.</summary>
    private protected override void ValidatePatternState(AttackState state)
    {
        if (state.CompletedSingleShots > LastStep)
            throw new InvalidDataException("Saved attack cycle differs from the Slime Queen prefab.");
        if (state.Volley is { Phase: ProjectileVolleyPhase.SplitGelFlight } flight)
        {
            if (state.ShotPending || state.CompletedSingleShots is not (0 or LastStep) ||
                flight.Direction == Vector2.zero || flight.Direction.magnitude > SlimeQueenSplitGel.MaxDistance + .001f ||
                flight.Remaining > SlimeQueenSplitGel.Duration(flight.Direction) + .0001d ||
                !TryGetComponent<SlimeQueenSplitGel>(out _))
                throw new InvalidDataException("Invalid saved Slime Queen split gel flight.");
            return;
        }
        // 대기시간을 줄인 프리팹도 기존 기본값으로 저장된 후속탄을 복원할 수 있어야 한다.
        if (state.Volley is { Phase: ProjectileVolleyPhase.FollowUpWindup } split && state.CompletedSingleShots == LastStep)
        {
            if (state.ShotPending || split.Remaining > System.Math.Max(DefaultSplitFollowUpDelay, splitFollowUpDelay) + .0001d ||
                !TryGetComponent<SlimeQueenSplitGel>(out _))
                throw new InvalidDataException("Invalid saved Slime Queen split gel follow-up.");
            return;
        }
        if (state.Volley is { } followUp &&
            (followUp.Phase != ProjectileVolleyPhase.FollowUpWindup || state.ShotPending ||
             state.CompletedSingleShots != 0 || followUp.Remaining > System.Math.Max(DefaultFollowUpDelay, followUpDelay) + .0001d ||
             (followUp.Direction - state.Direction).sqrMagnitude > .0001f))
            throw new InvalidDataException("Invalid saved Slime Queen follow-up volley.");
    }

    /// <summary>저장한 공격 순서와 분열탄 비행 또는 후속탄 예약을 복원한다.</summary>
    internal override void RestoreAttackState(AttackState state)
    {
        base.RestoreAttackState(state);
        _enragedShot = IsEnraged;
        _patternStep = state.CompletedSingleShots;
        _isVolley = state.IsSingleShotAttack;
        _prediction = default;
        _followUpTime = null;
        if (_splitGel != null) _splitGel.Cancel();
        if (state.Volley is not { } followUp) return;
        if (followUp.Phase == ProjectileVolleyPhase.SplitGelFlight)
        {
            _splitGel.Launch(followUp.Origin, followUp.Direction, followUp.Remaining, _enragedShot);
            return;
        }
        ScheduleFollowUp(followUp.Origin, followUp.Direction, FieldSimulationTime.Seconds(this) + followUp.Remaining);
    }
}
