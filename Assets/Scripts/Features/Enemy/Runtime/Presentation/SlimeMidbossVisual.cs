using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>매 프레임 슬라임 중간보스의 이동·피격·공격 자세를 적용하고, 왕관 위에 표시할 이름과 체력바 높이를 MidbossPresentation에 전달합니다.</summary>
[DisallowMultipleComponent]
public sealed class SlimeMidbossVisual : MonoBehaviour
{
    // 상수와 공통 식별자
    private static readonly int MoveState = Animator.StringToHash("Move");
    private static readonly int IdleState = Animator.StringToHash("Idle");
    private static readonly int AttackState = Animator.StringToHash("Attack");
    // 같은 Animator 상태를 킹은 지면 가시, 퀸은 충전 발사에 사용합니다.
    private static readonly int SingleShotState = Animator.StringToHash("SingleShot");
    private static readonly int MoveX = Animator.StringToHash("MoveX");
    private const float GroundImpactTime = 0.66f;
    private const float KingHopTakeoff = .4f;
    private const float KingHopHeight = .76f;
    private const float KingStrideOffset = .5f;
    private const float QueenHopTakeoff = .32f;
    private const float QueenHopHeight = .86f;
    private const float QueenStrideOffset = .34f;

    // 발 피벗에서 체력바 하단까지의 로컬 높이입니다. 방향별 최대 높이와 피격 반동을 고려해 연타 중에도 높이를 유지합니다.
    private const float KingBaseBarHeight = 2.16f;
    private const float KingWalkBarHeight = 2.44f;
    private const float KingGroundSpikeBarHeight = 2.36f;
    private const float KingAttackBarHeight = 2.56f;
    private const float KingLeapBarHeight = 2.62f;
    private const float QueenBaseBarHeight = 2f;
    private const float QueenWalkBarHeight = 2.22f;
    private const float QueenCastBarHeight = 2.34f;
    private const float BarTransitionSeconds = .15f;

    // Inspector 설정과 제작 참조
    [SerializeField] private ParticleSystem gel;
    [SerializeField] private ParticleSystem dustPrefab;
    [SerializeField] private BossGroundRuptureVisual landingShockwave;
    [SerializeField, HideInInspector] private Vector2 walkSquash;

    // 실행 중 참조와 상태
    private ParticleSystem _dust;
    private ParticleSystem _groundGel;
    private Animator _animator;
    private EnemyHitDeathVisual _body;
    private EnemyHealth _health;
    private SlimeMidbossEnrage _enrage;
    private SlimeKingLeap _leap;
    private Transform _shadow;
    private Vector3 _shadowRestPosition;
    private Vector2 _strideOffset;
    private float _hopHeight;
    private MidbossPresentation _presentation;
    private bool _burstPlayed;
    private bool _isKing;
    private System.Random _random;
    private Vector2 _previousPosition;
    private Vector2 _travelDirection;
    internal Vector2 LandingOffset => _strideOffset + Vector2.up * _hopHeight;
    private int _lastLanding = -1;
    private int _lastBubble = -1;

    // Unity 생명주기
    /// <summary>킹과 퀸의 이동 모션, 그림자, 점액 연출에 필요한 참조를 준비한다.</summary>
    private void Awake()
    {
        _animator = GetComponent<Animator>();
        _health = GetComponent<EnemyHealth>();
        TryGetComponent(out _enrage);
        TryGetComponent(out _leap);
        _shadow = _leap != null ? _leap.Shadow : transform.Find("Shadow");
        if (_shadow != null) _shadowRestPosition = _shadow.localPosition;
        TryGetComponent(out _presentation);
        _body = GetComponent<EnemyHitDeathVisual>();
        _isKing = TryGetComponent<SlimeKingSpikeAbility>(out _);
        _random = new System.Random(GetInstanceID());
        var main = gel.main;
        main.maxParticles = 48;
    }

    /// <summary>활성화한 위치를 기준으로 이동 방향 추적을 다시 시작한다.</summary>
    private void OnEnable()
    {
        _previousPosition = transform.position;
        _travelDirection = Vector2.zero;
    }

    /// <summary>비활성화할 때 자세와 입자, 체력바 높이를 초기화해 다시 생성될 때 이전 동작의 보정이 남지 않게 합니다.</summary>
    private void OnDisable()
    {
        ResetHop();
        _lastLanding = _lastBubble = -1;
        if (_presentation != null)
            _presentation.LocalHealthBarHeight = null;
        _burstPlayed = false;
        if (_body != null)
        {
            _body.SetEnrageTint(0f);
            _body.SetAttackBodyPose(Vector2.zero, 0f);
        }
        if (_dust != null) _dust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
    }

    /// <summary>공격과 도약 상태에 따라 이름과 체력바 높이, 몸통 자세, 그림자와 착지 파편을 갱신합니다.</summary>
    private void LateUpdate()
    {
        Vector2 position = transform.position;
        Vector2 travel = position - _previousPosition;
        _previousPosition = position;
        if (!_animator.isActiveAndEnabled || _health.CurrentHealth <= 0)
        {
            if (_hopHeight > 0f || _strideOffset != Vector2.zero)
                _body.SetAttackBodyPose(Vector2.zero, 0f);
            ResetHop();
            return;
        }
        if (!FieldSimulationTime.CanAdvance(this))
            return;

        AnimatorStateInfo state = _animator.GetCurrentAnimatorStateInfo(0);
        if (_presentation != null)
            UpdateHealthBarHeight(state.shortNameHash);

        if ((_enrage != null && _enrage.IsEnraged && UpdateEnrage(_enrage.EnrageElapsed)) ||
            (_leap != null && _leap.DrawPose(_body)))
        {
            ResetHop();
            return;
        }

        if (state.shortNameHash != MoveState)
        {
            if (_hopHeight > 0f || _strideOffset != Vector2.zero)
            {
                // 이동을 멈춘 프레임에 지면으로 순간 이동하지 않도록 남은 변위만 정리한다.
                _lastLanding = -1;
                _travelDirection = Vector2.zero;
                ApplyWalkHop(0f, false, Time.deltaTime);
                if (state.shortNameHash == IdleState) return;
            }
            else ResetHop();
            if (state.shortNameHash == IdleState)
                _body.SetAttackBodyPose(Vector2.zero, 0f);
            else if (_isKing)
            {
                float time = state.shortNameHash == SingleShotState ? state.normalizedTime * state.length : 0f;
                _body.SetAttackBodyPose(GroundSpikePose(time), 0f, LandingOffset);
            }
            return;
        }

        // 물리 스텝 사이의 렌더 프레임에서도 마지막 이동 방향을 유지한다.
        if (travel.sqrMagnitude > .000001f)
            _travelDirection = travel.normalized;

        // 재생 배속에 관계없이 원본 클립에서 그림자가 가장 넓어지는 시점에 방출한다.
        float landingTime = Mathf.Abs(_animator.GetFloat(MoveX)) > .5f
            ? (_isKing ? .24f : .22f) : (_isKing ? .34f : .32f);
        float clipDuration = _isKing ? .54f : .48f;
        int cycle = Mathf.FloorToInt(state.normalizedTime);
        float cycleTime = state.normalizedTime - cycle;
        float hopPhase = Mathf.Repeat(cycleTime - landingTime / clipDuration, 1f);
        ApplyWalkHop(hopPhase, _body.IsHitDeforming, Time.deltaTime);

        if (_lastLanding == cycle || cycleTime * clipDuration < landingTime)
            return;
        _lastLanding = cycle;
        Vector2 backward = -_travelDirection;
        if (backward == Vector2.zero || ((_enrage == null || !_enrage.IsEnraged) && _random.NextDouble() >= .65)) return;
        int count = _random.Next(1, 4);
        float side = Mathf.Abs(backward.x) > .5f ? Mathf.Sign(backward.x) : (_random.Next(2) == 0 ? -1f : 1f);
        for (int i = 0; i < count; i++)
        {
            float sign = i == 1 && Mathf.Abs(backward.x) < .5f ? -side : side;
            Vector3 foot = transform.TransformPoint(sign * (_isKing ? .63f : .55f), .03f, 0f)
                + (Vector3)_strideOffset;
            if (i == 0 && _enrage != null && _enrage.IsEnraged)
                _presentation?.EmitLandingEmbers(foot, backward);
            Vector2 velocity = backward * .6f + new Vector2(sign * Range(.65f, 1.2f), Range(.7f, 1.15f));
            Emit(gel, foot, velocity, Range(.12f, .21f), Range(.16f, .25f));
        }
    }

    // 이동과 공격 자세
    /// <summary>접지와 체공 구간에 맞춰 몸통의 높이와 진행 방향 변위를 조절한다.</summary>
    private void ApplyWalkHop(float phase, bool hit, float deltaTime)
    {
        // 착지부터 다음 착지까지 한 주기. 접지 중에는 루트보다 뒤처지고 공중에서 앞질러 간다.
        float takeoff = _isKing ? KingHopTakeoff : QueenHopTakeoff;
        float maxHeight = _isKing ? KingHopHeight : QueenHopHeight;
        float maxStride = _isKing ? KingStrideOffset : QueenStrideOffset;
        float flight = Mathf.InverseLerp(takeoff, 1f, phase);
        float arc = 4f * flight * (1f - flight);
        // 접지 구간의 중간에서 루트가 몸통을 따라잡고, 점프 정점에서 몸통이 다시 앞선다.
        float stride = maxStride * Mathf.Sin((takeoff * .5f - phase) * 2f * Mathf.PI);
        float height = _travelDirection == Vector2.zero ? 0f : maxHeight * arc;

        // 방향 전환으로 상하·좌우 클립의 착지 시각이 바뀌어도 한 프레임에 튀지 않게 한다.
        _strideOffset = Vector2.MoveTowards(_strideOffset, _travelDirection * stride, 4f * deltaTime);
        _hopHeight = Mathf.MoveTowards(_hopHeight, height, 7f * deltaTime);
        if (_shadow != null)
            _shadow.localPosition = _shadowRestPosition + transform.InverseTransformVector(_strideOffset);

        float lean = hit ? 0f : _travelDirection.x * arc * (_isKing ? .055f : .04f);
        Vector2 squash = hit || _travelDirection == Vector2.zero ? Vector2.zero : walkSquash;
        _body.SetAttackBodyPose(squash, lean, _strideOffset + Vector2.up * _hopHeight);
    }

    /// <summary>이동 중에 적용한 높이와 진행 방향 보정을 초기화한다.</summary>
    private void ResetHop()
    {
        if (_strideOffset != Vector2.zero && _shadow != null)
            _shadow.localPosition = _shadowRestPosition;
        _strideOffset = Vector2.zero;
        _hopHeight = 0f;
        _lastLanding = -1;
        _travelDirection = Vector2.zero;
    }

    /// <summary>지면 가시가 솟는 순간에 맞춰 몸통이 눌렸다 펴지는 정도를 구한다.</summary>
    private static Vector2 GroundSpikePose(float time)
    {
        const float release = GroundImpactTime - .07f;
        var compressed = new Vector2(.15f, -.22f);
        var extended = new Vector2(-.065f, .12f);
        if (time < release)
            return compressed * Mathf.SmoothStep(0f, 1f, time / release);
        if (time < GroundImpactTime)
            return Vector2.Lerp(compressed, extended, Mathf.InverseLerp(release, GroundImpactTime, time));
        return extended * Mathf.SmoothStep(1f, 0f, (time - GroundImpactTime) / .18f);
    }

    /// <summary>본체의 포즈를 적용하기 전에 이름과 체력바가 왕관을 가리지 않도록 높이를 조절합니다.</summary>
    /// <param name="motion">현재 클라이언트에서 재생 중인 애니메이터 상태의 짧은 이름 해시입니다.</param>
    private void UpdateHealthBarHeight(int motion)
    {
        bool transitioning = _enrage != null && _enrage.IsTransitioning;
        float target;
        if (_isKing)
        {
            // 도약은 애니메이터와 별도로 이동 프레임을 교체합니다. 실제로 떠오른 거리는 MidbossPresentation이 한 번만 더합니다.
            if (_leap != null && _leap.Active)
                target = KingLeapBarHeight;
            else if (transitioning || motion == AttackState)
                target = KingAttackBarHeight;
            else if (motion == SingleShotState)
                target = KingGroundSpikeBarHeight;
            else
                target = motion == MoveState ? KingWalkBarHeight : KingBaseBarHeight;
        }
        else
        {
            if (transitioning || motion == SingleShotState)
                target = QueenCastBarHeight;
            else
                target = motion == MoveState ? QueenWalkBarHeight : QueenBaseBarHeight;
        }

        // 이동은 첫 프레임부터 왕관이 높아 필요한 공간을 즉시 확보합니다. 공격 준비와 복귀 중에는 높이를 서서히 바꿉니다.
        float height = _presentation.LocalHealthBarHeight ?? target;
        if (motion == MoveState)
            height = Mathf.Max(height, _isKing ? KingWalkBarHeight : QueenWalkBarHeight);
        float range = _isKing ? KingLeapBarHeight - KingBaseBarHeight : QueenCastBarHeight - QueenBaseBarHeight;
        _presentation.LocalHealthBarHeight = Mathf.MoveTowards(height, target, range * Time.deltaTime / BarTransitionSeconds);
    }

    // [광폭화 전환]
    /// <summary>광폭화 전환 중 몸통을 떨고 불씨를 뿌린 뒤 붉은빛의 강도를 주기적으로 바꾼다.</summary>
    private bool UpdateEnrage(float elapsed)
    {
        const float burst = SlimeMidbossEnrage.BurstTime;
        const float end = SlimeMidbossEnrage.TransitionDuration;
        if (elapsed >= end)
        {
            _body.SetEnrageTint(.2f + .09f * Mathf.Cos((float)FieldSimulationTime.Seconds(this) * 9f));
            return false;
        }

        // 몸통과 왕관만 떨리게 하고 루트, 발 피벗과 충돌 위치는 고정한다.
        var crouch = new Vector2(.22f, -.31f);
        var expanded = new Vector2(.12f, .24f);
        if (elapsed < burst)
        {
            float shake = Mathf.InverseLerp(.15f, burst, elapsed);
            _body.SetAttackBodyPose(crouch * Mathf.SmoothStep(0f, 1f, elapsed / .15f),
                .085f * shake * Mathf.Sin(elapsed * 96f));
            _body.SetEnrageTint(Mathf.SmoothStep(0f, .81f, elapsed / burst));
        }
        else
        {
            if (!_burstPlayed)
            {
                _burstPlayed = true;
                _presentation?.EmitEnrageBurst();
            }
            float settle = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.56f, end, elapsed));
            Vector2 pose = Vector2.Lerp(crouch, expanded, (elapsed - burst) / .08f);
            _body.SetAttackBodyPose(pose * (1f - settle), 0f);
            _body.SetEnrageTint(Mathf.Lerp(.81f, .2f, settle));
        }
        return true;
    }

    // 피격과 발사 연출
    /// <summary>피격 시 몸통 가장자리에서 점액 파편을 튀긴다.</summary>
    internal void SplashOnHit(Vector3 edge, Vector3 outward)
    {
        int heavy = _random.Next(1, 3);
        int total = heavy + _random.Next(3, 6);
        for (int i = 0; i < total; i++)
        {
            bool large = i < heavy;
            Vector3 origin = edge + Vector3.up * Range(-.12f, .12f);
            Vector3 velocity = outward * (large ? Range(1f, 1.6f) : Range(1.6f, 2.6f))
                + Vector3.up * Range(-.45f, large ? 1.25f : 1.85f);
            Emit(gel, origin, velocity, large ? Range(.32f, .42f) : Range(.15f, .24f),
                large ? Range(.26f, .33f) : Range(.17f, .25f));
        }
    }

    /// <summary>퀸의 충전 단계가 바뀔 때 발사점에 점액 방울을 띄운다.</summary>
    internal void ShowChargeBubble(Vector3 origin, float progress)
    {
        int step = Mathf.FloorToInt(progress * 4f);
        if (_lastBubble == step) return;
        _lastBubble = step;
        Emit(gel, origin + Vector3.right * Range(-.22f, .22f),
            new Vector2(Range(-.4f, .4f), 1.8f), Range(.09f, .14f), .2f);
    }

    /// <summary>퀸이 발사하는 순간 발사점에서 점액을 튀긴다.</summary>
    internal void SplashOnLaunch(Vector3 origin, float scale)
    {
        _lastBubble = -1;
        Vector2 direction = (origin - transform.TransformPoint(0f, SlimeQueenVolleyAbility.MuzzleHeight, 0f)).normalized;
        int count = scale > 1f ? 6 : 3;
        for (int i = 0; i < count; i++)
        {
            Vector2 velocity = direction * Range(1.1f, 2.1f) + Vector2.Perpendicular(direction) * Range(-1.6f, 1.6f);
            Emit(gel, origin, velocity, Range(.12f, .22f), Range(.15f, .25f));
        }
    }

    /// <summary>분열 지점에서 굵은 점액 줄기와 작은 방울을 사방으로 뿌린다.</summary>
    internal void SplashOnSplit(Vector3 center)
    {
        // 굵은 점액 줄기마다 작은 방울이 다른 속도로 따라 튄다.
        float startAngle = Range(0f, 50f);
        for (int i = 0; i < 7; i++)
        {
            float angle = startAngle + i * (360f / 7f) + Range(-14f, 14f);
            Vector3 radial = Quaternion.Euler(0f, 0f, angle) * Vector3.right;
            Vector3 velocity = radial * Range(6f, 11f);
            Emit(gel, center, velocity * .55f, Range(.85f, 1.25f), Range(.11f, .16f));
            Emit(gel, center + radial * .12f, velocity, Range(.56f, .86f), Range(.16f, .23f));
            Vector3 spray = Quaternion.Euler(0f, 0f, Range(-22f, 22f)) * velocity;
            Emit(gel, center + radial * .24f, spray * 1.4f, Range(.25f, .44f), Range(.14f, .22f));
        }
    }

    // 착지와 지면 파열
    /// <summary>킹의 착지 범위에 맞춰 점액과 충격파를 표시한다.</summary>
    internal void SplashOnLanding(Vector2 center, float radius, bool shockwave)
    {
        // 착지 시트의 타원 비율과 발밑 중심에 파편을 맞춘다. 피해 반경은 그대로 유지한다.
        const float heightRatio = .41f;
        if (!shockwave)
        {
            SplashOnRupture(gel, center, radius, heightRatio);
            return;
        }
        float horizontalRadius = radius * 1.55f;
        if (landingShockwave != null) landingShockwave.Play(center, horizontalRadius, playImpact: false);
        Vector2 footCenter = center + Vector2.up * (horizontalRadius / 16f);
        SplashOnRupture(gel, footCenter, horizontalRadius, heightRatio);
        for (int i = 0; i < 16; i++)
        {
            Vector2 radial = Quaternion.Euler(0f, 0f, i * 22.5f + Range(-6f, 6f)) * Vector3.right;
            radial.y *= heightRatio;
            Vector2 edge = footCenter + radial * horizontalRadius * .75f;
            Emit(gel, edge, radial * Range(4f, 7f), Range(.42f, .72f), .28f);
            if (i % 2 == 0)
                Emit(_dust, edge, radial * 3f + Vector2.up, Range(.66f, 1.05f), .3f);
        }
    }

    /// <summary>지면 가시가 솟는 위치에서 파편을 뿌린다.</summary>
    internal void SplashOnRupture(ParticleSystem groundGel, Vector3 center, float radius, float heightRatio = 1f)
    {
        if (_dust == null)
        {
            _dust = Instantiate(dustPrefab, transform, false);
            _dust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            PrepareGroundParticles(_dust);
        }
        if (groundGel != gel && _groundGel != groundGel)
        {
            _groundGel = groundGel;
            PrepareGroundParticles(_groundGel);
        }
        for (int i = 0; i < 6; i++)
        {
            Vector2 radial = Quaternion.Euler(0f, 0f, i * 60f + Range(-15f, 15f)) * Vector3.right;
            radial.y *= heightRatio;
            Vector3 position = center + (Vector3)radial * radius * .68f;
            Emit(groundGel, position, radial * Range(1.4f, 2.1f) + Vector2.up, Range(.16f, .25f), .25f);
            if (i % 2 == 0)
                Emit(_dust, position, radial * 1.3f + Vector2.up * 2f, Range(.28f, .45f), .18f);
        }
    }

    // 내부 처리
    /// <summary>지면 파편이 본체를 따라가지 않도록 월드 좌표를 사용하고 자동 방출을 끈다.</summary>
    private static void PrepareGroundParticles(ParticleSystem particles)
    {
        var main = particles.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 32;
        var emission = particles.emission;
        emission.enabled = false;
    }

    /// <summary>전투 난수와 별개로 입자 연출에 쓸 값을 뽑는다.</summary>
    private float Range(float min, float max) => Mathf.Lerp(min, max, (float)_random.NextDouble());

    /// <summary>지정한 위치에 속도와 크기, 수명을 적용한 입자 한 개를 생성한다.</summary>
    private static void Emit(ParticleSystem particles, Vector3 position, Vector3 velocity, float size, float lifetime)
    {
        if (!particles.isPlaying) particles.Play(false);
        particles.Emit(new ParticleSystem.EmitParams
        {
            position = position, velocity = velocity, startSize = size, startLifetime = lifetime,
            applyShapeToPosition = false
        }, 1);
    }
}
