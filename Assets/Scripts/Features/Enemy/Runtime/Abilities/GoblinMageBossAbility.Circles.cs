using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// 서버가 마법진 위치를 차례로 확정하고 예고한 시각에 피해를 적용합니다.
// MidbossPresentation이 확정된 패턴을 전달하면 각 화면이 동일한 위치와 시각으로 예고와 폭발을 표시합니다.
public sealed partial class GoblinMageBossAbility
{
    // Inspector 설정과 제작 참조
    [Header("마법진")]
    [SerializeField, Min(1)] private int circleDamage = 24;
    [SerializeField] private MageCircleVisual circlePrefab;
    [SerializeField] private Sprite[] circleFrames;

    // 실행 중 참조와 상태
    private readonly HashSet<TargetableComponent> _circleVictims = new();
    private MageCirclePatternState _circles;
    private int _nextCircleIndex;
    private MageCircleVisual _circleVisual;

    // 순간이동 직후에는 3발이 준비돼 있습니다. 후속 2발 뒤 시작한 원은 타깃을 잃어 하나만 남아도 끝까지 기다립니다.
    private bool CirclesBlockAttack => _nextCircleIndex < _circles.Count &&
        !(_circles.Enraged && _circles.Count == 1 && _completedSingleShots == singleShotsBeforeSpread);

    // [마법진 배치와 폭발 시각]
    private const float MaxLead = 5.5f;
    private const float FlankOffset = 2.4f;

    /// <summary>마법진 하나의 월드 좌표와 첫 폭발을 기준으로 한 시간차(초)를 보관합니다.</summary>
    internal struct MageCircleWarning
    {
        public Vector2 Center;
        public double BlastOffset;
    }

    /// <summary>일반 마법진, 순간이동 잔상과 마력 폭풍의 시전 상태를 동기화합니다.
    /// Count는 계획한 전체 개수이며, 실제 판정과 표시에는 서버가 Warnings에 공개한 원만 사용합니다.</summary>
    internal struct MageCirclePatternState : INetworkSerializeByMemcpy
    {
        internal const float Radius = 1.65f;
        public bool Storm;
        public bool Blink;
        public byte BlinkSourceRow;
        public byte BlinkArrivalRow;

        /// <summary>마력 폭풍의 마지막 중앙 폭발인지 확인합니다.</summary>
        internal bool IsStormFinale(int index) => Storm && index == Count - 1;

        /// <summary>중앙 폭발과 일반 마법진에 각각 적용할 반경을 구합니다.</summary>
        internal float BlastRadius(int index) => IsStormFinale(index) ? 4f : Radius;
        private double FirstWarning => Storm ? StormOuterWarning : Enraged ? .75d : .9d;
        internal double FollowUpWarning => Enraged ? .3d : .35d;

        /// <summary>시전 종류와 폭발 순서에 따라 각 원의 예고 시간을 구합니다.</summary>
        internal double WarningDuration(int index) => Storm ? FirstWarning + Warnings[index].BlastOffset :
            index == 0 ? FirstWarning : FollowUpWarning;
        internal const double Interval = .2d;
        internal const double Afterglow = .55d;
        internal const int MinCount = 3;
        internal const int MaxCount = 5;

        public FixedList128Bytes<MageCircleWarning> Warnings;
        public int Count;
        public bool Enraged;
        public double StartedAt;

        internal int Announced => Warnings.Length;
        internal double Duration => Warnings[Announced - 1].BlastOffset + FirstWarning + Afterglow;

        /// <summary>첫 예고 시각에 각 원의 지연 시간을 더해 폭발 시각을 구합니다.</summary>
        internal double BlastAt(int index) => StartedAt + FirstWarning + Warnings[index].BlastOffset;

        /// <summary>이미 예고한 원의 중심을 반환합니다.</summary>
        internal Vector2 Position(int index) => Warnings[index].Center;

        /// <summary>서버가 선택한 위치에 예고를 추가하고 첫 폭발 기준의 시간차를 기록합니다.</summary>
        /// <param name="center">확정된 마법진의 월드 좌표입니다.</param>
        /// <param name="now">예고를 시작한 필드 시각(초)입니다.</param>
        internal void Announce(Vector2 center, double now)
        {
            double offset = Announced == 0 ? 0d : now - StartedAt + FollowUpWarning - FirstWarning;
            Warnings.Add(new MageCircleWarning { Center = center, BlastOffset = offset });
        }
    }

    /// <summary>플레이어의 진행 경로와 양옆에서 앞선 원과 겹치지 않는 위치를 찾습니다.</summary>
    /// <param name="player">대상 플레이어의 현재 월드 좌표입니다.</param>
    /// <param name="velocity">초당 월드 단위로 측정한 이동 속도입니다.</param>
    /// <returns>앞선 예고를 피한 지점이며 후보가 없으면 원래 예측 지점을 사용합니다.</returns>
    private Vector2 FindFollowUpCenter(Vector2 player, Vector2 velocity)
    {
        const float radiusSquared = MageCirclePatternState.Radius * MageCirclePatternState.Radius;
        Vector2 lead = Vector2.ClampMagnitude(velocity * (float)_circles.FollowUpWarning, MaxLead);
        // 2·4번은 직진 경로, 3·5번은 진행 방향 기준 왼쪽과 오른쪽을 차례로 압박합니다.
        if (_circles.Announced is 2 or 4 && velocity.sqrMagnitude > 4f)
        {
            Vector2 side = Vector2.Perpendicular(lead.normalized) * (_circles.Announced == 2 ? FlankOffset : -FlankOffset);
            Vector2 flank = player + Vector2.ClampMagnitude(lead + side, MaxLead);
            if (!OverlapsAnnouncedCircle(flank)) return flank;
        }
        Vector2 predicted = player + lead;
        if (!OverlapsAnnouncedCircle(predicted)) return predicted;

        // 감속으로 직전 원과 조금 겹치면 경로를 따라 최소한만 옮깁니다.
        Vector2 previous = _circles.Position(_circles.Announced - 1);
        Vector2 travel = predicted - previous;
        if (travel.sqrMagnitude >= radiusSquared && travel.sqrMagnitude < 4f * radiusSquared)
        {
            Vector2 adjusted = previous + travel.normalized * (MageCirclePatternState.Radius * 2f + .01f);
            if ((adjusted - player).sqrMagnitude <= MaxLead * MaxLead && !OverlapsAnnouncedCircle(adjusted))
                return adjusted;
        }

        // 중복을 피할 때도 예측 지점이 아닌 플레이어를 중심으로 빈 공간을 찾습니다.
        float heading = lead == Vector2.zero ? _circles.Announced * 2.4f : Mathf.Atan2(lead.y, lead.x);
        Vector2 closest = predicted;
        float bestError = float.PositiveInfinity;
        for (int ring = 0; ring < 2; ring++)
        {
            float distance = ring == 0 ? MageCirclePatternState.Radius * 2f + .25f : MaxLead;
            int samples = ring == 0 ? 8 : 24;
            for (int i = 0; i < samples; i++)
            {
                float angle = heading + i * 2f * Mathf.PI / samples;
                Vector2 candidate = player + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                float error = (candidate - predicted).sqrMagnitude;
                if (error >= bestError || OverlapsAnnouncedCircle(candidate)) continue;
                if (lead == Vector2.zero) return candidate;
                closest = candidate;
                bestError = error;
            }
        }
        return closest;
    }

    /// <summary>후보 위치가 앞서 예고한 마법진과 겹치는지 확인합니다.</summary>
    /// <param name="point">다음 예고의 후보 월드 좌표입니다.</param>
    /// <returns>이미 공개한 원과 면적이 겹치면 true입니다.</returns>
    private bool OverlapsAnnouncedCircle(Vector2 point)
    {
        const float radiusSquared = MageCirclePatternState.Radius * MageCirclePatternState.Radius;
        for (int i = 0; i < _circles.Announced; i++)
            if ((_circles.Position(i) - point).sqrMagnitude < radiusSquared * 4f) return true;
        return false;
    }

    // 내부 처리
    /// <summary>광폭화 순간이동의 출발 위치에 마법진을 남깁니다.</summary>
    private void StartBlinkCircle(Vector2 previous, Vector2 player, double now)
    {
        _circles = new MageCirclePatternState
        {
            Count = 1, Enraged = true, Blink = true, StartedAt = now,
            BlinkSourceRow = GoblinMageStormVisual.DirectionRow(player - previous),
            BlinkArrivalRow = GoblinMageStormVisual.DirectionRow(player - (Vector2)transform.position)
        };
        _nextCircleIndex = 0;
        _circles.Announce(previous, now);
        _presentation?.SyncMageCircles(_circles);
    }

    /// <summary>첫 마법진을 예고하고 이번 시전의 폭발 횟수를 정합니다.</summary>
    private void StartCircles(Vector2 player, double now)
    {
        if (AttackRandom is { IsAvailable: false }) return;
        _circles = new MageCirclePatternState
        {
            Enraged = IsEnraged, StartedAt = now,
            Count = IsEnraged ? MageCirclePatternState.MaxCount :
                AttackRandom?.NextInt(MageCirclePatternState.MinCount, MageCirclePatternState.MaxCount + 1) ??
                Random.Range(MageCirclePatternState.MinCount, MageCirclePatternState.MaxCount + 1)
        };
        _nextCircleIndex = 0;
        _circles.Announce(player, now);
        _presentation?.SyncMageCircles(_circles);
    }

    /// <summary>후속 위치를 차례로 예고하고 폭발 시각이 된 원마다 피해를 적용합니다.</summary>
    private void AdvanceCircles(double now)
    {
        if (_circles.Count == 0 || !CanAdvanceAbility) return;
        if (_circles.Announced < _circles.Count &&
            now + _circles.FollowUpWarning >= _circles.BlastAt(_circles.Announced - 1) + MageCirclePatternState.Interval)
        {
            // 프레임이 늦어져도 새로 표시한 원에는 온전한 회피 시간을 줍니다.
            if (TryGetTarget(out var target) && target.CanBeTargeted && target.TargetType == TargetType.Player)
            {
                Vector2 center = FindFollowUpCenter(target.transform.position, _playerMotion.Velocity(target, now));
                _circles.Announce(center, now);
            }
            else
                // 대상을 잃으면 추가 예고만 중단하고, 이미 표시한 원은 예약한 위치에서 폭발시킵니다.
                _circles.Count = _circles.Announced;
            _presentation?.SyncMageCircles(_circles);
        }
        while (_nextCircleIndex < _circles.Announced && now >= _circles.BlastAt(_nextCircleIndex) && CanAdvanceAbility)
        {
            int index = _nextCircleIndex++;
            Vector2 center = _circles.Position(index);
            int damage = _circles.IsStormFinale(index) ? stormFinaleDamage : circleDamage;
            float radius = _circles.BlastRadius(index);
            float radiusSquared = radius * radius;
            // 같은 원에 콜라이더가 여러 개 닿아도 한 번만 맞습니다. 다음 원은 별도 타격으로 판정합니다.
            _circleVictims.Clear();
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, radius, EnemyAreaTargetRules.PlayerFeetFilter, _playerHits);
            var attacker = GetComponentInParent<EnemyHealth>();
            foreach (Collider2D hit in _playerHits)
            {
                if (!CanAdvanceAbility) return;
                if (!TryGetFieldPlayer(hit, out var player) ||
                    !EnemyAreaTargetRules.IsHitByGroundCircle(player, hit, center, radiusSquared) || !_circleVictims.Add(player)) continue;
                player.TryApplyDamage(damage, attacker);
            }
        }

        if (_circles.Count > 0 && _circles.Announced == _circles.Count && now >= _circles.StartedAt + _circles.Duration)
            ClearCircles();
    }

    // 마법진 표시와 정리
    /// <summary>화면에 전달된 위치와 시각에 맞춰 마법진과 폭발을 표시합니다.</summary>
    private void DrawCircles()
    {
        var cast = UseRemotePresentation ? _presentation.MageCircles : _circles;
        if (cast.Count == 0 || circlePrefab == null)
        {
            if (_circleVisual != null) _circleVisual.Hide();
            return;
        }

        if (_circleVisual == null)
        {
            _circleVisual = Instantiate(circlePrefab, transform, false);
            _circleVisual.name = "Mage Magic Circles";
            _circleVisual.Initialize(circleFrames);
        }
        _circleVisual.Draw(cast, FieldSimulationTime.Seconds(this));
    }

    /// <summary>남은 폭발과 화면에 표시한 마법진을 정리합니다.</summary>
    private void ClearCircles()
    {
        if (_circles.Count > 0)
        {
            _circles = default;
            _nextCircleIndex = 0;
            _circleVictims.Clear();
            _presentation?.SyncMageCircles(default);
        }
        if (_circleVisual != null) _circleVisual.Hide();
    }
}
