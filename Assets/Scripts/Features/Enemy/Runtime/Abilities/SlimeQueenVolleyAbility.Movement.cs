using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;

// 공격 사이에 퀸이 킹과 다른 방향에서 공격할 수 있도록 회피 경로를 정한다.
public sealed partial class SlimeQueenVolleyAbility
{
    // Inspector 설정과 제작 참조
    [Header("회피")]
    [SerializeField, Range(.1f, 3f)] private float dodgeCooldown = 3f;
    private const float DodgeDuration = .74f;

    // 실행 중 참조와 상태
    private double _dodgeReadyAt;
    private double _dodgeStartedAt;
    private Vector2 _dodgeOrigin, _dodgeOffset;
    private NavMeshAgent _dodgeAgent;
    private EnemyAnimation _dodgeAnimation;
    private bool _dodging;
    internal double DodgeRemaining => System.Math.Max(0d, _dodgeReadyAt - FieldSimulationTime.Seconds(this));

    /// <summary>남은 대기시간으로 다음 회피 가능 시각을 복원한다.</summary>
    internal void RestoreDodge(double remaining) => _dodgeReadyAt = FieldSimulationTime.Seconds(this) + remaining;
    public override bool ControlsMovement => _dodging;

    // 내부 처리
    /// <summary>플레이어와의 거리와 킹의 위치를 기준으로 물러날 방향과 거리를 구한다.</summary>
    private static Vector2 DodgeOffset(Vector2 away, Vector2 partnerOffset, bool alternate)
    {
        bool retreat = away.sqrMagnitude < 25f;
        away = away.sqrMagnitude < .001f ? Vector2.up : away.normalized;
        Vector2 side = Vector2.Perpendicular(away);
        if ((Vector2.Dot(side, partnerOffset) > 0f) != alternate) side = -side;
        return retreat ? away * 4.8f + side * 1.5f : side * 3.5f + away * 1.5f;
    }

    /// <summary>공격 대기 중 킹과 다른 쪽에서 공격할 수 있도록 회피 경로를 찾는다.</summary>
    private void TryStartDodge(double now)
    {
        if (now < _dodgeReadyAt || !IsOnCooldown || !TryGetTarget(out var player) ||
            player.TargetType != TargetType.Player || !player.CanBeTargeted ||
            !TryGetComponent(out _dodgeAgent) || !_dodgeAgent.isActiveAndEnabled || !_dodgeAgent.isOnNavMesh)
            return;

        _dodgeOrigin = transform.position;
        Vector2 away = _dodgeOrigin - (Vector2)player.transform.position;
        if (away.sqrMagnitude >= 81f) return;
        Vector2 partnerOffset = _enrage != null && _enrage.Partner != null
            ? (Vector2)_enrage.Partner.position - _dodgeOrigin : Vector2.zero;

        _dodgeReadyAt = now + .35d;
        for (int i = 0; i < 2; i++)
        {
            Vector2 offset = DodgeOffset(away, partnerOffset, i != 0);
            if (!NavMesh.SamplePosition(_dodgeOrigin + offset, out var hit, .45f,
                    GetComponent<EnemyMovement>().GetNavigationFilter(gameObject.scene)) ||
                _dodgeAgent.Raycast(hit.position, out _)) continue;
            _dodgeOffset = (Vector2)hit.position - _dodgeOrigin;
            _dodgeAgent.ResetPath();
            _dodgeAgent.isStopped = true;
            _dodgeStartedAt = now;
            _dodgeReadyAt = now + dodgeCooldown;
            _dodging = true;
            _dodgeAnimation = GetComponent<EnemyAnimation>();
            _dodgeAnimation.SetFacingDirection(_dodgeOffset.normalized);
            _dodgeAnimation.PlayMovementAnimation(1f, 1f);
            return;
        }
    }

    /// <summary>회피 시작점에서 경과 시간에 맞춰 목표 지점까지 이동한다.</summary>
    private void FixedUpdate()
    {
        if (!_dodging || !CanAdvanceAbility) return;
        if (_dodgeAgent == null || !_dodgeAgent.isActiveAndEnabled || !_dodgeAgent.isOnNavMesh)
        {
            StopDodge();
            return;
        }
        float progress = (float)(FieldSimulationTime.Seconds(this) - _dodgeStartedAt) / DodgeDuration;
        Vector2 point = _dodgeOrigin + _dodgeOffset * Mathf.SmoothStep(0f, 1f, progress);
        _dodgeAgent.Move(point - (Vector2)_dodgeAgent.nextPosition);
        if (progress >= 1f) StopDodge();
    }

    /// <summary>회피 이동을 마치고 일반 이동으로 돌아간다.</summary>
    private void StopDodge()
    {
        if (_dodging && _dodgeAnimation != null) _dodgeAnimation.StopMovementAnimation();
        _dodging = false;
    }
}
