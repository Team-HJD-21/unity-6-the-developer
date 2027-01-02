using System.Collections.Generic;
using NavMeshPlus.Components;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// 서버가 뿌리 파열을 시작할 때 발 위치와 방향, 페이즈별 갈래 형태를 고정해 각 화면에 전달합니다.
/// 서버의 피해 판정과 클라이언트의 균열 표시가 같은 칸과 필드 시각을 사용합니다.
/// </summary>
internal struct BossRootRupture : INetworkSerializeByMemcpy
{
    public const int Count = 7;
    // 2페이즈는 정중앙 칸이 솟은 뒤 0.25초를 기다렸다가 좌우로 두 칸씩 뻗습니다.
    private const int JunctionIndex = Count / 2;
    private const double BranchDelay = .25d;
    // 3페이즈는 보스 발밑에서 시작해 더 좁은 각도로 다섯 칸씩 뻗습니다.
    private const float SideAngle = 25f * Mathf.Deg2Rad;
    private const double SideDelay = .3d;
    public const float Width = 4f;
    public const float Range = Count * Width;
    public const float Windup = .65f;
    public const float Speed = 26f;
    public const float Recovery = .45f;

    public Vector2 Origin;
    public Vector2 Direction;
    public double StartedAt;
    public bool Active;
    public bool Enhanced;
    public bool Branching;

    /// <summary>시전할 때 선택한 형태에 따라 한쪽 갈래에서 예고하고 타격할 칸 수를 구합니다.</summary>
    // 서버가 시전 시 내벽에 맞게 자른 각 줄의 길이입니다. 원격 화면도 같은 마지막 칸에서 끝납니다.
    public byte CenterCount, LeftCount, RightCount;
    public int SideCount => Mathf.Max(LeftCount, RightCount);

    /// <summary>가운데 줄은 0, 진행 방향의 왼쪽은 1, 오른쪽은 -1로 조회합니다.</summary>
    public int CountFor(int side) => side == 0 ? CenterCount : side > 0 ? LeftCount : RightCount;

    /// <summary>회전된 타격 칸 전체가 내벽 안에 있는 구간까지만 예고와 피해 판정에 사용합니다.</summary>
    /// <param name="room">월드 좌표 기준 내벽입니다. 전용 바닥이 없는 씬에서는 기본 길이를 유지합니다.</param>
    public void LimitToRoom(Bounds? room)
    {
        CenterCount = LengthInside(0, Count, room);
        int sideLength = Branching ? (CenterCount > JunctionIndex ? 2 : 0) : Enhanced ? 5 : 0;
        LeftCount = LengthInside(1, sideLength, room);
        RightCount = LengthInside(-1, sideLength, room);
    }

    private byte LengthInside(int side, int limit, Bounds? room)
    {
        if (!room.HasValue) return (byte)limit;
        Vector2 direction = DirectionFor(side);
        float extent = Width * .5f * (Mathf.Abs(direction.x) + Mathf.Abs(direction.y));
        Vector2 available = (Vector2)room.Value.extents - Vector2.one * extent;
        for (byte index = 0; index < limit; index++)
        {
            Vector2 offset = Center(index, direction, side != 0) - (Vector2)room.Value.center;
            if (Mathf.Abs(offset.x) > available.x || Mathf.Abs(offset.y) > available.y) return index;
        }
        return (byte)limit;
    }

    /// <summary>좌우 갈래를 중앙에서 같은 각도로 벌려 피해 판정과 예고에 사용할 진행 방향을 구합니다.</summary>
    /// <param name="side">중앙은 0, 진행 방향을 기준으로 왼쪽은 1, 오른쪽은 -1입니다.</param>
    /// <returns>처음 조준한 방향을 기준으로 회전한 월드 단위 벡터입니다.</returns>
    public Vector2 DirectionFor(int side)
    {
        if (side == 0) return Direction;
        Vector2 lateral = Vector2.Perpendicular(Direction) * side;
        return Branching ? (Direction + lateral).normalized :
            Direction * Mathf.Cos(SideAngle) + lateral * Mathf.Sin(SideAngle);
    }

    /// <summary>각 갈래의 시작 위치와 진행 방향을 반영해 정사각형의 중심을 구합니다.</summary>
    /// <param name="index">해당 갈래에서 처음 솟는 칸부터 0으로 세는 순서입니다.</param>
    /// <param name="direction">현재 갈래가 진행하는 월드 단위 벡터입니다.</param>
    /// <param name="lateral">좌우 갈래인 경우에만 2페이즈 분기점을 적용합니다.</param>
    /// <returns>시전 이후 보스나 플레이어가 이동해도 바뀌지 않는 월드 좌표입니다.</returns>
    public Vector2 Center(int index, Vector2 direction, bool lateral)
    {
        if (!Branching || !lateral) return Origin + direction * ((index + .5f) * Width);

        // 첫 칸은 분기점에서 전방과 옆으로 각각 한 칸 떨어져 중앙 경로에 닿습니다.
        // 다음 칸은 45도 방향으로 한 변만큼만 이동해 앞선 칸과 빈틈없이 잇습니다.
        Vector2 junction = Origin + Direction * ((JunctionIndex + .5f) * Width);
        return junction + direction * ((Mathf.Sqrt(2f) + index) * Width);
    }

    /// <summary>첫 예고가 끝나면 한 칸을 지나는 시간마다 다음 뿌리를 솟게 합니다.</summary>
    /// <param name="index">첫 타격을 0으로 세는 순서입니다.</param>
    /// <param name="lateral">양쪽 갈래이면 중앙보다 늦게 타격합니다. 예고는 세 갈래가 동시에 시작합니다.</param>
    /// <returns>해당 칸에 피해를 적용할 필드 시각입니다. 단위는 초입니다.</returns>
    public double ImpactAt(int index, bool lateral = false)
    {
        double time = StartedAt + Windup + index * Width / Speed;
        if (!lateral) return time;
        return time + (Branching ? JunctionIndex * Width / Speed + BranchDelay : SideDelay);
    }

    /// <summary>마지막으로 솟은 뿌리의 잔상까지 사라지는 필드 시각입니다.</summary>
    public double EndsAt => (SideCount > 0 ? System.Math.Max(ImpactAt(CenterCount - 1), ImpactAt(SideCount - 1, true))
        : ImpactAt(CenterCount - 1)) + Recovery;
}

/// <summary>
/// 서버가 땅을 구를 때 선택한 패턴에 맞춰 가시, 뿌리 파열 또는 대침식을 예고합니다.
/// 필드 시각이 각 타격에 도달하면 예고한 범위의 대상을 검사해 피해를 전달합니다.
/// </summary>
public sealed class BossStompAbility : EnemyAbility
{
    // Inspector 설정과 제작 참조
    [Header("참조")]
    [SerializeField] private EnemyTargeting enemyTargeting;
    [SerializeField] private BossSkillNetworkView skillView;

    [Header("범위 공격")]
    [SerializeField, Min(1)] private int damage = 20;
    [SerializeField, Min(0.1f)] private float radius = 3f;
    [SerializeField, Min(0.1f)] private float warningDuration = .5f;
    [SerializeField] private LayerMask damageLayers;
    [SerializeField, Min(1f)] private float playerSearchRadius = 15f;

    [Header("3페이즈 추적 가시")]
    [SerializeField, Min(1)] private int trackingWaveCount = 6;
    [SerializeField, Min(.01f)] private double trackingInterval = .35d;
    [SerializeField, Min(.01f)] private float trackingWarningDuration = .45f;
    [Tooltip("마지막 단일 가시가 솟은 뒤 같은 대상의 위치를 다시 읽기까지 기다리는 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(0f)] private float trackingFinisherDelay = .9f;
    [Tooltip("마지막 T자 가시의 네 지점을 고정하고 타격하기까지의 시간입니다. 단위는 초입니다.")]
    [SerializeField, Min(.1f)] private float trackingFinisherWarning = .8f;

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _hits = new(32);
    private readonly HashSet<TargetableComponent> _damaged = new();
    private ContactFilter2D _filter;
    // 2페이즈의 후속 예고를 정할 때만 같은 씬의 지형 충돌을 검사합니다. 판정 때는 좌표를 다시 고르지 않습니다.
    private ContactFilter2D _terrainFilter;
    private readonly List<RaycastHit2D> _terrainHits = new(4);
    // 보스방 내벽은 전투 중 움직이지 않으므로 같은 씬에서는 한 번만 읽습니다.
    private Scene _boundsScene;
    private Bounds? _roomBounds;
    private Vector2 _warningCenter;
    private int _strikeCount, _layout;
    // 컨트롤러가 패턴을 고를 때 설정하는 전방 가시의 최대 예측 거리입니다. 0이면 기존 간격을 사용합니다.
    internal float MaxSpikeLead { get; set; }
    // 서버가 플레이어를 예고할 때 확정해 타격 시까지 유지합니다. 다음 예고와 시전 취소 때 해제합니다.
    private bool _isPhaseTwoFollowup;
    private GroundAttackPrediction _prediction;
    private double _nextObservation;
    internal bool UseBarrage { get; set; }
    internal bool TrackPlayer { get; set; }
    // 단일 가시는 앞뒤 예고가 겹칩니다. 마지막 단일 타격과 T자 예고 사이에는 큐가 비어도 추적 대상을 유지합니다.
    private readonly Queue<(Vector2 center, double impactAt, int count, int layout)> _trackingStrikes = new(2);
    private TargetableComponent _trackingTarget;
    private double _nextTrackingWarning;
    internal bool FinishWithRootInvasion { get; set; }
    // 다음 시전의 선택과 이미 공개된 파열을 분리해 도중에 타깃이 바뀌어도 경로를 유지합니다.
    internal bool UseRootRupture { get; set; }
    internal bool UseEnhancedRupture { get; set; }
    internal bool UseBranchingRupture { get; set; }
    private BossRootRupture _rupture;
    // 중앙과 양옆의 타격 시각이 달라 각자 다음 칸을 기록합니다. 양옆은 같은 시각에 함께 솟습니다.
    private int _nextRuptureIndex, _nextSideIndex;
    private BossRootInvasion _invasion;
    private int _nextRootWave;
    private double _damageAt;
    // 컨트롤러가 시전 전에 지정하는 일반 가시의 후속 예고 시간입니다. 단위는 초입니다.
    private float _followupWarningDuration = .4f;
    private int _waveCount = 1;
    private int _remainingWaves;
    private bool _isExecuting;
    private bool _warningActive;
    private bool _animationFinished;

    /// <summary>가시 판정이나 공격 모션이 남아 있는지 반환한다.</summary>
    public override bool IsExecuting => _isExecuting;

    /// <summary>가시의 피해 대상과 예고에 사용할 참조를 준비한다.</summary>
    protected override void Awake()
    {
        // Unity 생명주기
        base.Awake();
        if (enemyTargeting == null) enemyTargeting = GetComponent<EnemyTargeting>();
        if (skillView == null) skillView = GetComponent<BossSkillNetworkView>();
        _filter = EnemyAreaTargetRules.CreateGroundAttackFilter(damageLayers);
        _terrainFilter = new ContactFilter2D { useTriggers = false };
        _terrainFilter.SetLayerMask(LayerMask.GetMask("Default", "Water", "Forest", "WorldGeometry", "TurretBase", "CU"));
    }

    /// <summary>필드 시각에 맞춰 추적 예고와 가시 타격, 대침식을 순서대로 처리한다.</summary>
    private void Update()
    {
        if (!CanAdvanceAbility)
            return;

        double now = FieldSimulationTime.Seconds(this);
        if (_rupture.Active)
        {
            AdvanceRupture(now);
            return;
        }
        if (_invasion.Active)
        {
            AdvanceRootInvasion(now);
            return;
        }
        if (now >= _nextObservation && enemyTargeting != null)
        {
            _nextObservation = now + GroundAttackPrediction.SampleInterval;
            // 일반 가시는 전투 대상의 이동을 관측하고, 추격이 시작되면 고정된 플레이어만 관측합니다.
            var target = _trackingTarget is not null ? _trackingTarget :
                enemyTargeting.TargetComponent != null ? FindWarningTarget() : null;
            _prediction.Observe(target, now);
        }
        if (!_isExecuting) return;
        // 타격 예약이 없는 마무리 준비 시간에도 대상 소실과 다음 예고 시각을 계속 검사합니다.
        if (_trackingTarget is not null || _trackingStrikes.Count > 0)
        {
            AdvanceTracking(now);
            if (_trackingTarget is not null || _trackingStrikes.Count > 0 || !_isExecuting) return;
        }
        if (_warningActive && now >= _damageAt)
        {
            // 재진입이나 중복 이벤트가 이전 타격을 다시 실행하지 않게 먼저 소비한다.
            _warningActive = false;
            _remainingWaves--;
            ResolveStrikes();
            if (!_isExecuting || !isActiveAndEnabled)
                return;

            if (_remainingWaves > 0 && CheckCondition()) BeginWarning();
            else if (_remainingWaves == 0 && FinishWithRootInvasion && skillView.HasRootSprites && CheckCondition())
            {
                BeginRootInvasion(now);
                return;
            }
            else _remainingWaves = 0;
        }

        // 공격 애니메이션과 마지막 가시 판정 중 늦게 끝나는 쪽까지 다음 행동을 보류한다.
        if (!_warningActive && _remainingWaves == 0 && _animationFinished)
            _isExecuting = false;
    }

    /// <summary>비활성화할 때 남아 있는 땅 구르기를 취소한다.</summary>
    private void OnDisable() => CancelStomp();

    /// <summary>비활성화와 탈진 시 예약한 타격과 예고를 지우고 다음 시전의 파열 설정과 공격 잠금을 해제합니다.</summary>
    internal void CancelStomp()
    {
        if (_invasion.Active) ClearRootInvasion();
        if (_rupture.Active) ClearRupture();
        UseRootRupture = false;
        UseEnhancedRupture = false;
        UseBranchingRupture = false;
        _isExecuting = false;
        _warningActive = false;
        _strikeCount = 0;
        _isPhaseTwoFollowup = false;
        _trackingStrikes.Clear();
        _trackingTarget = null;
        _prediction = default;
        _nextObservation = 0;
        _remainingWaves = 0;
        if (skillView != null) skillView.HideWarning();
    }

    // 외부 호출과 상태 변경
    /// <summary>실행 전에 이번 공격의 예고 횟수를 지정한다.</summary>
    public void SetWaveCount(int count)
    {
        if (!_isExecuting) _waveCount = Mathf.Max(1, count);
    }

    /// <summary>서버가 일반 공격을 고를 때 가시 예고와 같은 이동 표본으로 플레이어의 속도를 구합니다.</summary>
    /// <param name="player">현재 전투 대상으로 지정된 플레이어입니다.</param>
    /// <returns>필드 시간 1초당 이동 벡터입니다. 유효한 표본이 없거나 대시 중이면 영벡터입니다.</returns>
    internal Vector2 GetTargetVelocity(TargetableComponent player) =>
        _prediction.Velocity(player, FieldSimulationTime.Seconds(this));

    /// <summary>보스가 패턴을 선택할 때 파동별 예고 시간을 설정합니다. 시전 중인 공격의 타격 시각은 바꾸지 않습니다.</summary>
    /// <param name="duration">첫 파동과 시설 공격, T자 연속 가시에 적용하는 예고 시간입니다. 단위는 초입니다.</param>
    /// <param name="followupDuration">플레이어의 진행 경로를 막는 두 번째 파동의 최대 예고 시간입니다. 단위는 초입니다.</param>
    public void SetWarningDuration(float duration, float followupDuration = .4f)
    {
        if (_isExecuting) return;
        warningDuration = Mathf.Max(.1f, duration);
        _followupWarningDuration = Mathf.Max(.1f, followupDuration);
    }

    /// <summary>예고를 표시할 수 있고 공격 대상과 피해 레이어가 유효한지 확인한다.</summary>
    public override bool CheckCondition() =>
        skillView != null && skillView.IsSpawned && skillView.IsConfigured &&
        enemyTargeting != null && enemyTargeting.TargetComponent != null &&
        enemyTargeting.TargetComponent.CanBeTargeted && damageLayers.value != 0;

    /// <summary>원거리에도 예고를 놓으므로 일반 공격의 거리 결과는 사용하지 않는다.</summary>
    public override bool CheckCondition(bool isInTargetRange) => CheckCondition();

    /// <summary>Stomp 클립 종료 직전의 Animation Event에서 호출한다.</summary>
    public void OnStompAnimationFinished()
    {
        if (isActiveAndEnabled && HasAbilityAuthority && _isExecuting)
            _animationFinished = true;
    }

    /// <summary>컨트롤러가 고른 뿌리 파열 경로 또는 일반 가시의 첫 파동을 공개합니다.</summary>
    /// <returns>시전할 수 없는 대상이나 연출이면 공격을 시작하지 않고 false를 반환합니다.</returns>
    protected override bool Activate()
    {
        if (!CheckCondition()) return false;
        if (UseRootRupture) return BeginRupture();

        _isExecuting = true;
        _animationFinished = false;
        _remainingWaves = _waveCount;
        BeginWarning();
        return true;
    }

    /// <summary>현재 플레이어를 향하는 경로를 한 번 정하고 시각과 함께 각 화면에 알립니다.</summary>
    /// <returns>시트나 유효한 방향이 없으면 예고 없는 타격을 막기 위해 false를 반환합니다.</returns>
    private bool BeginRupture()
    {
        var player = enemyTargeting.TargetComponent;
        if (!skillView.HasRootSprites || player == null || !player.CanBeTargeted ||
            player.TargetType != TargetType.Player || !IsEligibleFieldTarget(player)) return false;

        Vector2 offset = player.transform.position - transform.position;
        if (offset.sqrMagnitude < .0001f) return false;
        _rupture = new BossRootRupture
        {
            Active = true, Enhanced = UseEnhancedRupture, Branching = UseBranchingRupture && !UseEnhancedRupture,
            Origin = transform.position, Direction = offset.normalized,
            StartedAt = FieldSimulationTime.Seconds(this)
        };
        _rupture.LimitToRoom(RoomBounds());
        if (_rupture.CenterCount == 0)
        {
            _rupture = default;
            return false;
        }
        _isExecuting = true;
        _animationFinished = false;
        _damaged.Clear();
        _nextRuptureIndex = 0;
        _nextSideIndex = 0;
        skillView.SyncRootRupture(_rupture);
        return true;
    }

    /// <summary>서버가 지난 타격을 순서대로 소비하고 마지막 뿌리의 잔상과 모션이 끝나면 이동을 풀어 줍니다.</summary>
    /// <param name="now">일시 정지와 배속이 반영된 현재 필드 시각입니다. 단위는 초입니다.</param>
    private void AdvanceRupture(double now)
    {
        // 한 프레임에 여러 칸을 지나쳐도 먼저 예고한 타격 시각부터 처리합니다.
        while (_rupture.Active && (_nextRuptureIndex < _rupture.CenterCount ||
               _nextSideIndex < _rupture.SideCount) && CanAdvanceAbility)
        {
            double centerAt = _nextRuptureIndex < _rupture.CenterCount
                ? _rupture.ImpactAt(_nextRuptureIndex) : double.PositiveInfinity;
            double sideAt = _nextSideIndex < _rupture.SideCount
                ? _rupture.ImpactAt(_nextSideIndex, true) : double.PositiveInfinity;
            if (now < centerAt && now < sideAt) return;
            if (centerAt <= sideAt)
            {
                StrikeRuptureCell(_nextRuptureIndex++, 0);
                continue;
            }

            int index = _nextSideIndex++;
            if (index < _rupture.LeftCount) StrikeRuptureCell(index, 1);
            // 첫 갈래의 피해 처리 중 탈진이나 사망으로 시전이 취소될 수 있습니다.
            if (!_rupture.Active || !CanAdvanceAbility) return;
            if (index < _rupture.RightCount) StrikeRuptureCell(index, -1);
        }

        if (!_rupture.Active || !_animationFinished || now < _rupture.EndsAt ||
            _nextRuptureIndex < _rupture.CenterCount || _nextSideIndex < _rupture.SideCount) return;
        ClearRupture();
        _isExecuting = false;
    }

    /// <summary>타격 순간 해당 칸에 발을 둔 플레이어를 검사합니다. 모든 갈래가 한 시전의 피격 목록을 공유합니다.</summary>
    /// <param name="index">현재 뿌리가 솟는 칸의 순서입니다.</param>
    /// <param name="side">중앙은 0, 왼쪽은 1, 오른쪽은 -1입니다.</param>
    private void StrikeRuptureCell(int index, int side)
    {
        Vector2 direction = _rupture.DirectionFor(side);
        Vector2 center = _rupture.Center(index, direction, side != 0);
        Vector2 size = Vector2.one * BossRootRupture.Width;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        _hits.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapBox(center, size, angle, EnemyAreaTargetRules.PlayerFeetFilter, _hits);
        var attacker = GetComponentInParent<EnemyHealth>();
        foreach (var hit in _hits)
        {
            if (!_rupture.Active || !CanAdvanceAbility || attacker == null || attacker.IsDead) return;
            if (!TryGetFieldPlayer(hit, out var player) ||
                !EnemyAreaTargetRules.IsInsideGroundBox(player.transform.position, center, direction, size) ||
                !_damaged.Add(player)) continue;
            player.TryApplyDamage(damage, attacker);
        }
    }

    /// <summary>정상 종료와 취소 모두 남은 판정과 각 화면의 경로 표시를 함께 지웁니다.</summary>
    private void ClearRupture()
    {
        _rupture = default;
        _damaged.Clear();
        if (skillView != null) skillView.SyncRootRupture(default);
    }

    /// <summary>마지막 가시가 가라앉으면 서버가 보스룸의 전투 범위와 첫 예고 시각을 확정해 각 화면에 전달합니다.</summary>
    /// <param name="now">두 번째 T자 가시를 판정한 필드 시각입니다. 단위는 초입니다.</param>
    private void BeginRootInvasion(double now)
    {
        _invasion = BossRootInvasion.Create(gameObject.scene, _warningCenter, now);
        _nextRootWave = 0;
        skillView.SyncRootInvasion(_invasion);
    }

    /// <summary>타격 시각을 지난 대침식 파동을 순서대로 처리합니다.</summary>
    private void AdvanceRootInvasion(double now)
    {
        while (_invasion.Active && _nextRootWave < BossRootInvasion.WaveCount &&
               now >= _invasion.ImpactAt(_nextRootWave) && CanAdvanceAbility)
            ResolveRootWave(_nextRootWave++);

        if (!_invasion.Active || now < _invasion.EndsAt) return;

        // 정상 종료에만 시작 시각을 남겨 각 화면이 같은 시각에 허리를 숙이도록 합니다. 취소 시에는 시전 정보까지 지웁니다.
        _invasion.Active = false;
        skillView.SyncRootInvasion(_invasion);
        _invasion = default;
        _isExecuting = false;
    }

    /// <summary>이번 파동에서 뿌리가 솟는 칸에 발을 둔 플레이어에게 피해를 준다.</summary>
    private void ResolveRootWave(int wave)
    {
        _hits.Clear();
        _damaged.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapBox(_invasion.Center,
            _invasion.Size, 0f, EnemyAreaTargetRules.PlayerDetectionFilter, _hits);
        var attacker = GetComponentInParent<EnemyHealth>();
        foreach (var hit in _hits)
        {
            if (!_invasion.Active || !CanAdvanceAbility || attacker == null || attacker.IsDead) return;
            // 경계에 걸친 상체나 복수 콜라이더 대신 플레이어의 발 피벗으로 한 칸만 판정한다.
            if (TryGetFieldPlayer(hit, out var player) && _damaged.Add(player) &&
                _invasion.Hits(wave, player.transform.position))
                player.TryApplyDamage(damage, attacker);
        }
    }

    /// <summary>대침식을 취소할 때 소진 연출이 시작되지 않도록 진행 상태와 화면의 예고를 함께 지웁니다.</summary>
    private void ClearRootInvasion()
    {
        _invasion = default;
        if (skillView != null) skillView.SyncRootInvasion(default);
    }

    /// <summary>각 파동의 예고를 시작할 때 대상의 위치와 속도를 읽고, 표시와 피해 판정에 쓸 중심과 타격 시각을 고정합니다.</summary>
    private void BeginWarning()
    {
        _isPhaseTwoFollowup = false;
        var target = FindWarningTarget();
        double now = FieldSimulationTime.Seconds(this);
        if (TrackPlayer && target.TargetType == TargetType.Player)
        {
            _trackingTarget = target;
            _remainingWaves = trackingWaveCount;
            _nextTrackingWarning = now;
            AdvanceTracking(now);
            return;
        }
        Vector2 position = target.transform.position;
        Vector2 velocity = _prediction.Velocity(target, now);
        _warningCenter = position;
        _strikeCount = 1;
        _layout = 0;
        float duration = warningDuration;
        if (target.TargetType == TargetType.Player)
        {
            _isPhaseTwoFollowup = !UseBarrage && MaxSpikeLead > 0f && _remainingWaves < _waveCount;
            _layout = GetSpikeLayout(position, velocity);
            if (UseBarrage)
            {
                // 발밑을 찌르고 전방 세 곳을 가로막는다. 다음 파동은 회피 후 위치에서 다시 조준한다.
                _strikeCount = 4;
            }
            else if (_remainingWaves == _waveCount)
            {
                // 발밑을 벗어날 수 있을 때만 전방 가시를 추가합니다. 예고가 뜬 뒤 방향을 바꾸면
                // 회피할 수 있도록 서버가 여기서 한 번만 계산하고 타격 시에는 같은 배치를 사용합니다.
                float travel = velocity.magnitude * duration;
                if (travel > radius)
                {
                    _strikeCount = 2;
                    if (MaxSpikeLead > 0f)
                        _layout = GroundStrikeLayout.WithForwardSpikeDistance(_layout, radius, Mathf.Min(travel, MaxSpikeLead));
                }
            }
            else
            {
                // 2페이즈에서만 가로 간격과 전방 예측 거리를 분리합니다. 3페이즈의 두 번째 파동은 기존 간격을 유지합니다.
                duration = Mathf.Min(duration, _followupWarningDuration);
                _strikeCount = 3;
                if (_isPhaseTwoFollowup)
                    _warningCenter = PredictFollowup(position, Mathf.Min(velocity.magnitude * duration, MaxSpikeLead));
                else
                    _warningCenter += Vector2.ClampMagnitude(velocity * duration, GroundStrikeLayout.TreantSpikeSpacing(radius));
            }
        }
        if (target.TargetType == TargetType.Player)
            LimitSpikesToGround(position, ref _warningCenter, ref _strikeCount, ref _layout);
        _damageAt = now + duration;
        _warningActive = true;
        skillView.ShowStompWarning(_warningCenter, radius, _strikeCount, _layout, now, duration);
    }

    /// <summary>
    /// 서버가 2페이즈의 두 번째 파동을 예고할 때 이동 경로 앞을 가로막습니다. 예고를 보고 멈추면 피할 수 있습니다.
    /// 전방이 막혔거나 걸어서 발밑 원을 벗어날 수 없으면 발밑을 중심으로 펼칩니다. 예고한 위치에서만 피해를 판정합니다.
    /// </summary>
    /// <param name="feet">예고를 시작할 때 대상의 발 월드 좌표입니다.</param>
    /// <param name="lead">예고 시간과 예측 상한을 반영한 보행 거리입니다. 단위는 월드 유닛입니다.</param>
    private Vector2 PredictFollowup(Vector2 feet, float lead)
    {
        if (lead <= radius) return feet;
        int layout = GroundStrikeLayout.WithForwardSpikeDistance(_layout, radius, lead);
        return GroundStrikeLayout.GetGroundStrikeCenter(feet, radius, 2, layout, 1);
    }

    /// <summary>클라이언트가 내려찍기 모션을 재생하기 전에 서버가 보낸 실제 전장 경계를 적용합니다.</summary>
    /// <param name="bounds">호스트가 피해 판정에 사용하는 보스방 내벽의 월드 영역입니다.</param>
    internal void SetRemoteRoomBounds(Bounds bounds)
    {
        _boundsScene = gameObject.scene;
        _roomBounds = bounds;
    }

    /// <summary>보스가 다른 씬으로 옮겨지면 기존 내벽 정보를 버리고 현재 씬의 경계를 읽습니다.</summary>
    internal Bounds? RoomBounds()
    {
        if (_boundsScene != gameObject.scene)
        {
            _boundsScene = gameObject.scene;
            _roomBounds = BossRootInvasion.TryGetRoomBounds(_boundsScene, out var bounds) ? bounds : null;
        }
        return _roomBounds;
    }

    /// <summary>
    /// 서버가 예고 직전에 플레이어를 겨냥한 가시를 통행 가능한 지면으로 제한합니다.
    /// 위치와 배치를 함께 확정해 네트워크 예고, 실제 타격, 솟아나는 연출이 같은 좌표를 사용합니다.
    /// </summary>
    /// <param name="feet">예측하기 전 대상의 발 위치입니다.</param>
    /// <param name="center">이동 예측이 막혔을 때 발 근처로 되돌릴 기준점입니다.</param>
    /// <param name="count">벽에 막힌 가시를 제외한 뒤 남은 배치 수입니다.</param>
    /// <param name="layout">서버와 각 화면이 공유할 방향과 전방 거리입니다.</param>
    private void LimitSpikesToGround(Vector2 feet, ref Vector2 center, ref int count, ref int layout)
    {
        var scene = gameObject.scene;
        var physics = scene.GetPhysicsScene2D();
        var room = RoomBounds();
        Vector2 anchor = feet;
        if (room.HasValue)
        {
            Vector2 min = (Vector2)room.Value.min + Vector2.one * radius;
            Vector2 max = (Vector2)room.Value.max - Vector2.one * radius;
            anchor = Vector2.Max(min, Vector2.Min(max, feet));
        }

        // 보스 전용 대형 보행면을 사용하면 플레이어가 걸을 수 있는 가장자리까지 제외됩니다.
        bool hasNavMesh = false;
        foreach (var surface in NavMeshSurface.activeSurfaces)
        {
            if (surface.gameObject.scene != scene || surface.agentTypeID != 0 || !surface.navMeshDataInstance.valid) continue;
            hasNavMesh = true;
            break;
        }

        if (center == feet || !IsClear(anchor, center)) center = anchor;
        if (count == 1) return;
        if (count == 2 || count == 4)
        {
            Vector2 ahead = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, count, layout, 1);
            if (IsClear(center, ahead))
            {
                if (count == 2) return;
                // T자에서 한쪽이 막히면 검증된 발밑과 전방 두 곳만 유지합니다.
                for (int i = 2; i < 4; i++)
                {
                    Vector2 wing = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, count, layout, i);
                    if (IsClear(ahead, wing) && IsClear(center, wing)) continue;
                    count = 2;
                    break;
                }
                return;
            }
            // 앞이 막힌 T자는 발밑을 지나는 가로줄로 바꿉니다.
            if (count == 2) { count = 1; return; }
            count = 3;
        }

        Vector2 left = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, 3, layout, 1);
        Vector2 right = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, 3, layout, 2);
        bool hasLeft = IsClear(center, left) && (center == anchor || IsClear(anchor, left));
        bool hasRight = IsClear(center, right) && (center == anchor || IsClear(anchor, right));
        if (hasLeft && hasRight) return;
        count = hasLeft || hasRight ? 2 : 1;
        if (count == 2) layout = GroundStrikeLayout.TreantSpikeLayout((hasLeft ? left : right) - center);

        bool IsClear(Vector2 from, Vector2 to)
        {
            if (room.HasValue)
            {
                Vector2 offset = to - (Vector2)room.Value.center;
                if (Mathf.Abs(offset.x) + radius > room.Value.extents.x ||
                    Mathf.Abs(offset.y) + radius > room.Value.extents.y) return false;
            }
            physics.Linecast(from, to, _terrainFilter, _terrainHits);
            foreach (var hit in _terrainHits)
                if (hit.collider.gameObject.scene == scene) return false;

            return !hasNavMesh || (NavMesh.SamplePosition(to, out var end, .35f, NavMesh.AllAreas) &&
                ((Vector2)end.position - to).sqrMagnitude <= .01f &&
                !NavMesh.Raycast(from, end.position, out _, NavMesh.AllAreas));
        }
    }

    /// <summary>가시를 예고할 때 플레이어의 진행 방향을 우선합니다. 정지한 플레이어의 2페이즈 후속 가시는
    /// 가장 가까운 직속 소환수의 접근 방향에 수직으로 펼칩니다. 대상과 예고 중심은 그대로 둡니다.</summary>
    /// <param name="position">예고를 시작할 때 플레이어의 발 월드 좌표입니다.</param>
    /// <param name="velocity">필드 시간 1초당 이동 벡터입니다. 보행 방향을 알 수 없으면 영벡터입니다.</param>
    /// <returns>진행 각도를 기록한 트렌트 가시 배치 값입니다.</returns>
    private int GetSpikeLayout(Vector2 position, Vector2 velocity)
    {
        if (velocity != Vector2.zero) return GroundStrikeLayout.TreantSpikeLayout(velocity);

        // 직속 소환수가 없거나 플레이어와 위치가 겹치면 기존처럼 보스에서 플레이어를 향합니다.
        Vector2 direction = position - (Vector2)transform.position;
        if (_isPhaseTwoFollowup && TryGetComponent(out EnemySummonGenerator generator))
        {
            float nearestDistanceSquared = float.PositiveInfinity;
            foreach (var summon in generator.AliveSummons)
            {
                if (summon == null) continue;
                Vector2 approach = position - (Vector2)summon.transform.position;
                float distanceSquared = approach.sqrMagnitude;
                if (distanceSquared < .0001f || distanceSquared >= nearestDistanceSquared) continue;
                nearestDistanceSquared = distanceSquared;
                direction = approach;
            }
        }
        return GroundStrikeLayout.TreantSpikeLayout(direction == Vector2.zero ? Vector2.up : direction);
    }

    /// <summary>
    /// 서버가 예고 순서대로 가시를 판정합니다. 다섯 번째 타격 뒤 잠시 쉬었다가 같은 대상의
    /// 현재 위치와 보행 속도로 T자 네 곳을 한 번만 정합니다. 대상을 잃으면 새 예고를 취소합니다.
    /// </summary>
    /// <param name="now">시전 시작 또는 갱신 시점의 필드 시각입니다. 단위는 초입니다.</param>
    private void AdvanceTracking(double now)
    {
        while (_trackingStrikes.Count > 0 && now >= _trackingStrikes.Peek().impactAt)
        {
            var strike = _trackingStrikes.Dequeue();
            if (_trackingStrikes.Count == 0) skillView.HideWarning();
            ApplyStrikes(strike.center, strike.count, strike.layout);
            if (!_isExecuting || !CanAdvanceAbility) return;
            if (_remainingWaves == 1 && _trackingStrikes.Count == 0)
                _nextTrackingWarning = now + trackingFinisherDelay;
        }

        // 대상을 잃어도 이미 예고한 가시는 그대로 솟는다. 다른 플레이어에게 옮겨가지 않는다.
        if (_trackingTarget == null || !_trackingTarget.CanBeTargeted ||
            _trackingTarget.gameObject.scene != gameObject.scene)
            _remainingWaves = 0;
        if (_remainingWaves == 0)
        {
            if (_trackingStrikes.Count == 0) _trackingTarget = null;
            return;
        }
        // 앞선 타격이 끝나기 전에는 마무리 위치를 정하지 않습니다. 대상이 방향을 바꿨다면 새 진행 방향을 사용합니다.
        if (now < _nextTrackingWarning || (_remainingWaves == 1 && _trackingStrikes.Count > 0)) return;

        Vector2 center = _trackingTarget.transform.position;
        Vector2 velocity = _prediction.Velocity(_trackingTarget, now);
        int layout = GetSpikeLayout(center, velocity);
        _remainingWaves--;
        bool finisher = _remainingWaves == 0;
        float duration = finisher ? trackingFinisherWarning : trackingWarningDuration;
        if (finisher)
        {
            // 길어진 예고 동안 계속 걸으면 닿을 지점에 가로줄을 놓고, 이미 표시한 뒤에는 따라가지 않습니다.
            float lead = Mathf.Min(velocity.magnitude * duration, 28f);
            layout = GroundStrikeLayout.WithForwardSpikeDistance(layout, radius, lead);
        }
        else
            center += Vector2.ClampMagnitude(velocity * duration, GroundStrikeLayout.TreantSpikeSpacing(radius));

        int count = finisher ? 4 : 1;
        LimitSpikesToGround(_trackingTarget.transform.position, ref center, ref count, ref layout);
        var previous = _trackingStrikes.Count > 0 ? _trackingStrikes.Peek() : default;
        skillView.ShowStompWarning(center, radius, count, layout, now, duration,
            previous.center, previous.impactAt);
        _trackingStrikes.Enqueue((center, now + duration, count, layout));
        _nextTrackingWarning = now + System.Math.Max(trackingInterval, trackingWarningDuration * .5d);
    }

    /// <summary>이동 관측과 일반 가시 예고에 같은 전투 대상을 사용합니다. 분대 타깃은 바꾸지 않습니다.</summary>
    /// <returns>일반 가시는 지정된 플레이어를, 시설 공격과 전용 연속 가시는 주변 플레이어를 우선합니다.</returns>
    private TargetableComponent FindWarningTarget()
    {
        var target = enemyTargeting.TargetComponent;
        if ((!_isExecuting || !UseBarrage) && target != null && target.TargetType == TargetType.Player &&
            target.CanBeTargeted && IsEligibleFieldTarget(target))
            return target;

        return TryFindNearestFieldPlayer(playerSearchRadius, EnemyAreaTargetRules.PlayerFeetFilter, _hits, out var player)
            ? player : target;
    }

    /// <summary>타격 순간에만 조회하며, 여러 콜라이더가 있는 대상도 한 번만 맞힌다.</summary>
    private void ResolveStrikes()
    {
        skillView.HideWarning();
        ApplyStrikes(_warningCenter, _strikeCount, _layout);
    }

    /// <summary>같은 파동에서 여러 가시에 닿아도 대상마다 한 번만 피해를 준다.</summary>
    private void ApplyStrikes(Vector2 origin, int count, int layout)
    {
        if (!_isExecuting) return;
        skillView.PlayGroundRupture(origin, radius, count, layout, _isPhaseTwoFollowup);
        // 한 파동의 모든 가시가 피격 목록을 공유한다. 다음 파동에서는 같은 대상도 다시 맞을 수 있다.
        _damaged.Clear();
        float radiusSquared = radius * radius;
        var physics = gameObject.scene.GetPhysicsScene2D();
        EnemyHealth attacker = GetComponentInParent<EnemyHealth>();
        for (int i = 0; i < count && CanAdvanceAbility; i++)
        {
            Vector2 center = GroundStrikeLayout.GetGroundStrikeCenter(origin, radius, count, layout, i);
            _hits.Clear();
            physics.OverlapCircle(center, radius, _filter, _hits);
            foreach (var hit in _hits)
            {
                if (!CanAdvanceAbility) return;
                if (hit == null) continue;
                var target = hit.GetComponentInParent<TargetableComponent>();
                if (target == null || !target.CanBeTargeted ||
                    !EnemyAreaTargetRules.IsHitByGroundCircle(target, hit, center, radiusSquared) ||
                    !IsEligibleFieldTarget(target) || !_damaged.Add(target)) continue;
                target.TryApplyDamage(damage, attacker);
                if (!_isExecuting) return;
            }
        }
    }
}
