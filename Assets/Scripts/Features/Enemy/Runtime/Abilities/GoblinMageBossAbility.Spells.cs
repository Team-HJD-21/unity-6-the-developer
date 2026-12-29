using System;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

// 순간이동과 회전 마법구를 처리하고 주문의 저장과 복원을 담당한다.
public sealed partial class GoblinMageBossAbility : IMidbossCheckpoint
{
    internal IRandomSource AttackRandom { get; set; }

    // 이전 체크포인트의 순간이동 대기시간 상한을 유지한다.
    private const float MaxBlinkCooldown = 8f;

    // Inspector 설정과 제작 참조
    [Header("순간이동")]
    [SerializeField, Range(.1f, MaxBlinkCooldown)] private float blinkCooldown = 6f;
    [SerializeField, Range(.1f, MaxBlinkCooldown)] private float enragedBlinkCooldown = 4f;
    [SerializeField, Min(.1f)] private float retreatDistance = 6f;
    [SerializeField, Min(.1f)] private float blinkRange = 33f;
    [SerializeField, Min(0f)] private float maxOrbLead = 12f;
    [SerializeField] private SpriteRenderer orbitOrbPrefab;

    // 상수와 공통 식별자
    private const int OrbCount = 4;
    private const int EnragedOrbCount = 6;
    private const double FirstOrbDelay = .9d;
    private const double OrbInterval = .4d;
    private const double EnragedOrbInterval = .28d;
    private const float OrbitRadius = 2.1f;
    private const float OrbitSpeed = 85f;

    // 실행 중 참조와 상태
    private double _blinkReadyAt;
    private MidbossPresentation _presentation;
    private Orbit _orbit;
    private SpriteRenderer _bodyRenderer;
    private SpriteRenderer[] _orbSprites;

    /// <summary>회전 중인 마법구의 수와 다음 발사 순서, 궤도 시작 시각을 공유한다.</summary>
    internal struct Orbit : INetworkSerializeByMemcpy
    {
        public double StartedAt;
        public double StormImpactAt;
        public byte StormRow;
        public int Remaining;
        public int Total;
        public bool Active => Remaining > 0;
        public int NextIndex => Total - Remaining;
        public bool Storm => Total == StormOrbCount;
        public bool LeadsTarget => Total switch
        {
            OrbCount => NextIndex is 1 or 3,
            EnragedOrbCount => NextIndex is 1 or 4,
            _ => false
        };
        public float Radius => Storm ? 3.6f : OrbitRadius;
        public double Interval => Total == EnragedOrbCount ? EnragedOrbInterval : OrbInterval;
        public double NextShotAt => StartedAt + (Storm ? StormShotTime(NextIndex) : FirstOrbDelay + NextIndex * Interval);

        /// <summary>각 마법구가 궤도에 나타난 뒤 흐른 시간을 구한다.</summary>
        public float Age(int index, float elapsed) =>
            elapsed - (Storm ? index * .08f : Total == EnragedOrbCount ? index * .04f : 0f);

        /// <summary>회전 방향과 소환 순서에 따라 타원 궤도 위의 상대 위치를 구한다.</summary>
        public Vector3 Offset(int index, float elapsed)
        {
            float degrees = Storm ? -index * 360f / Total - elapsed * 48f :
                index * 360f / Total + elapsed * (Total == EnragedOrbCount ? 125f : OrbitSpeed);
            float angle = degrees * Mathf.Deg2Rad;
            float radius = Radius * Mathf.SmoothStep(0f, 1f, Age(index, elapsed) / .28f);
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle) * .7f) * radius;
        }
    }

    // 순간이동
    /// <summary>주문을 조준할 플레이어의 현재 위치를 찾는다.</summary>
    private bool TryGetPlayerPosition(out Vector2 position)
    {
        position = default;
        if (!TryGetTarget(out var target) || !target.CanBeTargeted || target.TargetType != TargetType.Player)
            return false;
        position = target.transform.position;
        return true;
    }

    /// <summary>순간이동이 가능하면 새 위치로 이동하고 네트워크 위치를 동기화한다.</summary>
    private bool TryBlink()
    {
        // 이미 예고한 공격과 회전 중인 마법구의 발사점을 순간이동으로 옮기지 않는다.
        double now = FieldSimulationTime.Seconds(this);
        if (now < _blinkReadyAt || _orbit.Active || ProjectileSpawner == null ||
            !TryGetPlayerPosition(out var player) ||
            (player - (Vector2)transform.position).sqrMagnitude > blinkRange * blinkRange ||
            !TryGetComponent<EnemyMovement>(out var movement))
            return false;

        Vector3 previous = transform.position;
        if (!TryFindBlinkDestination(player, movement, out var destination) ||
            !movement.TryWarp(destination))
        {
            _blinkReadyAt = now + .35d;
            return false;
        }

        if (TryGetComponent<NetworkTransform>(out var sync) && sync.IsSpawned)
            sync.Teleport(transform.position, transform.rotation, transform.localScale);

        FinishBlink(previous, player, now);
        return true;
    }

    /// <summary>이동 전 위치의 감속을 해제하고 도착 지점에서 탄막을 준비한다.</summary>
    private void FinishBlink(Vector3 previous, Vector2 player, double now)
    {
        _blinkReadyAt = now + (IsEnraged ? enragedBlinkCooldown : blinkCooldown);
        _completedSingleShots = singleShotsBeforeSpread;
        if (IsEnraged)
            StartBlinkCircle(previous, player, now);
        _animation?.SetFacingDirection((player - (Vector2)transform.position).normalized);
        _slowZone.Clear();
        float scale = IsEnraged ? 5.2f : 4f;
        ProjectileSpawner.PlayLaunchEffect(previous + Vector3.up, scale);
        ProjectileSpawner.PlayLaunchEffect(transform.position + Vector3.up, scale);
    }

    /// <summary>플레이어의 진행 방향과 남은 거리를 고려해 이동 가능한 순간이동 지점을 찾는다.</summary>
    private bool TryFindBlinkDestination(Vector2 player, EnemyMovement movement, out Vector3 destination)
    {
        destination = default;
        if (AttackRandom is { IsAvailable: false }) return false;
        var filter = movement.GetNavigationFilter(gameObject.scene);
        var physics = gameObject.scene.GetPhysicsScene2D();
        int blockers = LayerMask.GetMask("CU", "TurretBase", "PlayerFieldDevice", "WorldGeometry",
            "Forest", "Water", "PlayerFeetBox", "EnemyFeetBox");
        Vector2 fromPlayer = (Vector2)transform.position - player;
        bool retreat = fromPlayer.sqrMagnitude <= retreatDistance * retreatDistance;
        bool prepareStorm = StormReady(FieldSimulationTime.Seconds(this));
        TryGetTarget(out var target);
        Vector2 heading = _playerMotion.Velocity(target, FieldSimulationTime.Seconds(this));
        bool intercept = !retreat && !prepareStorm && heading.sqrMagnitude > 4f &&
            Vector2.Dot(heading.normalized, fromPlayer.normalized) < .35f;
        // 시전 중 달려올 거리보다 앞에서 길을 막되 기본 공격 사거리 안에 남는다.
        float interceptDistance = Mathf.Clamp(heading.magnitude * SpreadWindup + 2f, 8f, 12f);
        int forwardCandidates = intercept ? 4 : 0;
        float defaultDistance = prepareStorm ? 9f : retreat ? 8f : 6f;
        float forwardAngle = Mathf.Atan2(heading.y, heading.x) * Mathf.Rad2Deg;
        float flankAngle = Mathf.Atan2(fromPlayer.y, fromPlayer.x) * Mathf.Rad2Deg;
        float side = (AttackRandom?.NextFloat() ?? UnityEngine.Random.value) < .5f ? -1f : 1f;
        // 진행 방향의 사선 네 곳이 막히면 기존 측면 후보로 돌아간다.
        for (int i = 0; i < 12; i++)
        {
            bool ahead = i < forwardCandidates;
            float minDistance = ahead ? interceptDistance : defaultDistance;
            float maxDistance = minDistance + 2f;
            float initialAngle = ahead ? forwardAngle : flankAngle;
            float offset = ahead ? 24f + i / 2 * 12f + BlinkRange(-5f, 5f)
                : 70f + (i - forwardCandidates) / 2 * 18f + BlinkRange(-8f, 8f);
            float angle = (initialAngle + side * offset) * Mathf.Deg2Rad;
            side = -side;
            Vector2 candidate = player + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) *
                BlinkRange(minDistance, maxDistance);
            if (!NavMesh.SamplePosition(candidate, out var hit, .45f, filter))
                continue;
            Vector2 point = hit.position;
            float distanceSquared = (point - player).sqrMagnitude;
            if (distanceSquared < minDistance * minDistance || distanceSquared > maxDistance * maxDistance ||
                NavMesh.Raycast(transform.position, hit.position, out _, filter) ||
                physics.OverlapCircle(point + Vector2.up * .35f, .9f, blockers) != null)
                continue;
            destination = hit.position;
            return true;
        }
        return false;
    }

    /// <summary>순간이동 후보를 정할 때 매치의 공격 난수로 범위 안의 값을 뽑는다.</summary>
    private float BlinkRange(float min, float max) =>
        AttackRandom?.NextFloat(min, max) ?? UnityEngine.Random.Range(min, max);

    // 마법구 소환과 발사
    /// <summary>공격 종류에 맞춰 마법구 수와 회전 시작 시각을 정한다.</summary>
    private void StartOrbit(double now)
    {
        int count = IsEnraged || _enrage.Phase == EnragePhase.Summoning ? EnragedOrbCount : OrbCount;
        _orbit = new Orbit { StartedAt = now, Remaining = count, Total = count };
        _presentation?.SyncMageOrbit(_orbit);
    }

    /// <summary>발사 시각이 된 마법구를 현재 궤도 위치에서 플레이어 쪽으로 발사한다.</summary>
    private void AdvanceOrbit(double now)
    {
        if (!_orbit.Active) return;
        if (!TryGetPlayerPosition(out var player))
        {
            if (_orbit.Storm) CancelStorm(now);
            else ClearOrbit();
            return;
        }
        if (now < _orbit.NextShotAt) return;

        Vector3 origin = OrbitCenter + _orbit.Offset(_orbit.NextIndex, (float)(now - _orbit.StartedAt));
        Vector2 direction = player - (Vector2)origin;
        if (_orbit.LeadsTarget && TryGetTarget(out var target))
            direction += GetOrbLead(direction, _playerMotion.Velocity(target, now));
        // 회전 마법구는 지팡이 탄과 투사체를 공유하지만, 적중 시 속박은 걸지 않는다.
        if (direction.sqrMagnitude > .0001f &&
            TryFireProjectile(origin, direction.normalized, _orbit.Storm ? stormOrbDamage : sideProjectileDamage, suppressesSecondaryEffects: true,
                speedMultiplier: ShotSpeedMultiplier))
            ProjectileSpawner.PlayLaunchEffect(origin, orbBurstScale);

        _orbit.Remaining--;
        _presentation?.SyncMageOrbit(_orbit);
    }

    /// <summary>대상과 마법구의 상대 속도로 명중 시점까지 대상이 이동할 변위를 구한다.</summary>
    private Vector2 GetOrbLead(Vector2 toPlayer, Vector2 velocity)
    {
        if (velocity == Vector2.zero || CheckpointProjectilePrefab == null || ProjectileSpawner == null)
            return Vector2.zero;

        float speed = CheckpointProjectilePrefab.BaseProjectileSpeed *
            ProjectileSpawner.ProjectileSpeedMultiplier * ShotSpeedMultiplier;
        // 횡이동을 따라가는 데 필요한 속도를 제외한 뒤 두 대상의 거리가 줄어드는 속도를 구한다.
        float radialSpeed = Vector2.Dot(velocity, toPlayer.normalized);
        float forwardSpeedSquared = speed * speed - (velocity.sqrMagnitude - radialSpeed * radialSpeed);
        if (forwardSpeedSquared <= 0f) return Vector2.zero;
        float closingSpeed = Mathf.Sqrt(forwardSpeedSquared) - radialSpeed;
        if (closingSpeed <= 0f) return Vector2.zero;
        return Vector2.ClampMagnitude(velocity * (toPlayer.magnitude / closingSpeed), maxOrbLead);
    }

    /// <summary>회전과 발사를 끝내고 남은 마법구를 숨긴다.</summary>
    private void ClearOrbit()
    {
        if (_orbit.Total != 0)
        {
            _orbit = default;
            _presentation?.SyncMageOrbit(_orbit);
        }
        HideOrbSprites();
    }

    // 마법구 표시
    /// <summary>궤도 연출에 사용한 마법구 렌더러를 모두 숨긴다.</summary>
    private void HideOrbSprites()
    {
        if (_orbSprites == null) return;
        foreach (var orb in _orbSprites)
            if (orb != null) orb.enabled = false;
    }

    private Vector3 OrbitCenter => transform.position + Vector3.up * 1.55f;

    /// <summary>아직 발사하지 않은 마법구를 궤도 방향과 앞뒤 순서에 맞춰 그린다.</summary>
    private void DrawOrbit()
    {
        Orbit orbit = UseRemotePresentation ? _presentation.MageOrbit : _orbit;
        if (!orbit.Active)
        {
            HideOrbSprites();
            return;
        }
        if (_orbSprites == null || _orbSprites.Length < orbit.Total) CreateOrbSprites(orbit.Total);
        float elapsed = (float)(FieldSimulationTime.Seconds(this) - orbit.StartedAt);
        Vector3 center = OrbitCenter;
        int bodyOrder = _bodyRenderer.sortingOrder;
        for (int i = 0; i < _orbSprites.Length; i++)
        {
            var orb = _orbSprites[i];
            float age = orbit.Age(i, elapsed);
            orb.enabled = i < orbit.Total && i >= orbit.NextIndex && age >= 0f;
            if (!orb.enabled) continue;
            // 소환 중 바깥으로 퍼지는 구간과 역회전도 같은 궤도에서 진행 방향을 구한다.
            const float lookAheadSeconds = .001f;
            Vector3 offset = orbit.Offset(i, elapsed);
            // 타원의 위쪽 절반은 메이지 뒤로 지나간다.
            orb.sortingOrder = bodyOrder + (offset.y > 0f ? -1 : 1);
            Vector3 direction = orbit.Offset(i, elapsed + lookAheadSeconds) - offset;
            float heading = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
            orb.transform.SetPositionAndRotation(center + offset, Quaternion.Euler(0f, 0f, heading));
            float charge = i == orbit.NextIndex
                ? Mathf.Clamp01(1f - (float)(orbit.NextShotAt - orbit.StartedAt - elapsed) / .22f) : 0f;
            float scale = Mathf.SmoothStep(0f, 1.4f + .5f * charge, age / .23f);
            Vector3 parentScale = transform.lossyScale;
            orb.transform.localScale = new Vector3(scale / parentScale.x, scale / parentScale.y, 1f);
        }
    }

    /// <summary>회전 중인 마법구를 표시할 렌더러를 준비한다.</summary>
    private void CreateOrbSprites(int count)
    {
        // 회전 중에는 렌더러만 사용하고 실제 탄은 서버의 발사 시점에 생성한다.
        _bodyRenderer = GetComponent<SpriteRenderer>();
        int existing = _orbSprites?.Length ?? 0;
        Array.Resize(ref _orbSprites, count);
        for (int i = existing; i < count; i++)
        {
            _orbSprites[i] = Instantiate(orbitOrbPrefab, transform, false);
            _orbSprites[i].name = "Orbiting Arcane Orb";
        }
    }

    // [안전장치 복원 실패 시 롤백]
    bool IMidbossCheckpoint.UsesStandardAttackState => true;

    /// <summary>생성기가 복원 직전에 주문을 보관합니다. 재도전용 파일에는 이 상태를 쓰지 않습니다.</summary>
    /// <returns>Core가 원래 필드 시각을 복구한 뒤 새로 생성한 메이지에 적용할 동작입니다.</returns>
    MidbossRollback IMidbossCheckpoint.CaptureRollback()
    {
        if (!StormActive && !_circles.Storm)
        {
            var spells = CaptureSpells();
            return new MidbossRollback(restoreState: actor => actor.GetComponent<GoblinMageBossAbility>().RestoreSpells(spells));
        }

        // 폭풍은 일반 주문과 달리 열 개의 구체와 같은 시각에 터지는 마법진을 사용합니다.
        // 필드 시각이 함께 되돌아오므로 폭발 순서와 절대 시각을 그대로 적용합니다.
        var orbit = _orbit;
        var circles = _circles;
        var enrage = _enrage;
        int nextCircle = _nextCircleIndex;
        double blink = _blinkReadyAt, ready = _stormReadyAt, finale = _stormFinaleAt, recovery = _stormRecoveryUntil;
        return new MidbossRollback(restoreState: actor =>
        {
            var mage = actor.GetComponent<GoblinMageBossAbility>();
            mage.SetEnrage(enrage.Phase, enrage.EndsAt);
            mage._blinkReadyAt = blink;
            mage._stormReadyAt = ready;
            mage._stormFinaleAt = finale;
            mage._stormRecoveryUntil = recovery;
            mage._orbit = orbit;
            mage._circles = circles;
            mage._nextCircleIndex = nextCircle;
            mage._presentation?.SyncMageOrbit(orbit);
            mage._presentation?.SyncMageCircles(circles);
        });
    }

    // [일반 주문 상태]
    /// <summary>저장 시점의 순간이동과 마법구, 마법진, 광폭화와 마력 폭풍 진행 상태를 보관한다.</summary>
    internal readonly struct SpellState
    {
        public readonly double BlinkRemaining, NextShotRemaining;
        public readonly int OrbsRemaining;
        public readonly MageCirclePatternState Circles;
        public readonly int NextCircleIndex;
        public readonly double CircleElapsed;
        public readonly EnragePhase Phase;
        public readonly double TransitionRemaining;
        public readonly double StormRemaining;

        /// <summary>주문의 진행 단계와 남은 시간을 검사하고 복원에 사용할 값을 보관한다.</summary>
        public SpellState(double blinkRemaining, int orbsRemaining, double nextShotRemaining,
            MageCirclePatternState circles, int nextCircleIndex, double circleElapsed, EnragePhase phase, double transitionRemaining, double stormRemaining = 0d)
        {
            if (phase > EnragePhase.Enraged || !double.IsFinite(transitionRemaining) ||
                transitionRemaining < 0 || transitionRemaining > TransitionDuration ||
                ((phase is EnragePhase.Normal or EnragePhase.Pending or EnragePhase.Enraged) && transitionRemaining != 0) ||
                ((phase is EnragePhase.Charging or EnragePhase.Burst) && orbsRemaining != 0))
                throw new InvalidDataException("Invalid Goblin Mage enrage state.");
            if (!double.IsFinite(stormRemaining) || stormRemaining < 0d || stormRemaining > MaxStormCooldown ||
                (phase != EnragePhase.Enraged && stormRemaining > 0d))
                throw new InvalidDataException("Invalid mana storm cooldown.");
            StormRemaining = stormRemaining;
            Phase = phase;
            TransitionRemaining = transitionRemaining;
            bool empowered = phase is EnragePhase.Summoning or EnragePhase.Enraged;
            int total = empowered ? EnragedOrbCount : OrbCount;
            double maximumDelay = orbsRemaining == total ? FirstOrbDelay : empowered ? EnragedOrbInterval : OrbInterval;
            // v11의 기존 8초 대기시간으로 저장한 기록도 읽는다.
            if (!double.IsFinite(blinkRemaining) || blinkRemaining < 0 || blinkRemaining > MaxBlinkCooldown + .001d ||
                orbsRemaining < 0 || orbsRemaining > total || !double.IsFinite(nextShotRemaining) ||
                nextShotRemaining < 0 || nextShotRemaining > maximumDelay + .001d ||
                (orbsRemaining == 0 && nextShotRemaining != 0))
                throw new InvalidDataException("Invalid Goblin Mage spell state.");
            BlinkRemaining = blinkRemaining;
            OrbsRemaining = orbsRemaining;
            NextShotRemaining = nextShotRemaining;
            circles.Enraged = phase == EnragePhase.Enraged;
            if (circles.Count != 0 && (circles.Count > MageCirclePatternState.MaxCount ||
                circles.Announced < 1 || circles.Announced > circles.Count ||
                nextCircleIndex < 0 || nextCircleIndex > circles.Announced ||
                !double.IsFinite(circleElapsed) || circleElapsed < 0d || circleElapsed > circles.Duration))
                throw new InvalidDataException("Invalid Goblin Mage magic circle state.");
            for (int i = 0; i < circles.Announced; i++)
            {
                var warning = circles.Warnings[i];
                if (!float.IsFinite(warning.Center.x) || !float.IsFinite(warning.Center.y) ||
                    !double.IsFinite(warning.BlastOffset) || (i == 0 ? warning.BlastOffset != 0 :
                        warning.BlastOffset - circles.Warnings[i - 1].BlastOffset < MageCirclePatternState.Interval - .0001d))
                    throw new InvalidDataException("Invalid Goblin Mage warning.");
            }
            Circles = circles;
            NextCircleIndex = nextCircleIndex;
            CircleElapsed = circleElapsed;
        }

        /// <summary>주문별 진행 상태와 남은 시간을 체크포인트에 기록한다.</summary>
        internal void Write(BinaryWriter writer)
        {
            writer.Write(BlinkRemaining);
            writer.Write(OrbsRemaining);
            writer.Write(NextShotRemaining);
            writer.Write((byte)Phase);
            writer.Write(TransitionRemaining);
            writer.Write(StormRemaining);
            writer.Write(Circles.Count);
            if (Circles.Count == 0) return;
            writer.Write(Circles.Announced);
            for (int i = 0; i < Circles.Announced; i++)
            {
                var warning = Circles.Warnings[i];
                writer.Write(warning.Center.x);
                writer.Write(warning.Center.y);
                writer.Write(warning.BlastOffset);
            }
            writer.Write(NextCircleIndex);
            writer.Write(CircleElapsed);
        }

        /// <summary>저장 버전에 맞춰 주문 상태를 읽고 이전 버전의 예고 위치를 복원한다.</summary>
        internal static SpellState Read(BinaryReader reader, int version)
        {
            double blink = reader.ReadDouble();
            int orbs = reader.ReadInt32();
            double nextShot = reader.ReadDouble();
            var phase = version >= 13 ? (EnragePhase)reader.ReadByte() : EnragePhase.Normal;
            double transition = version >= 13 ? reader.ReadDouble() : 0d;
            double storm = version >= 15 ? reader.ReadDouble() : phase == EnragePhase.Enraged ? 4d : 0d;
            int count = version >= 12 ? reader.ReadInt32() : 0;
            if (count == 0) return new SpellState(blink, orbs, nextShot, default, 0, 0d, phase, transition, storm);
            if (count < 1 || count > MageCirclePatternState.MaxCount)
                throw new InvalidDataException("Invalid Goblin Mage circle count.");
            var circles = new MageCirclePatternState { Count = count };
            if (version >= 14)
            {
                int announced = reader.ReadInt32();
                if (announced < 1 || announced > count)
                    throw new InvalidDataException("Invalid Goblin Mage warning count.");
                for (int i = 0; i < announced; i++)
                    circles.Warnings.Add(new MageCircleWarning
                    {
                        Center = new Vector2(reader.ReadSingle(), reader.ReadSingle()), BlastOffset = reader.ReadDouble()
                    });
            }
            else
            {
                // v12·13에서는 시전과 함께 모든 위치가 공개됐으므로 남은 원도 옮기지 않는다.
                Vector2 center = new(reader.ReadSingle(), reader.ReadSingle());
                int seed = reader.ReadInt32();
                if (seed <= 0 || count < MageCirclePatternState.MinCount)
                    throw new InvalidDataException("Invalid legacy Goblin Mage layout.");
                for (int i = 0; i < count; i++)
                    circles.Warnings.Add(new MageCircleWarning
                    {
                        Center = GroundStrikeLayout.GetRadialStrikeCenter(center, MageCirclePatternState.Radius, count, seed, i),
                        BlastOffset = i * MageCirclePatternState.Interval
                    });
            }
            return new SpellState(blink, orbs, nextShot, circles, reader.ReadInt32(), reader.ReadDouble(),
                phase, transition, storm);
        }
    }

    /// <summary>현재 필드 시각을 기준으로 주문마다 남은 시간을 계산한다.</summary>
    internal SpellState CaptureSpells()
    {
        double now = FieldSimulationTime.Seconds(this);
        if (StormActive) throw new InvalidOperationException("Retry after the mana storm finishes.");
        // 같은 프레임에 마법진 정리보다 저장이 먼저 실행될 수 있다.
        double elapsed = _circles.Count > 0 ? Math.Clamp(now - _circles.StartedAt, 0d, _circles.Duration) : 0d;
        return new SpellState(Math.Max(0d, _blinkReadyAt - now), _orbit.Remaining,
            _orbit.Active ? Math.Max(0d, _orbit.NextShotAt - now) : 0d,
            _circles, _nextCircleIndex, elapsed, _enrage.Phase,
            _enrage.Transitioning ? Math.Clamp(_enrage.EndsAt - now, 0d, TransitionDuration) : 0d, IsEnraged ? Math.Max(0d, _stormReadyAt - now) : 0d);
    }

    /// <summary>복원 시점의 필드 시각에 맞춰 다음 발사와 폭발, 전환 시각을 다시 정한다.</summary>
    internal void RestoreSpells(SpellState state)
    {
        // 저장 시각과 복원 시각이 달라질 수 있으므로 남은 시간을 현재 필드 시각에 더해 기한을 복원한다.
        double now = FieldSimulationTime.Seconds(this);
        SetEnrage(state.Phase, now + state.TransitionRemaining);
        _stormReadyAt = now + state.StormRemaining;
        _stormFinaleAt = _stormRecoveryUntil = 0d;
        _blinkReadyAt = now + Math.Min(state.BlinkRemaining, IsEnraged ? enragedBlinkCooldown : blinkCooldown);
        _orbit = new Orbit
        {
            Remaining = state.OrbsRemaining,
            Total = IsEnraged || state.Phase == EnragePhase.Summoning ? EnragedOrbCount : OrbCount
        };
        if (_orbit.Active)
            _orbit.StartedAt = now + state.NextShotRemaining - FirstOrbDelay - _orbit.NextIndex * _orbit.Interval;
        _presentation?.SyncMageOrbit(_orbit);
        _circles = state.Circles;
        _nextCircleIndex = state.NextCircleIndex;
        if (_circles.Count > 0) _circles.StartedAt = now - state.CircleElapsed;
        _presentation?.SyncMageCircles(_circles);
    }
}
