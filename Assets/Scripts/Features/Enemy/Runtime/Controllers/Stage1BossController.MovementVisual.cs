using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using SlamFissure = BossCloseRangeAbility.SlamFissure;

// Stage1BossController가 LateUpdate에서 현재 행동과 애니메이션 진행도에 맞춰 본체와 발밑 연출을 갱신합니다.
// 도약은 서버에서 고정한 착지점에 예고를 그린 뒤 실제 착지 시각에 맞춰 본체와 지면을 함께 전환합니다.
// 근접 공격은 서버가 지정한 방향과 타순에 따라 지면, 본체, 전면 효과를 함께 표시하고 행동 전환 시 정리합니다.
// 보행은 Animator의 걸음 주기를, 돌진과 땅구르기는 서버의 단계별 시각을 따릅니다.
// 전투 자세를 선택한 뒤 그 프레임의 몸체 영역을 피격 연출에 전달해 서리가 발에서 시작하도록 합니다.
// 페이즈 첫 포효 중에는 전환 자세를 우선하며 실제 소환 시점은 Animator 이벤트가 결정합니다.
// 대침식을 끝까지 시전하면 마지막 잔상이 걷힌 시각부터 후딜 동안만 몸을 숙였다가 일어납니다.
public sealed partial class Stage1BossController
{
    // 0.5초짜리 보행 클립에 두 걸음. 감속과 페이즈에 관계없이 한 걸음은 약 1.625유닛이다.
    protected override float WalkAnimationReferenceSpeed => 6.5f;

    // 상수와 공통 식별자
    private static readonly int MoveState = Animator.StringToHash("Move");
    private static readonly int IdleState = Animator.StringToHash("Idle");
    private static readonly int Moving = Animator.StringToHash("IsMoving");
    private static readonly int AttackAnimSpeed = Animator.StringToHash("AttackAnimSpeed");
    private static readonly int FacingX = Animator.StringToHash("MoveX");
    private static readonly int FacingY = Animator.StringToHash("MoveY");

    // 실행 중 참조와 상태
    private Animator _movementAnimator;
    private bool _walking;
    private int _lastFootfall;
    private Vector2 _plantedAt;
    private Vector2 _walkFacing;
    private SpriteRenderer _supportShadow;
    private SpriteRenderer _otherShadow;
    private EnemyHitDeathVisual _bodyVisual;
    [Tooltip("서버 행동 시각에 맞춰 자세와 접지를 선택할 때 읽는 모션 표입니다.")]
    [SerializeField] private Stage1BossMotionProfile motionProfile;
    [SerializeField] private ParticleSystem movementDebrisPrefab;
    private ParticleSystem _movementDebris;

    /// <summary>같은 피벗으로 제작한 한 프레임의 세 레이어입니다. 효과가 없는 칸은 비워 둡니다.</summary>
    [System.Serializable]
    private struct MeleeFrame
    {
        public Sprite body;
        public Sprite ground;
        public Sprite foreground;
    }

    // [근접 공격 모션]
    [Header("근접 공격 · 아래 / 왼쪽 / 오른쪽 / 위 순서로 각 18장")]
    [SerializeField] private SpriteRenderer meleeGround;
    [SerializeField] private SpriteRenderer slamFissure;
    [SerializeField] private SpriteRenderer leftSlamFissure;
    [SerializeField] private SpriteRenderer rightSlamFissure;
    // 공격 시작 시 서버가 보낸 발 위치와 방향으로 계산합니다. 플레이어가 이동해도 예고 위치를 바꾸지 않습니다.
    private (SlamFissure Center, SlamFissure Left, SlamFissure Right) _slamFissures;
    // 부채꼴까지 최대 세 갈래입니다. 처음 표시하는 칸만 생성하고 이후 공격에서 같은 뿌리를 재사용합니다.
    private const int RootsPerLane = 7;
    private readonly SpriteRenderer[] _slamRoots = new SpriteRenderer[3 * RootsPerLane];
    private bool _showFanRoots;
    private bool _windingUpSlam;
    private bool _leapLanded;
    // 도약에 진입할 때 원본 그림자의 기준을 보관하고, 착지 취소나 행동 전환 때도 되돌립니다.
    private Transform _leapShadow;
    private Vector3 _restingShadowPosition, _restingShadowScale;
    [SerializeField] private SpriteRenderer meleeForeground;
    [SerializeField] private MeleeFrame[] cleaveFrames;
    [SerializeField] private MeleeFrame[] backswingFrames;
    [SerializeField] private MeleeFrame[] slamFrames;



    // 2·3페이즈 내려찍기에서 무기를 높이 든 다섯 번째 자세를 길게 유지하고, 마지막 하강은 짧게 표시합니다.
    // 피해 이벤트가 발생하는 2/7부터는 기존 내려찍기의 자세와 재생 속도로 복귀합니다.
    private const float MeleeHitProgress = 2f / 7f;

    // 원격 화면은 서버의 행동 선택을 실행하지 않으므로 전환 포효 전에는 1페이즈로 표시합니다.
    internal int VisualPhase => skillView != null && skillView.IsSpawned && !skillView.IsServer
        ? Mathf.Max(1, skillView.CurrentPhaseEntry.Phase) : Phase;

    // 각 타격을 시작할 때만 교체해 그 타격이 끝날 때까지 같은 방향을 유지합니다.
    private bool _useOpeningMeleeTiming;
    private MeleeFrame[] _activeMeleeFrames;
    private int _meleeRow;
    private bool _showingSwing;

    [Header("전투 모션 · 아래 / 왼쪽 / 오른쪽 / 위")]
    [Tooltip("도약 준비 5장, 공중 9장, 착지와 복귀 10장 순서입니다. 네 방향을 각각 24장씩 연결합니다.")]
    [SerializeField] private Sprite[] leapFrames;
    [Tooltip("서버가 지정한 착지점에서 예고 14장과 충격 10장을 차례로 표시합니다.")]
    [SerializeField] private Sprite[] landingFrames;
    [Tooltip("내려찍기 한 갈래의 예고 12장과 파열 12장입니다. 좌우 갈래도 같은 시트를 회전해서 사용합니다.")]
    [SerializeField] private Sprite[] slamLaneFrames;
    [Tooltip("아래·왼쪽·오른쪽·위 순서이며 방향마다 준비 8장, 돌진 26장, 제동 6장을 연결합니다.")]
    [SerializeField] private Sprite[] chargeFrames;
    [Tooltip("돌진 첫발과 도약 이륙 때 발뒤에 남는 흙먼지입니다. 방향마다 20장을 연결합니다.")]
    [SerializeField] private Sprite[] chargePushOffFrames;
    [Tooltip("돌진 중 반대 발을 디딘 지점에서 흩어지는 흙먼지입니다. 방향마다 16장을 연결합니다.")]
    [SerializeField] private Sprite[] chargeStrideFrames;
    [Tooltip("멈출 때 발 앞쪽으로 튀는 흙덩이입니다. 방향마다 12장을 연결합니다.")]
    [SerializeField] private Sprite[] chargeBrakeFrames;
    [Header("도약 착지")]
    [Tooltip("착지 시 균열과 흙먼지를 본체 뒤에 표시하는 14장입니다.")]
    [SerializeField] private Sprite[] phase1LandingGroundFrames;
    [Tooltip("착지 시 양옆으로 튀는 흙덩이를 본체 앞에 표시하는 14장입니다.")]
    [SerializeField] private Sprite[] phase1LandingFrontFrames;
    [Header("땅구르기와 기본 동작")]
    [Tooltip("한 방향에 발을 드는 8장과 구르는 8장을 연결합니다.")]
    [SerializeField] private Sprite[] stompFrames;
    [Tooltip("기존 보행 한 주기에 두 걸음, 방향별 16장을 재생합니다.")]
    [SerializeField] private Sprite[] strideFrames;
    [Tooltip("대기할 때 본체 호흡을 네 방향에 8장씩 반복합니다.")]
    [SerializeField] private Sprite[] breathFrames;
    [SerializeField] private Sprite[] rootInvasionFrames;
    [SerializeField] private Sprite[] exhaustionFrames;
    [SerializeField] private Sprite[] deathFrames;

    // 대침식과 사망 모션 상태
    private const int InvasionFramesPerDirection = 40;
    private Vector2 _invasionFacing;
    private const int DeathFramesPerDirection = 24;
    // 네 방향 모두 무릎을 낮춘 채 껍질이 벌어지기 시작하는 프레임입니다.
    private const int KneelingCollapseFrame = 10;
    private const float DeathFramesPerSecond = 12f;
    private bool _showingDeath;
    private Vector2 _deathFacing;
    private SpriteRenderer _bodyRenderer;
    private Sprite _animatorSprite;
    private Sprite _combatSprite;
    private BossChargeAbility.ChargeState _shownCharge;
    // [돌진 자세와 접지]
    private const int ChargeFramesPerDirection = 40;
    private const int ChargeStartFrame = 8;
    private const int ChargeStrideFrame = 20;
    private const int ChargeBrakeFrame = 33;
    private const int ChargeRecoveryFrame = 34;
    private const float ChargeRecoverySeconds = .45f;


    // 출발·두 번째 걸음·제동 시각과 월드 좌표입니다. 제동 중에는 유지하고 다음 돌진이나 중단 시 비웁니다.
    private readonly (double StartedAt, Vector2 Center)?[] _chargeFootfalls = new (double, Vector2)?[3];
    private double _lastStompImpact = double.NegativeInfinity;
    // 파열을 끝낸 프레임과 다음 행동을 선택하는 물리 갱신 사이에만 마지막 자세를 이어 줍니다.
    private double _ruptureRecoveryEndsAt = double.NegativeInfinity;
    private bool _showingCombat;

    // Unity 생명주기
    /// <summary>사망과 탈진을 우선하고 현재 행동에 맞춰 본체와 발밑 연출을 갱신합니다.</summary>
    private void LateUpdate()
    {
        UpdateCombatVisuals();
        // 포효 클립이 본체를 직접 그리는 첫 프레임에는 이전 전투 자세의 발 좌표를 Animator에 돌려줍니다.
        if (_combatSprite != null && _bodyRenderer != null && _bodyRenderer.sprite != _combatSprite)
            ReleaseCombatSprite();
        UpdateCryoArmMask();
    }

    /// <summary>필드 시각과 현재 행동에 맞춰 이번 프레임에 표시할 본체 자세와 지면 효과를 선택합니다.</summary>
    private void UpdateCombatVisuals()
    {
        // 사망은 서버가 통지한 시각을 따른다. 클라이언트의 로컬 HP와 필드 정지 여부에 의존하지 않는다.
        if (_bodyVisual != null && _bodyVisual.DeathPoseDuration > 0f && _bodyVisual.DeathElapsed >= 0f)
        {
            UpdateDeathVisual(_bodyVisual.DeathElapsed);
            return;
        }
        if (_showingDeath) ResetMovementVisual();
        if (skillView != null && skillView.IsServer)
            skillView.SyncDamageStatus(enemyHealth != null && !enemyHealth.IsDead ? damageRule : null,
                _waitEndsAt, RestDuration);
        if (skillView == null || !skillView.IsSpawned || chargeAbility == null || !chargeAbility.isActiveAndEnabled ||
            _movementAnimator == null || !_movementAnimator.isActiveAndEnabled || enemyHealth == null || enemyHealth.IsDead)
        {
            HideStatusVisuals();
            if (_walking || _showingCombat || (_supportShadow != null && _supportShadow.enabled))
                ResetMovementVisual();
            return;
        }
        if (!FieldSimulationTime.CanAdvance(this)) return;

        var state = _movementAnimator.GetCurrentAnimatorStateInfo(0);
        if (_showingSwing && state.shortNameHash != AttackState) ResetMovementVisual();
        Vector2 facing = new(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY));
        double now = FieldSimulationTime.Seconds(this);
        UpdateHitFragments(Time.time);
        // 각성 중 전멸한 경우 서버가 각성 종료 후에만 탈진 시각을 보냅니다.
        var entry = skillView.CurrentPhaseEntry;
        bool exhausted = UpdateExhaustion(skillView.CurrentExhaustion, now, facing);
        if (!UpdatePhaseVisual(entry, now))
        {
            // 탈진 중에는 공격 자세만 생략합니다. 무릎을 꿇은 프레임에도 현재 단계의 감염색과 감염핵을 유지합니다.
            if (!exhausted) UpdateActionVisual(state, facing, now);
            UpdateBlightCore(entry, now);
        }

        // 도약과 보행의 표시 변위는 본체 자세를 정할 때 갱신됩니다. 각성·탈진 중에도 보호막 해제를 놓치지 않습니다.
        UpdateSummonShield(now);
    }

    /// <summary>포효가 끝나면 대침식, 이동 공격, 근접 공격, 지면 파열과 보행 순서로 본체 모션을 선택합니다.</summary>
    /// <param name="state">현재 Animator의 동작과 클립 진행률입니다.</param>
    /// <param name="facing">마지막으로 동기화된 바라보는 방향입니다.</param>
    /// <param name="now">동작을 재생할 필드 시각입니다. 단위는 초입니다.</param>
    private void UpdateActionVisual(AnimatorStateInfo state, Vector2 facing, double now)
    {
        if (skillView.DrawRootInvasion(now, out var invasion))
        {
            UpdateRootInvasionVisual(invasion, now, facing);
            return;
        }
        if (UpdateInvasionRecovery(invasion, now, facing)) return;
        if (_invasionFacing != Vector2.zero) ResetMovementVisual();
        var charge = skillView.CurrentCharge;
        if (charge.State != BossChargeAbility.ChargeState.Idle)
        {
            if (_walking || _showingSwing) ResetMovementVisual();
            _showingCombat = true;
            UpdateChargeVisual(charge, now);
            return;
        }
        if (_shownCharge != BossChargeAbility.ChargeState.Idle) ResetMovementVisual();

        if (state.shortNameHash == AttackState)
        {
            if (!_showingSwing && (_walking || _showingCombat)) ResetMovementVisual();
            UpdateSwingVisual(state.normalizedTime);
            return;
        }

        // 한 모션에 여러 번 가시가 솟아도 매번 실제 파열과 같은 프레임에 발을 내립니다.
        if (state.shortNameHash == StompState || skillView.HasGroundWarning || now < skillView.RuptureEndsAt ||
            (state.shortNameHash == IdleState && now - skillView.LastGroundImpactAt < .22d))
        {
            if (_walking) ResetMovementVisual();
            _showingCombat = true;
            UpdateStompVisual(facing, now, skillView.LastGroundImpactAt, skillView.HasGroundWarning);
            return;
        }

        // 지면 표시가 먼저 회수돼도 다음 포효가 도착하기 전까지 대기 자세가 한 프레임 끼지 않게 합니다.
        // 실제로 끝난 파열에만 짧게 적용하며, 이동·포효·탈진이나 새 공격은 즉시 우선합니다.
        if (state.shortNameHash == IdleState && now >= _ruptureRecoveryEndsAt && now - _ruptureRecoveryEndsAt < .08d)
        {
            ShowCombatFrame(stompFrames, 16, facing, 15);
            return;
        }

        if (_showingCombat) ResetMovementVisual();
        UpdateWalkVisual();
    }

    // 사망과 전투 모션
    /// <summary>서버의 사망 시각에 맞춰 일반 사망은 선 자세부터, 탈진 중 사망은 껍질이 무너지는 자세부터 재생합니다.</summary>
    /// <param name="elapsed">서버가 사망을 확정한 뒤 흐른 초입니다.</param>
    private void UpdateDeathVisual(float elapsed)
    {
        if (!_showingDeath)
        {
            _deathFacing = _movementAnimator != null && _movementAnimator.isInitialized
                ? EnemyAnimation.GetAnimationDirection(new Vector2(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY)))
                : Vector2.down;
            HideStatusVisuals();
            ResetMovementVisual();
            if (skillView != null)
            {
                if (skillView.IsServer) skillView.SyncDamageStatus(null);
                skillView.ClearAttackVisuals();
            }
            _showingDeath = true;
        }
        Vector2 deathFacing = skillView != null ? skillView.CurrentExhaustion.DeathFacing : Vector2.zero;
        int firstFrame = deathFacing == Vector2.zero ? 0 : KneelingCollapseFrame;
        if (deathFacing != Vector2.zero) _deathFacing = deathFacing;
        int frame = Mathf.Min(firstFrame + Mathf.FloorToInt(elapsed * DeathFramesPerSecond), DeathFramesPerDirection - 1);
        ShowCombatFrame(deathFrames, DeathFramesPerDirection, _deathFacing, frame);
    }

    /// <summary>매 화면에서 서버가 알린 이동 종류와 시각으로 도약 또는 돌진 자세를 결정합니다.</summary>
    /// <param name="motion">출발점, 변위, 시작 시각과 복귀까지의 시간을 담은 서버 상태입니다.</param>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    private void UpdateChargeVisual(BossSkillNetworkView.ChargeMotion motion, double now)
    {
        Vector2 facing = EnemyAnimation.GetAnimationDirection(motion.Travel);
        float elapsed = Mathf.Max(0f, (float)(now - motion.StartedAt));
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(.001f, motion.Duration));
        bool entering = _shownCharge != motion.State;
        // 달리다가 멈출 때에는 마지막 발의 흙이 이미 튀었을 수 있어 같은 접지 기록을 유지합니다.
        bool braking = _shownCharge == BossChargeAbility.ChargeState.Charging &&
                       motion.State == BossChargeAbility.ChargeState.Recovery;
        if (entering && !braking) ClearMovementLayers();
        _shownCharge = motion.State;
        if (approachAbility != null && motion.State is BossChargeAbility.ChargeState.Leap or BossChargeAbility.ChargeState.ShortLeap)
        {
            UpdateLeapVisual(facing, motion, elapsed, entering);
            return;
        }
        // 위 대각선에서는 앞세운 어깨가 보이도록 본체만 옆모습을 씁니다. 예고와 제동, 판정은 실제 경로를 따릅니다.
        if (facing == Vector2.up && Mathf.Abs(motion.Travel.x) >= motion.Travel.y * .6f && motion.Travel.y > 0f)
            facing = motion.Travel.x < 0f ? Vector2.left : Vector2.right;

        if (chargeFrames == null || chargeFrames.Length != ChargeFramesPerDirection * 4 || chargeFrames[0] == null)
        {
            HideFootContacts();
            return;
        }
        int frame = GetChargeFrame(motion.State, progress, elapsed);
        ShowCombatFrame(chargeFrames, ChargeFramesPerDirection, facing, frame);
        if (_bodyVisual != null) _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);
        UpdateChargeContacts(motion, facing, frame, now);
    }

    /// <summary>서버의 단계에 맞춰 앞쪽 어깨를 고정하고 한 번의 돌진 안에서만 발을 교대합니다.</summary>
    /// <param name="state">도약을 제외한 준비, 돌진 또는 제동 단계입니다.</param>
    /// <param name="progress">현재 단계의 시작부터 경과한 비율이며 0에서 1 사이입니다.</param>
    /// <param name="elapsed">현재 단계가 시작된 뒤 흐른 필드 시간입니다. 단위는 초입니다.</param>
    /// <returns>해당 방향의 첫 자세를 0으로 하는 시트 번호입니다.</returns>
    private int GetChargeFrame(BossChargeAbility.ChargeState state, float progress, float elapsed)
    {
        if (state == BossChargeAbility.ChargeState.Windup)
        {
            int pose = 0;
            while (pose + 1 < motionProfile.chargeWindupStartsMs.Length && progress * 650f >= motionProfile.chargeWindupStartsMs[pose + 1])
                pose++;
            return pose;
        }
        if (state == BossChargeAbility.ChargeState.Charging)
        {
            int offset = (int)(progress * (ChargeRecoveryFrame - ChargeStartFrame));
            return Mathf.Min(ChargeStartFrame + offset, ChargeBrakeFrame);
        }

        // 빗나가서 후딜이 길어지면 마지막 자세를 유지합니다.
        float recovery = Mathf.Max(progress, elapsed / ChargeRecoverySeconds);
        return motionProfile.chargeRecoveryPoses[Mathf.Min((int)(recovery * motionProfile.chargeRecoveryPoses.Length), motionProfile.chargeRecoveryPoses.Length - 1)];
    }

    /// <summary>현재 자세에 접지 그림자를 맞추고, 각 발이 처음 닿은 자리에만 흙을 남깁니다.</summary>
    /// <param name="motion">서버에서 정한 경로와 단계별 시작 시각입니다.</param>
    /// <param name="facing">실제로 그리는 상하좌우 방향입니다.</param>
    /// <param name="frame">해당 방향의 본체 시트 번호입니다.</param>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    private void UpdateChargeContacts(BossSkillNetworkView.ChargeMotion motion, Vector2 facing, int frame, double now)
    {
        var contact = (facing.x == 0f ? motionProfile.downChargeContacts : motionProfile.leftChargeContacts)[frame];
        int x = contact.x, y = contact.y, otherX = contact.otherX;
        if (x == 0) HideFootContacts();
        else
        {
            // 짝수 폭 시트의 중앙선은 두 픽셀 사이에 있습니다. 위·오른쪽은 반대 방향의 접지점을 뒤집습니다.
            if (facing == Vector2.up || facing == Vector2.right)
            {
                x = -1 - x;
                y = -y;
                if (otherX != 0) otherX = -1 - otherX;
            }
            float pixel = 1f / chargeFrames[0].pixelsPerUnit;
            ShowFootContacts(x * pixel, otherX * pixel, transform.TransformVector(0f, y * pixel, 0f), .4f);
            if (frame < ChargeStartFrame) return;

            // 조기 충돌이나 프레임 생략으로 마지막 발이 보이지 않으면 제동 첫 자세에서 한 번만 기록합니다.
            int step = frame >= ChargeBrakeFrame ? 2 : frame >= ChargeStrideFrame ? 1 : 0;
            if (!_chargeFootfalls[step].HasValue)
            {
                Vector2 center = transform.TransformPoint(x * pixel, y * pixel, 0f);
                _chargeFootfalls[step] = (now, center);
                if (VisualPhase >= 2) EmitBlightDebris(center, motion.Travel.normalized, 2, 1.1f);
            }
        }

        int row = GetDirectionRow(facing);
        float angle = Vector2.SignedAngle(facing, motion.Travel);
        DrawFootfall(0, meleeGround, chargePushOffFrames, .75f);
        DrawFootfall(1, slamFissure, chargeStrideFrames, .75f);
        DrawFootfall(2, meleeForeground, chargeBrakeFrames, .48f);

        // 세 레이어 모두 보스의 자식이므로 매 화면마다 저장한 월드 좌표에 다시 정렬합니다.
        void DrawFootfall(int step, SpriteRenderer layer, Sprite[] frames, float duration)
        {
            if (layer == null || !_chargeFootfalls[step].HasValue) return;
            var (startedAt, center) = _chargeFootfalls[step].Value;
            int count = (frames?.Length ?? 0) / 4;
            int index = Mathf.Max(0, (int)((now - startedAt) * count / duration));
            if (index >= count || frames[row * count + index] == null)
            {
                SetMeleeLayer(layer, null);
                return;
            }

            if (layer == meleeForeground && _bodyRenderer != null) layer.sortingOrder = _bodyRenderer.sortingOrder + 1;
            ShowPushOff(layer, frames[row * count + index], center, angle, chargeFrames[0].pixelsPerUnit);
        }
    }

    /// <summary>돌진과 도약에서 발을 뗀 위치에 본체와 같은 픽셀 배율로 흙먼지를 고정합니다.</summary>
    /// <param name="layer">이번 발자국에 할당된 표시 레이어입니다.</param>
    /// <param name="sprite">진행 방향과 경과 시간에 맞는 흙먼지 프레임입니다.</param>
    /// <param name="center">발이 닿았던 월드 좌표입니다.</param>
    /// <param name="angle">본체가 바라보는 방향에서 실제 이동 방향까지의 각도입니다. 단위는 도입니다.</param>
    /// <param name="pixelsPerUnit">본체 시트의 유닛당 픽셀 수입니다.</param>
    private void ShowPushOff(SpriteRenderer layer, Sprite sprite, Vector2 center, float angle, float pixelsPerUnit)
    {
        Vector2 size = sprite == null ? Vector2.zero : Vector2.Scale(sprite.rect.size, transform.lossyScale) / pixelsPerUnit;
        ShowGroundSprite(layer, sprite, center, size, angle);
    }

    /// <summary>도약 착지 시 근접 공격의 지면과 전면 레이어에 충격과 파편을 재생합니다.</summary>
    /// <param name="layer">본체 뒤의 지면 또는 본체 앞의 파편 렌더러입니다.</param>
    /// <param name="frames">진행 순서대로 정렬한 시트입니다. 누락되면 이 효과만 숨깁니다.</param>
    /// <param name="progress">0에서 시작해 1에 도달하면 종료하는 재생 진행률입니다.</param>
    /// <param name="center">착지점의 월드 좌표입니다.</param>
    /// <param name="size">시트 한 칸을 표시할 월드 크기입니다.</param>
    /// <param name="angle">시트의 기본 방향을 기준으로 한 회전각입니다. 단위는 도입니다.</param>
    private void ShowMovementLayer(SpriteRenderer layer, Sprite[] frames, float progress, Vector2 center, Vector2 size, float angle)
    {
        if (layer == null) return;
        int frame = frames == null ? 0 : Mathf.FloorToInt(progress * frames.Length);
        if (layer == meleeForeground && _bodyRenderer != null) layer.sortingOrder = _bodyRenderer.sortingOrder + 1;
        var sprite = frames != null && frame < frames.Length ? frames[frame] : null;
        ShowGroundSprite(layer, sprite, center, size, angle);
    }

    /// <summary>돌진 제동과 도약 종료, 피격 중단 시 다음 근접 공격에 이동 효과의 위치와 크기가 남지 않도록 합니다.</summary>
    private void ClearMovementLayers()
    {
        if (_leapShadow != null)
        {
            _leapShadow.localPosition = _restingShadowPosition;
            _leapShadow.localScale = _restingShadowScale;
            _leapShadow = null;
        }
        System.Array.Clear(_chargeFootfalls, 0, _chargeFootfalls.Length);
        ResetLayer(slamFissure);
        ResetLayer(meleeGround);
        ResetLayer(meleeForeground);

        static void ResetLayer(SpriteRenderer layer)
        {
            if (layer == null) return;
            SetMeleeLayer(layer, null);
            layer.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            layer.transform.localScale = Vector3.one;
        }
    }

    /// <summary>
    /// 도약 중 본체만 들어 올리고 착지 예고는 서버가 정한 월드 위치에 고정합니다.
    /// 착지 판정 시각에 양팔과 지면 충격을 함께 표시하고, 페이즈별 추가 대기는 복귀 자세에만 배분합니다.
    /// </summary>
    /// <param name="facing">출발할 때 정한 네 방향 중 하나입니다.</param>
    /// <param name="motion">출발점, 착지 변위와 전체 동작 시간을 담은 서버의 도약 정보입니다.</param>
    /// <param name="elapsed">서버가 도약을 시작한 뒤 흐른 시간입니다. 단위는 초입니다.</param>
    /// <param name="entering">처음 표시할 때만 그림자 원본을 기록하고 착지 파편을 준비합니다.</param>
    private void UpdateLeapVisual(Vector2 facing, BossSkillNetworkView.ChargeMotion motion, float elapsed, bool entering)
    {
        if (entering)
        {
            _leapLanded = false;
            _leapShadow = transform.Find("Shadow");
            if (_leapShadow != null)
            {
                _restingShadowPosition = _leapShadow.localPosition;
                _restingShadowScale = _leapShadow.localScale;
            }
        }

        int phase = VisualPhase;
        // 송신된 이동 벡터를 사용해야 도중에 접속하거나 화면상 위치가 보간되어도 서버와 같은 시각에 착지합니다.
        bool shortLeap = motion.State == BossChargeAbility.ChargeState.ShortLeap;
        var (takeoff, landing, _, height) = shortLeap
            ? approachAbility.ShortLeapMotion : approachAbility.GetLeapMotion(phase, motion.Travel.magnitude);
        float radius = shortLeap ? approachAbility.ShortLeapRadius : approachAbility.GetLandingRadius(phase);
        Vector2 center = motion.Origin + motion.Travel;
        float flight = Mathf.InverseLerp(takeoff, landing, elapsed);
        float recovery = Mathf.InverseLerp(landing, motion.Duration, elapsed);
        int frame = elapsed < takeoff ? FindPoseFrame(motionProfile.leapPreparationStarts, elapsed / takeoff)
            : elapsed < landing ? 5 + FindPoseFrame(motionProfile.leapFlightStarts, flight)
            : 14 + FindPoseFrame(motionProfile.leapRecoveryStarts, recovery);
        ShowCombatFrame(leapFrames, 24, facing, frame);

        // 물리 틱 사이에도 그림자와 몸통은 같은 경로를 따릅니다. 실제 위치와 충돌 판정은 서버에 맡기고
        // 착지가 끝날 때까지 화면에 남은 위치 차이만 서서히 해제합니다.
        float arc = flight - .26f * flight * (1f - flight);
        float lift = 4f * arc * (1f - arc);
        Vector2 offset = motion.Origin + motion.Travel * flight - (Vector2)transform.position;
        offset *= Mathf.SmoothStep(0f, 1f, elapsed / takeoff) *
                  (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.4f, .9f, recovery)));
        if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f, offset + Vector2.up * (height * lift));
        if (_leapShadow != null)
        {
            _leapShadow.localPosition = _restingShadowPosition + transform.InverseTransformVector(offset);
            _leapShadow.localScale = _restingShadowScale * (1f - .27f * lift);
        }
        if (elapsed >= takeoff && elapsed < landing)
        {
            HideFootContacts();
            // 이륙 먼지는 보스와 함께 날아가지 않도록 발을 뗀 월드 위치에 고정합니다.
            if (chargePushOffFrames is { Length: 80 } && leapFrames is { Length: 96 } && leapFrames[0] != null)
            {
                var sprite = chargePushOffFrames[GetDirectionRow(facing) * 20 + Mathf.Min(19, (int)(flight * 20f))];
                ShowPushOff(meleeGround, sprite, motion.Origin, Vector2.SignedAngle(facing, motion.Travel),
                    leapFrames[0].pixelsPerUnit);
            }
        }
        else ShowFootContacts(-.07f, .07f, offset, .36f);

        // 도약과 내려찍기는 동시에 실행되지 않아 중앙 지면 레이어를 공유합니다.
        // 96픽셀 시트에서 반경 26픽셀까지가 피해 경계입니다. 바깥 여백은 날아가는 나무 파편에만 사용합니다.
        if (landingFrames != null && landingFrames.Length == 24)
        {
            int impactFrame = elapsed < landing ? Mathf.Min(13, Mathf.FloorToInt(14f * elapsed / landing))
                : 14 + Mathf.Min(9, Mathf.FloorToInt(10f * recovery));
            float width = radius * (96f / 26f);
            ShowGroundSprite(slamFissure, landingFrames[impactFrame], center, Vector2.one * width, 0f);
        }

        if (elapsed < landing) return;
        // 세 페이즈 모두 손이 닿은 프레임부터 균열과 전면 파편을 켭니다. 파편에는 추가 피해가 없습니다.
        Vector2 impactSize = new Vector2(21.6f, 14.56f) * (radius / 6f);
        ShowMovementLayer(meleeGround, phase1LandingGroundFrames, recovery, center, impactSize, 0f);
        ShowMovementLayer(meleeForeground, phase1LandingFrontFrames, recovery, center, impactSize, 0f);
        if (_leapLanded) return;
        _leapLanded = true;
        EmitDebris(center, 8);
        if (phase >= 2) EmitBlightDebris(center, facing, phase == 2 ? 4 : 6, radius);
    }

    /// <summary>타격 시작 시 모션과 방향을 고정하고 피해와 종료 이벤트가 있는 기존 공격 클립을 재생합니다.</summary>
    /// <param name="skill">서버가 연타 순서에 따라 결정한 근접 모션입니다.</param>
    /// <param name="facing">이번 타격을 시작할 때의 바라보는 방향입니다.</param>
    /// <param name="origin">공격 시점의 서버 발 위치입니다. 본체 보간으로 균열이 밀리지 않도록 고정합니다.</param>
    internal void PlayMeleeAnimation(BossSkill skill, Vector2 facing, Vector2 origin)
    {
        _activeMeleeFrames = skill switch
        {
            BossSkill.Backswing => backswingFrames,
            BossSkill.Slam or BossSkill.FissureSlam or BossSkill.RangedSlam
                or BossSkill.RetreatSlam or BossSkill.FanSlam => slamFrames,
            _ => cleaveFrames
        };
        _meleeRow = GetDirectionRow(EnemyAnimation.GetAnimationDirection(facing));
        int phase = VisualPhase;
        // 원격 화면에는 서버의 연타 순서가 없으므로 전송한 스킬 번호로 예고 폭과 타격 시간을 정합니다.
        _showFanRoots = skill == BossSkill.FanSlam;
        _windingUpSlam = skill is BossSkill.RangedSlam or BossSkill.FissureSlam or BossSkill.RetreatSlam or BossSkill.FanSlam;
        _slamFissures = _windingUpSlam ? normalAttack.GetSlamFissures(phase, origin, facing, skill) : default;
        // Attack 상태만 조절합니다. 필드 일시 정지가 관리하는 Animator 전체 속도는 유지합니다.
        _useOpeningMeleeTiming = phase == 1;
        _movementAnimator.SetFloat(AttackAnimSpeed, normalAttack.GetWindupSpeed(phase, skill));
        _movementAnimator.SetTrigger(AttackState);
        enemyAnimation.PlayAbilitySound();
    }

    /// <summary>공격 클립의 현재 자세를 세 레이어에 적용합니다. 시트가 누락되면 기존 클립을 그대로 표시합니다.</summary>
    /// <param name="progress">현재 공격 클립의 정규화된 진행률입니다.</param>
    private void UpdateSwingVisual(float progress)
    {
        // 타격 뒤의 파편과 복귀 자세는 기존 속도로 재생합니다. 시트가 없어도 배속은 복구합니다.
        if (_windingUpSlam && progress >= MeleeHitProgress)
        {
            EndSlamWindup();
            // 준비를 정상적으로 마친 한 프레임에만 세 갈래에서 진액이 튑니다. 취소할 때는 배속만 복구합니다.
            if (_slamFissures.Left.Direction != Vector2.zero)
            {
                EmitFissureDebris(_slamFissures.Center);
                EmitFissureDebris(_slamFissures.Left);
                EmitFissureDebris(_slamFissures.Right);
            }
        }
        // 본체의 대체 시트가 누락되어도 피해 영역은 알리고 취소·탈진 시 같은 경로로 지웁니다.
        _showingCombat = _showingSwing = true;
        UpdateSlamFissure(progress);
        var frameStarts = _useOpeningMeleeTiming ? motionProfile.openingMeleeFrameStarts : motionProfile.meleeFrameStarts;
        int stride = frameStarts.Length;
        if (_bodyRenderer == null || _activeMeleeFrames == null || _activeMeleeFrames.Length != 4 * stride) return;

        var starts = _windingUpSlam ? motionProfile.slamWindupStarts : frameStarts;
        int frame = FindPoseFrame(starts, progress);
        var pose = _activeMeleeFrames[_meleeRow * stride + frame];
        ShowFootContacts(-.07f, .07f, Vector2.zero, .32f);
        SetCombatSprite(pose.body);

        // 균열은 프리팹의 지면 레이어에 고정하고 전면 파편만 본체의 정렬 순서를 따릅니다.
        SetMeleeLayer(meleeGround, pose.ground);
        if (meleeForeground != null) meleeForeground.sortingOrder = _bodyRenderer.sortingOrder + 1;
        SetMeleeLayer(meleeForeground, pose.foreground);
    }

    /// <summary>도약과 근접 동작에서 각 자세의 시작 시점에 도달한 마지막 프레임을 고릅니다.</summary>
    /// <param name="starts">오름차순으로 정리한 구간별 시작 비율입니다.</param>
    /// <param name="progress">해당 구간에서 지난 시간의 비율입니다.</param>
    /// <returns>현재 자세에 대응하는 시트 내 상대 인덱스입니다.</returns>
    private static int FindPoseFrame(float[] starts, float progress)
    {
        int frame = starts.Length - 1;
        while (frame > 0 && progress < starts[frame]) frame--;
        return frame;
    }

    /// <summary>내려찍기가 적중 시점에 도달하거나 탈진 등으로 중단되면 준비 동작의 배속을 해제합니다.</summary>
    private void EndSlamWindup()
    {
        _windingUpSlam = false;
        if (_movementAnimator != null && _movementAnimator.isInitialized)
            _movementAnimator.SetFloat(AttackAnimSpeed, 1f);
    }

    /// <summary>서버의 피해 영역과 같은 축과 길이에 지면 효과를 배치하고 타격 시점에 최대로 펼칩니다.</summary>
    /// <param name="progress">내려찍기 클립의 현재 진행률입니다. 첫 두 타에서는 효과를 숨깁니다.</param>
    private void UpdateSlamFissure(float progress)
    {
        if (_slamFissures.Center.Direction == Vector2.zero || skillView == null || normalAttack == null)
        {
            HideSlamFissures();
            return;
        }

        // 한 갈래의 전체 길이를 먼저 보여 주고, 실제 타격 이벤트가 발생하는 2/7 지점에서 파열로 전환합니다.
        int frame = progress < MeleeHitProgress
            ? Mathf.Clamp(Mathf.FloorToInt(12f * progress / MeleeHitProgress), 0, 11)
            : 12 + Mathf.Min(11, Mathf.FloorToInt(12f * Mathf.InverseLerp(MeleeHitProgress, 1f, progress)));
        Sprite sprite = slamLaneFrames != null && slamLaneFrames.Length == 24
            ? slamLaneFrames[frame] : skillView.GetRootSpreadFrame(progress);
        ShowSlamFissure(slamFissure, _slamFissures.Center, sprite);
        ShowSlamFissure(leftSlamFissure, _slamFissures.Left, sprite);
        ShowSlamFissure(rightSlamFissure, _slamFissures.Right, sprite);
        if (slamFissure == null) return;
        bool singleLane = _slamFissures.Left.Direction == Vector2.zero && _slamFissures.Right.Direction == Vector2.zero;
        float recovery = Mathf.InverseLerp(MeleeHitProgress, 1f, progress);
        float alpha = 1f;
        if (singleLane)
        {
            float windup = Mathf.InverseLerp(.12f, .88f, progress / MeleeHitProgress);
            float fade = Mathf.InverseLerp(.02f, .22f, recovery);
            alpha = Mathf.SmoothStep(.52f, .88f, windup) * Mathf.SmoothStep(1f, .45f, fade);
        }
        slamFissure.color = new Color(1f, 1f, 1f, alpha);
        if (progress < MeleeHitProgress || (!singleLane && !_showFanRoots))
        {
            HideSlamRoots();
            return;
        }

        ShowSlamRoots(_slamFissures.Center, recovery, 0);
        if (!_showFanRoots) return;
        ShowSlamRoots(_slamFissures.Left, recovery, 1);
        ShowSlamRoots(_slamFissures.Right, recovery, 2);
    }

    /// <summary>
    /// 직선과 부채꼴 내려찍기가 적중할 때 길이에 맞춰 뿌리를 나눠 세웁니다. 판정은 전 구간에 한 번만 적용되므로
    /// 예고는 끝까지 한꺼번에 표시하고, 타격 이후에만 가까운 뿌리부터 조금씩 시차를 둡니다.
    /// </summary>
    /// <param name="lane">서버가 정한 공격의 중심과 진행 방향, 길이와 폭입니다.</param>
    /// <param name="recovery">타격 직후부터 복귀까지 0에서 1로 변하는 진행률입니다.</param>
    /// <param name="laneIndex">중앙은 0, 왼쪽은 1, 오른쪽은 2로 같은 갈래의 표시 슬롯을 재사용합니다.</param>
    private void ShowSlamRoots(SlamFissure lane, float recovery, int laneIndex)
    {
        // 벽에서 잘린 갈래에는 남은 길이만큼만 뿌리를 세우고, 없어진 갈래의 이전 표시는 지웁니다.
        int count = Mathf.Clamp(Mathf.CeilToInt(lane.Size.x / 4f), 1, RootsPerLane);
        Vector2 side = Vector2.Perpendicular(lane.Direction);
        for (int i = 0; i < RootsPerLane; i++)
        {
            int slot = laneIndex * RootsPerLane + i;
            float along = (i + .5f) / count;
            float progress = (recovery - .15f * along) / (.9f - .05f * along);
            // 출발점에 세 뿌리가 겹치지 않도록 양옆 첫 칸은 중앙의 뿌리를 공유합니다.
            var sprite = lane.Direction != Vector2.zero && i < count && (laneIndex == 0 || i > 0) ? skillView.GetSlamRootFrame(i, progress) : null;
            if (sprite == null)
            {
                SetMeleeLayer(_slamRoots[slot], null);
                continue;
            }

            if (_slamRoots[slot] == null)
            {
                var root = Instantiate(slamFissure, transform);
                root.name = "Slam Root " + slot;
                root.sortingOrder = slamFissure.sortingOrder + 1;
                root.color = Color.white;
                _slamRoots[slot] = root;
            }
            // 균열만 진행 방향으로 돌립니다. 뿌리는 대각선 공격에서도 화면 위로 자라며 원본 비율을 유지합니다.
            Vector2 center = lane.Center + lane.Direction * ((along - .5f) * lane.Size.x)
                + side * ((i % 3 - 1) * lane.Size.y * .1f);
            float variation = (i % 3) switch { 0 => .87f, 1 => 1.14f, _ => 1f };
            float width = lane.Size.y * 1.65f * variation;
            ShowGroundSprite(_slamRoots[slot], sprite, center, sprite.rect.size * (width / sprite.rect.width), 0f);
        }
    }

    /// <summary>공격을 취소하거나 다른 행동으로 전환할 때 직선과 부채꼴 뿌리를 모두 숨깁니다.</summary>
    private void HideSlamRoots()
    {
        foreach (var root in _slamRoots) SetMeleeLayer(root, null);
    }

    /// <summary>한 갈래의 스프라이트를 실제 지면 판정의 중심, 회전각, 길이와 폭에 맞춥니다.</summary>
    /// <param name="renderer">프리팹에 지정한 지면 레이어입니다.</param>
    /// <param name="fissure">공격 시작 시 고정한 월드 영역입니다. 방향이 없는 갈래는 숨깁니다.</param>
    /// <param name="sprite">모든 갈래가 동시에 사용할 균열 프레임입니다.</param>
    private void ShowSlamFissure(SpriteRenderer renderer, SlamFissure fissure, Sprite sprite) =>
        ShowGroundSprite(renderer, fissure.Direction == Vector2.zero ? null : sprite, fissure.Center, fissure.Size, fissure.Angle);

    /// <summary>보스의 크기와 이동에 관계없이 지면 예고를 판정과 같은 위치와 크기로 그립니다.</summary>
    /// <param name="renderer">월드 좌표에 고정할 지면 또는 전면 파편 레이어입니다.</param>
    /// <param name="sprite">중앙 피벗을 가진 프레임입니다. 비어 있으면 표시를 해제합니다.</param>
    /// <param name="center">지면 효과의 월드 중심입니다.</param>
    /// <param name="size">여백을 포함한 가로와 세로 길이입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="angle">오른쪽을 기준으로 반시계 방향으로 회전할 각도입니다. 단위는 도입니다.</param>
    private void ShowGroundSprite(SpriteRenderer renderer, Sprite sprite, Vector2 center, Vector2 size, float angle)
    {
        if (renderer == null) return;
        SetMeleeLayer(renderer, sprite);
        if (!renderer.enabled) return;

        Transform layer = renderer.transform;
        layer.SetPositionAndRotation(new Vector3(center.x, center.y, transform.position.z),
            Quaternion.Euler(0f, 0f, angle));
        Vector2 sheetSize = sprite.rect.size / sprite.pixelsPerUnit;
        Vector3 scale = transform.lossyScale;
        layer.localScale = new Vector3(size.x / (sheetSize.x * Mathf.Abs(scale.x)),
            size.y / (sheetSize.y * Mathf.Abs(scale.y)), 1f);
    }

    /// <summary>근접 공격이 끝나거나 다른 행동으로 전환할 때 세 갈래를 함께 숨깁니다.</summary>
    private void HideSlamFissures()
    {
        HideSlamRoots();
        if (slamFissure != null) slamFissure.color = Color.white;
        SetMeleeLayer(slamFissure, null);
        SetMeleeLayer(leftSlamFissure, null);
        SetMeleeLayer(rightSlamFissure, null);
    }

    /// <summary>효과가 없는 프레임과 공격 중단 시 이전 타격의 잔상이 남지 않도록 렌더러를 끕니다.</summary>
    /// <param name="layer">지면 또는 전면 효과를 그리는 렌더러입니다.</param>
    /// <param name="sprite">표시할 스프라이트입니다. 비어 있으면 표시를 해제합니다.</param>
    private static void SetMeleeLayer(SpriteRenderer layer, Sprite sprite)
    {
        if (layer == null) return;
        layer.sprite = sprite;
        layer.enabled = sprite != null;
    }

    /// <summary>대침식이나 후딜을 처음 표시할 때만 방향을 정합니다. 도중 접속해도 남은 자세를 같은 방향으로 재생합니다.</summary>
    /// <param name="facing">현재 화면의 애니메이터가 마지막으로 표시한 방향입니다.</param>
    private void BeginInvasionPose(Vector2 facing)
    {
        if (_invasionFacing != Vector2.zero) return;
        ResetMovementVisual();
        _invasionFacing = facing == Vector2.zero ? Vector2.down : EnemyAnimation.GetAnimationDirection(facing);
        _showingCombat = true;
    }

    /// <summary>대침식의 시전 시각으로 현재 자세를 찾고 파동에 맞춰 파편을 뿌립니다.</summary>
    private void UpdateRootInvasionVisual(BossRootInvasion cast, double now, Vector2 facing)
    {
        BeginInvasionPose(facing);

        // 시간 누적 없이 중간 접속과 일시 정지 후에도 현재 자세를 바로 찾는다.
        double elapsed = now - cast.StartedAt + BossRootInvasion.PreparationDuration;
        int ticks = (int)(elapsed * 100d + 1e-6d);
        int pose = motionProfile.invasionPoses.Length - 1;
        while (pose > 0 && ticks < motionProfile.invasionPoses[pose].startCentiseconds) pose--;
        ShowCombatFrame(rootInvasionFrames, InvasionFramesPerDirection, _invasionFacing, motionProfile.invasionPoses[pose].frame);
        float stance = ticks is >= 11 and < 484 ? .085f : .06f;
        ShowFootContacts(-stance, stance, Vector2.zero, .34f);

        // 첫 균열에는 뿌리를 심고, 이후에는 실제 파동에 맞춰 파편을 한 번만 뿌린다.
        if (now < cast.StartedAt) return;
        int wave = BossRootInvasion.WaveCount - 1;
        while (wave >= 0 && now < cast.ImpactAt(wave)) wave--;
        double impact = wave < 0 ? cast.StartedAt : cast.ImpactAt(wave);
        float age = (float)(now - impact);
        bool final = wave == BossRootInvasion.WaveCount - 1;
        if (age < .15f && _lastStompImpact != impact)
        {
            _lastStompImpact = impact;
            EmitDebris(transform.position, final ? 16 : wave < 0 ? 5 : 10);
            // 마지막 파동에만 발 양옆으로 진액을 넓게 튀깁니다. 기존 파편 16개와 함께 최대 32개 안에서 재생합니다.
            if (final) EmitBlightDebris(transform.position, Vector2.up, 12, 4f);
        }

        DrawInvasionSpores(wave, age);
    }

    /// <summary>
    /// 대침식이 정상 종료되면 선 채로 한 번 호흡합니다. 무릎을 꿇는 자세는 실제 탈진에만 사용합니다.
    /// 소환수 전멸로 발생하는 탈진과 피해 배율은 바꾸지 않습니다.
    /// </summary>
    /// <param name="cast">정상 종료 시에만 시작 시각이 남아 있는 서버의 시전 정보입니다.</param>
    /// <param name="now">일시 정지를 반영한 현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="facing">후딜 도중 합류한 화면에서 사용할 방향입니다.</param>
    /// <returns>후딜 자세를 표시하면 true입니다. 취소되었거나 후딜이 끝났으면 다른 모션을 선택합니다.</returns>
    private bool UpdateInvasionRecovery(BossRootInvasion cast, double now, Vector2 facing)
    {
        if (cast.Active || cast.StartedAt <= 0d || now < cast.EndsAt ||
            now >= cast.EndsAt + phase3InvasionRecoveryDuration) return false;

        BeginInvasionPose(facing);
        float progress = (float)((now - cast.EndsAt) / phase3InvasionRecoveryDuration);
        int frame = Mathf.Min(7, Mathf.FloorToInt(progress * 8f));
        ShowCombatFrame(breathFrames, 8, _invasionFacing, frame);
        ShowFootContacts(-.06f, .06f, Vector2.zero, .26f);
        return true;
    }

    /// <summary>대침식 동작에 맞춰 본체 주변의 포자를 표시합니다.</summary>
    private void DrawInvasionSpores(int wave, float age)
    {
        if (_phaseSpores == null || age >= .65f) return;
        bool final = wave == BossRootInvasion.WaveCount - 1;
        int count = final ? FinalWaveSporeCount : wave < 0 ? 4 : 9;
        for (int i = 0; i < count; i++)
        {
            int seed = 45 * (wave + 1) + i;
            float t = age / (.32f + .33f * SporeVariation(seed));
            _phaseSpores[i].enabled = t < 1f;
            if (t >= 1f) continue;
            float side = i % 2 == 0 ? -1f : 1f;
            float travel = (final ? 1.2f : .78f) * t * (2f - t);
            Vector2 offset = new(side * (.09f + (.04f + .14f * SporeVariation(seed + 21)) * travel),
                .27f + (.08f + .2f * SporeVariation(seed + 42)) * travel - .19f * t * t);
            Color color = SporeColor(blightSporeColors, i);
            color.a = 1f - t * t;
            PlaceSpore(i, offset, color, .6f);
        }
    }

    /// <summary>지면 예고 동안 발을 들고 타격에 맞춰 한 번 디딥니다. 뿌리 파열 중에는 마지막 칸이 걷힐 때까지 천천히 일어납니다.</summary>
    /// <param name="facing">땅구르기 동작을 표시할 상하좌우 방향입니다.</param>
    /// <param name="now">초 단위 현재 필드 시각입니다.</param>
    /// <param name="impact">최근 지면 파열이 발생한 필드 시각입니다. 첫 파열 전에는 음의 무한대입니다.</param>
    /// <param name="warning">아직 터지지 않은 다음 가시 예고가 있으면 참입니다.</param>
    private void UpdateStompVisual(Vector2 facing, double now, double impact, bool warning)
    {
        float sinceImpact = (float)(now - impact);
        int frame;
        float compression;
        // 첫 디딤 네 장은 가시와 같은 속도로 재생합니다. 파열은 클립이 먼저 끝나므로
        // 뒤의 네 장만 지면 진행에 맞춰 늘려서 도중에 대기 자세로 돌아가지 않도록 합니다.
        double ruptureEnd = skillView.RuptureEndsAt;
        if (!warning && now < ruptureEnd && sinceImpact >= .11f)
        {
            _ruptureRecoveryEndsAt = ruptureEnd;
            float recovery = Mathf.InverseLerp(.11f, (float)(ruptureEnd - impact), sinceImpact);
            frame = 12 + Mathf.Min(3, (int)(recovery * 4f));
            compression = .5f * (1f - Mathf.SmoothStep(0f, 1f, recovery));
        }
        else if (sinceImpact < .22f)
        {
            if (_lastStompImpact != impact)
            {
                _lastStompImpact = impact;
                EmitDebris(transform.position, 10);
            }
            frame = 8 + Mathf.Clamp((int)(sinceImpact * (8f / .22f)), 0, 7);
            compression = 1f - Mathf.SmoothStep(0f, 1f, sinceImpact / .22f);
        }
        else
        {
            // 길어진 첫 페이즈 예고 동안 발을 천천히 들어 올리고, 착지는 실제 파열 시각에 맞춥니다.
            float liftDuration = VisualPhase == 1 ? .42f : .20f;
            float lift = Mathf.Clamp01((float)(now - System.Math.Max(
                skillView.GroundWarningStartedAt, impact + .22d)) / liftDuration);
            frame = warning ? Mathf.Min(7, (int)(lift * 8f)) : 0;
            compression = warning ? -.3f * lift : 0f;
        }
        ShowCombatFrame(stompFrames, 16, facing, frame);
        // 들린 발의 작은 그림자를 지우고 실제로 발을 구른 순간에 양발을 다시 붙입니다.
        bool lifted = frame >= 2 && frame < 8;
        float support = facing.x > 0f ? -.06f : .06f;
        ShowFootContacts(support, lifted ? 0f : -support, Vector2.zero, .28f + .13f * compression);
        if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(new Vector2(.07f, -.095f) * compression, 0f);
    }

    /// <summary>방향별 스프라이트 수가 맞으면 해당 방향의 전투 프레임을 본체에 적용합니다.</summary>
    /// <param name="frames">네 방향을 순서대로 담은 스프라이트 배열입니다.</param>
    /// <param name="stride">방향당 프레임 수입니다.</param>
    /// <param name="facing">현재 모션의 상하좌우 방향입니다.</param>
    /// <param name="frame">해당 방향에서 0부터 시작하는 프레임 번호입니다.</param>
    private void ShowCombatFrame(Sprite[] frames, int stride, Vector2 facing, int frame)
    {
        if (_bodyRenderer == null || frames == null || frames.Length != stride * 4) return;
        SetCombatSprite(frames[GetDirectionRow(facing) * stride + frame]);
    }

    /// <summary>전투 모션 시트의 공통 방향 순서를 사용합니다.</summary>
    /// <param name="facing">상하좌우 중 하나로 정해진 재생 방향입니다.</param>
    /// <returns>아래, 왼쪽, 오른쪽, 위 순서의 0부터 시작하는 행 번호입니다.</returns>
    private static int GetDirectionRow(Vector2 facing) =>
        facing.x < 0f ? 1 : facing.x > 0f ? 2 : facing.y > 0f ? 3 : 0;

    /// <summary>모션 종료 시 복원할 Animator의 마지막 자세를 보관하고 전투 자세를 표시합니다.</summary>
    /// <param name="sprite">현재 전투 모션에서 선택한 본체 스프라이트입니다.</param>
    private void SetCombatSprite(Sprite sprite)
    {
        if (sprite == null) return;
        if (_bodyRenderer.sprite != _combatSprite) _animatorSprite = _bodyRenderer.sprite;
        // Animator가 같은 자세 사이에도 기본 시트를 다시 쓰므로 표시할 스프라이트는 매번 복구합니다.
        _bodyRenderer.sprite = sprite;
        if (_combatSprite == sprite) return;
        _combatSprite = sprite;
        if (_bodyVisual != null) _bodyVisual.SetCombatFrostFrame(sprite, GetBodyUv(sprite));
    }

    /// <summary>전투 모션이 끝나면 본체와 서리를 Animator에 돌려줍니다. 클립이 이미 그린 새 자세는 그대로 사용합니다.</summary>
    private void ReleaseCombatSprite()
    {
        if (_combatSprite == null) return;
        if (_bodyRenderer != null && _bodyRenderer.sprite == _combatSprite)
            _bodyRenderer.sprite = _animatorSprite;
        _combatSprite = _animatorSprite = null;
        if (_bodyVisual != null) _bodyVisual.SetCombatFrostFrame(null, Vector4.zero);
    }

    // [보행과 접지 보정]
    /// <summary>이동 시 클립 진행률에 맞춰 발을 디디고 대기 중에는 필드 시각에 맞춰 호흡 자세를 표시합니다.</summary>
    private void UpdateWalkVisual()
    {
        if (_movementAnimator == null || !_movementAnimator.isActiveAndEnabled)
        {
            ResetMovementVisual();
            return;
        }
        var state = _movementAnimator.GetCurrentAnimatorStateInfo(0);
        var facing = new Vector2(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY));
        if (state.shortNameHash != MoveState || !_movementAnimator.GetBool(Moving))
        {
            if (_walking) ResetMovementVisual();
            if (state.shortNameHash == IdleState)
            {
                int frame = Mathf.FloorToInt((float)FieldSimulationTime.Seconds(this) * 6f) % 8;
                ShowCombatFrame(breathFrames, 8, EnemyAnimation.GetAnimationDirection(facing), frame);
                ShowFootContacts(-.06f, .06f, Vector2.zero, .26f);
            }
            else HideFootContacts();
            return;
        }
        UpdateWalkPose(state.normalizedTime, facing);
    }

    /// <summary>발을 디딘 동안 몸통이 앞으로 미끄러지지 않도록 이동량을 보정한다.</summary>
    private void UpdateWalkPose(float cycle, Vector2 facing)
    {
        // 기존 이동 클립의 2/6과 5/6 접지 시각을 유지합니다. 전용 시트는 첫 접지부터 반 주기마다 지지하는 발이 바뀝니다.
        float steps = (cycle - 2f / 6f) * 2f;
        int footfall = Mathf.FloorToInt(steps);
        float progress = steps - footfall;
        float side = (footfall & 1) == 0 ? -1f : 1f;
        Vector2 position = transform.position;
        int pose = (footfall & 1) * 8 + Mathf.Min(7, (int)(progress * 8f));
        ShowCombatFrame(strideFrames, 16, EnemyAnimation.GetAnimationDirection(facing), pose);
        bool landed = _walking && footfall > _lastFootfall;
        if (!_walking || footfall != _lastFootfall || _walkFacing != facing)
            _plantedAt = position;
        _walking = true;
        _lastFootfall = footfall;
        _walkFacing = facing;

        // 디딘 직후에만 실제 이동량을 상쇄하고 발을 떼기 전에 부드럽게 따라잡습니다.
        bool canPose = _bodyVisual != null && !_bodyVisual.IsHitDeforming;
        float hold = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.13f, .72f, progress));
        Vector2 offset = canPose ? Vector2.ClampMagnitude(_plantedAt - position, .20f) * hold : Vector2.zero;
        float weight = .5f + .5f * Mathf.Cos((progress - .14f) * 2f * Mathf.PI);
        float sway = side * Mathf.Cos((progress - .28f) * Mathf.PI);
        float lean = facing.x != 0f ? facing.x * (.013f + .012f * weight) : -facing.y * sway * .025f;
        if (canPose)
            _bodyVisual.SetAttackBodyPose(new Vector2(.003f, -.015f) * weight, lean, offset);
        else if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);

        // 지지하는 발이 앞으로 나와 닿은 뒤 몸을 통과해 뒤로 밀리는 동안 접지 그림자도 함께 움직입니다.
        int frame = Mathf.Min(2, (int)(progress * 3f));
        bool lateral = facing.x != 0f;
        float footX = lateral
            ? facing.x * (frame == 0 ? .065f : frame == 1 ? .02f : -.06f)
            : -facing.y * side * (frame == 0 ? .05f : .035f);
        float otherX = lateral && frame == 0 ? -footX : 0f;
        ShowFootContacts(footX, otherX, offset, .22f + .14f * weight);
        if (landed)
        {
            Vector2 contact = transform.TransformPoint(footX, 0f, 0f);
            EmitDebris(contact + offset, 2, true);
        }
    }

    /// <summary>현재 자세에서 지면에 닿는 발에만 접촉 그림자를 표시합니다.</summary>
    /// <param name="supportX">지지발의 로컬 X 좌표입니다.</param>
    /// <param name="otherX">반대 발의 로컬 X 좌표입니다. 0이면 두 번째 그림자를 숨깁니다.</param>
    /// <param name="offset">본체 피벗과 실제 발 위치 사이의 월드 보정량입니다.</param>
    /// <param name="opacity">지지발 그림자의 불투명도입니다.</param>
    private void ShowFootContacts(float supportX, float otherX, Vector2 offset, float opacity)
    {
        if (_supportShadow == null)
        {
            var shadow = transform.Find("Shadow");
            if (shadow == null || !shadow.TryGetComponent<SpriteRenderer>(out var source)) return;
            _supportShadow = Instantiate(source, transform);
            _otherShadow = Instantiate(source, transform);
            _supportShadow.name = "Foot Contact";
            _otherShadow.name = "Second Foot Contact";
            _supportShadow.transform.localScale = _otherShadow.transform.localScale = new Vector3(.115f, .029f, 1f);
        }
        _supportShadow.enabled = true;
        _supportShadow.color = new Color(0f, 0f, 0f, opacity);
        _supportShadow.transform.position = transform.TransformPoint(supportX, -.006f, 0f) + (Vector3)offset;
        _otherShadow.enabled = otherX != 0f;
        if (!_otherShadow.enabled) return;
        _otherShadow.color = new Color(0f, 0f, 0f, opacity * .8f);
        _otherShadow.transform.position = transform.TransformPoint(otherX, -.006f, 0f) + (Vector3)offset;
    }

    /// <summary>두 발의 접지 그림자를 숨긴다.</summary>
    private void HideFootContacts()
    {
        if (_supportShadow != null) _supportShadow.enabled = false;
        if (_otherShadow != null) _otherShadow.enabled = false;
    }

    /// <summary>행동이 바뀌거나 보스가 비활성화되면 발 위치 보정과 근접 효과를 지우고 본체를 Animator에 돌려줍니다.</summary>
    private void ResetMovementVisual()
    {
        _showingDeath = false;
        _ruptureRecoveryEndsAt = double.NegativeInfinity;
        _invasionFacing = Vector2.zero;
        HideFootContacts();
        _walking = false;
        if (_bodyVisual != null) _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);
        ReleaseCombatSprite();
        // 연속 돌진, 착지 취소와 탈진 때 흙자국이나 착지 예고를 다음 동작으로 넘기지 않습니다.
        if (_shownCharge != BossChargeAbility.ChargeState.Idle)
        {
            ClearMovementLayers();
        }
        _shownCharge = BossChargeAbility.ChargeState.Idle;
        if (_showingSwing)
        {
            if (_windingUpSlam) EndSlamWindup();
            SetMeleeLayer(meleeGround, null);
            _slamFissures = default;
            HideSlamFissures();
            SetMeleeLayer(meleeForeground, null);
            _showingSwing = false;
        }
        _showingCombat = false;
    }

    // [이동 및 지면 파편]
    /// <summary>지면 가시가 실제로 터질 때 BossGroundRuptureVisual이 호출하며 기존 이동 파편을 재사용합니다.</summary>
    /// <param name="center">방금 솟은 가시의 월드 중심입니다.</param>
    /// <param name="isFollowup">2페이즈 두 번째 파동에서는 기존 파편을 세 개 더 내보냅니다.</param>
    internal void EmitSpikeDebris(Vector2 center, bool isFollowup) => EmitDebris(center, isFollowup ? 8 : 5);

    /// <summary>걸음과 전투 모션에서 재사용할 파편 효과를 준비한다.</summary>
    private bool PrepareDebris()
    {
        if (_movementDebris == null)
        {
            if (movementDebrisPrefab == null) return false;
            _movementDebris = Instantiate(movementDebrisPrefab, transform, false);
            _movementDebris.name = "Movement Debris";
        }

        // 원본은 재생 시간이 짧아 다음 발걸음 전에 정지할 수 있다.
        if (!_movementDebris.isPlaying) _movementDebris.Play(false);
        return true;
    }

    /// <summary>내려찍기가 지면에 닿으면 세 갈래가 갈라져 보이는 각 균열의 중간 지점에 진액을 뿌립니다.</summary>
    /// <param name="fissure">이번 타격에서 표시한 균열 한 갈래의 월드 영역입니다.</param>
    private void EmitFissureDebris(SlamFissure fissure) =>
        EmitBlightDebris(fissure.Center, fissure.Direction, 5, fissure.Size.y * .4f);

    /// <summary>이동 파편을 재사용해 2페이즈에는 옅은 황갈색 포자, 3페이즈에는 적갈색 진액을 뿌립니다.</summary>
    /// <param name="position">포자와 진액이 튀는 월드 위치입니다.</param>
    /// <param name="direction">돌진 또는 균열의 단위 방향입니다. 대침식에서는 위쪽을 기준으로 좌우에 뿌립니다.</param>
    /// <param name="count">한 번에 생성할 파편 수입니다.</param>
    /// <param name="spread">진행 축 양옆으로 뿌릴 최대 거리입니다. 단위는 월드 유닛입니다.</param>
    private void EmitBlightDebris(Vector2 position, Vector2 direction, int count, float spread)
    {
        bool isDecaying = VisualPhase == 2;
        var colors = isDecaying ? decaySporeColors : blightSporeColors;
        if (colors == null || colors.Length == 0 || !PrepareDebris()) return;
        Vector2 lateral = Vector2.Perpendicular(direction);
        for (int i = 0; i < count; i++)
        {
            Vector2 side = i % 2 == 0 ? lateral : -lateral;
            float t = SporeVariation(i + 31);
            Color32 color = colors[(i + 1) % colors.Length];
            if (isDecaying) color.a = (byte)(color.a * .65f);
            _movementDebris.Emit(new ParticleSystem.EmitParams
            {
                position = position + side * (spread * (.35f + .65f * t)),
                velocity = side * (2f + 4f * t) + Vector2.up * (4f + i % 3),
                startLifetime = .16f + .1f * t,
                startSize = .3f + .2f * t,
                startColor = color
            }, 1);
        }
    }

    /// <summary>발을 디디거나 내리찍은 위치에서 파편을 튀긴다.</summary>
    private void EmitDebris(Vector2 position, int count, bool footstep = false)
    {
        if (!PrepareDebris()) return;
        for (int i = 0; i < count; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            _movementDebris.Emit(new ParticleSystem.EmitParams
            {
                position = position + Vector2.right * (side * (footstep ? .55f : .4f + i * .18f)),
                velocity = footstep ? new Vector3(side * 3f, 2.1f, 0f) : new Vector3(side * (2f + i * .5f), 2f + i % 3),
                startLifetime = footstep ? .12f : .24f + i % 3 * .05f,
                startSize = footstep ? .2f + i * .05f : .32f + i % 3 * .09f,
                startColor = footstep ? new Color32(193, 156, 104, 185) :
                    i % 3 == 0 ? new Color32(169, 197, 86, 230) : new Color32(204, 161, 105, 215)
            }, 1);
        }
    }
}
