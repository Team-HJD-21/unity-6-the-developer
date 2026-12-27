using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 킹 슬라임이 공격을 고를 때 대상과의 거리, 광폭화 상태와 재사용 대기시간에 따라 가시 또는 도약을 준비합니다.
/// 지면 가시는 예고한 위치에서 타격하고, 도약은 착지 후 퍼지는 충격파까지 피격 목록을 공유합니다.
/// </summary>
public sealed class SlimeKingSpikeAbility : BossCloseRangeAbility
{
    internal IRandomSource AttackRandom { get; set; }

    // Inspector 설정과 제작 참조
    [SerializeField, Min(0.1f)] private float groundSpikeRange = 13f;
    [SerializeField, Min(0f)] private float groundSpikeCooldown = 3.8f;

    [Header("퀸과 협동 도약")]
    [SerializeField, Min(.1f)] private double pairRequestDuration = 2.6d;
    [SerializeField, Range(.1f, 10f)] private float pairLeapCooldown = 10f;

    [Header("광폭화")]
    [SerializeField] private float enragedGroundRange = 16f;
    [SerializeField] private float enragedGroundCooldown = 2.8f;
    [SerializeField] private float enragedAttackCooldown = 1.5f;
    [SerializeField] private int enragedDamage = 24;

    [SerializeField, Min(1)] private int shockwaveDamage = 16;
    [SerializeField, Min(1)] private int followUpCount = 3;

    // 상수와 공통 식별자
    private const double GroundHitTime = .66d;
    private const double MovingWarningDuration = .33d;
    private const float MaxTrackingLead = 5.5f;
    private const float FollowUpInterval = 0.35f;

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _players = new(8);
    private readonly Queue<(Vector2 center, double hitAt)> _followUps = new(2);
    private SlimeMidbossEnrage _enrage;
    private SlimeKingLeap _leap;
    private bool _useLeap;
    private TargetableComponent _pairTarget;
    private Vector2 _pairPoolCenter;
    private double _pairDeadline, _pairReadyAt;
    private bool _pairLeap;
    private bool _wallAttack;
    private float _waveRadius;
    private HashSet<TargetableComponent> _outsidePreviousWave = new();
    private HashSet<TargetableComponent> _outsideCurrentWave = new();

    /// <summary>복원 실패 시 새 킹에 적용할 공격 순서와 대기 중인 협동 도약을 메모리에 보관합니다.</summary>
    /// <returns>필드 시각과 짝이 복구된 뒤 새 플레이어를 논리 ID로 다시 찾는 동작입니다.</returns>
    internal System.Action<SlimeKingSpikeAbility> CaptureRollback()
    {
        bool trackingNext = TrackingNext;
        double groundReadyAt = _nextGroundSpikeTime, pairReadyAt = _pairReadyAt;
        double leapCooldown = _leap.RemainingCooldown;
        double deadline = _pairDeadline;
        Vector2 center = _pairPoolCenter;
        string target = _enrage.Partner != null && _pairTarget != null && _pairTarget.CanBeTargeted &&
            deadline >= FieldSimulationTime.Seconds(this)
            ? CheckpointSceneReferences.Capture(_pairTarget.transform) : null;
        return king =>
        {
            king.TrackingNext = trackingNext;
            king._nextGroundSpikeTime = groundReadyAt;
            king._pairReadyAt = pairReadyAt;
            king._leap.RestoreCooldown(leapCooldown);
            // 복원 중에는 필드가 정지되어 새 요청을 받을 수 없으므로 기존 요청의 마감 시각을 유지합니다.
            if (target == null || king._enrage.Partner == null) return;
            king._pairTarget = CheckpointSceneReferences.Resolve(king.gameObject.scene, target).GetComponent<TargetableComponent>();
            king._pairPoolCenter = center;
            king._pairDeadline = deadline;
        };
    }

    // 협동 도약
    /// <summary>퀸의 분열탄이 터진 위치와 대상을 받아 협동 도약을 예약한다.</summary>
    internal void RequestPairLeap(TargetableComponent player, Vector2 poolCenter, double now)
    {
        if (!CanAdvanceAbility || Enraged || _enrage == null || _enrage.Partner == null ||
            now < _pairReadyAt || player == null || !player.CanBeTargeted) return;
        _pairTarget = player;
        _pairPoolCenter = poolCenter;
        _pairDeadline = now + pairRequestDuration;
    }

    /// <summary>요청이 유효한 동안 협동 도약에 필요한 조건과 착지점을 확인한다.</summary>
    private bool TryPairLeap()
    {
        if (_pairTarget == null || Enraged || _enrage.Partner == null ||
            FieldSimulationTime.Seconds(this) > _pairDeadline || !_pairTarget.CanBeTargeted ||
            _pairTarget.gameObject.scene != gameObject.scene)
        {
            _pairTarget = null;
            return false;
        }
        // 유효 시간 안에는 쿨다운이 끝나는 대로 다시 시도할 수 있도록 협동 도약 요청을 남겨 둔다.
        if (IsOnCooldown || _leap == null || _leap.RemainingCooldown > 0d) return false;
        Vector2 player = _pairTarget.transform.position;
        return (player - (Vector2)transform.position).sqrMagnitude <= groundSpikeRange * groundSpikeRange &&
            TryPlanLeap(_pairTarget, player, true);
    }

    /// <summary>협동 여부와 광폭화 상태에 맞춰 도약 거리와 착지점을 정한다.</summary>
    private bool TryPlanLeap(TargetableComponent target, Vector2 player, bool paired)
    {
        Vector2 velocity = _prediction.Velocity(target, FieldSimulationTime.Seconds(this));
        Vector2 lead = LeapLead(player, velocity, paired, Enraged, _pairPoolCenter);
        float range = paired || Enraged ? GroundRange : _leap.ShortLeapDistance;
        return _leap.TryGetLanding(player, lead, range, out _groundCenter);
    }

    /// <summary>대상의 이동 방향과 퀸의 점액 지대 위치로 착지점을 예측한다.</summary>
    private static Vector2 LeapLead(Vector2 player, Vector2 velocity, bool paired, bool enraged, Vector2 poolCenter)
    {
        if (!paired)
            return enraged ? Vector2.ClampMagnitude(velocity * .42f, 5.5f) :
                Vector2.ClampMagnitude(velocity * .25f, 3f);

        // 퀸의 점액 안으로 되돌아가는 대상은 지대 바깥의 현재 위치에서 막는다.
        Vector2 lead = Vector2.ClampMagnitude(velocity * .45f, 6f);
        float poolRadiusSquared = SlimeQueenSplitGel.PoolRadius * SlimeQueenSplitGel.PoolRadius;
        if ((player + lead - poolCenter).sqrMagnitude <= poolRadiusSquared &&
            (player - poolCenter).sqrMagnitude > poolRadiusSquared) return Vector2.zero;
        return lead;
    }

    private bool _enragedAttack;
    private bool _trackingAttack;
    private int _warningsLeft;
    private double _nextWarningTime;
    private Vector2 _groundCenter;
    private TargetableComponent _groundTarget;
    private GroundAttackPrediction _prediction;
    private TargetableComponent _pendingSpikeTarget;
    private double _revealSpikesAt;
    private double _nextSampleTime;
    private bool _useGroundSpikes;
    private double _nextGroundSpikeTime;

    // 지면 가시 상태
    private bool TrackingNext { get; set; }

    private bool Enraged => _enrage != null && _enrage.IsEnraged;
    private float GroundRange => Enraged ? enragedGroundRange : groundSpikeRange;
    private bool IsLeaping => _leap != null && _leap.Active;
    internal override bool UsesAttackTrigger => !IsLeaping;
    public override bool IsExecuting => base.IsExecuting || IsLeaping || _warningsLeft > 0 || _followUps.Count > 0 ||
        (_enrage != null && _enrage.IsTransitioning);
    protected override float AttackCooldown => _enragedAttack ? enragedAttackCooldown : base.AttackCooldown;
    protected override int AttackDamage => _enragedAttack ? enragedDamage : base.AttackDamage;
    internal override bool UsesSingleShotAnimation => UsesGroundAttack;

    // Unity 생명주기
    /// <summary>광폭화 상태와 도약, 지면 가시 판정에 사용할 참조를 준비한다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _enrage = GetComponent<SlimeMidbossEnrage>();
        _leap = GetComponent<SlimeKingLeap>();
    }
    protected override bool UsesGroundAttack => _useGroundSpikes && base.UsesGroundAttack;

    // 공격 선택과 실행
    /// <summary>몸통 가시는 발동 때와 같은 콜라이더 표면 거리로 타격 시점의 대상을 다시 찾는다.</summary>
    protected override void CollectMeleeHits(Vector2 origin, ContactFilter2D filter, List<Collider2D> hits) =>
        CollectBodyHits(activationRange, filter, hits);

    /// <summary>대상과의 거리와 대기시간에 따라 몸통 가시, 지면 가시, 도약이 가능한지 확인한다.</summary>
    public override bool IsInRange(Collider2D[] targetColliders)
    {
        if (IsExecuting)
            return UsesGroundAttack || base.IsInRange(targetColliders);

        _useGroundSpikes = false;
        _pairLeap = TryPairLeap();
        _useLeap = _pairLeap;
        if (_pairLeap) return true;
        if (Enraged && _enrage.OpeningPending)
        {
            _useGroundSpikes = base.UsesGroundAttack && TryFindGroundCenter(out _groundCenter);
            return _useGroundSpikes;
        }
        // 일반 상태에서는 가시 사이의 빈 시간에만 짧게 거리를 좁힌다.
        bool groundReady = FieldSimulationTime.Seconds(this) >= _nextGroundSpikeTime;
        if ((Enraged || !groundReady) && _leap != null && !IsOnCooldown && _leap.RemainingCooldown <= 0d &&
            TryFindGroundCenter(out var player, playerOnly: true) && TryPlanLeap(_groundTarget, player, false))
        {
            _useLeap = true;
            return true;
        }
        if (base.IsInRange(targetColliders))
            return true;

        if (!base.UsesGroundAttack || !groundReady)
            return false;

        _useGroundSpikes = TryFindGroundCenter(out _groundCenter);
        return _useGroundSpikes;
    }

    /// <summary>지면 가시나 도약을 준비할 때 현재 전투 타깃을 바꾸지 않고 가장 가까운 필드 플레이어를 찾습니다.</summary>
    /// <param name="center">성공하면 선택한 대상의 월드 위치입니다. 실패하면 공격 위치로 사용하지 않습니다.</param>
    /// <param name="playerOnly">true이면 플레이어를 찾지 못했을 때 현재 전투 타깃으로 대체하지 않습니다.</param>
    /// <returns>사거리 안에 플레이어가 있거나 허용된 대체 대상을 찾으면 true를 반환합니다.</returns>
    private bool TryFindGroundCenter(out Vector2 center, bool playerOnly = false)
    {
        float range = GroundRange;
        if (TryFindNearestFieldPlayer(range, EnemyAreaTargetRules.PlayerDetectionFilter, _players, out _groundTarget))
        {
            center = _groundTarget.transform.position;
            return true;
        }

        center = default;
        if (playerOnly || !TryGetTarget(out var target) || !target.CanBeTargeted) return false;
        _groundTarget = target;
        center = target.transform.position;
        return (center - (Vector2)transform.position).sqrMagnitude <= range * range;
    }

    /// <summary>선택한 공격에 따라 도약을 시작하거나 가시 공격을 준비한다.</summary>
    protected override bool Activate()
    {
        bool opening = Enraged && _enrage.OpeningPending;
        if (!opening && UsesGroundAttack && FieldSimulationTime.Seconds(this) < _nextGroundSpikeTime)
            return false;

        _enragedAttack = Enraged;
        if (_useLeap)
        {
            if (_pairLeap)
            {
                _pairReadyAt = FieldSimulationTime.Seconds(this) + pairLeapCooldown;
                _pairTarget = null;
            }
            _leap.Begin(_groundCenter, !_enragedAttack);
            return true;
        }
        _wallAttack = UsesGroundAttack && _enragedAttack && !opening && !TrackingNext;
        _trackingAttack = UsesGroundAttack && _enragedAttack && !opening && TrackingNext;
        if (!base.Activate()) return false;

        if (UsesGroundAttack)
        {
            double now = FieldSimulationTime.Seconds(this);
            _nextGroundSpikeTime = now + (_enragedAttack ? enragedGroundCooldown : groundSpikeCooldown);
            if (opening) _enrage.ConsumeOpening();
            if (_enragedAttack) TrackingNext = !_trackingAttack;
            if (_trackingAttack)
            {
                _warningsLeft = followUpCount;
                _nextWarningTime = now + GroundHitTime + FollowUpInterval - MovingWarningDuration;
            }
        }

        return true;
    }

    // 지면 가시 예고
    /// <summary>대상의 이동 여부에 따라 지면 가시를 예고할 시점을 정한다.</summary>
    protected override void BeginGroundAttack()
    {
        double now = FieldSimulationTime.Seconds(this);
        if (_prediction.Velocity(_groundTarget, now) == Vector2.zero)
        {
            WarnSpikes(_groundCenter, Vector2.zero);
            return;
        }

        // 이동 중에는 공격 모션 전반부까지 같은 대상의 움직임을 읽고 예고 순간에 고정한다.
        _pendingSpikeTarget = _groundTarget;
        _revealSpikesAt = now + GroundHitTime - MovingWarningDuration;
    }

    /// <summary>이번 공격에 사용할 가시 수와 배치를 정해 타격 전에 표시한다.</summary>
    private void WarnSpikes(Vector2 position, Vector2 velocity)
    {
        if (_trackingAttack)
        {
            ShowGroundWarning(TrackingCenter(position, velocity));
            return;
        }
        if (AttackRandom is { IsAvailable: false }) return;
        int count = _enragedAttack ? 5 : RollSpike(2, 6);
        int layout = velocity == Vector2.zero
            ? RollSpike(1, GroundStrikeLayout.FirstDirectionalSeed)
            : GroundStrikeLayout.SpikeFanLayout(velocity);
        // 광폭화 동시 공격은 이동 경로를 가로막고, 양옆에는 빠져나갈 틈을 남긴다.
        if (_wallAttack && velocity != Vector2.zero)
            layout = GroundStrikeLayout.SpikeWallLayout(velocity);
        ShowGroundWarning(position, count, layout);
    }

    /// <summary>가시 배치에는 매치의 공격 난수를 사용하고 매치가 없는 독립 시험에서는 Unity 난수를 사용한다.</summary>
    private int RollSpike(int min, int maxExclusive) =>
        AttackRandom?.NextInt(min, maxExclusive) ?? Random.Range(min, maxExclusive);

    /// <summary>예고 시간 동안의 이동량을 최대 예측 거리 안으로 제한한다.</summary>
    private static Vector2 TrackingCenter(Vector2 position, Vector2 velocity) =>
        position + Vector2.ClampMagnitude(velocity * (float)MovingWarningDuration, MaxTrackingLead);

    /// <summary>예고할 시점에 대상의 위치를 확인하고 가시가 솟을 지점을 확정한다.</summary>
    private void UpdateSpikeWarning(double now)
    {
        var target = _pendingSpikeTarget;
        if (target == null) return;
        if (!target.CanBeTargeted || target.gameObject.scene != gameObject.scene || !base.IsExecuting)
        {
            _pendingSpikeTarget = null;
            return;
        }
        _prediction.Observe(target, now);
        if (now < _revealSpikesAt) return;
        _pendingSpikeTarget = null;
        WarnSpikes(target.transform.position, _prediction.Velocity(target, now));
    }

    /// <summary>공격 모션을 마치면 예고를 기다리던 가시 대상의 참조를 해제한다.</summary>
    protected override void OnAttackFinished() => _pendingSpikeTarget = null;

    // 도약과 착지 판정
    /// <summary>물리 갱신에 맞춰 도약의 이동과 착지 판정을 진행한다.</summary>
    private void FixedUpdate()
    {
        if (IsLeaping && CanAdvanceAbility) _leap.Advance(this);
    }

    /// <summary>착지 지점에 피해를 적용하고 충격파의 첫 반경을 정한다.</summary>
    internal void HitLanding(Vector2 center)
    {
        GroundAttackView.PlayLanding(center, _leap.Radius, _enragedAttack);
        _waveRadius = _leap.Radius;
        _outsidePreviousWave.Clear();
        // 착지로 맞은 대상은 이어지는 충격파에서도 같은 피격 목록을 사용해 제외한다.
        ApplyAreaDamage(center, _leap.Radius);
    }

    /// <summary>도약 착지 후 충격파가 퍼질 때마다 경계를 통과한 플레이어를 찾아 착지 피해와 중복되지 않게 타격합니다.</summary>
    /// <param name="center">충격파가 시작된 착지점의 월드 좌표입니다.</param>
    /// <param name="radius">이번 갱신 시점의 충격파 반경입니다. 단위는 월드 유닛입니다.</param>
    internal void AdvanceShockwave(Vector2 center, float radius)
    {
        // 한 번의 갱신 사이에 고리를 지나 안쪽까지 이동한 플레이어도 판정하도록 직전 경계 밖의 대상을 기록합니다.
        _outsideCurrentWave.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, _leap.MaxWaveRadius + 1f,
            EnemyAreaTargetRules.PlayerDetectionFilter, _players);
        foreach (var hit in _players)
        {
            if (!CanAdvanceAbility || !IsLeaping) break;
            if (!TryGetFieldPlayer(hit, out var player)) continue;
            float distance = ((Vector2)player.transform.position - center).sqrMagnitude;
            if (distance > radius * radius)
                _outsideCurrentWave.Add(player);
            else if ((distance >= _waveRadius * _waveRadius || _outsidePreviousWave.Contains(player)) && MarkAdditionalHit(player))
                player.TryApplyDamage(shockwaveDamage, GetComponent<EnemyHealth>());
        }
        (_outsidePreviousWave, _outsideCurrentWave) = (_outsideCurrentWave, _outsidePreviousWave);
        _waveRadius = radius;
    }

    // 후속 공격과 정리
    /// <summary>도약과 가시의 조준 정보를 갱신하고 후속 가시의 예고와 타격을 처리한다.</summary>
    protected override void Update()
    {
        base.Update();
        if (!CanAdvanceAbility) return;
        double now = FieldSimulationTime.Seconds(this);
        // 도약과 가시가 준비되기 직전부터 원격 플레이어의 이동을 표본화한다.
        if (_pendingSpikeTarget != null)
            UpdateSpikeWarning(now);
        else if (now >= _nextSampleTime && (_warningsLeft > 0 || now >= _nextGroundSpikeTime - .35d ||
            (_leap != null && _leap.RemainingCooldown <= .35d)))
        {
            _nextSampleTime = now + GroundAttackPrediction.SampleInterval;
            if (_pairTarget != null && now <= _pairDeadline && !_trackingAttack)
                _prediction.Observe(_pairTarget, now);
            else
                _prediction.Observe(TryFindGroundCenter(out _, playerOnly: true) ? _groundTarget : null, now);
        }
        if (!_trackingAttack) return;

        // 첫 타격은 애니메이션 이벤트가 담당하고 후속 가시는 각 예고 시점에 다시 조준한다.
        if (_warningsLeft > 0 && now >= _nextWarningTime)
        {
            _warningsLeft--;
            _nextWarningTime = now + FollowUpInterval;
            if (TryFindGroundCenter(out var center))
            {
                center = TrackingCenter(center, _prediction.Velocity(_groundTarget, now));
                _followUps.Enqueue((center, now + MovingWarningDuration));
                GroundAttackView.AddFollowUpWarning(center, SweepRadius);
            }
        }

        if (_followUps.Count > 0 && now >= _followUps.Peek().hitAt)
        {
            GroundAttackView.RemoveFollowUpWarning();
            ApplyFollowUpStrike(_followUps.Peek().center);
            if (_followUps.Count > 0) _followUps.Dequeue();
        }
        if (_warningsLeft == 0 && _followUps.Count == 0) _trackingAttack = false;
    }

    /// <summary>도약과 후속 가시를 취소하고 다음 공격에 남은 상태를 정리한다.</summary>
    protected override void OnDisable()
    {
        if (_leap != null) _leap.Cancel();
        base.OnDisable();
        _pairTarget = null;
        _outsidePreviousWave.Clear();
        _outsideCurrentWave.Clear();
        _pairReadyAt = 0d;
        _warningsLeft = 0;
        _prediction = default;
        _groundTarget = null;
        _pendingSpikeTarget = null;
        _nextSampleTime = 0d;
        _trackingAttack = false;
        _followUps.Clear();
        if (GroundAttackView != null) GroundAttackView.ClearFollowUpWarnings();
    }
}
