using System;
using System.Collections.Generic;
using System.IO;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>단발과 연속 탄막을 번갈아 사용하고 각 탄막의 시전 시작에 조준을 고정한다.</summary>
public sealed partial class GoblinMageBossAbility : EnemyProjectileAbility
{
    // Inspector 설정과 제작 참조
    [Header("지팡이 충전 및 발사 효과")]
    [SerializeField] private Transform staffChargePrefab;
    [SerializeField, Min(0f)] private float singleShotBurstScale = 1.55f;
    [SerializeField, Min(0f)] private float spreadBurstScale = 2.45f;
    [SerializeField, Min(0f)] private float followUpBurstScale = 1.95f;
    [SerializeField, Min(0f)] private float orbBurstScale = 1.15f;

    // SingleShot 클립의 발사 이벤트 0.315초 / 상태 재생 배율 0.9.
    private const float SingleShotWindup = .35f;
    private const float SpreadWindup = .6f;

    [SerializeField, Min(1)] private int singleShotsBeforeSpread = 2;
    [SerializeField, Range(1f, 45f)] private float spreadAngle = 22f;
    [SerializeField, Range(1f, 45f)] private float followUpAngle = 9f;
    [SerializeField, Min(1)] private int sideProjectileDamage = 6;
    [SerializeField, Min(0f)] private float retargetDelay = 0.3f;
    [FormerlySerializedAs("followUpWarningDuration")]
    [SerializeField, Min(SingleShotWindup)] private float followUpWindupDuration = 0.45f;
    [SerializeField, Min(0f)] private float recoveryDuration = 0.5f;

    [Header("감속 구역")]
    [SerializeField, Min(0.01f)] private float slowZoneRadius = 5f;
    [SerializeField, Range(0.05f, 1f)] private float slowZoneSpeedMultiplier = 0.85f;
    [SerializeField] private LineRenderer slowZoneRingPrefab;

    [Header("발사 자세의 지팡이 끝 (로컬 XY)")]
    [SerializeField] private Vector2 castStaffTipDown;
    [SerializeField] private Vector2 castStaffTipUp;
    [SerializeField] private Vector2 castStaffTipLeft;
    [SerializeField] private Vector2 castStaffTipRight;

    // 실행 중 참조와 상태
    private int _completedSingleShots;
    private bool _isSingleShotAttack;
    private bool _followUpAnimationStarted;
    private ProjectileVolleyPhase? _phase;
    private Vector3 _volleyOrigin;
    private Vector2 _volleyDirection;
    private double _nextPhaseTime;
    private EnemyAnimation _animation;
    private GroundAttackPrediction _playerMotion;
    private GoblinMageCastVisual _castVisual;
    private readonly List<Collider2D> _playerHits = new();
    private AreaSlowTracker _slowZone;
    private LineRenderer _slowZoneRing;
    private Vector3 _ringScale;
    private float _ringRadius;

    /// <summary>메이지의 다음 공격을 보류해야 하는지 확인한다.</summary>
    private bool AttackInProgress => StormActive || base.IsExecuting || _phase.HasValue || CirclesBlockAttack;
    public override bool IsExecuting => AttackInProgress || EnrageBlocksAttack;
    internal override bool UsesSingleShotAnimation => _isSingleShotAttack;

    // Unity 생명주기
    /// <summary>지팡이 공격과 주문 연출, 감속에 필요한 참조를 준비한다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _animation = GetComponent<EnemyAnimation>();
        _presentation = GetComponent<MidbossPresentation>();
        _health = GetComponent<EnemyHealth>();
        _movement = GetComponent<EnemyMovement>();
        _slowZone ??= new AreaSlowTracker(this, GetInstanceID(), _playerHits);

        if (slowZoneRingPrefab != null)
        {
            _slowZoneRing = Instantiate(slowZoneRingPrefab, transform, false);
            _slowZoneRing.name = "Slow Zone Ring";
            UpdateSlowZoneRing();
        }
    }

    /// <summary>광폭화 조건을 확인할 수 있도록 피격 알림을 구독한다.</summary>
    private void OnEnable()
    {
        if (_health != null) _health.DamageApplied += OnDamageApplied;
        if (_slowZoneRing != null)
            _slowZoneRing.enabled = true;
    }

    private bool UseRemotePresentation => _presentation != null && _presentation.IsSpawned && !_presentation.IsServer;

    /// <summary>감속 범위와 지팡이, 마법구, 마법진을 현재 시전 단계에 맞춰 표시한다.</summary>
    private void LateUpdate()
    {
        UpdateSlowZoneRing();
        if (_presentation != null && staffChargePrefab != null)
        {
            if (_castVisual == null || !_castVisual.IsInitialized)
                _castVisual = new GoblinMageCastVisual(GetComponent<Animator>(), staffChargePrefab);
            DrawEnrage();
        }
        DrawOrbit();
        DrawCircles();
    }

    /// <summary>공격 권한이 있는 쪽에서 순간이동과 감속 영역의 진입과 이탈을 처리한다.</summary>
    private void FixedUpdate()
    {
        if (!HasAbilityAuthority)
        {
            _slowZone.Clear();
            return;
        }
        if (!CanAdvanceAbility)
            return;

        // 공격 사거리 밖에서도 감지한 플레이어에게 접근한다.
        if (!IsExecuting && TryBlink())
            ResetCooldown();

        _slowZone.Collect(transform.position, slowZoneRadius, slowZoneSpeedMultiplier);
        _slowZone.FinishStep();
    }

    /// <summary>메이지의 위치와 감속 반경에 맞춰 범위 표시를 갱신한다.</summary>
    private void UpdateSlowZoneRing()
    {
        if (_slowZoneRing == null)
            return;

        Vector3 scale = transform.lossyScale;
        if (_ringScale == scale && _ringRadius == slowZoneRadius)
            return;
        _ringScale = scale;
        _ringRadius = slowZoneRadius;
        var ringTransform = _slowZoneRing.transform;
        int segments = _slowZoneRing.positionCount;
        for (int i = 0; i < segments; i++)
        {
            float angle = i * (2f * Mathf.PI / segments);
            Vector3 offset = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * slowZoneRadius;
            _slowZoneRing.SetPosition(i, ringTransform.InverseTransformVector(offset));
        }
    }

    /// <summary>필드 진행 상태를 확인하며 주문과 탄막의 다음 단계를 처리한다.</summary>
    protected override void Update()
    {
        base.Update();
        if (!CanAdvanceAbility) return;

        double now = FieldSimulationTime.Seconds(this);
        TryGetTarget(out var target);
        _playerMotion.Observe(target, now);
        UpdateEnrage(now);
        if (StormActive) AdvanceStorm(now);
        // 앞선 공격의 피해 처리 중 전투가 끝날 수 있어, 같은 프레임의 다음 공격도 실행 직전에 다시 확인한다.
        if (_orbit.Active && CanAdvanceAbility) AdvanceOrbit(now);
        if (_circles.Count > 0 && CanAdvanceAbility) AdvanceCircles(now);
        if (_phase.HasValue && _phase != ProjectileVolleyPhase.FirstWindup && CanAdvanceAbility)
            AdvanceVolley(now);
    }

    /// <summary>첫 탄막 이후 대상을 다시 조준하고 후속탄의 준비와 발사, 후딜을 처리한다.</summary>
    private void AdvanceVolley(double now)
    {
        // 첫 탄막의 마무리 자세가 끝나면 후속탄 발사 시점에 맞춰 짧은 시전 모션을 한 번 재생한다.
        if (_phase == ProjectileVolleyPhase.FollowUpWindup && !_followUpAnimationStarted &&
            now >= _nextPhaseTime - SingleShotWindup && now < _nextPhaseTime)
        {
            _followUpAnimationStarted = true;
            _animation?.PlayAbilityAnimation(singleShot: true);
        }
        if (now < _nextPhaseTime)
            return;

        switch (_phase.Value)
        {
            case ProjectileVolleyPhase.WaitingToRetarget:
                if (!TryGetAimPosition(out Vector2 targetPosition) || targetPosition == (Vector2)transform.position)
                {
                    _completedSingleShots = 0;
                    BeginRecovery(now);
                    return;
                }

                Vector2 aimDirection = (targetPosition - (Vector2)transform.position).normalized;
                _animation?.SetFacingDirection(aimDirection);
                Vector3 origin = GetStaffTip(EnemyAnimation.GetAnimationDirection(aimDirection));
                BeginWindup(ProjectileVolleyPhase.FollowUpWindup, origin,
                    AimFromStaffTip(origin, targetPosition, aimDirection), now + followUpWindupDuration);
                break;
            case ProjectileVolleyPhase.FollowUpWindup:
                int firedCount = FirePair(_volleyOrigin, _volleyDirection, followUpAngle);
                if (firedCount > 0)
                    ProjectileSpawner.PlayLaunchEffect(_volleyOrigin, followUpBurstScale);
                if (firedCount == 2)
                {
                    _completedSingleShots = 0;
                    if (!EnrageBlocksAttack && TryGetPlayerPosition(out Vector2 player))
                        StartCircles(player, now);
                }
                BeginRecovery(now);
                break;
            case ProjectileVolleyPhase.Recovery:
                ClearVolley();
                break;
        }
    }

    /// <summary>피격 알림을 해제하고 남아 있는 감속과 시전 상태를 정리한다.</summary>
    protected override void OnDisable()
    {
        base.OnDisable();
        if (_health != null) _health.DamageApplied -= OnDamageApplied;
        _stormReadyAt = _stormFinaleAt = _stormRecoveryUntil = 0d;
        ResetEnrage();
        _playerMotion = default;
        _castVisual?.Hide();
        ClearOrbit();
        ClearCircles();
        _slowZone?.Clear();
        if (_slowZoneRing != null)
            _slowZoneRing.enabled = false;
        ClearVolley();
    }

    // 공격 선택과 발사
    /// <summary>순간이동을 먼저 시도하고 마력 폭풍이 준비되면 일반 공격보다 먼저 사용한다.</summary>
    protected override bool Activate()
    {
        TryBlink();
        double now = FieldSimulationTime.Seconds(this);
        if (StormReady(now) && TryGetPlayerPosition(out _))
        {
            _isSingleShotAttack = false;
            StartStorm(now);
            return true;
        }
        return base.Activate();
    }

    /// <summary>단발과 탄막에 사용할 조준 방향을 지팡이 끝에서 대상 쪽으로 정한다.</summary>
    protected override Vector2 PrepareQueuedDirection(Vector2 direction, Vector2 targetPosition)
    {
        _isSingleShotAttack = _completedSingleShots < singleShotsBeforeSpread;
        // 퇴로를 선점한 뒤에는 달려오는 플레이어가 시전 중 지나갈 지점을 향한다.
        if (!_isSingleShotAttack && TryGetTarget(out var target))
        {
            Vector2 velocity = _playerMotion.Velocity(target, FieldSimulationTime.Seconds(this));
            if (Vector2.Dot(velocity, direction) < 0f)
            {
                Vector2 predicted = targetPosition + Vector2.ClampMagnitude(velocity * SpreadWindup, 10f);
                Vector2 aim = predicted - (Vector2)transform.position;
                if (aim.sqrMagnitude > 1f && Vector2.Dot(aim, direction) > 0f)
                {
                    targetPosition = predicted;
                    direction = aim.normalized;
                    _animation?.SetFacingDirection(direction);
                }
            }
        }
        Vector3 origin = GetStaffTip(EnemyAnimation.GetAnimationDirection(direction));
        Vector2 shotDirection = AimFromStaffTip(origin, targetPosition, direction);
        if (!_isSingleShotAttack)
            BeginWindup(ProjectileVolleyPhase.FirstWindup, origin, shotDirection, 0d);
        return shotDirection;
    }

    /// <summary>발사 이벤트에서 단발이나 첫 탄막을 발사하고 성공한 탄막에 후속 공격을 예약한다.</summary>
    protected override void ReleaseQueuedShot(Vector2 direction)
    {
        Vector2 facing = _animation != null ? _animation.FacingDirection : Vector2.zero;
        if (facing == Vector2.zero)
            facing = EnemyAnimation.GetAnimationDirection(direction);
        Vector3 origin = GetStaffTip(facing);

        if (_isSingleShotAttack)
        {
            if (!TryFireCenterShot(origin, direction, ShotSpeedMultiplier))
                return;

            // 탄막 준비 완료 값은 기존 체크포인트와 동일하게 유지한다.
            _completedSingleShots = IsEnraged ? singleShotsBeforeSpread : _completedSingleShots + 1;
            if (!EnrageBlocksAttack && !_orbit.Active && (_completedSingleShots == 1 || IsEnraged) &&
                TryGetPlayerPosition(out _))
                StartOrbit(FieldSimulationTime.Seconds(this));
            ProjectileSpawner.PlayLaunchEffect(origin, singleShotBurstScale);
            return;
        }

        // v5·v6에서 복원한 진행 중 공격은 기존 3발로 마친다.
        bool hasFollowUp = _phase == ProjectileVolleyPhase.FirstWindup;
        ClearVolley();
        if (!TryFireCenterShot(origin, direction, ShotSpeedMultiplier))
            return;

        int firedSideCount = FirePair(origin, direction, spreadAngle);
        ProjectileSpawner.PlayLaunchEffect(origin, spreadBurstScale);
        if (firedSideCount != 2)
            return;

        // 중앙탄과 양쪽 탄이 모두 나갔을 때만 대상을 다시 조준해 후속 2발을 준비한다.
        if (hasFollowUp)
        {
            _phase = ProjectileVolleyPhase.WaitingToRetarget;
            _nextPhaseTime = FieldSimulationTime.Seconds(this) + retargetDelay;
        }
        else
            _completedSingleShots = 0;
    }

    /// <summary>공격 모션이 끝나면 단발 상태와 발사되지 않은 첫 탄막을 정리한다.</summary>
    protected override void OnQueuedShotFinished()
    {
        _isSingleShotAttack = false;
        if (_phase == ProjectileVolleyPhase.FirstWindup)
            ClearVolley();
    }

    // 내부 처리
    /// <summary>바라보는 방향에 맞는 지팡이 끝의 월드 위치를 구한다.</summary>
    private Vector3 GetStaffTip(Vector2 facing)
    {
        if (facing.x != 0f)
            return transform.TransformPoint(facing.x < 0f ? castStaffTipLeft : castStaffTipRight);
        return transform.TransformPoint(facing.y > 0f ? castStaffTipUp : castStaffTipDown);
    }

    /// <summary>지팡이 끝과 조준점이 일치하면 기존 발사 방향을 유지한다.</summary>
    private static Vector2 AimFromStaffTip(Vector3 origin, Vector2 targetPosition, Vector2 fallbackDirection)
    {
        Vector2 direction = (targetPosition - (Vector2)origin).normalized;
        return direction == Vector2.zero ? fallbackDirection : direction;
    }

    /// <summary>탄막의 준비 단계와 발사 위치, 방향, 종료 시각을 저장한다.</summary>
    private void BeginWindup(ProjectileVolleyPhase phase, Vector3 origin, Vector2 direction, double endTime)
    {
        _phase = phase;
        _volleyOrigin = origin;
        _volleyDirection = direction;
        _nextPhaseTime = endTime;
    }

    /// <summary>탄막을 마치고 다음 공격까지의 후딜을 시작한다.</summary>
    private void BeginRecovery(double now)
    {
        ClearVolley();
        _phase = ProjectileVolleyPhase.Recovery;
        _nextPhaseTime = now + recoveryDuration;
    }

    /// <summary>예약한 탄막의 단계와 조준 정보를 초기화한다.</summary>
    private void ClearVolley()
    {
        _phase = null;
        _followUpAnimationStarted = false;
        _volleyOrigin = default;
        _volleyDirection = default;
        _nextPhaseTime = 0d;
    }

    /// <summary>조준선 양쪽으로 부가 효과가 없는 탄을 한 발씩 쏘고 발사에 성공한 수를 반환한다.</summary>
    private int FirePair(Vector3 origin, Vector2 direction, float angle)
    {
        bool leftFired = TryFireProjectile(origin, OffsetDirection(direction, -angle), sideProjectileDamage,
            suppressesSecondaryEffects: true, speedMultiplier: ShotSpeedMultiplier);
        bool rightFired = TryFireProjectile(origin, OffsetDirection(direction, angle), sideProjectileDamage,
            suppressesSecondaryEffects: true, speedMultiplier: ShotSpeedMultiplier);
        return (leftFired ? 1 : 0) + (rightFired ? 1 : 0);
    }

    /// <summary>기준 방향을 지정한 각도만큼 회전한다.</summary>
    private static Vector2 OffsetDirection(Vector2 direction, float angle) =>
        Quaternion.Euler(0f, 0f, angle) * (Vector3)direction;

    // 체크포인트 저장과 복원
    /// <summary>단발 횟수와 진행 중인 탄막을 공통 발사 상태와 함께 저장한다.</summary>
    internal override AttackState CaptureAttackState()
    {
        ProjectileVolleyState? volley = _phase is { } phase
            ? new ProjectileVolleyState(phase, _volleyOrigin, _volleyDirection,
                Math.Max(0d, _nextPhaseTime - FieldSimulationTime.Seconds(this)))
            : null;
        return CaptureAttackState(_completedSingleShots, _isSingleShotAttack, volley);
    }

    /// <summary>저장된 단발 횟수와 탄막 단계가 메이지의 발사 순서에 맞는지 검사한다.</summary>
    private protected override void ValidatePatternState(AttackState state)
    {
        if (state.CompletedSingleShots > singleShotsBeforeSpread ||
            (state.Volley.HasValue && state.IsSingleShotAttack))
            throw new InvalidDataException("Saved attack cycle differs from the Goblin Mage prefab.");

        if (state.Volley is not { } volley)
            return;

        bool validPhase = volley.Phase switch
        {
            ProjectileVolleyPhase.FirstWindup => state.Executing && state.ShotPending &&
                (volley.Direction - state.Direction).sqrMagnitude < 0.0001f,
            ProjectileVolleyPhase.WaitingToRetarget or ProjectileVolleyPhase.FollowUpWindup or
                ProjectileVolleyPhase.Recovery => !state.ShotPending,
            _ => false
        };
        if (!validPhase || (volley.Phase != ProjectileVolleyPhase.Recovery &&
                            state.CompletedSingleShots != singleShotsBeforeSpread))
            throw new InvalidDataException("Saved Goblin Mage volley phase disagrees with the pending shot.");
    }

    /// <summary>단발 횟수와 조준 정보를 복원하고 남은 시간부터 탄막을 이어간다.</summary>
    internal override void RestoreAttackState(AttackState state)
    {
        base.RestoreAttackState(state);
        _completedSingleShots = state.CompletedSingleShots;
        _isSingleShotAttack = state.IsSingleShotAttack;
        ClearVolley();
        if (state.Volley is not { } volley)
            return;

        _phase = volley.Phase;
        // 이미 재생 중인 모션은 체크포인트의 Animator 상태가 복원한다.
        _followUpAnimationStarted = volley.Phase == ProjectileVolleyPhase.FollowUpWindup &&
            volley.Remaining <= SingleShotWindup;
        _volleyOrigin = volley.Origin;
        _volleyDirection = volley.Direction;
        _nextPhaseTime = FieldSimulationTime.Seconds(this) + volley.Remaining;
    }
}
