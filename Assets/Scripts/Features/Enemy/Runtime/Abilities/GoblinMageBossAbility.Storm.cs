using UnityEngine;

// 광폭화 전용 마력 폭풍의 연속 발사와 마지막 마법진 폭발을 처리한다.
public sealed partial class GoblinMageBossAbility
{
    // 상수와 공통 식별자
    private const int StormOrbCount = 10;
    private const double StormCharge = 1.2d;
    private const double StormFinaleDelay = 3.2d;
    private const double StormWarning = .8d;
    private const double StormOuterWarning = .6d;
    internal const double StormRecovery = 1.5d;
    private const float MaxStormCooldown = 14f;

    // Inspector 설정과 제작 참조
    [Header("마력 폭풍")]
    [SerializeField, Range(0f, MaxStormCooldown)] private float firstStormDelay = 4f;
    [SerializeField, Range(.1f, MaxStormCooldown)] private float stormCooldown = 14f;
    [SerializeField, Min(1)] private int stormOrbDamage = 12;
    [SerializeField, Min(1)] private int stormFinaleDamage = 36;

    // 실행 중 참조와 상태
    private double _stormReadyAt;
    private double _stormFinaleAt;
    private double _stormRecoveryUntil;
    private bool StormActive => _stormFinaleAt > 0d || _stormRecoveryUntil > 0d;

    /// <summary>광폭화 중 다른 마법구가 남아 있지 않고 재사용 시간이 지났는지 확인한다.</summary>
    private bool StormReady(double now) => IsEnraged && !StormActive && !_orbit.Active && now >= _stormReadyAt;

    [SerializeField] private Sprite[] stormFrames;
    [SerializeField] private Sprite[] blinkFrames;

    // 마력 폭풍 시전과 종료
    /// <summary>발사 간격을 0.28초부터 0.12초까지 0.02초씩 줄여 시전 3초에 마지막 탄을 발사한다.</summary>
    private static double StormShotTime(int index) => StormCharge + index * (.28d - .01d * (index - 1));

    /// <summary>마력 폭풍의 회전을 시작하고 마지막 폭발을 준비할 시각을 정한다.</summary>
    private void StartStorm(double now)
    {
        _stormReadyAt = now + stormCooldown;
        _stormFinaleAt = now + StormFinaleDelay;
        _completedSingleShots = 0;
        Vector2 aim = TryGetPlayerPosition(out var player) ? player - (Vector2)transform.position : Vector2.down;
        _orbit = new Orbit
        {
            StartedAt = now, Total = StormOrbCount, Remaining = StormOrbCount,
            StormRow = GoblinMageStormVisual.DirectionRow(aim)
        };
        _presentation?.SyncMageOrbit(_orbit);
    }

    /// <summary>남은 마법구와 마지막 폭발을 취소하고 후딜에 들어간다.</summary>
    private void CancelStorm(double now)
    {
        ClearOrbit();
        _stormFinaleAt = 0d;
        _stormRecoveryUntil = now + StormRecovery;
    }

    /// <summary>회전탄 발사를 마치면 외곽 네 곳과 중앙의 폭발을 예고하고 후딜을 처리한다.</summary>
    private void AdvanceStorm(double now)
    {
        if (_stormRecoveryUntil > 0d)
        {
            if (now >= _stormRecoveryUntil)
            {
                _stormRecoveryUntil = 0d;
                ClearOrbit();
            }
            return;
        }
        // 마지막 구체가 발사될 때까지 기다린 뒤 피날레 예고 시점의 플레이어 위치를 사용한다.
        if (_stormFinaleAt <= 0d || _orbit.Active) return;
        if (!TryGetPlayerPosition(out var player))
        {
            CancelStorm(now);
            return;
        }
        if (now < _stormFinaleAt) return;
        _stormFinaleAt = 0d;
        TryGetTarget(out var target);
        Vector2 velocity = _playerMotion.Velocity(target, now);
        Vector2 forward = velocity.sqrMagnitude > 4f ? velocity.normalized : (player - (Vector2)transform.position).normalized;
        if (forward == Vector2.zero) forward = Vector2.up;
        float distance = Mathf.Clamp(velocity.magnitude * (float)StormOuterWarning, 6.5f, 9.5f);
        Vector2 side = Vector2.Perpendicular(forward);

        // 진행 방향 기준 네 방향을 막고 대각선은 비워 둔다. 중앙은 마지막에 폭발한다.
        _nextCircleIndex = 0;
        _circles = new MageCirclePatternState { Enraged = true, Storm = true, StartedAt = now };
        _circles.Warnings.Add(new MageCircleWarning { Center = player + forward * distance });
        _circles.Warnings.Add(new MageCircleWarning { Center = player + side * distance });
        _circles.Warnings.Add(new MageCircleWarning { Center = player - side * distance });
        _circles.Warnings.Add(new MageCircleWarning { Center = player - forward * distance });
        _circles.Warnings.Add(new MageCircleWarning { Center = player, BlastOffset = StormWarning - StormOuterWarning });
        _circles.Count = _circles.Announced;
        _presentation?.SyncMageCircles(_circles);
        // 프레임 지연 시에도 본체가 지팡이를 찍는 시각을 실제 중앙 폭발에 맞춘다.
        _orbit.StormImpactAt = _circles.BlastAt(_circles.Count - 1);
        _presentation?.SyncMageOrbit(_orbit);
        _stormRecoveryUntil = _orbit.StormImpactAt + StormRecovery;
    }
}
