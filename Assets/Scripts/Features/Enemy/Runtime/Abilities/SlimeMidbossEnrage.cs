using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

/// <summary>같은 소환 세트의 상대가 전사했을 때만 생존자를 강화한다.</summary>
[DisallowMultipleComponent]
public sealed class SlimeMidbossEnrage : NetworkBehaviour, IMidbossCheckpoint
{
    // Inspector 설정과 제작 참조
    [SerializeField, Min(0f)] private float enragedMoveSpeed;

    // 상수와 공통 식별자
    internal const float TransitionDuration = .8f;
    internal const float BurstTime = .45f;

    // 실행 중 참조와 상태
    // 음수는 평상시, 0은 전환 완료, 양수는 필드 시계 기준 종료 시각입니다.
    private readonly NetworkVariable<double> _transitionEnd = new(-1d);
    private double _endsAt = -1d;
    private bool _waitingForAttack;
    private SlimeMidbossEnrage _partner;
    private EnemyHealth _health;
    private EnemyMovement _movement;
    private EnemyAbility _ability;

    internal Transform Partner => _partner != null ? _partner.transform : null;
    internal bool IsEnraged => _endsAt >= 0d;
    internal bool IsTransitioning => _endsAt > 0d && FieldSimulationTime.Seconds(this) < _endsAt;
    internal float EnrageElapsed => _endsAt == 0d ? TransitionDuration :
        Mathf.Max(0f, TransitionDuration + (float)(FieldSimulationTime.Seconds(this) - _endsAt));
    internal bool OpeningPending { get; private set; }

    /// <summary>광폭화 직후의 첫 공격을 다시 사용하지 않도록 예약을 해제한다.</summary>
    internal void ConsumeOpening() => OpeningPending = false;

    // Unity 생명주기
    /// <summary>체력과 이동 속도, 진행 중인 공격을 확인할 참조를 찾는다.</summary>
    private void Awake()
    {
        _health = GetComponent<EnemyHealth>();
        _movement = GetComponent<EnemyMovement>();
        _ability = GetComponent<EnemyAbility>();
    }

    // 상대 연결과 사망 처리
    /// <summary>같은 세트로 소환된 상대를 연결하고 사망 알림을 구독한다.</summary>
    internal void BindPartner(SlimeMidbossEnrage partner)
    {
        if (partner == null || partner == this || _partner != null || partner._partner != null ||
            IsEnraged || partner.IsEnraged || _health.IsDead || partner._health.IsDead ||
            TryGetComponent<SlimeKingSpikeAbility>(out _) == partner.TryGetComponent<SlimeKingSpikeAbility>(out _))
            return;

        _partner = partner;
        partner._partner = this;
        _health.Died += partner.OnPartnerDied;
        partner._health.Died += OnPartnerDied;
    }

    /// <summary>기존 상대의 사망 알림과 연결을 해제한다.</summary>
    private void Unbind()
    {
        if (_partner == null) return;
        _health.Died -= _partner.OnPartnerDied;
        _partner._health.Died -= OnPartnerDied;
        _partner._partner = null;
        _partner = null;
    }

    /// <summary>짝의 사망을 한 번만 처리하고, 이미 시작한 공격이 있으면 끝난 뒤 광폭화합니다.</summary>
    /// <param name="partner">사망 이벤트 또는 즉시 디스폰 시점에 전달받은 짝의 체력 컴포넌트입니다.</param>
    private void OnPartnerDied(EnemyHealth partner)
    {
        // 디스폰 중에 이미 연결을 해제했다면 뒤늦게 호출된 사망 이벤트는 무시합니다.
        if (_partner == null || _partner._health != partner) return;
        Unbind();
        if (_health.IsDead || !isActiveAndEnabled || (IsSpawned && !IsServer)) return;
        // 이미 예고한 피해와 애니메이션 이벤트는 끝까지 처리한다.
        _waitingForAttack = _ability.IsExecuting;
        if (!_waitingForAttack) BeginTransition();
    }

    // 광폭화 전환
    /// <summary>기존 공격이 끝나면 대기 중인 광폭화 전환을 시작한다.</summary>
    private void Update()
    {
        if (_waitingForAttack && !_health.IsDead && !_ability.IsExecuting && FieldSimulationTime.CanAdvance(this))
            BeginTransition();
    }

    /// <summary>전환 종료 시각을 정하고 광폭화 첫 공격을 예약한다.</summary>
    private void BeginTransition()
    {
        _waitingForAttack = false;
        OpeningPending = true;
        _ability.ResetCooldown();
        double end = FieldSimulationTime.Seconds(this) + TransitionDuration;
        if (IsSpawned) _transitionEnd.Value = end;
        else SetTransitionEnd(end);
    }

    // 네트워크 동기화와 복원
    /// <summary>현재 전환 상태를 적용하고 종료 시각의 변경을 구독한다.</summary>
    public override void OnNetworkSpawn()
    {
        if (IsServer) _transitionEnd.Value = _endsAt;
        SetTransitionEnd(_transitionEnd.Value);
        _transitionEnd.OnValueChanged += OnEnrageChanged;
    }

    /// <summary>서버가 전달한 전환 종료 시각을 반영한다.</summary>
    private void OnEnrageChanged(double previous, double current) => SetTransitionEnd(current);

    // 도약과 회피 도중의 모션은 취소하고 킹과 퀸이 별도로 보관한 공격 상태만 적용합니다.
    bool IMidbossCheckpoint.UsesStandardAttackState => false;

    /// <summary>실행기가 모든 적을 복구한 뒤 살아 있던 짝을 먼저 연결하고 공격과 광폭화 상태를 되돌립니다.</summary>
    /// <returns>복원 실패 시 새 개체의 논리 ID를 기준으로 실행할 동작입니다.</returns>
    MidbossRollback IMidbossCheckpoint.CaptureRollback()
    {
        var state = new RollbackState(this);
        return new MidbossRollback(restoreReferences: (actor, resolve) =>
        {
            var slime = actor.GetComponent<SlimeMidbossEnrage>();
            if (state.PartnerId != null)
                slime.BindPartner(resolve(state.PartnerId).GetComponent<SlimeMidbossEnrage>());
            state.Restore(slime);
        });
    }

    /// <summary>
    /// 생성기가 복원을 시작할 때만 만드는 임시 백업입니다. 실패 시 Core가 시계를 원래 시각으로
    /// 되돌린 뒤 새 개체에 적용하므로 기존 종료 시각을 그대로 사용하며 파일에는 기록하지 않습니다.
    /// </summary>
    private sealed class RollbackState
    {
        internal readonly string PartnerId;
        private readonly double _transitionEnd;
        private readonly bool _openingPending, _waitingForAttack;
        private readonly System.Action<SlimeKingSpikeAbility> _restoreKing;
        private readonly System.Action<SlimeQueenVolleyAbility> _restoreQueen;

        /// <summary>기존 개체가 사라지기 전에 광폭화와 실제 능력의 진행 상태를 보관합니다.</summary>
        internal RollbackState(SlimeMidbossEnrage slime)
        {
            _transitionEnd = slime._endsAt;
            _openingPending = slime.OpeningPending;
            _waitingForAttack = slime._waitingForAttack;
            if (slime.TryGetComponent<SlimeKingSpikeAbility>(out var king))
            {
                // BindPartner가 양쪽을 연결하므로 킹에서만 퀸의 논리 ID를 보관합니다.
                if (slime._partner != null && !slime._partner._health.IsDead)
                    PartnerId = slime._partner.GetComponent<SceneEntityIdentity>().EntityId.Value;
                _restoreKing = king.CaptureRollback();
            }
            else
                _restoreQueen = slime.GetComponent<SlimeQueenVolleyAbility>().CaptureRollback();
        }

        /// <summary>참조 복원이 끝난 새 개체에 이전 전투 상태를 적용하고 전환 시각을 클라이언트에 전달합니다.</summary>
        internal void Restore(SlimeMidbossEnrage slime)
        {
            slime.OpeningPending = _openingPending;
            slime._waitingForAttack = _waitingForAttack;
            if (slime.IsSpawned) slime._transitionEnd.Value = _transitionEnd;
            else slime.SetTransitionEnd(_transitionEnd);
            _restoreKing?.Invoke(slime.GetComponent<SlimeKingSpikeAbility>());
            _restoreQueen?.Invoke(slime.GetComponent<SlimeQueenVolleyAbility>());
        }
    }

    /// <summary>전환 종료 시각을 저장하고 광폭화 여부에 맞는 이동 속도를 적용한다.</summary>
    private void SetTransitionEnd(double end)
    {
        _endsAt = end;
        _movement.MoveSpeedOverride = IsEnraged ? enragedMoveSpeed : null;
    }

    /// <summary>디스폰 시 짝에게 사망 알림이 누락되지 않도록 처리하고 연결과 광폭화 상태를 초기화합니다.</summary>
    public override void OnNetworkDespawn()
    {
        _transitionEnd.OnValueChanged -= OnEnrageChanged;

        // 사망 페이드가 없으면 짝이 사망 이벤트를 받기 전에 디스폰됩니다.
        // 살아 있는 개체를 제거할 때는 광폭화가 발동하지 않도록 사망 여부를 확인합니다.
        if (_health != null && _health.IsDead && _partner != null)
            _partner.OnPartnerDied(_health);

        Unbind();
        _waitingForAttack = OpeningPending = false;
        SetTransitionEnd(-1d);
        base.OnNetworkDespawn();
    }

    /// <summary>파괴될 때 남아 있는 상대 연결을 해제한다.</summary>
    public override void OnDestroy()
    {
        Unbind();
        base.OnDestroy();
    }
}
