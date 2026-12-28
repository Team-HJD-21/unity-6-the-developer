using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// 마법진 위치를 차례로 확정하고 예고한 순서대로 폭발시킨다.
public sealed partial class GoblinMageBossAbility
{
    // Inspector 설정과 제작 참조
    [Header("마법진")]
    [SerializeField, Min(1)] private int circleDamage = 24;
    [SerializeField] private MageCircleVisual circlePrefab;
    [SerializeField] private Sprite[] circleFrames;

    // 실행 중 참조와 상태
    private readonly HashSet<TargetableComponent> _circleVictims = new();
    private CircleCast _circles;
    private int _nextCircleIndex;
    private MageCircleVisual _circleVisual;

    // 순간이동 직후에는 3발이 준비돼 있다. 후속 2발 뒤 시작한 원은 타깃을 잃어 하나만 남아도 끝까지 기다린다.
    private bool CirclesBlockAttack => _nextCircleIndex < _circles.Count &&
        !(_circles.Enraged && _circles.Count == 1 && _completedSingleShots == singleShotsBeforeSpread);

    // 마법진 배치와 폭발 시각
    /// <summary>마법진 한 곳의 중심과 첫 폭발로부터의 시간차를 보관한다.</summary>
    internal struct CircleWarning
    {
        public Vector2 Center;
        // 첫 폭발 기준의 시간차. 기존 저장본도 모든 원의 예고 시간이 같아 이 값과 일치한다.
        public double BlastOffset;
    }

    /// <summary>서버가 예고를 마친 위치와 폭발 시각만 각 화면에 전달한다.</summary>
    internal struct CircleCast : INetworkSerializeByMemcpy
    {
        internal const float Radius = 1.65f;
        private const float MaxLead = 5.5f;
        private const float FlankOffset = 2.4f;
        public bool Storm;
        public bool Blink;
        public byte BlinkSourceRow;
        public byte BlinkArrivalRow;

        /// <summary>마력 폭풍의 마지막 중앙 폭발인지 확인한다.</summary>
        internal bool IsStormFinale(int index) => Storm && index == Count - 1;

        /// <summary>중앙 폭발과 일반 마법진에 각각 적용할 반경을 구한다.</summary>
        internal float BlastRadius(int index) => IsStormFinale(index) ? 4f : Radius;
        private double FirstWarning => Storm ? StormOuterWarning : Enraged ? .75d : .9d;
        internal double FollowUpWarning => Enraged ? .3d : .35d;

        /// <summary>시전 종류와 폭발 순서에 따라 각 원의 예고 시간을 구한다.</summary>
        internal double WarningDuration(int index) => Storm ? FirstWarning + Warnings[index].BlastOffset :
            index == 0 ? FirstWarning : FollowUpWarning;
        internal const double Interval = .2d;
        internal const double Afterglow = .55d;
        internal const int MinCount = 3;
        internal const int MaxCount = 5;

        public FixedList128Bytes<CircleWarning> Warnings;
        public int Count;
        public bool Enraged;
        public double StartedAt;

        internal int Announced => Warnings.Length;
        internal double Duration => Warnings[Announced - 1].BlastOffset + FirstWarning + Afterglow;

        /// <summary>첫 예고 시각에 각 원의 지연 시간을 더해 폭발 시각을 구한다.</summary>
        internal double BlastAt(int index) => StartedAt + FirstWarning + Warnings[index].BlastOffset;

        /// <summary>이미 예고한 원의 중심을 반환한다.</summary>
        internal Vector2 Position(int index) => Warnings[index].Center;

        /// <summary>이번에 예고할 원의 중심과 폭발 시각을 확정한다.</summary>
        internal void Announce(Vector2 player, Vector2 velocity, double now)
        {
            // 첫 원은 발밑에 고정하고, 후속 원은 짧은 예고 구간만 앞질러 조준한다.
            Vector2 center = Announced == 0 ? player : FindFollowUpCenter(player, velocity);
            double offset = Announced == 0 ? 0d : now - StartedAt + FollowUpWarning - FirstWarning;
            Warnings.Add(new CircleWarning { Center = center, BlastOffset = offset });
        }

        /// <summary>플레이어의 진행 경로와 양옆에서 앞선 원과 겹치지 않는 위치를 찾는다.</summary>
        private Vector2 FindFollowUpCenter(Vector2 player, Vector2 velocity)
        {
            Vector2 lead = Vector2.ClampMagnitude(velocity * (float)FollowUpWarning, MaxLead);
            // 2·4번은 직진 경로, 3·5번은 진행 방향 기준 왼쪽과 오른쪽을 차례로 압박한다.
            if (Announced is 2 or 4 && velocity.sqrMagnitude > 4f)
            {
                Vector2 side = Vector2.Perpendicular(lead.normalized) * (Announced == 2 ? FlankOffset : -FlankOffset);
                Vector2 flank = player + Vector2.ClampMagnitude(lead + side, MaxLead);
                if (!Overlaps(flank)) return flank;
            }
            Vector2 predicted = player + lead;
            if (!Overlaps(predicted)) return predicted;

            // 감속으로 직전 원과 조금 겹치면 경로를 따라 최소한만 옮긴다.
            Vector2 previous = Position(Announced - 1);
            Vector2 travel = predicted - previous;
            if (travel.sqrMagnitude >= Radius * Radius && travel.sqrMagnitude < 4f * Radius * Radius)
            {
                Vector2 adjusted = previous + travel.normalized * (Radius * 2f + .01f);
                if ((adjusted - player).sqrMagnitude <= MaxLead * MaxLead && !Overlaps(adjusted))
                    return adjusted;
            }

            // 중복을 피할 때도 예측 지점이 아닌 플레이어를 중심으로 빈 공간을 찾는다.
            float heading = lead == Vector2.zero ? Announced * 2.4f : Mathf.Atan2(lead.y, lead.x);
            Vector2 closest = predicted;
            float bestError = float.PositiveInfinity;
            for (int ring = 0; ring < 2; ring++)
            {
                float distance = ring == 0 ? Radius * 2f + .25f : MaxLead;
                int samples = ring == 0 ? 8 : 24;
                for (int i = 0; i < samples; i++)
                {
                    float angle = heading + i * 2f * Mathf.PI / samples;
                    Vector2 candidate = player + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
                    float error = (candidate - predicted).sqrMagnitude;
                    if (error >= bestError || Overlaps(candidate)) continue;
                    if (lead == Vector2.zero) return candidate;
                    closest = candidate;
                    bestError = error;
                }
            }
            return closest;
        }

        /// <summary>후보 위치가 앞서 예고한 마법진과 겹치는지 확인한다.</summary>
        private bool Overlaps(Vector2 point)
        {
            for (int i = 0; i < Announced; i++)
                if ((Position(i) - point).sqrMagnitude < Radius * Radius * 4f) return true;
            return false;
        }
    }

    // 내부 처리
    /// <summary>광폭화 순간이동의 출발 위치에 마법진을 남긴다.</summary>
    private void StartBlinkCircle(Vector2 previous, Vector2 player, double now)
    {
        _circles = new CircleCast
        {
            Count = 1, Enraged = true, Blink = true, StartedAt = now,
            BlinkSourceRow = GoblinMageStormVisual.DirectionRow(player - previous),
            BlinkArrivalRow = GoblinMageStormVisual.DirectionRow(player - (Vector2)transform.position)
        };
        _nextCircleIndex = 0;
        _circles.Announce(previous, Vector2.zero, now);
        _presentation?.SyncMageCircles(_circles);
    }

    /// <summary>첫 마법진을 예고하고 이번 시전의 폭발 횟수를 정한다.</summary>
    private void StartCircles(Vector2 player, double now)
    {
        if (AttackRandom is { IsAvailable: false }) return;
        _circles = new CircleCast
        {
            Enraged = IsEnraged, StartedAt = now,
            Count = IsEnraged ? CircleCast.MaxCount :
                AttackRandom?.NextInt(CircleCast.MinCount, CircleCast.MaxCount + 1) ??
                Random.Range(CircleCast.MinCount, CircleCast.MaxCount + 1)
        };
        _nextCircleIndex = 0;
        _circles.Announce(player, Vector2.zero, now);
        _presentation?.SyncMageCircles(_circles);
    }

    /// <summary>후속 위치를 차례로 예고하고 폭발 시각이 된 원마다 피해를 적용한다.</summary>
    private void AdvanceCircles(double now)
    {
        if (_circles.Count == 0 || !CanAdvanceAbility) return;
        if (_circles.Announced < _circles.Count &&
            now + _circles.FollowUpWarning >= _circles.BlastAt(_circles.Announced - 1) + CircleCast.Interval)
        {
            // 프레임이 늦어져도 새로 표시한 원에는 온전한 회피 시간을 준다.
            if (TryGetTarget(out var target) && target.CanBeTargeted && target.TargetType == TargetType.Player)
                _circles.Announce(target.transform.position, _playerMotion.Velocity(target, now), now);
            else
                // 대상을 잃으면 추가 예고만 중단하고, 이미 표시한 원은 예약한 위치에서 폭발시킨다.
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
            // 같은 원에 콜라이더가 여러 개 닿아도 한 번만 맞는다. 다음 원은 별도 타격으로 판정한다.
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
    /// <summary>화면에 전달된 위치와 시각에 맞춰 마법진과 폭발을 표시한다.</summary>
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

    /// <summary>남은 폭발과 화면에 표시한 마법진을 정리한다.</summary>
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
