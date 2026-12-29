using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

// 체력에 따른 광폭화 전환과 전환 이후의 능력치를 관리한다.
public sealed partial class GoblinMageBossAbility
{
    // Inspector 설정과 제작 참조
    [Header("광폭화")]
    [SerializeField] private Transform enragePrefab;
    [SerializeField, Range(.01f, 1f)] private float enrageHealthFraction = .5f;
    [SerializeField, Min(.1f)] private float enragedMoveSpeed = 8.5f;
    [SerializeField, Min(.1f)] private float enragedRange = 18f;
    [SerializeField, Min(.01f)] private float enragedAttackCooldown = 1.15f;
    [SerializeField, Min(.1f)] private float enragedShotSpeedMultiplier = 24f / 21f;

    // 상수와 공통 식별자
    internal const double TransitionDuration = 1.2d;
    internal const double BurstTime = .5d;
    private const double SummonTime = .75d;

    /// <summary>체력 조건을 만족한 시점부터 광폭화 전환을 마칠 때까지의 단계를 구분한다.</summary>
    internal enum EnragePhase : byte { Normal, Pending, Charging, Burst, Summoning, Enraged }

    /// <summary>광폭화 단계와 전환 종료 시각을 각 화면에 전달한다.</summary>
    internal struct EnrageState : INetworkSerializeByMemcpy
    {
        public EnragePhase Phase;
        public double EndsAt;
        public bool Transitioning => Phase is EnragePhase.Charging or EnragePhase.Burst or EnragePhase.Summoning;
    }

    // 실행 중 참조와 상태
    private EnemyHealth _health;
    private EnemyMovement _movement;
    private EnrageState _enrage;
    private GoblinMageEnrageVisual _enrageVisual;

    private bool IsEnraged => _enrage.Phase == EnragePhase.Enraged;
    private bool BelowThreshold => _health != null && _health.CurrentHealth > 0 &&
        _health.CurrentHealth <= _health.MaxHealth * enrageHealthFraction;
    private bool EnrageBlocksAttack => _enrage.Transitioning || _enrage.Phase == EnragePhase.Pending ||
        (_enrage.Phase == EnragePhase.Normal && BelowThreshold);
    private float ShotSpeedMultiplier => IsEnraged ? enragedShotSpeedMultiplier : 1f;
    protected override float AttackCooldown => IsEnraged ? enragedAttackCooldown : base.AttackCooldown;

    // 광폭화 조건과 전환
    /// <summary>광폭화 여부에 맞는 사거리로 공격 가능한지 확인한다.</summary>
    public override bool IsInRange(Collider2D[] targets) => IsInRange(targets, IsEnraged ? enragedRange : activationRange);

    /// <summary>피격으로 광폭화 체력에 도달하면 전환을 예약한다.</summary>
    private void OnDamageApplied(EnemyHealth health, int damage, AttackSourceType source)
    {
        // 같은 프레임에 회복해도 이미 넘은 체력 경계는 기억한다.
        if (_enrage.Phase == EnragePhase.Normal && HasAbilityAuthority && BelowThreshold)
            _enrage.Phase = EnragePhase.Pending;
    }

    /// <summary>진행 중인 공격을 마친 뒤 충전과 폭발, 마법구 소환을 차례로 처리한다.</summary>
    private void UpdateEnrage(double now)
    {
        if (IsEnraged || _health == null || _health.IsDead) return;
        if (_enrage.Phase == EnragePhase.Normal)
        {
            if (!BelowThreshold) return;
            _enrage.Phase = EnragePhase.Pending;
        }

        if (_enrage.Phase == EnragePhase.Pending)
        {
            // 예고된 공격과 독립적으로 진행 중인 마법구는 기존 속도로 마친다.
            if (AttackInProgress || _orbit.Active) return;
            _completedSingleShots = 0;
            _animation?.PlayAbilityAnimation();
            SetEnrage(EnragePhase.Charging, now + TransitionDuration);
        }

        // 전환 단계는 같은 종료 시각을 공유한다. 프레임이 늦어지면 이미 지난 단계의 연출도 순서대로 처리한다.
        double elapsed = TransitionDuration - (_enrage.EndsAt - now);
        if (_enrage.Phase == EnragePhase.Charging && elapsed >= BurstTime)
        {
            SetEnrage(EnragePhase.Burst, _enrage.EndsAt);
            ProjectileSpawner?.PlayLaunchEffect(transform.position + Vector3.up * 1.55f, 5.5f);
        }
        if (_enrage.Phase == EnragePhase.Burst && elapsed >= SummonTime)
        {
            SetEnrage(EnragePhase.Summoning, _enrage.EndsAt);
            if (TryGetPlayerPosition(out _))
                StartOrbit(_enrage.EndsAt - (TransitionDuration - SummonTime));
        }
        if (now < _enrage.EndsAt) return;
        SetEnrage(EnragePhase.Enraged, 0d);
        _stormReadyAt = now + firstStormDelay;
        ResetCooldown();
        _blinkReadyAt = System.Math.Min(_blinkReadyAt, now + enragedBlinkCooldown);
    }

    /// <summary>광폭화 단계에 맞는 이동 속도를 적용하고 전환 시각을 공유한다.</summary>
    private void SetEnrage(EnragePhase phase, double endsAt)
    {
        _enrage = new EnrageState { Phase = phase, EndsAt = endsAt };
        if (_movement != null) _movement.MoveSpeedOverride = IsEnraged ? enragedMoveSpeed : null;
        _presentation?.SyncMageEnrage(_enrage);
    }

    /// <summary>광폭화 연출과 이동 속도, 체력바 높이를 초기화한다.</summary>
    private void ResetEnrage()
    {
        if (_presentation != null) _presentation.MageBarLift = 0f;
        if (_enrage.Phase != EnragePhase.Normal)
            SetEnrage(EnragePhase.Normal, 0d);
        _enrageVisual?.Hide();
    }

    // 광폭화 연출
    /// <summary>동기화된 전환 단계에 맞춰 본체와 지팡이 효과를 표시한다.</summary>
    private void DrawEnrage()
    {
        _presentation.MageBarLift = 0f;
        bool remote = UseRemotePresentation;
        var state = remote ? _presentation.MageEnrage : _enrage;
        if (_health != null && _health.IsDead)
        {
            _enrageVisual?.Hide();
            _castVisual.Hide();
            return;
        }
        if (!state.Transitioning && state.Phase != EnragePhase.Enraged)
        {
            _enrageVisual?.Hide();
            _castVisual.DrawStaff();
            return;
        }

        double now = FieldSimulationTime.Seconds(this);
        float elapsed = state.Transitioning ? (float)(TransitionDuration - (state.EndsAt - now)) : (float)TransitionDuration;
        _enrageVisual ??= new GoblinMageEnrageVisual(GetComponent<SpriteRenderer>(), enragePrefab);
        var pose = new GoblinMageStormVisual(remote ? _presentation.MageOrbit : _orbit,
            remote ? _presentation.MageCircles : _circles, now, stormFrames, blinkFrames);
        Vector3 offset = _enrageVisual.Draw(elapsed, (float)now, pose);
        if (pose.Body != null)
        {
            _presentation.MageBarLift = pose.Lift * transform.lossyScale.y * .23f;
            _castVisual.DrawStorm(pose);
        }
        else _castVisual.DrawStaff(true, (float)now, offset);
    }
}
