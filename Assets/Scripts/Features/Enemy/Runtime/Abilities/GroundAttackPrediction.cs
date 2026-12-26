using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>서버가 예고를 시작할 때만 이동을 예측한다. 원격 대상은 필드 시각에 따른 위치 변화를 사용한다.</summary>
internal struct GroundAttackPrediction
{
    internal const double SampleInterval = .1d;

    // 실행 중 참조와 상태
    private TargetableComponent _player;
    private Vector2 _position;
    private Vector2 _velocity;
    private double _sampleTime;

    // 외부 호출과 상태 변경
    /// <summary>같은 대상의 위치를 필드 시각에 따라 기록한다.</summary>
    internal void Observe(TargetableComponent target, double now)
    {
        if (target == null || target.TargetType != TargetType.Player || !target.CanBeTargeted)
        {
            this = default;
            return;
        }

        double elapsed = now - _sampleTime;
        if (target == _player && elapsed >= 0d && elapsed < SampleInterval) return;
        Vector2 position = target.transform.position;
        _velocity = target == _player && elapsed >= SampleInterval && elapsed <= .35d
            ? (position - _position) / (float)elapsed : Vector2.zero;
        _player = target;
        _position = position;
        _sampleTime = now;
    }

    /// <summary>물리 속도나 위치 변화에서 지면 공격을 예측할 보행 속도를 구한다.</summary>
    internal Vector2 Velocity(TargetableComponent target, double now)
    {
        if (target == null || target.TargetType != TargetType.Player ||
            (target.TryGetComponent<PlayerDash>(out var dash) && dash.IsDashing))
            return Vector2.zero;

        Vector2 velocity = target == _player && now - _sampleTime is >= 0d and <= .25d
            ? _velocity : Vector2.zero;
        if (target.TryGetComponent<Rigidbody2D>(out var body) && body.simulated &&
            body.bodyType == RigidbodyType2D.Dynamic)
        {
            // PlayerMovement가 물리 속도에 적용한 필드 배속을 되돌린다.
            float step = FieldSimulationTime.FixedDeltaTime(target);
            velocity = step > 0f ? body.linearVelocity * (Time.fixedDeltaTime / step) : Vector2.zero;
        }

        // 대시 마지막 물리 틱이나 원격 위치 보정을 일반 보행으로 외삽하지 않는다.
        float limit = target.TryGetComponent<PlayerMovement>(out var movement) ? movement.MoveSpeed * 1.1f : 24f;
        float speedSquared = velocity.sqrMagnitude;
        return speedSquared >= .25f && speedSquared <= limit * limit ? velocity : Vector2.zero;
    }
}
