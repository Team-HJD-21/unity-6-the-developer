using TeamHJD.Game.Presentation.Scene;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>서버가 방향과 함께 전달하는 보스 모션입니다. 기존 포효와 땅구르기의 전송 값을 유지합니다.</summary>
public enum BossSkill : byte
{
    Roar = 0,
    Stomp = 1,
    Cleave = 2,
    // 삭제된 되치기의 전송 번호 3은 다른 모션에 재사용하지 않습니다.
    Slam = 4,
    FissureSlam = 5,
    RangedSlam = 6,
    RetreatSlam = 7,
    FanSlam = 8
}

/// <summary>서버가 정한 보스 모션과 지면 예고를 전달합니다. 피해 판정은 각 능력이 담당합니다.</summary>
[RequireComponent(typeof(Animator))]
public sealed class BossSkillNetworkView : NetworkBehaviour
{
    // 상수와 공통 식별자
    private static readonly int RoarHash = Animator.StringToHash("Roar");
    private static readonly int StompHash = Animator.StringToHash("Stomp");
    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");
    private const int CirclePoints = 64;
    private static readonly Vector2[] CircleDirections = BuildCircleDirections();
    private readonly Vector3[] _circlePositions = new Vector3[CirclePoints];
    // Layout.w를 나눈 몫은 배치 시드, 나머지는 가시 수다. 가시 수는 WarningSeedStride보다 작아야 한다.
    private const int WarningSeedStride = 8;
    private LineRenderer _shockwave;

    // Inspector 설정과 제작 참조
    [SerializeField] private Animator animator;
    [SerializeField] private LineRenderer warningCircle;
    [SerializeField] private MeshRenderer warningFill;
    [SerializeField] private Color warningFillColor = new(1f, 0f, 0f, 0.22f);
    [SerializeField] private Color warningOutlineColor = Color.red;
    [SerializeField] private SpriteRenderer warningSprite;
    [SerializeField] private Sprite[] warningSpriteFrames;
    [SerializeField, Min(0.01f)] private float warningSpriteFrameInterval = 0.18f;
    [SerializeField] private float warningZ;
    [SerializeField] private LineRenderer chargeWarning;
    [Tooltip("돌진 경로에 표시할 균열입니다. 중심 피벗과 같은 크기를 유지하고 오른쪽으로 뻗는 순서로 지정합니다.")]
    [SerializeField] private Sprite[] chargeWarningFrames;
    [SerializeField] private LineRenderer landingWavePrefab;
    [SerializeField] private SpriteRenderer groundFissurePrefab;
    [SerializeField] private SpriteRenderer looseEarthPrefab;
    [SerializeField] private BossGroundRuptureVisual groundRupture;
    [SerializeField] private Sprite[] rootSpreadFrames;
    [SerializeField] private Sprite[] rootFinaleFrames;
    [SerializeField] private Sprite[] rootShockwaveFrames;
    [SerializeField] private TeamHJD.Game.Presentation.GameAudioCue rootImpactSound;
    [Tooltip("일반 뿌리 파열의 흙과 균열만 강조합니다. 대침식 격자에는 적용하지 않습니다.")]
    [SerializeField] private Material ruptureWarningMaterial;
    [SerializeField] private Sprite[] rootFissureFrames;
    [SerializeField] private Sprite[] rootEruptionFrames;
    [Tooltip("지면 파열과 근접 공격의 직선 내려찍기에서 두 종류의 뿌리를 한 칸씩 번갈아 표시합니다. 종류별로 20장입니다.")]
    [SerializeField] private Sprite[] phase1RuptureFrames;

    [Header("2·3페이즈 트렌트 소환")]
    [Tooltip("서버가 예약한 순서로 트렌트 최대 네 마리를 표시합니다. 실제 소환수와 발 피벗을 맞춥니다.")]
    [SerializeField] private SpriteRenderer[] treantEmergenceRenderers;
    [Tooltip("앞 20장은 소환 직전 1초 동안 몸을 꺼내는 동작입니다. 뒤 10장은 소환 후 0.25초 동안 흙이 가라앉는 동작입니다.")]
    [SerializeField] private Sprite[] treantEmergenceFrames;

    // 첫 각성은 이 시간만큼 먼저 땅을 파기 시작합니다. 반복 포효는 네 방향 클립의 방출 이벤트를
    // Roar 상태의 재생 속도로 나눈 시간이 이 값과 같아야 몸을 꺼내는 동작이 끝까지 보입니다.
    internal const float TreantEmergenceDurationSeconds = 1f;
    private const int MaxEmergingTreants = 4;
    private const int SoilFramesPerSecond = 40;
    private const int SoilFrame = 20;
    private const int EmergenceFrameCount = 30;

    /// <summary>첫 각성과 반복 포효에서 서버가 고른 최대 네 곳의 발 위치와 시작 시각을 공유해 중도 접속 시 남은 프레임만 표시합니다.</summary>
    private struct TreantEmergence : INetworkSerializeByMemcpy
    {
        public FixedList64Bytes<Vector3> Positions;
        public double StartedAt;
        public bool Released;
    }
    private readonly NetworkVariable<TreantEmergence> _treantEmergence = new();
    private EnemySummonAbility _emergenceSource;
    private bool _emergenceVisible;

    /// <summary>서버가 위치를 예약하기 전에 이번 포효에 필요한 등장 시트와 렌더러가 있는지 검사합니다.</summary>
    /// <param name="count">현재 페이즈에서 요청하는 소환 수입니다.</param>
    /// <returns>표시할 수 없으면 거짓을 반환해 기존 방출 시점의 배치로 진행합니다.</returns>
    internal bool CanShowTreantEmergence(int count)
    {
        if (!IsSpawned || !IsServer || count is < 1 or > MaxEmergingTreants ||
            treantEmergenceFrames is not { Length: EmergenceFrameCount } ||
            treantEmergenceRenderers == null || treantEmergenceRenderers.Length < count) return false;
        for (int i = 0; i < count; i++)
            if (treantEmergenceRenderers[i] == null) return false;
        return true;
    }

    // 실행 중 참조와 상태
    private static readonly int ColorHash = Shader.PropertyToID("_Color");
    private MaterialPropertyBlock _fillProperties;
    private Vector4 _visibleWarning;

    /// <summary>추가 예고 원의 외곽선과 채움, 월드 중심과 반경을 보관한다.</summary>
    private struct AdditionalWarning
    {
        public LineRenderer Outline;
        public MeshRenderer Fill;
        public Vector3 Disk; // 월드 중심 XY와 반경
    }

    private readonly AdditionalWarning[] _additionalWarnings = new AdditionalWarning[4];
    private double _warningStartedAt;
    private NetworkList<Vector3> _followUpWarnings;
    private NetworkList<ulong> _protectingSummons;

    /// <summary>탈진 시작 자세와 회복 자세를 맞출 종료 시각과 지속 시간을 공유한다.</summary>
    internal struct ExhaustionMotion : INetworkSerializeByMemcpy
    {
        // 서버가 탈진 중 사망을 확정한 방향입니다. 영벡터이면 일반 사망 모션을 사용합니다.
        public Vector2 DeathFacing;
        public double EndsAt;
        public float Duration;
    }
    private readonly NetworkVariable<ExhaustionMotion> _exhaustion = new();
    // 탈진 해제보다 먼저 받은 공격이 다음 화면 갱신에서 다시 탈진 자세로 덮이지 않도록
    // 원격 화면에서 마지막으로 수락한 공격의 서버 필드 시각(초)을 보관합니다.
    private double _lastRemoteSkillStartedAt = double.NegativeInfinity;

    internal ExhaustionMotion CurrentExhaustion
    {
        get
        {
            var motion = _exhaustion.Value;
            // 탈진 중 사망할 때는 지속 시간이 0이고 붕괴 방향만 남으므로 그대로 전달합니다.
            return motion.Duration > 0f && _lastRemoteSkillStartedAt >= motion.EndsAt ? default : motion;
        }
    }
    internal bool IsExposed => CurrentExhaustion.Duration > 0f;
    internal int ProtectionCount => _protectingSummons.Count;
    private System.Collections.Generic.List<Vector3> _offlineWarnings;
    private readonly LineRenderer[] _followUpCircles = new LineRenderer[3];

    /// <summary>지면 공격의 배치와 예고 시각, 직전 가시의 정보를 공유한다.</summary>
    internal struct GroundWarning : INetworkSerializeByMemcpy
    {
        // X와 Y는 중심, Z는 반경, W는 배치 시드와 가시 수다. 반경이 0이면 예고를 숨긴다.
        public Vector4 Layout;
        public double StartedAt;
        public float Duration;
        // 추격 연타 중 뒤늦게 접속해도 아직 솟지 않은 앞 가시 한 곳을 함께 보낸다.
        public Vector2 PreviousCenter;
        public double PreviousImpactAt;
    }

    /// <summary>각 화면이 서버의 첫 각성 시작 시각과 진입 방향에서 현재 자세를 재현합니다. 종료 후에도 페이즈는 유지합니다.</summary>
    internal struct PhaseEntry : INetworkSerializeByMemcpy
    {
        public int Phase;
        public Vector2 InitialFacing;
        public double StartedAt;
        public bool IsAwakening;
    }
    private readonly NetworkVariable<GroundWarning> _warning = new();
    private readonly NetworkVariable<PhaseEntry> _phaseEntry = new();
    private readonly NetworkVariable<BossRootInvasion> _rootInvasion = new();
    // 뿌리 파열은 시전 정보만 동기화합니다. 각 화면은 같은 필드 시각에서 아직 남은 칸만 그립니다.
    private readonly NetworkVariable<BossRootRupture> _rootRupture = new();
    private BossRootRupture _currentRupture;
    private BossRootInvasionVisual _rootVisual;
    internal bool HasRootSprites => _rootVisual != null && _rootVisual.IsReady;
    internal PhaseEntry CurrentPhaseEntry => _phaseEntry.Value;
    private BossAttackWarningVisual _attackWarning;
    private Stage1BossController _stageBoss;

    /// <summary>돌진 경로와 자세가 같은 단계에서 바뀌도록 시작 시각과 함께 전달한다.</summary>
    internal struct ChargeMotion : INetworkSerializeByMemcpy
    {
        public BossChargeAbility.ChargeState State;
        public Vector2 Origin, Travel;
        public float Duration;
        public double StartedAt;
    }
    private readonly NetworkVariable<ChargeMotion> _chargeMotion = new();
    internal ChargeMotion CurrentCharge => _chargeMotion.Value;
    internal bool HasGroundWarning => _visibleWarning.z > 0f ||
        (_currentRupture.Active && LastGroundImpactAt < _currentRupture.StartedAt);
    /// <summary>본체가 마지막 뿌리의 잔상에 맞춰 일어나도록 파열이 끝나는 필드 시각을 초 단위로 전달합니다.</summary>
    internal double RuptureEndsAt => _currentRupture.Active ? _currentRupture.EndsAt : double.NegativeInfinity;
    internal double GroundWarningStartedAt => _warningStartedAt;
    internal double LastGroundImpactAt { get; private set; } = double.NegativeInfinity;

    public bool IsConfigured => warningCircle != null && warningCircle.sharedMaterial != null &&
                                warningFill != null && warningFill.sharedMaterial != null;
    public bool IsChargeConfigured => chargeWarning != null && chargeWarning.sharedMaterial != null;

    // Unity 생명주기
    /// <summary>보스 모션과 지면 예고에 사용할 렌더러와 동기화 목록을 준비한다.</summary>
    private void Awake()
    {
        _followUpWarnings = new NetworkList<Vector3>();
        _protectingSummons = new NetworkList<ulong>();
        TryGetComponent(out _stageBoss);
        if (animator == null) animator = GetComponent<Animator>();
        if (warningCircle == null) return;
        // 추가·후속 원도 이 렌더러를 복제한다. 지면 예고는 플레이어(Entities)보다 아래에 둔다.
        warningCircle.sortingLayerName = "Default";
        warningCircle.useWorldSpace = true;
        warningCircle.loop = true;
        warningCircle.positionCount = CirclePoints;
        warningCircle.startColor = warningOutlineColor;
        warningCircle.endColor = warningOutlineColor;
        warningCircle.enabled = false;
        if (warningSprite != null)
        {
            warningSprite.sortingLayerID = warningCircle.sortingLayerID;
            warningSprite.enabled = false;
        }
        if (chargeWarning != null)
        {
            chargeWarning.useWorldSpace = true;
            chargeWarning.positionCount = 2;
            chargeWarning.enabled = false;
            if (_stageBoss != null && TryGetComponent<BossChargeAbility>(out var charge))
                _attackWarning = new BossAttackWarningVisual(charge, chargeWarning, warningZ,
                    warningSpriteFrames, groundFissurePrefab, looseEarthPrefab, chargeWarningFrames);
        }
        if (warningFill != null)
        {
            warningFill.sortingLayerID = warningCircle.sortingLayerID;
            _fillProperties = new MaterialPropertyBlock();
            _fillProperties.SetColor(ColorHash, warningFillColor);
            warningFill.SetPropertyBlock(_fillProperties);
            warningFill.enabled = false;
        }
    }

    // 소환수 보호와 탈진 동기화
    /// <summary>보호막을 유지하는 소환수 목록과 탈진 상태를 각 화면에 전달한다.</summary>
    internal void SyncDamageStatus(BossDamageRule rule, double restEndsAt = 0d, float restDuration = 0f)
    {
        // 개체 수가 같아도 소환수가 교체될 수 있다. 위치는 각 개체의 기존 동기화를 사용한다.
        if (!IsSpawned || !IsServer) return;
        if (rule == null || !rule.IsExposed)
        {
            if (IsExposed) _exhaustion.Value = default;
        }
        else if (CurrentExhaustion.EndsAt != restEndsAt)
            _exhaustion.Value = new ExhaustionMotion { EndsAt = restEndsAt, Duration = restDuration };
        int index = 0;
        if (rule != null && rule.IsProtectedBySummons)
        {
            foreach (ulong id in rule.SummonGenerator.AliveSummonIds)
            {
                if (index == _protectingSummons.Count) _protectingSummons.Add(id);
                else if (_protectingSummons[index] != id) _protectingSummons[index] = id;
                index++;
            }
        }
        while (_protectingSummons.Count > index)
            _protectingSummons.RemoveAt(_protectingSummons.Count - 1);
    }

    /// <summary>서버가 탈진 중 사망을 확정하면 약점 시간을 종료하고 붕괴 방향만 디스폰까지 유지합니다.</summary>
    /// <param name="facing">탈진 자세에서 보스가 바라보던 방향입니다.</param>
    internal void SetExhaustedDeathFacing(Vector2 facing)
    {
        if (IsSpawned && IsServer)
            _exhaustion.Value = new ExhaustionMotion { DeathFacing = EnemyAnimation.GetAnimationDirection(facing) };
    }

    /// <summary>소환수의 네트워크 식별자로 현재 화면에 생성된 개체를 찾는다.</summary>
    internal Transform GetProtectingSummon(int index)
    {
        // 늦게 참가한 클라이언트에서 소환수보다 보스가 먼저 생성될 수 있다.
        return NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(_protectingSummons[index], out var summon)
            ? summon.transform : null;
    }

    // 네트워크 상태 반영과 정리
    /// <summary>필드 시각에 맞춰 트렌트와 공격 예고를 갱신합니다. 보스가 밀려도 표시 위치는 서버가 정한 월드 좌표에 고정합니다.</summary>
    private void LateUpdate()
    {
        if (_emergenceVisible || _treantEmergence.Value.Positions.Length > 0)
            UpdateTreantEmergence(FieldSimulationTime.Seconds(this));
        if (_attackWarning != null && _attackWarning.Active)
            _attackWarning.Tick(FieldSimulationTime.Seconds(this));
        if (warningFill != null && warningFill.enabled && _visibleWarning.z > 0f)
        {
            UpdateFillTransform(warningFill, _visibleWarning);
            foreach (var warning in _additionalWarnings)
                if (warning.Fill != null && warning.Fill.enabled)
                    UpdateFillTransform(warning.Fill, warning.Disk);
        }

        if (warningSprite == null || !warningSprite.enabled) return;
        double elapsed = FieldSimulationTime.Seconds(this) - _warningStartedAt;
        int frame = Mathf.Clamp((int)(elapsed / warningSpriteFrameInterval), 0, warningSpriteFrames.Length - 1);
        if (warningSprite.sprite != warningSpriteFrames[frame])
            warningSprite.sprite = warningSpriteFrames[frame];
    }

    /// <summary>보스가 생성되면 예고 변경을 구독하고 이미 진행 중인 공격을 표시한다.</summary>
    public override void OnNetworkSpawn()
    {
        _lastRemoteSkillStartedAt = double.NegativeInfinity;
        if (_stageBoss != null)
        {
            if (IsServer)
            {
                _phaseEntry.Value = default;
                _treantEmergence.Value = default;
                _exhaustion.Value = default;
                _rootInvasion.Value = default;
                _rootRupture.Value = default;
            }
            PrepareRootVisual();
            _rootRupture.OnValueChanged += OnRootRuptureChanged;
            OnRootRuptureChanged(default, _rootRupture.Value);
        }
        _followUpWarnings.OnListChanged += OnFollowUpChanged;
        DrawFollowUpWarnings();
        _warning.OnValueChanged += OnWarningChanged;
        _chargeMotion.OnValueChanged += OnChargeMotionChanged;
        DrawWarning(_warning.Value);
        DrawChargeWarning(CurrentCharge);
    }

    /// <summary>네트워크에서 제거될 때 변경 알림과 공격 표시를 정리한다.</summary>
    public override void OnNetworkDespawn()
    {
        _followUpWarnings.OnListChanged -= OnFollowUpChanged;
        foreach (var circle in _followUpCircles)
            if (circle != null) circle.enabled = false;
        _warning.OnValueChanged -= OnWarningChanged;
        _chargeMotion.OnValueChanged -= OnChargeMotionChanged;
        _rootRupture.OnValueChanged -= OnRootRuptureChanged;
        ClearAttackVisuals();
        base.OnNetworkDespawn();
    }

    /// <summary>탈진이나 사망으로 포효 또는 공격이 중단되면 임시 트렌트와 공격 예고, 파열 효과를 지웁니다.</summary>
    internal void ClearAttackVisuals()
    {
        CancelTreantEmergence();
        _rootVisual?.Clear();
        _currentRupture = default;
        LastGroundImpactAt = double.NegativeInfinity;
        DrawWarning(default);
        _attackWarning?.HideCharge();
        if (chargeWarning != null) chargeWarning.enabled = false;
        DrawShockwave(default, 0f);
        if (groundRupture != null) groundRupture.Clear();
    }

    /// <summary>비활성화할 때 대침식과 방출 대기 중인 트렌트의 임시 표시를 정리합니다.</summary>
    private void OnDisable()
    {
        CancelTreantEmergence();
        _rootVisual?.Clear();
    }

    /// <summary>파괴 전에 대침식이 사용한 화면 효과를 해제한다.</summary>
    public override void OnDestroy()
    {
        _rootVisual?.Clear();
        base.OnDestroy();
    }

    // [뿌리 파열과 대침식]
    /// <summary>최종보스가 두 패턴에 공용으로 사용할 균열과 뿌리 연출을 준비합니다.</summary>
    private void PrepareRootVisual()
    {
        if (chargeWarning != null)
            _rootVisual ??= new BossRootInvasionVisual(chargeWarning, warningZ,
                rootSpreadFrames, rootFissureFrames, rootEruptionFrames,
                rootFinaleFrames, rootShockwaveFrames, rootImpactSound,
                _stageBoss != null ? _stageBoss.RootSporeSprite : null, ruptureWarningMaterial);
        if (!HasRootSprites) Debug.LogError("Stage1Boss의 뿌리 대침식 스프라이트를 확인하세요.", this);
    }

    /// <summary>땅구르기 능력이 뿌리 파열을 시작하거나 종료할 때 서버에서 한 번씩 전송합니다.</summary>
    /// <param name="cast">발 위치와 방향, 필드 시작 시각과 측면 갈래 사용 여부가 고정된 시전 정보입니다. 취소와 종료에는 기본값을 전달합니다.</param>
    internal void SyncRootRupture(BossRootRupture cast)
    {
        if (IsSpawned && IsServer) _rootRupture.Value = cast;
        else if (!IsSpawned && NetworkManager?.IsListening != true) OnRootRuptureChanged(_currentRupture, cast);
    }

    /// <summary>중도 접속과 시전 변경 시 본체의 준비 자세를 맞추고 종료 즉시 지면 표시를 회수합니다.</summary>
    private void OnRootRuptureChanged(BossRootRupture previous, BossRootRupture current)
    {
        _currentRupture = current;
        if (current.Active) _warningStartedAt = current.StartedAt;
        else if (previous.Active) _rootVisual?.Clear();
    }

    /// <summary>서버에서 확정한 대침식 위치와 시전 시각을 공유합니다.</summary>
    internal void SyncRootInvasion(BossRootInvasion cast)
    {
        if (IsSpawned && IsServer) _rootInvasion.Value = cast;
    }

    /// <summary>본체가 매 프레임 전달한 시각에 맞춰 뿌리 파열 또는 대침식의 남은 지면 효과를 그립니다.</summary>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="cast">본체의 전용 모션에 사용할 대침식 정보입니다.</param>
    /// <returns>대침식 전용 모션이 필요할 때만 true입니다. 뿌리 파열에는 기존 땅구르기 모션을 유지합니다.</returns>
    internal bool DrawRootInvasion(double now, out BossRootInvasion cast)
    {
        cast = _rootInvasion.Value;
        if (isActiveAndEnabled && HasRootSprites && _currentRupture.Active)
        {
            // 발을 내리는 시각은 첫 칸에만 맞춥니다. 후속 칸마다 본체와 파편을 다시 재생하지 않습니다.
            double firstImpact = _currentRupture.ImpactAt(0);
            if (now >= firstImpact) LastGroundImpactAt = firstImpact;
            // 중도 접속해도 현재 보스의 모션과 무관하게 시전 시 확정한 1·2페이즈의 뿌리 시트를 유지합니다.
            var frames = _currentRupture.Enhanced ? null : phase1RuptureFrames;
            _rootVisual.DrawRupture(_currentRupture, now, frames);
            return false;
        }
        if (!isActiveAndEnabled || !cast.Active || now >= cast.EndsAt || !HasRootSprites)
        {
            _rootVisual?.Clear();
            return false;
        }

        _rootVisual.Draw(cast, now, transform.position);
        return true;
    }

    // [트렌트 소환 연출]
    /// <summary>서버가 소환 1초 전에 확정한 위치만 표시합니다. 실제 소환과 피해 판정은 기존 능력에서 처리합니다.</summary>
    /// <param name="positions">보행면 위에 확보한 최대 네 곳의 월드 좌표입니다.</param>
    /// <param name="source">실제 방출 시점과 취소 여부를 확인할 소환 능력입니다.</param>
    internal void BeginTreantEmergence(Vector3[] positions, EnemySummonAbility source)
    {
        if (!CanShowTreantEmergence(positions.Length)) return;
        _emergenceSource = source;
        var state = new TreantEmergence { StartedAt = FieldSimulationTime.Seconds(this) };
        foreach (var position in positions) state.Positions.Add(position);
        _treantEmergence.Value = state;
    }

    /// <summary>방출 전에는 땅을 짚는 마지막 자세에서 기다리고, 서버가 소환을 처리한 프레임부터 흙만 표시합니다.</summary>
    /// <param name="now">일시 정지와 배속을 반영한 필드 시각입니다. 단위는 초입니다.</param>
    private void UpdateTreantEmergence(double now)
    {
        var state = _treantEmergence.Value;
        if (state.Positions.Length == 0 || IsExposed || _stageBoss == null || !_stageBoss.isActiveAndEnabled)
        {
            CancelTreantEmergence();
            return;
        }

        if (IsServer && !state.Released)
        {
            if (_emergenceSource == null || !_emergenceSource.IsExecuting)
            {
                CancelTreantEmergence();
                return;
            }
            if (!_emergenceSource.HasPlannedSummons)
            {
                state.Released = true;
                state.StartedAt = now;
                _treantEmergence.Value = state;
            }
        }

        float elapsedSeconds = (float)System.Math.Max(0d, now - state.StartedAt);
        DrawTreantEmergence(elapsedSeconds, state.Released, state.Positions);
    }

    /// <summary>땅을 짚는 순간을 개체별로 엇갈리게 하고, 남은 시간에는 모두 마지막 자세까지 몸을 일으킵니다.</summary>
    /// <param name="elapsedSeconds">땅을 파기 시작한 뒤 흐른 필드 시간입니다. 단위는 초입니다.</param>
    /// <param name="index">서버가 예약한 위치의 순서입니다. 좌우 두 마리의 동작부터 구분합니다.</param>
    /// <returns>방출이 늦어져도 흙만 남은 프레임으로 넘어가지 않는 본체 프레임 번호입니다.</returns>
    private static int GetTreantBodyFrame(float elapsedSeconds, int index)
    {
        const int handPlantFrame = 10;
        // 흙이 갈라지는 앞부분에 35~47%를 쓰고, 팔로 몸을 밀어 올리는 뒷부분에 더 긴 시간을 둡니다.
        // 두 번째 쌍의 첫 자세가 앞 쌍과 같은 프레임으로 내림되지 않도록 간격을 조정합니다.
        float handPlantRatio = index switch { 0 => .35f, 1 => .43f, 2 => .385f, _ => .47f };
        float handPlantTime = TreantEmergenceDurationSeconds * handPlantRatio;
        if (elapsedSeconds < handPlantTime)
            return Mathf.FloorToInt(handPlantFrame * (elapsedSeconds / handPlantTime));

        float progress = (elapsedSeconds - handPlantTime) / (TreantEmergenceDurationSeconds - handPlantTime);
        return Mathf.Min(SoilFrame - 1, handPlantFrame + Mathf.FloorToInt(progress * (SoilFrame - handPlantFrame)));
    }

    /// <summary>방출 전에는 몸을 꺼내고, 방출 후에는 같은 위치에서 흙이 가라앉는 동작만 재생합니다.</summary>
    /// <param name="elapsedSeconds">예고 또는 실제 방출 이후 흐른 필드 시간입니다. 단위는 초입니다.</param>
    /// <param name="released">서버가 소환을 처리하면 참입니다. 이때부터 실제 트렌트가 본체를 표시합니다.</param>
    /// <param name="positions">생존 상한과 배치 검사를 통과한 소환 지점입니다. 순서대로 렌더러에 대응합니다.</param>
    private void DrawTreantEmergence(float elapsedSeconds, bool released, FixedList64Bytes<Vector3> positions)
    {
        int soilFrame = SoilFrame + Mathf.FloorToInt(elapsedSeconds * SoilFramesPerSecond);
        if (released && soilFrame >= EmergenceFrameCount)
        {
            CancelTreantEmergence();
            return;
        }
        if (treantEmergenceRenderers == null || treantEmergenceFrames is not { Length: EmergenceFrameCount }) return;
        _emergenceVisible = true;
        var player = released ? null : Stage1BossController.GetFollowedPlayer();
        for (int i = 0; i < treantEmergenceRenderers.Length; i++)
        {
            var layer = treantEmergenceRenderers[i];
            if (layer == null) continue;
            if (i >= positions.Length)
            {
                layer.enabled = false;
                continue;
            }

            int frame = released ? soilFrame : GetTreantBodyFrame(elapsedSeconds, i);
            var sprite = treantEmergenceFrames[frame];
            layer.enabled = sprite != null;
            if (!layer.enabled) continue;
            layer.transform.SetPositionAndRotation(positions[i], Quaternion.identity);
            if (layer.sprite != sprite)
            {
                layer.sprite = sprite;
                layer.sortingLayerName = frame < SoilFrame ? "Entities" : "Default";
                layer.sortingOrder = frame < SoilFrame ? 0 : 29999;
            }
            // 같은 프레임을 유지하는 동안에도 플레이어가 걸어 나올 수 있습니다. 흙은 지면에만 표시합니다.
            Color tint = layer.color;
            float height = frame < 3 ? 0f : frame < 10 ? 18f : frame < 15 ? 30f : 44f;
            tint.a = released || height == 0f ? 1f : Stage1BossController.GetTreantOpacity(layer.transform, player, height);
            layer.color = tint;
        }
    }

    /// <summary>포효 중단, 사망 및 네트워크 해제 시 실제 소환수는 유지하고 임시 표시와 서버 예약 정보만 제거합니다.</summary>
    internal void CancelTreantEmergence()
    {
        _emergenceSource = null;
        if (IsSpawned && IsServer && _treantEmergence.Value.Positions.Length != 0) _treantEmergence.Value = default;
        if (!_emergenceVisible) return;
        _emergenceVisible = false;
        foreach (var layer in treantEmergenceRenderers)
            if (layer != null) layer.enabled = false;
    }

    // 페이즈 진입과 공격 모션
    /// <summary>서버가 새 페이즈의 첫 소환을 시작할 때만 각성 정보를 게시합니다. 일반 포효 클립의 이벤트는 실행하지 않습니다.</summary>
    /// <param name="phase">진입할 페이즈입니다.</param>
    /// <param name="initialFacing">소환 대상으로 시선을 바꾸기 전의 네 방향 중 하나입니다.</param>
    /// <param name="startedAt">서버가 소환 능력을 시작한 필드 시각입니다. 단위는 초입니다.</param>
    internal void BeginAwakening(int phase, Vector2 initialFacing, double startedAt)
    {
        if (!IsSpawned || !IsServer) return;
        _phaseEntry.Value = new PhaseEntry
        {
            Phase = phase, InitialFacing = initialFacing, StartedAt = startedAt, IsAwakening = true
        };
    }

    /// <summary>서버가 각성을 완료하거나 보스를 비활성화할 때 이전 모션을 다시 재생하지 않도록 표시합니다.</summary>
    internal void EndAwakening()
    {
        if (!IsSpawned || !IsServer || !CurrentPhaseEntry.IsAwakening) return;
        var entry = CurrentPhaseEntry;
        entry.IsAwakening = false;
        _phaseEntry.Value = entry;
    }

    /// <summary>서버가 능력 시작 시 모션을 한 번 재생하고 같은 동작과 방향을 클라이언트에 전달합니다.</summary>
    /// <param name="skill">근접 연타 순서 또는 사용한 능력에 대응하는 모션입니다.</param>
    /// <param name="direction">내려찍기에는 균열의 실제 방향을 사용합니다. 생략하면 현재 애니메이터 방향을 사용합니다.</param>
    public void PlaySkill(BossSkill skill, Vector2 direction = default)
    {
        if (!IsSpawned || !IsServer) return;
        if (direction == Vector2.zero)
            direction = new Vector2(animator.GetFloat(MoveXHash), animator.GetFloat(MoveYHash));
        Vector2 origin = transform.position;
        double startedAt = FieldSimulationTime.Seconds(this);
        ApplySkill(skill, direction, origin);
        // 원격 보스가 필드 씬에 남아 있어도 보스방의 내벽을 기준으로 균열을 잘라야 합니다.
        Vector4 room = default;
        if (skill is BossSkill.FissureSlam or BossSkill.RangedSlam or BossSkill.RetreatSlam or BossSkill.FanSlam &&
            TryGetComponent<BossStompAbility>(out var stomp) && stomp.RoomBounds() is Bounds bounds)
            room = new Vector4(bounds.center.x, bounds.center.y, bounds.size.x, bounds.size.y);
        PlaySkillRpc(skill, direction, origin, room, startedAt);
    }

    /// <summary>호스트의 중복 재생을 건너뛰고 서버가 보낸 모션을 원격 화면에 전달합니다.</summary>
    /// <param name="skill">서버가 정한 공격 모션입니다.</param>
    /// <param name="direction">공격을 시작한 방향입니다. 지면 균열은 대각선도 그대로 유지합니다.</param>
    /// <param name="origin">서버에서 공격을 시작한 보스의 발 위치입니다.</param>
    /// <param name="room">서버 보스방의 중심과 가로·세로 길이입니다. 전용 경계가 없으면 영벡터입니다.</param>
    /// <param name="startedAt">서버에서 모션을 시작한 필드 시각입니다. 단위는 초입니다.</param>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlaySkillRpc(BossSkill skill, Vector2 direction, Vector2 origin, Vector4 room, double startedAt)
    {
        if (!IsServer) ApplyRemoteSkill(skill, direction, origin, room, startedAt);
    }

    /// <summary>탈진으로 취소된 공격은 무시하고 회복 직후의 첫 공격부터 서버와 같은 순서로 표시합니다.</summary>
    /// <param name="skill">서버가 선택한 공격 모션입니다.</param>
    /// <param name="direction">공격을 시작한 방향입니다.</param>
    /// <param name="origin">공격을 시작한 월드 좌표입니다.</param>
    /// <param name="room">균열을 제한할 보스방의 중심과 크기입니다.</param>
    /// <param name="startedAt">탈진 종료 시각과 비교할 서버의 공격 시작 시각입니다. 단위는 초입니다.</param>
    private void ApplyRemoteSkill(BossSkill skill, Vector2 direction, Vector2 origin, Vector4 room, double startedAt)
    {
        // RPC가 탈진 해제 동기화보다 먼저 도착할 수 있으므로 클라이언트의 수신 시각으로 판단하지 않습니다.
        var exhaustion = _exhaustion.Value;
        if (exhaustion.Duration > 0f && startedAt < exhaustion.EndsAt) return;
        _lastRemoteSkillStartedAt = startedAt;
        if (room.z > 0f && room.w > 0f && TryGetComponent<BossStompAbility>(out var stomp))
            stomp.SetRemoteRoomBounds(new Bounds(new Vector3(room.x, room.y), new Vector3(room.z, room.w)));
        ApplySkill(skill, direction, origin);
    }

    /// <summary>서버와 각 클라이언트가 공격 시작 방향을 적용하고 해당 모션을 한 번 재생합니다.</summary>
    /// <param name="skill">서버가 선택한 모션입니다.</param>
    /// <param name="direction">공격을 시작한 방향입니다. 지면 균열은 대각선도 그대로 유지합니다.</param>
    /// <param name="origin">서버에서 공격을 시작한 보스의 발 위치입니다.</param>
    private void ApplySkill(BossSkill skill, Vector2 direction, Vector2 origin)
    {
        // 지원하지 않는 번호를 받으면 방향을 바꾸거나 땅구르기를 재생하지 않습니다.
        bool isMelee = skill is BossSkill.Cleave or BossSkill.Slam or BossSkill.FissureSlam
            or BossSkill.RangedSlam or BossSkill.RetreatSlam or BossSkill.FanSlam;
        if (!isMelee && skill is not (BossSkill.Roar or BossSkill.Stomp)) return;

        Vector2 facing = direction == Vector2.zero ? Vector2.zero : EnemyAnimation.GetAnimationDirection(direction);
        animator.SetFloat(MoveXHash, facing.x);
        animator.SetFloat(MoveYHash, facing.y);
        if (isMelee)
        {
            // 모션과 방향을 같은 RPC로 받으므로 일반 적의 공격 RPC를 추가로 보내지 않습니다.
            if (_stageBoss != null) _stageBoss.PlayMeleeAnimation(skill, direction, origin);
            return;
        }
        animator.SetTrigger(skill == BossSkill.Roar ? RoarHash : StompHash);
    }

    /// <summary>3페이즈 전환 균열에 대침식의 확산 프레임을 제공합니다. 내려찍기의 전용 시트가 빠진 경우에도 사용합니다.</summary>
    /// <param name="progress">확산부터 소멸까지 0에서 1로 변하는 진행률입니다.</param>
    /// <returns>해당 시각의 지면 스프라이트입니다. 프레임이 없으면 null입니다.</returns>
    internal Sprite GetRootSpreadFrame(float progress) =>
        rootSpreadFrames is { Length: > 0 }
            ? rootSpreadFrames[Mathf.RoundToInt(Mathf.Clamp01(progress) * (rootSpreadFrames.Length - 1))]
            : null;

    /// <summary>본체가 직선 내려찍기를 표시할 때 지면 파열에 연결된 두 종류의 뿌리를 번갈아 제공합니다.</summary>
    /// <param name="index">보스에게 가장 가까운 뿌리부터 매긴 순서입니다. 0부터 시작합니다.</param>
    /// <param name="progress">해당 뿌리가 솟아오른 뒤 사라질 때까지의 진행률입니다.</param>
    /// <returns>재생 구간 밖이거나 시트가 없으면 null을 반환해 해당 뿌리를 숨깁니다.</returns>
    internal Sprite GetSlamRootFrame(int index, float progress)
    {
        const int frameCount = 20;
        if (progress < 0f || progress >= 1f || phase1RuptureFrames?.Length != 2 * frameCount) return null;
        return phase1RuptureFrames[(index & 1) * frameCount + (int)(progress * frameCount)];
    }

    // 지면 공격 예고와 파열
    /// <summary>현재 필드 시각부터 지정한 위치에 공격 범위를 표시한다.</summary>
    public void ShowWarning(Vector2 center, float radius, int count = 1, int seed = 0)
        => ShowStompWarning(center, radius, count, seed, FieldSimulationTime.Seconds(this), 0f);

    /// <summary>이번 파동의 배치와 아직 솟지 않은 직전 가시 위치를 함께 공유한다.</summary>
    internal void ShowStompWarning(Vector2 center, float radius, int count, int seed, double startedAt, float duration,
        Vector2 previousCenter = default, double previousImpactAt = 0d)
    {
        var warning = new GroundWarning
        {
            Layout = new Vector4(center.x, center.y, radius, seed * WarningSeedStride + count),
            StartedAt = startedAt, Duration = duration,
            PreviousCenter = previousCenter, PreviousImpactAt = previousImpactAt
        };
        if (IsSpawned && IsServer) _warning.Value = warning;
        else if (!IsSpawned && NetworkManager?.IsListening != true) DrawWarning(warning);
    }

    /// <summary>진행 중인 지면 공격 예고를 숨긴다.</summary>
    public void HideWarning()
    {
        if (IsSpawned && IsServer) _warning.Value = default;
        else if (!IsSpawned && NetworkManager?.IsListening != true) DrawWarning(default);
    }

    /// <summary>서버의 피해 판정에 사용한 가시 배치와 높이 연출을 각 화면에 전달합니다.</summary>
    /// <param name="center">예고한 배치의 기준 월드 좌표입니다.</param>
    /// <param name="radius">각 가시의 월드 반경입니다.</param>
    /// <param name="count">실제로 타격할 가시 수입니다.</param>
    /// <param name="seed">예고 때 서버가 고정한 배치 값입니다.</param>
    /// <param name="raiseSpikes">2페이즈의 두 번째 파동일 때 가시만 더 높게 표시합니다.</param>
    public void PlayGroundRupture(Vector2 center, float radius, int count = 1, int seed = 0, bool raiseSpikes = false)
    {
        if (!IsSpawned && NetworkManager?.IsListening != true)
        {
            PlayGroundRuptures(center, radius, count, seed, raiseSpikes);
            return;
        }
        if (!IsSpawned || !IsServer) return;
        PlayGroundRuptureRpc(center, radius, count, seed, raiseSpikes);
    }

    /// <summary>탈진 중이 아니면 서버가 타격 시점에 전달한 위치와 높이로 파열을 재생합니다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayGroundRuptureRpc(Vector2 center, float radius, int count, int seed, bool raiseSpikes)
    {
        if (IsExposed) return;
        PlayGroundRuptures(center, radius, count, seed, raiseSpikes);
    }

    /// <summary>예고한 배치 값을 피해 판정과 같은 방식으로 풀어 가시마다 월드 좌표와 높이 연출을 지정합니다.</summary>
    private void PlayGroundRuptures(Vector2 center, float radius, int count, int seed, bool raiseSpikes)
    {
        LastGroundImpactAt = FieldSimulationTime.Seconds(this);
        if (groundRupture == null) return;
        // 첫 파동부터 두 파동의 자리를 확보한다. 도중에 풀을 늘리면 첫 가시를 덮어쓴다.
        bool treantSpikes = seed >= GroundStrikeLayout.FirstDirectionalSeed && TryGetComponent<BossStompAbility>(out _);
        groundRupture.EnsureCapacity(treantSpikes ? 8 : count);
        for (int i = 0; i < count; i++)
        {
            Vector2 point = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, count, seed, i);
            groundRupture.Play(point, radius, raiseSpike: raiseSpikes);
        }
    }

    // 후속 가시 예고
    /// <summary>다음 타격까지 유지할 후속 가시 예고를 추가한다.</summary>
    internal void AddFollowUpWarning(Vector2 center, float radius)
    {
        var warning = new Vector3(center.x, center.y, radius);
        if (IsSpawned && IsServer) _followUpWarnings.Add(warning);
        else if (!IsSpawned && NetworkManager?.IsListening != true)
        {
            (_offlineWarnings ??= new(3)).Add(warning);
            DrawFollowUpWarnings();
        }
    }

    /// <summary>타격을 마친 위치의 후속 예고를 제거한다.</summary>
    internal void RemoveFollowUpWarning()
    {
        if (IsSpawned && IsServer && _followUpWarnings.Count > 0) _followUpWarnings.RemoveAt(0);
        else if (!IsSpawned && _offlineWarnings is { Count: > 0 })
        {
            _offlineWarnings.RemoveAt(0);
            DrawFollowUpWarnings();
        }
    }

    /// <summary>남아 있는 후속 가시 예고를 모두 지운다.</summary>
    internal void ClearFollowUpWarnings()
    {
        if (IsSpawned && IsServer && _followUpWarnings.Count > 0) _followUpWarnings.Clear();
        if (_offlineWarnings is { Count: > 0 })
        {
            _offlineWarnings.Clear();
            DrawFollowUpWarnings();
        }
    }

    /// <summary>후속 가시 목록이 바뀌면 화면의 예고 원을 갱신한다.</summary>
    private void OnFollowUpChanged(NetworkListEvent<Vector3> change) => DrawFollowUpWarnings();

    /// <summary>남은 후속 가시마다 원을 표시하고 사용하지 않는 원은 숨긴다.</summary>
    private void DrawFollowUpWarnings()
    {
        if (warningCircle == null) return;
        int count = IsSpawned ? _followUpWarnings.Count : _offlineWarnings?.Count ?? 0;
        for (int i = 0; i < _followUpCircles.Length; i++)
        {
            if (i >= count)
            {
                if (_followUpCircles[i] != null) _followUpCircles[i].enabled = false;
                continue;
            }
            if (_followUpCircles[i] == null)
                _followUpCircles[i] = Instantiate(warningCircle, warningCircle.transform.parent);
            Vector3 warning = IsSpawned ? _followUpWarnings[i] : _offlineWarnings[i];
            DrawCircle(_followUpCircles[i], warning, warning.z);
            _followUpCircles[i].enabled = true;
        }
    }

    /// <summary>서버가 갱신한 지면 예고를 화면에 반영한다.</summary>
    private void OnWarningChanged(GroundWarning previous, GroundWarning current) => DrawWarning(current);

    // 돌진 경로와 모션
    /// <summary>돌진의 현재 단계와 경로, 지속 시간을 공유한다.</summary>
    internal void SetChargeMotion(BossChargeAbility.ChargeState state, Vector2 origin, Vector2 travel, float duration)
    {
        if (!IsSpawned || !IsServer) return;
        _chargeMotion.Value = new ChargeMotion
        {
            State = state, Origin = origin, Travel = travel, Duration = duration,
            StartedAt = FieldSimulationTime.Seconds(this)
        };
    }

    /// <summary>돌진을 마치면 경로와 모션 상태를 초기화한다.</summary>
    internal void ClearChargeMotion()
    {
        if (IsSpawned && IsServer) _chargeMotion.Value = default;
    }

    /// <summary>돌진 단계가 바뀌면 경로 예고를 갱신한다.</summary>
    private void OnChargeMotionChanged(ChargeMotion previous, ChargeMotion current) => DrawChargeWarning(current);

    /// <summary>서버가 예고한 방향과 준비 시간을 전달하고, 실제 이동이 시작되면 전체 경로 표시를 지웁니다.</summary>
    /// <param name="motion">현재 동기화된 돌진 단계, 시작 위치, 변위와 필드 시각입니다.</param>
    private void DrawChargeWarning(ChargeMotion motion)
    {
        if (chargeWarning == null) return;
        if (_attackWarning != null)
        {
            if (motion.State == BossChargeAbility.ChargeState.Windup) _attackWarning.ShowCharge(motion);
            else _attackWarning.HideCharge();
            return;
        }
        chargeWarning.enabled = motion.State == BossChargeAbility.ChargeState.Windup;
        if (!chargeWarning.enabled) return;
        Vector2 end = motion.Origin + motion.Travel;
        chargeWarning.SetPosition(0, new Vector3(motion.Origin.x, motion.Origin.y, warningZ));
        chargeWarning.SetPosition(1, new Vector3(end.x, end.y, warningZ));
    }

    // 지면 예고 표시
    /// <summary>예고가 시작될 때 경계와 첫 프레임을 배치한다.</summary>
    private void DrawWarning(GroundWarning warning)
    {
        Vector4 state = warning.Layout;
        int layout = Mathf.RoundToInt(state.w);
        int seed = layout / WarningSeedStride;
        int count = layout % WarningSeedStride;
        Vector2 center = new(state.x, state.y);
        Vector2 firstStrike = GroundStrikeLayout.GetGroundStrikeCenter(center, state.z, count, seed, 0);
        state.x = firstStrike.x;
        state.y = firstStrike.y;
        _visibleWarning = state;
        if (state.z > 0f) _warningStartedAt = warning.StartedAt;
        bool showingFissures = _attackWarning?.ShowGround(center, state.z, count, seed, warning) == true;
        if (warningCircle == null) return;
        // 트렌트의 균열 시트가 범위까지 표시한다. 다른 보스와 예고 시트가 없는 경우 기존 원을 쓴다.
        warningCircle.enabled = state.z > 0f && !showingFissures;
        // 가시 수가 0인 도약은 착지 원만 표시한다.
        bool useSprite = count > 0 && warningSprite != null && warningSpriteFrames is { Length: > 0 };
        if (warningSprite != null)
        {
            warningSprite.enabled = warningCircle.enabled && useSprite;
            if (warningSprite.enabled)
            {
                warningSprite.sprite = warningSpriteFrames[0];
            }
        }
        if (warningFill != null)
        {
            warningFill.enabled = warningCircle.enabled && !useSprite;
            if (warningCircle.enabled) UpdateFillTransform(warningFill, state);
        }
        for (int i = 0; i < _additionalWarnings.Length; i++)
        {
            ref var extra = ref _additionalWarnings[i];
            if (!warningCircle.enabled || i + 1 >= count)
            {
                if (extra.Outline != null) extra.Outline.enabled = false;
                if (extra.Fill != null) extra.Fill.enabled = false;
                continue;
            }

            if (extra.Outline == null)
            {
                extra.Outline = Instantiate(warningCircle, warningCircle.transform.parent);
                extra.Fill = extra.Outline.GetComponentInChildren<MeshRenderer>(true);
            }
            Vector2 point = GroundStrikeLayout.GetGroundStrikeCenter(center, state.z, count, seed, i + 1);
            DrawCircle(extra.Outline, point, state.z);
            extra.Outline.enabled = true;
            if (extra.Fill == null) continue;
            extra.Fill.enabled = !useSprite;
            extra.Fill.SetPropertyBlock(_fillProperties);
            extra.Disk = new Vector3(point.x, point.y, state.z);
            UpdateFillTransform(extra.Fill, extra.Disk);
        }
        if (warningCircle.enabled)
            DrawCircle(warningCircle, firstStrike, state.z);
    }

    /// <summary>예고 원과 충격파에서 공통으로 사용할 원둘레 방향을 미리 구한다.</summary>
    private static Vector2[] BuildCircleDirections()
    {
        var directions = new Vector2[CirclePoints];
        for (int i = 0; i < CirclePoints; i++)
        {
            float angle = i * Mathf.PI * 2f / CirclePoints;
            directions[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return directions;
    }

    /// <summary>원의 중심과 반경에 맞춰 외곽선의 각 점을 배치한다.</summary>
    private void DrawCircle(LineRenderer circle, Vector2 center, float radius)
    {
        for (int i = 0; i < CirclePoints; i++)
        {
            Vector2 point = center + CircleDirections[i] * radius;
            _circlePositions[i] = new Vector3(point.x, point.y, warningZ);
        }
        circle.SetPositions(_circlePositions);
    }

    // 착지와 충격파
    /// <summary>현재 충격파 반경에 맞춰 고리를 그리고 반경이 없으면 숨긴다.</summary>
    internal void DrawShockwave(Vector2 center, float radius)
    {
        if (radius <= 0f)
        {
            if (_shockwave != null) _shockwave.enabled = false;
            return;
        }
        if (_shockwave == null)
        {
            _shockwave = Instantiate(landingWavePrefab, transform, false);
            _shockwave.name = "Landing Wave";
            _shockwave.sortingOrder = warningCircle.sortingOrder;
        }
        _shockwave.enabled = true;
        if (_stageBoss != null)
        {
            float fade = Mathf.SmoothStep(1f, 0f, (radius - 3.5f) / 2.5f);
            _shockwave.startColor = _shockwave.endColor = new Color(.64f, .17f, .09f, .86f * fade);
            _shockwave.widthMultiplier = .06f + .2f * fade;
        }
        DrawCircle(_shockwave, center, radius);
    }

    /// <summary>킹의 착지 위치와 반경, 충격파 여부를 각 화면에 전달한다.</summary>
    internal void PlayLanding(Vector2 center, float radius, bool shockwave)
    {
        if (IsSpawned && IsServer) PlayLandingRpc(center, radius, shockwave);
        else if (!IsSpawned) GetComponent<SlimeMidbossVisual>().SplashOnLanding(center, radius, shockwave);
    }

    /// <summary>서버가 전달한 착지 위치에서 점액 파편을 튀긴다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayLandingRpc(Vector2 center, float radius, bool shockwave) =>
        GetComponent<SlimeMidbossVisual>().SplashOnLanding(center, radius, shockwave);

    /// <summary>반경 1의 공유 원판을 피해 반경으로 확대하고 부모 프리팹 스케일을 상쇄한다.</summary>
    private void UpdateFillTransform(MeshRenderer renderer, Vector3 state)
    {
        Transform fill = renderer.transform;
        fill.SetPositionAndRotation(new Vector3(state.x, state.y, warningZ), Quaternion.identity);
        Vector3 parentScale = fill.parent != null ? fill.parent.lossyScale : Vector3.one;
        fill.localScale = new Vector3(
            state.z / Mathf.Max(0.0001f, Mathf.Abs(parentScale.x)),
            state.z / Mathf.Max(0.0001f, Mathf.Abs(parentScale.y)),
            1f / Mathf.Max(0.0001f, Mathf.Abs(parentScale.z)));
    }
}
