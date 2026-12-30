using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>MoveToTarget 동안 경로 코너를 향해 Wander 조향을 적용합니다.</summary>
internal sealed class AllyPlayerMovement
{
    private const float WanderAngle = 14f;
    private const float WanderFrequency = 1.8f;
    private const float TurnDegreesPerSecond = 540f;

    private readonly PlayerMovement _playerMovement;
    private readonly Rigidbody2D _body;
    private readonly PlayerControlState _controls;
    private readonly PlayerDirectionalColliders _colliders;
    private readonly PlayerSlowEffects _slowEffects;
    private readonly PlayerPrecisionShotSkill _precision;
    private readonly AllyPlayerNavigation _navigation;
    private Vector2 _waypoint;
    private Vector2 _heading;
    private bool _ownsMovement;

    internal AllyPlayerMovement(GameObject owner, AllyPlayerNavigation navigation)
    {
        _navigation = navigation;
        _playerMovement = owner.GetComponent<PlayerMovement>();
        _body = owner.GetComponent<Rigidbody2D>();
        _controls = owner.GetComponent<PlayerControlState>();
        _colliders = owner.GetComponent<PlayerDirectionalColliders>();
        _slowEffects = owner.GetComponent<PlayerSlowEffects>();
        _precision = owner.GetComponent<PlayerPrecisionShotSkill>();
    }

    internal void SteerTowards(Vector2 waypoint)
    {
        if (_body == null || _playerMovement == null) return;
        if (!_ownsMovement)
        {
            if (!_playerMovement.enabled) return;
            _playerMovement.enabled = false;
            _ownsMovement = true;
        }
        _waypoint = waypoint;
    }

    internal void FixedTick()
    {
        if (!_ownsMovement) return;
        float step = FieldSimulationTime.FixedDeltaTime(_playerMovement);
        if (step <= 0f || !_playerMovement.CanMove || (_controls != null && !_controls.CanMove) ||
            (_precision != null && _precision.IsAiming))
        {
            _body.linearVelocity = Vector2.zero;
            _heading = Vector2.zero;
            return;
        }

        Vector2 position = _body.position;
        Vector2 feet = _colliders != null
            ? position + (_colliders.GroundPosition - (Vector2)_playerMovement.transform.position)
            : position;
        Vector2 toWaypoint = _waypoint - position;
        float distance = toWaypoint.magnitude;
        float travel = Mathf.Min(distance, _playerMovement.MoveSpeed * (_slowEffects?.SpeedMultiplier ?? 1f) * step);
        if (travel <= 0f)
        {
            _body.linearVelocity = Vector2.zero;
            return;
        }

        Vector2 forward = toWaypoint / distance;
        // 부드럽게 변화하는 Wander 각도를 경로 방향에 더하고 코너에 가까워지면 줄입니다.
        float time = (float)FieldSimulationTime.Seconds(_playerMovement);
        float noise = Mathf.Clamp(Mathf.PerlinNoise(time * WanderFrequency, 0.37f) * 2f - 1f, -1f, 1f);
        float angle = noise * WanderAngle * Mathf.Clamp01((distance - .18f) / 1.2f);
        Vector2 desired = Quaternion.Euler(0f, 0f, angle) * forward;
        Vector2 heading = _heading == Vector2.zero ? desired : (Vector2)(Quaternion.Euler(0f, 0f,
            Mathf.Clamp(Vector2.SignedAngle(_heading, desired), -TurnDegreesPerSecond * step, TurnDegreesPerSecond * step)) * _heading);
        Vector2 displacement = heading * travel;
        if (Vector2.Dot(heading, forward) < .85f ||
            !_navigation.CanWanderStep(position, feet, position + displacement))
        {
            displacement = forward * travel;
            if (!_navigation.CanFollowRouteStep(position, position + displacement))
                displacement = Vector2.zero;
        }

        _heading = displacement.normalized;
        _body.linearVelocity = displacement / Time.fixedDeltaTime;
    }

    internal void Release()
    {
        if (!_ownsMovement) return;
        _ownsMovement = false;
        _heading = Vector2.zero;
        if (_body != null) _body.linearVelocity = Vector2.zero;
        if (_playerMovement != null) _playerMovement.enabled = true;
    }
}
