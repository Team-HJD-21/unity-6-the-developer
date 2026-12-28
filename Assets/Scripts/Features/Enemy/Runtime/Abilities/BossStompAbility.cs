using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>타깃 위치를 원으로 예고하고, 필드 시각의 예고 종료 시 범위 피해를 적용한다.</summary>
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

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _hits = new(32);
    private readonly HashSet<TargetableComponent> _damaged = new();
    private ContactFilter2D _filter;
    private Vector2 _warningCenter;
    private int _strikeCount, _layout;
    private GroundAttackPrediction _prediction;
    private double _nextObservation;
    internal bool UseBarrage { get; set; }
    internal bool TrackPlayer { get; set; }
    // 예고는 직전 타격과 다음 타격까지 두 개를 동시에 표시한다.
    private readonly Queue<(Vector2 center, double impactAt, int count, int layout)> _trackingStrikes = new(2);
    private TargetableComponent _trackingTarget;
    private double _nextTrackingWarning;
    internal bool FinishWithRootInvasion { get; set; }
    private BossRootInvasion _invasion;
    private int _nextRootWave;
    private double _damageAt;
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
    }

    /// <summary>필드 시각에 맞춰 추적 예고와 가시 타격, 대침식을 순서대로 처리한다.</summary>
    private void Update()
    {
        if (!CanAdvanceAbility)
            return;

        double now = FieldSimulationTime.Seconds(this);
        if (_invasion.Active)
        {
            AdvanceRootInvasion(now);
            return;
        }
        if (now >= _nextObservation && enemyTargeting != null)
        {
            _nextObservation = now + GroundAttackPrediction.SampleInterval;
            // 협동에서는 전투 타깃과 가장 가까운 플레이어가 다를 수 있다.
            var target = _trackingStrikes.Count > 0 ? _trackingTarget :
                enemyTargeting.TargetComponent != null ? FindWarningTarget() : null;
            _prediction.Observe(target, now);
        }
        if (!_isExecuting) return;
        if (_trackingStrikes.Count > 0)
        {
            AdvanceTracking(now);
            if (_trackingStrikes.Count > 0 || !_isExecuting) return;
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

    /// <summary>예약한 타격과 예고를 지우고 공격 잠금을 해제한다.</summary>
    internal void CancelStomp()
    {
        if (_invasion.Active) ClearRootInvasion();
        _isExecuting = false;
        _warningActive = false;
        _strikeCount = 0;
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

    /// <summary>다음 가시가 솟기 전까지의 예고 시간을 지정한다.</summary>
    public void SetWarningDuration(float duration)
    {
        if (!_isExecuting) warningDuration = Mathf.Max(.1f, duration);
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

    /// <summary>이번 공격의 파동 수를 정하고 첫 가시를 예고한다.</summary>
    protected override bool Activate()
    {
        if (!CheckCondition()) return false;
        _isExecuting = true;
        _animationFinished = false;
        _remainingWaves = _waveCount;
        BeginWarning();
        return true;
    }

    /// <summary>마지막 가시가 가라앉을 때에 맞춰 대침식 시작을 예약한다.</summary>
    private void BeginRootInvasion(double now)
    {
        // 내부 처리
        // 앞선 가시가 가라앉은 뒤 세로 예고를 시작한다. 준비 중에도 다음 행동은 잠근다.
        _invasion = new BossRootInvasion
        {
            Active = true, Center = RootInvasionCenter(), StartedAt = now + BossRootInvasion.PreparationDuration
        };
        _nextRootWave = 0;
        skillView.SyncRootInvasion(_invasion);
    }

    /// <summary>보스가 속한 전장의 중심을 찾고 전장이 없으면 마지막 조준점을 사용한다.</summary>
    private Vector2 RootInvasionCenter()
    {
        // Additive로 남아 있는 필드의 경계는 사용하지 않는다.
        Transform leftTop = null, rightBottom = null;
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name == "LeftTop") leftTop = root.transform;
            else if (root.name == "RightBottom") rightBottom = root.transform;
        }
        if (leftTop != null && rightBottom != null)
        {
            Vector2 size = rightBottom.position - leftTop.position;
            if (Mathf.Approximately(size.x, BossRootInvasion.Width) &&
                Mathf.Approximately(-size.y, BossRootInvasion.Width))
                return (leftTop.position + rightBottom.position) * .5f;
        }
        // EnemyTest처럼 전용 방이 없는 곳은 마지막 조준 위치에 고정한다.
        return _warningCenter;
    }

    /// <summary>타격 시각이 지난 대침식 파동을 순서대로 처리한다.</summary>
    private void AdvanceRootInvasion(double now)
    {
        while (_invasion.Active && _nextRootWave < BossRootInvasion.WaveCount &&
               now >= _invasion.ImpactAt(_nextRootWave) && CanAdvanceAbility)
            ResolveRootWave(_nextRootWave++);

        if (!_invasion.Active || now < _invasion.EndsAt) return;
        ClearRootInvasion();
        _isExecuting = false;
    }

    /// <summary>이번 파동에서 뿌리가 솟는 칸에 발을 둔 플레이어에게 피해를 준다.</summary>
    private void ResolveRootWave(int wave)
    {
        _hits.Clear();
        _damaged.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapBox(_invasion.Center,
            Vector2.one * BossRootInvasion.Width, 0f, EnemyAreaTargetRules.PlayerDetectionFilter, _hits);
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

    /// <summary>대침식의 진행 상태와 화면에 남은 예고를 정리한다.</summary>
    private void ClearRootInvasion()
    {
        _invasion = default;
        if (skillView != null) skillView.SyncRootInvasion(default);
    }

    /// <summary>대상의 이동 방향과 속도에 따라 이번 파동의 가시 위치를 정해 예고한다.</summary>
    private void BeginWarning()
    {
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
            _layout = GetSpikeLayout(position, velocity);
            if (UseBarrage)
            {
                // 발밑을 찌르고 전방 세 곳을 가로막는다. 다음 파동은 회피 후 위치에서 다시 조준한다.
                _strikeCount = 4;
            }
            else if (_remainingWaves == _waveCount)
            {
                // 걸어서 발밑 원을 벗어날 수 있을 때만 직진 경로를 막는다.
                if (velocity.sqrMagnitude * duration * duration > radius * radius) _strikeCount = 2;
            }
            else
            {
                // 빠르게 달려도 발밑 원 바로 앞까지만 막아 멈추거나 돌아서 피할 수 있다.
                duration = Mathf.Min(duration, .4f);
                _warningCenter += Vector2.ClampMagnitude(velocity * duration, GroundStrikeLayout.TreantSpikeSpacing(radius));
                _strikeCount = 3;
            }
        }
        _damageAt = now + duration;
        _warningActive = true;
        skillView.ShowStompWarning(_warningCenter, radius, _strikeCount, _layout, now, duration);
    }

    /// <summary>대상이 움직이면 진행 방향을, 멈춰 있으면 보스에서 대상을 향한 방향을 가시 배치에 사용한다.</summary>
    private int GetSpikeLayout(Vector2 position, Vector2 velocity)
    {
        Vector2 direction = velocity == Vector2.zero ? position - (Vector2)transform.position : velocity;
        return GroundStrikeLayout.TreantSpikeLayout(direction == Vector2.zero ? Vector2.up : direction);
    }

    /// <summary>추적 가시가 솟을 때마다 다음 위치를 다시 조준하고 예고한다.</summary>
    private void AdvanceTracking(double now)
    {
        while (_trackingStrikes.Count > 0 && now >= _trackingStrikes.Peek().impactAt)
        {
            var strike = _trackingStrikes.Dequeue();
            if (_trackingStrikes.Count == 0) skillView.HideWarning();
            ApplyStrikes(strike.center, strike.count, strike.layout);
            if (!_isExecuting || !CanAdvanceAbility) return;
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
        if (now < _nextTrackingWarning) return;

        Vector2 center = _trackingTarget.transform.position;
        Vector2 velocity = _prediction.Velocity(_trackingTarget, now);
        int layout = GetSpikeLayout(center, velocity);
        _remainingWaves--;
        bool finisher = _remainingWaves == 0;
        if (!finisher)
            center += Vector2.ClampMagnitude(velocity * trackingWarningDuration, GroundStrikeLayout.TreantSpikeSpacing(radius));

        // 마지막 T자는 현재 발밑과 진행 방향을 함께 막는다.
        int count = finisher ? 4 : 1;
        var previous = _trackingStrikes.Count > 0 ? _trackingStrikes.Peek() : default;
        skillView.ShowStompWarning(center, radius, count, layout, now, trackingWarningDuration,
            previous.center, previous.impactAt);
        _trackingStrikes.Enqueue((center, now + trackingWarningDuration, count, layout));
        _nextTrackingWarning = now + System.Math.Max(trackingInterval, trackingWarningDuration * .5d);
    }

    /// <summary>각 예고에서 가까운 유효 플레이어를 우선한다. 분대의 전투 타깃은 변경하지 않는다.</summary>
    private TargetableComponent FindWarningTarget() =>
        TryFindNearestFieldPlayer(playerSearchRadius, EnemyAreaTargetRules.PlayerFeetFilter, _hits, out var player)
            ? player : enemyTargeting.TargetComponent;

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
        skillView.PlayGroundRupture(origin, radius, count, layout);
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
