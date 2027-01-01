using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Sprites;
using UnityEngine.U2D;

/// <summary>
/// 몬스터의 피격·감속 통지를 받아 본체의 점멸과 서리를 갱신하고 사망하면 페이드아웃합니다.
/// 전투 모션이 Animator의 자세를 덮어쓰면 해당 모션에서 전달한 몸체 영역을 서리의 기준으로 유지합니다.
/// </summary>
public sealed class EnemyHitDeathVisual : MonoBehaviour
{
    internal enum BodyReaction : byte { Default, SquashOnly, LeanOnly, None }

    private const float HitParticleInterval = 0.075f;
    private const float LargeEnemyScaleThreshold = 9f;
    private const float LargeEnemyHitEffectInterval = 0.18f;
    private const float LargeEnemyFlashMultiplier = 0.65f;
    private const float LargeEnemyLeanMultiplier = 0.6f;
    private const float HitDeformationHoldDuration = 0.035f;
    private const float HitDeformationRecoveryGap = 0.07f;
    private const float HitParticleBoundaryPadding = 0.025f;
    private const float MovingHitPoseDuration = 0.12f;
    private const float HitPoseInterval = 0.40f;
    private const float CryoTintFadeDuration = 0.16f;
    private const float CryoFrostSweepDuration = 0.15f;
    private static readonly Color CryoShadowTint = new(0.02f, 0.13f, 0.22f, 1f);
    private static readonly Color CryoHighlightTint = new(0.08f, 0.38f, 0.58f, 1f);
    private const float CryoTintStrength = 0.58f;
    private static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
    private static readonly int EnrageId = Shader.PropertyToID("_Enrage");
    private static readonly int CryoHitId = Shader.PropertyToID("_CryoHit");
    private static readonly int CryoShadowTintId = Shader.PropertyToID("_CryoShadowTint");
    private static readonly int CryoHighlightTintId = Shader.PropertyToID("_CryoHighlightTint");
    private static readonly int CryoTintStrengthId = Shader.PropertyToID("_CryoTintStrength");
    private static readonly int CryoFrostProgressId = Shader.PropertyToID("_CryoFrostProgress");
    private static readonly int CryoFrostUvTransformId = Shader.PropertyToID("_CryoFrostUvTransform");
    private static readonly int HitRecoilOffsetId = Shader.PropertyToID("_HitRecoilOffset");
    private static readonly int HitSquashId = Shader.PropertyToID("_HitSquash");
    private static readonly int HitLeanId = Shader.PropertyToID("_HitLean");
    private static readonly int UseRendererSpaceHitDeformationId = Shader.PropertyToID("_UseRendererSpaceHitDeformation");
    private static readonly int HitRendererLocalToWorldId = Shader.PropertyToID("_HitRendererLocalToWorld");
    private static readonly int HitRendererWorldToLocalId = Shader.PropertyToID("_HitRendererWorldToLocal");
    private static readonly int MoveXId = Animator.StringToHash("MoveX");
    private static readonly int MoveYId = Animator.StringToHash("MoveY");
    private static readonly int IsMovingId = Animator.StringToHash("IsMoving");
    private static Material _cryoFrostMaterial;

    // Inspector 설정과 제작 참조

    [Header("피격 연출")]
    [SerializeField] private Color hitColor = new(1f, 0.25f, 0.25f, 1f);
    [SerializeField, Min(0f)] private float hitFlashDuration = 0.10f;
    [SerializeField, Min(0f)] private float hitRecoilPixels;
    [SerializeField, Range(0f, 0.5f)] private float hitSquashStrength;
    [SerializeField] private bool useRendererSpaceHitDeformation;
    [SerializeField, Range(0f, 0.5f)] private float hitLeanStrength;
    [SerializeField, Range(0f, 0.5f)] private float hitPitchStrength;
    [SerializeField, Min(0f)] private float hitDeformationDuration;
    [SerializeField, Min(0f)] private float hitPoseDuration = 0.25f;
    [SerializeField] private Sprite rightHitPose;
    [SerializeField] private Sprite leftHitPose;
    [SerializeField] private Sprite upHitPose;
    [SerializeField] private Sprite downHitPose;
    [SerializeField] private ParticleSystem hitParticles;
    [SerializeField] private Vector2 hitParticleOffsetRange;
    [SerializeField] private bool scatterHitParticlesAroundBody;

    [SerializeField, Tooltip("냉각 적중이 이어지면 발 주변에서 작은 냉기 입자가 여러 방향으로 흩어집니다.")]
    private ParticleSystem sustainedCryoFrostPrefab;

    [Header("사망 연출")]
    [SerializeField, Min(0f)] private float deathFadeDuration = 0.55f;

    // 실행 중 참조와 상태
    private SpriteRenderer[] _spriteRenderers;
    private Color[] _originalColors;
    private SpriteRenderer _bodyRenderer;
    private SpriteRenderer _flashRenderer;
    private bool _supportsCryoFrost;
    private bool _supportsHitRecoil;
    private bool _supportsHitDeformation;
    private bool _usesRendererSpaceHitDeformation;
    private bool _usesLargeEnemyHitFeedback;
    private float _hitFlashMultiplier = 1f;
    private Animator _bodyAnimator;
    private EnemyDetection _bodyDetection;
    private Sprite _animationSpriteBeforeHitPose;
    private Sprite _activeHitPose;
    private float _hitPoseStartedAt = float.NegativeInfinity;
    private float _hitDeformationStartedAt = float.NegativeInfinity;
    private Vector2 _attackSquash;
    private float _attackLean;
    internal Vector2 BodyOffset { get; private set; }
    private float _hitLeanDirection;
    private float _hitPitchDirection;
    private BodyReaction _hitBodyReaction;
    private MaterialPropertyBlock _flashProperties;
    private Collider2D[] _colliders;
    private bool[] _originalColliderStates;
    private Rigidbody2D _rigidbody2D;
    private bool _originalRigidbodySimulation;
    private float _hitReactionElapsed = -1f;
    private double _cryoSlowEndsAt;
    private double _cryoFrostStartedAt = double.NegativeInfinity;
    private float _cryoFrostProgress = 1f;
    private Sprite _cryoFrostSprite;
    private Sprite _combatPose;
    private Vector4 _combatPoseUv;
    private Sprite FrostSprite => _combatPose != null ? _combatPose : _flashRenderer.sprite;
    private bool _cryoFrostFlipY;
    // 연속 냉각의 다음 방출 시각(필드 초)과 입자 위치·방향을 바꾸는 방출 순번입니다. 새로운 감속이 시작되면 초기화합니다.
    private double _nextCryoVaporAt;
    private int _cryoVaporSequence;
    private ParticleSystem _cryoFrostParticles;
    private Collider2D _cryoFrostFootCollider;
    private float _nextHitFlashTime;
    private float _nextHitParticleTime;
    private Vector3 _hitParticleOrigin;
    private System.Random _hitParticleRandom;
    private SlimeMidbossVisual _slimeVisual;
    private float _deathElapsed;
    private bool _isDying;

    /// <summary>서버와 클라이언트에서 사망 페이드가 시작되면 은신 연출이 본체를 다시 표시할 수 있도록 알립니다.</summary>
    internal bool IsDeathFading => _isDying;

    // 전용 사망 모션이 없는 적은 기존 페이드를 즉시 시작한다.
    internal float DeathPoseDuration { get; set; }
    internal float DeathElapsed => _isDying ? _deathElapsed : -1f;

    /// <summary>서버가 네트워크 제거까지 기다릴 사망 모션과 페이드의 전체 시간이다.</summary>
    public float DeathFadeDuration => DeathPoseDuration + deathFadeDuration;

    private float HitDeformationDuration => hitDeformationDuration > 0f ? hitDeformationDuration : hitFlashDuration;

    // Unity 생명주기

    /// <summary>재사용 시 복원할 원래 색상과 충돌·물리 상태를 저장한다.</summary>
    private void Awake()
    {
        _spriteRenderers = GetComponentsInChildren<SpriteRenderer>(true);
        _originalColors = new Color[_spriteRenderers.Length];
        for (int i = 0; i < _spriteRenderers.Length; i++)
            _originalColors[i] = _spriteRenderers[i].color;

        Vector3 worldScale = transform.lossyScale;
        _usesLargeEnemyHitFeedback = Mathf.Max(Mathf.Abs(worldScale.x), Mathf.Abs(worldScale.y)) >= LargeEnemyScaleThreshold;

        _bodyRenderer = GetComponent<SpriteRenderer>();
        var body = _bodyRenderer;
        if (body != null && body.sharedMaterial != null && body.sharedMaterial.HasProperty(HitFlashId))
        {
            _flashRenderer = body;
            _supportsCryoFrost = body.sharedMaterial.HasProperty(CryoFrostProgressId);
            _supportsHitRecoil = body.sharedMaterial.HasProperty(HitRecoilOffsetId);
            _supportsHitDeformation = (hitSquashStrength > 0f || hitLeanStrength > 0f || hitPitchStrength > 0f) &&
                body.sharedMaterial.HasProperty(HitSquashId);
            _usesRendererSpaceHitDeformation = _supportsHitDeformation && useRendererSpaceHitDeformation &&
                body.sharedMaterial.HasProperty(UseRendererSpaceHitDeformationId);
            if (rightHitPose != null || leftHitPose != null || upHitPose != null || downHitPose != null ||
                (_supportsHitDeformation && (hitLeanStrength > 0f || hitPitchStrength > 0f)))
                _bodyAnimator = GetComponent<Animator>();

            if (_supportsHitDeformation)
                _bodyDetection = GetComponent<EnemyDetection>();
        }

        if (hitParticles != null && (hitParticleOffsetRange != Vector2.zero || scatterHitParticlesAroundBody))
        {
            _hitParticleOrigin = hitParticles.transform.localPosition;
            _hitParticleRandom = new System.Random(GetInstanceID());
            if (scatterHitParticlesAroundBody)
            {
                TryGetComponent(out _slimeVisual);
                var particleRenderer = hitParticles.GetComponent<ParticleSystemRenderer>();
                if (particleRenderer != null && _bodyRenderer != null)
                {
                    particleRenderer.sortingLayerID = _bodyRenderer.sortingLayerID;
                    particleRenderer.sortingOrder = _bodyRenderer.sortingOrder + 1;
                }
            }
        }

        _colliders = GetComponentsInChildren<Collider2D>(true);
        _originalColliderStates = new bool[_colliders.Length];
        for (int i = 0; i < _colliders.Length; i++)
            _originalColliderStates[i] = _colliders[i].enabled;

        _rigidbody2D = GetComponent<Rigidbody2D>();
        if (_rigidbody2D != null)
            _originalRigidbodySimulation = _rigidbody2D.simulated;
    }

    private void OnDisable()
    {
        EndHitFlash();
        ResetHitParticles();
    }

    /// <summary>Animator가 선택한 스프라이트를 기준으로 피격과 사망 연출을 갱신한다.</summary>
    private void LateUpdate()
    {
        if (_isDying)
        {
            _deathElapsed += DeathPoseDuration > 0f ? Time.unscaledDeltaTime : Time.deltaTime;
            ApplyDeathFade();
            return;
        }

        double cryoFadeElapsed = _cryoSlowEndsAt > 0d ? FieldSimulationTime.Seconds(this) - _cryoSlowEndsAt : -1d;
        bool updateFrost = _supportsCryoFrost && _cryoSlowEndsAt > 0d &&
            (_cryoFrostProgress < 1f || _cryoFrostSprite != FrostSprite || _cryoFrostFlipY != _flashRenderer.flipY);
        if (_hitReactionElapsed < 0f && cryoFadeElapsed < 0d && !updateFrost)
            return;

        if (cryoFadeElapsed >= CryoTintFadeDuration)
            _cryoSlowEndsAt = 0d;
        if (_hitReactionElapsed >= 0f)
            _hitReactionElapsed += Time.deltaTime;
        float progress = _hitReactionElapsed < 0f || hitFlashDuration <= 0f
            ? 1f
            : Mathf.Clamp01(_hitReactionElapsed / hitFlashDuration);

        float remaining = 1f - progress;
        if (_activeHitPose != null)
            UpdateHitPose();
        ApplyHitFlash(remaining * remaining);
        if (progress >= 1f && _activeHitPose == null && !IsHitDeforming)
            _hitReactionElapsed = -1f;
    }

    // 외부 호출과 상태 변경

    /// <summary>재사용되는 몬스터의 연출과 충돌 상태를 초기화한다.</summary>
    public void ResetPresentation()
    {
        _isDying = false;
        EndHitFlash();
        ResetHitParticles();
        _deathElapsed = 0f;
        RestoreOriginalColors();

        for (int i = 0; i < _colliders.Length; i++)
        {
            if (_colliders[i] != null)
                _colliders[i].enabled = _originalColliderStates[i];
        }

        if (_rigidbody2D != null)
            _rigidbody2D.simulated = _originalRigidbodySimulation;
    }

    /// <summary>피격 점멸과 몸통 반동을 시작하고 짧게 감쇠시킨다.</summary>
    public void PlayHitFlash() => PlayHitFlash(BodyReaction.Default);

    /// <summary>광폭화 색의 강도를 적용하고 사망 중에는 색을 해제한다.</summary>
    internal void SetEnrageTint(float strength)
    {
        if (_flashRenderer == null) return;
        _flashProperties ??= new MaterialPropertyBlock();
        _flashRenderer.GetPropertyBlock(_flashProperties);
        _flashProperties.SetFloat(EnrageId, _isDying ? 0f : strength);
        _flashRenderer.SetPropertyBlock(_flashProperties);
    }

    /// <summary>피격 반동과 점멸 강도를 적용하고 같은 피격 간격에 맞춰 부가 연출을 재생할지 반환한다.</summary>
    internal bool PlayHitFlash(BodyReaction bodyReaction, float flashMultiplier = 1f)
    {
        if (_isDying)
            return false;

        if (hitFlashDuration <= 0f)
        {
            EndHitFlash(clearCryo: false);
            return false;
        }

        if (_usesLargeEnemyHitFeedback)
        {
            float currentTime = Time.time;
            if (currentTime < _nextHitFlashTime)
            {
                if (bodyReaction == BodyReaction.None)
                    StopHitDeformation();
                return false;
            }

            _nextHitFlashTime = currentTime + LargeEnemyHitEffectInterval;
        }

        _hitFlashMultiplier = flashMultiplier;
        _hitReactionElapsed = 0f;
        float moveX = _bodyAnimator != null ? _bodyAnimator.GetFloat(MoveXId) : 0f;
        Sprite hitPose = bodyReaction != BodyReaction.None ? GetDirectionalHitPose(moveX) : null;
        if (bodyReaction == BodyReaction.None)
        {
            EndHitPose();
        }
        else if (hitPose != null && Time.time >= _hitPoseStartedAt + HitPoseInterval)
        {
            EndHitPose();
            _activeHitPose = hitPose;
            _hitPoseStartedAt = Time.time;
        }

        if (bodyReaction == BodyReaction.None || hitPose != null || _activeHitPose != null)
        {
            StopHitDeformation();
        }
        else if (hitDeformationDuration <= 0f ||
            Time.time >= _hitDeformationStartedAt + HitDeformationDuration + HitDeformationRecoveryGap)
        {
            float moveY = _bodyAnimator != null && hitPitchStrength > 0f ? _bodyAnimator.GetFloat(MoveYId) : 0f;
            _hitDeformationStartedAt = _supportsHitDeformation ? Time.time : float.NegativeInfinity;
            _hitBodyReaction = bodyReaction;
            _hitLeanDirection = moveX > 0f ? -1f : 1f;
            _hitPitchDirection = moveX == 0f ? moveY : 0f;
        }
        ApplyHitFlash(1f);
        return true;
    }

    /// <summary>플레이어 감속 종료까지 냉각색을 유지한 뒤 서서히 원래 색으로 돌아간다.</summary>
    internal void PlayCryoHit(double endsAt, bool showFrost = true)
    {
        double now = FieldSimulationTime.Seconds(this);
        if (_isDying || !isActiveAndEnabled || endsAt <= _cryoSlowEndsAt || endsAt <= now)
            return;

        bool isFirstHit = _cryoSlowEndsAt <= now;
        _cryoSlowEndsAt = endsAt;
        if (isFirstHit && showFrost)
            _cryoFrostStartedAt = now;
        ApplyHitFlash(0f);
        if (isFirstHit)
        {
            _nextCryoVaporAt = now + .25d;
            _cryoVaporSequence = 0;
            if (showFrost) PlayCryoFrost(false);
        }
        else if (showFrost && sustainedCryoFrostPrefab != null && now >= _nextCryoVaporAt)
        {
            PlayCryoFrost(true);
            _cryoVaporSequence++;
            _nextCryoVaporAt = now + .25d + .06d * Mathf.Repeat(_cryoVaporSequence * .618f, 1f);
        }
    }

    /// <summary>실제 냉각 적중 때 기존 입자 시스템을 재사용해 첫 적중의 서리 또는 발목에서 떠오르는 냉기를 방출합니다.</summary>
    /// <param name="sustained">연속 적중이면 발 주변의 서로 다른 위치에서 냉기를 비스듬히 흩뿌립니다.</param>
    private void PlayCryoFrost(bool sustained)
    {
        if (_flashRenderer == null || !_flashRenderer.enabled || _flashRenderer.sprite == null)
            return;

        if (_cryoFrostParticles == null)
        {
            _cryoFrostFootCollider = transform.Find("Foot")?.GetComponent<Collider2D>();
            _cryoFrostParticles = sustainedCryoFrostPrefab != null
                ? Instantiate(sustainedCryoFrostPrefab, transform, false)
                : CreateFirstHitFrost();
            if (_cryoFrostParticles == null) return;
            _cryoFrostParticles.name = "Cryo Hit Frost";
            _cryoFrostParticles.gameObject.layer = _flashRenderer.gameObject.layer;
        }

        var frostRenderer = _cryoFrostParticles.GetComponent<ParticleSystemRenderer>();
        frostRenderer.sortingLayerID = _flashRenderer.sortingLayerID;
        frostRenderer.sortingOrder = _flashRenderer.sortingOrder + 1;
        Vector3 origin = _cryoFrostFootCollider != null
            ? _cryoFrostFootCollider.transform.TransformPoint(_cryoFrostFootCollider.offset)
            : transform.position;
        _cryoFrostParticles.Play(false);
        if (sustained)
        {
            var settings = _cryoFrostParticles.main;
            var lifetime = settings.startLifetime;
            var size = settings.startSize;
            var colors = settings.startColor;
            float footHalfWidth = Mathf.Min(_flashRenderer.bounds.extents.x * .62f, 2.75f);
            Vector3 footPosition = origin + (Vector3)BodyOffset;
            // 발 사이와 바깥 가장자리를 고르게 샘플링하고, 방출 각도는 별도 주기로 바꿔 같은 궤적이 겹치는 것을 줄입니다.
            for (int index = 0; index < 2; index++)
            {
                bool isPrimary = index == 0;
                int particleIndex = _cryoVaporSequence * 2 + index + 1;
                float lateralPosition = Mathf.Repeat(particleIndex * .618034f, 1f) * 2f - 1f;
                float scatterAngle = Mathf.Lerp(-12f, 62f, Mathf.Repeat(particleIndex * .414214f, 1f)) * Mathf.Deg2Rad;
                float direction = lateralPosition < 0f ? -1f : 1f;
                float variation = Mathf.Repeat((_cryoVaporSequence + 1) * .618f + index * .37f, 1f);
                float height = .15f + .55f * variation;
                float speed = 2.8f + 1.1f * variation;
                _cryoFrostParticles.Emit(new ParticleSystem.EmitParams
                {
                    position = footPosition + new Vector3(lateralPosition * footHalfWidth, height),
                    velocity = new Vector3(direction * Mathf.Cos(scatterAngle), Mathf.Sin(scatterAngle)) * speed,
                    startLifetime = (isPrimary ? lifetime.constantMax : lifetime.constantMin) + .1f * variation,
                    startSize = (isPrimary ? size.constantMax : size.constantMin) + .05f * variation,
                    startColor = isPrimary ? colors.colorMax : colors.colorMin
                }, 1);
            }
            return;
        }

        float halfSpread = Mathf.Min(_flashRenderer.bounds.extents.x * 0.6f, 0.45f);
        for (int i = 0; i < 5; i++)
        {
            float spread = (i - 2) * 0.5f;
            var particle = new ParticleSystem.EmitParams
            {
                position = origin + Vector3.right * (spread * halfSpread),
                velocity = new Vector3(spread * 0.65f, 0.15f + (1f - Mathf.Abs(spread)) * 0.18f, 0f),
                startLifetime = 0.14f + (1f - Mathf.Abs(spread)) * 0.08f,
                startSize = 0.08f + Mathf.Abs(spread) * 0.025f,
                startColor = new Color(0.67f, 0.88f, 0.96f, 0.75f)
            };
            _cryoFrostParticles.Emit(particle, 1);
        }
    }

    /// <summary>별도의 냉기 프리팹이 없는 적이 처음 냉각될 때 사용할 서리 입자 시스템을 준비합니다.</summary>
    /// <returns>첫 적중에 재사용할 시스템입니다. 스프라이트 셰이더가 없으면 생성을 중단하고 null을 반환합니다.</returns>
    private ParticleSystem CreateFirstHitFrost()
    {
        if (_cryoFrostMaterial == null)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null)
                return null;
            _cryoFrostMaterial = new Material(shader) { hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild };
        }

        var frost = new GameObject("Cryo Hit Frost") { layer = _flashRenderer.gameObject.layer };
        frost.transform.SetParent(transform, false);
        var particles = frost.AddComponent<ParticleSystem>();
        particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = particles.main;
        main.playOnAwake = false;
        main.loop = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.scalingMode = ParticleSystemScalingMode.Local;
        main.maxParticles = 8;
        var emission = particles.emission;
        emission.enabled = false;
        var shape = particles.shape;
        shape.enabled = false;
        var fade = particles.colorOverLifetime;
        fade.enabled = true;
        fade.color = new Gradient
        {
            alphaKeys = new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) }
        };
        frost.GetComponent<ParticleSystemRenderer>().sharedMaterial = _cryoFrostMaterial;
        return particles;
    }

    /// <summary>이미 방출한 파편을 남겨 두고 새 피격 파편을 재생한다.</summary>
    public void PlayHitParticles()
    {
        if (hitParticles == null || Time.time < _nextHitParticleTime)
            return;

        float particleInterval = _usesLargeEnemyHitFeedback ? LargeEnemyHitEffectInterval : HitParticleInterval;
        _nextHitParticleTime = Time.time + particleInterval;
        if (scatterHitParticlesAroundBody)
        {
            EmitBodyEdgeParticles();
            return;
        }

        hitParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        if (_hitParticleRandom != null)
        {
            float x = (float)(_hitParticleRandom.NextDouble() * 2d - 1d);
            float y = (float)(_hitParticleRandom.NextDouble() * 2d - 1d);
            hitParticles.transform.localPosition = _hitParticleOrigin
                + new Vector3(x * hitParticleOffsetRange.x, y * hitParticleOffsetRange.y, 0f);
        }

        hitParticles.Play(true);
    }

    private void EmitBodyEdgeParticles()
    {
        if (_bodyRenderer == null || _bodyRenderer.sprite == null || _hitParticleRandom == null)
            return;

        Sprite sprite = _bodyRenderer.sprite;
        var vertices = sprite.vertices;
        var triangles = sprite.triangles;
        if (triangles.Length == 0)
            return;

        float bottom = float.PositiveInfinity;
        float top = float.NegativeInfinity;
        foreach (Vector2 vertex in vertices)
        {
            bottom = Mathf.Min(bottom, vertex.y);
            top = Mathf.Max(top, vertex.y);
        }

        bool rightSide = _hitParticleRandom.Next(2) == 0;
        float height = Mathf.Lerp(bottom, top, Mathf.Lerp(0.32f, 0.60f, (float)_hitParticleRandom.NextDouble()));
        float bodyEdge = rightSide ? float.NegativeInfinity : float.PositiveInfinity;
        for (int triangle = 0; triangle < triangles.Length; triangle += 3)
        {
            for (int edge = 0; edge < 3; edge++)
            {
                Vector2 from = vertices[triangles[triangle + edge]];
                Vector2 to = vertices[triangles[triangle + (edge + 1) % 3]];
                if ((from.y > height) == (to.y > height))
                    continue;

                float x = Mathf.Lerp(from.x, to.x, (height - from.y) / (to.y - from.y));
                bodyEdge = rightSide ? Mathf.Max(bodyEdge, x) : Mathf.Min(bodyEdge, x);
            }
        }

        if (float.IsInfinity(bodyEdge))
            return;

        float flipX = _bodyRenderer.flipX ? -1f : 1f;
        float flipY = _bodyRenderer.flipY ? -1f : 1f;
        Transform bodyTransform = _bodyRenderer.transform;
        Vector3 outward = bodyTransform.TransformVector(new Vector3(rightSide ? flipX : -flipX, 0f, 0f)).normalized;
        Vector3 tangent = bodyTransform.TransformVector(Vector3.up).normalized;
        Vector3 position = bodyTransform.TransformPoint(bodyEdge * flipX, height * flipY, 0f)
            + outward * HitParticleBoundaryPadding;

        if (_slimeVisual != null)
        {
            _slimeVisual.SplashOnHit(position + (Vector3)BodyOffset, outward);
            return;
        }

        hitParticles.Play(false);
        const int particleCount = 7;
        for (int i = 0; i < particleCount; i++)
        {
            float speed = Mathf.Lerp(0.8f, 1.6f, (float)_hitParticleRandom.NextDouble());
            float spread = Mathf.Lerp(-0.55f, 0.55f, (float)_hitParticleRandom.NextDouble());
            hitParticles.Emit(new ParticleSystem.EmitParams
            {
                position = position,
                velocity = (outward + tangent * spread).normalized * speed,
                applyShapeToPosition = false
            }, 1);
        }
    }

    /// <summary>네트워크 사망 시각을 기준으로 페이드를 시작하고 물리 충돌을 끈다.</summary>
    public void BeginDeathFade(double deathTime, double currentServerTime)
    {
        if (_isDying)
            return;

        _isDying = true;
        EndHitFlash();
        _deathElapsed = Mathf.Max(0f, (float)(currentServerTime - deathTime));

        foreach (Collider2D collider in _colliders)
        {
            if (collider != null)
                collider.enabled = false;
        }

        if (_rigidbody2D != null)
        {
            _rigidbody2D.linearVelocity = Vector2.zero;
            _rigidbody2D.angularVelocity = 0f;
            _rigidbody2D.simulated = false;
        }

        ApplyDeathFade();
    }

    // 내부 처리
    private void ResetHitParticles()
    {
        _nextHitParticleTime = 0f;
        if (_cryoFrostParticles != null)
            _cryoFrostParticles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (hitParticles == null)
            return;

        hitParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (_hitParticleRandom != null)
            hitParticles.transform.localPosition = _hitParticleOrigin;
    }

    private void EndHitFlash(bool clearCryo = true)
    {
        if (clearCryo)
        {
            if (_slimeVisual != null) SetEnrageTint(0f);
            SetAttackBodyPose(Vector2.zero, 0f);
        }
        _nextHitFlashTime = 0f;
        _hitPoseStartedAt = float.NegativeInfinity;
        EndHitPose();
        StopHitDeformation();
        if (_hitReactionElapsed < 0f && _cryoSlowEndsAt <= 0d)
            return;

        _hitReactionElapsed = -1f;
        if (clearCryo)
        {
            _cryoSlowEndsAt = 0d;
            _cryoFrostStartedAt = double.NegativeInfinity;
        }
        ApplyHitFlash(0f);
    }

    private Sprite GetDirectionalHitPose(float moveX)
    {
        if (_bodyAnimator == null)
            return null;

        if (moveX != 0f)
            return moveX > 0f ? rightHitPose : leftHitPose;

        float moveY = _bodyAnimator.GetFloat(MoveYId);
        return moveY switch
        {
            > 0f => upHitPose,
            < 0f => downHitPose,
            _ => null
        };
    }

    private void UpdateHitPose()
    {
        if (_flashRenderer == null || _bodyAnimator == null)
        {
            EndHitPose();
            return;
        }

        float poseDuration = _bodyAnimator.GetBool(IsMovingId)
            ? Mathf.Min(MovingHitPoseDuration, hitPoseDuration)
            : hitPoseDuration;
        if (Time.time >= _hitPoseStartedAt + poseDuration)
        {
            EndHitPose();
            return;
        }

        Sprite facingHitPose = GetDirectionalHitPose(_bodyAnimator.GetFloat(MoveXId));
        if (facingHitPose != null && facingHitPose != _activeHitPose)
        {
            EndHitPose();
            _activeHitPose = facingHitPose;
        }

        Sprite animationSprite = _flashRenderer.sprite;
        if (animationSprite != null && animationSprite != _activeHitPose)
        {
            // Animator가 기록한 최신 프레임을 보관하고 이번 렌더링에만 피격 포즈를 사용한다.
            _animationSpriteBeforeHitPose = animationSprite;
            _flashRenderer.sprite = _activeHitPose;
        }
    }

    private void EndHitPose()
    {
        if (_animationSpriteBeforeHitPose != null && _flashRenderer != null && _flashRenderer.sprite == _activeHitPose)
            _flashRenderer.sprite = _animationSpriteBeforeHitPose;

        _animationSpriteBeforeHitPose = null;
        _activeHitPose = null;
    }

    /// <summary>셰이더를 지원하는 몸통만 점멸시킨다. 기존 머티리얼은 색상 점멸을 사용한다.</summary>
    private void ApplyHitFlash(float amount)
    {
        double cryoTime = _cryoSlowEndsAt > 0d ? FieldSimulationTime.Seconds(this) : 0d;
        float cryoAmount = _cryoSlowEndsAt > 0d
            ? Mathf.SmoothStep(1f, 0f, (float)(cryoTime - _cryoSlowEndsAt) / CryoTintFadeDuration)
            : 0f;
        float flashAmount = Mathf.Clamp01(amount * _hitFlashMultiplier *
            (_usesLargeEnemyHitFeedback ? LargeEnemyFlashMultiplier : 1f)) * (1f - cryoAmount);

        if (_flashRenderer != null)
        {
            _flashProperties ??= new MaterialPropertyBlock();
            _flashRenderer.GetPropertyBlock(_flashProperties);
            _flashProperties.SetFloat(HitFlashId, flashAmount);
            _flashProperties.SetFloat(CryoHitId, cryoAmount);
            _flashProperties.SetColor(CryoShadowTintId, CryoShadowTint);
            _flashProperties.SetColor(CryoHighlightTintId, CryoHighlightTint);
            _flashProperties.SetFloat(CryoTintStrengthId, CryoTintStrength);
            if (_supportsCryoFrost && cryoAmount > 0f)
                ApplyCryoFrostProperties(cryoTime);
            if (_supportsHitRecoil)
            {
                var sprite = _flashRenderer.sprite;
                float offset = sprite != null && _hitBodyReaction != BodyReaction.None
                    ? hitRecoilPixels * amount / sprite.pixelsPerUnit
                    : 0f;
                _flashProperties.SetFloat(HitRecoilOffsetId, offset);
            }
            if (_supportsHitDeformation)
                WriteBodyDeformationProperties();
            _flashRenderer.SetPropertyBlock(_flashProperties);
            return;
        }

        for (int i = 0; i < _spriteRenderers.Length; i++)
        {
            SpriteRenderer spriteRenderer = _spriteRenderers[i];
            if (spriteRenderer == null)
                continue;

            Color tint = hitColor;
            tint.a = _originalColors[i].a;
            Color currentColor = Color.Lerp(_originalColors[i], tint, flashAmount);
            spriteRenderer.color = ApplyCryoTint(currentColor, cryoAmount);
        }
    }

    /// <summary>전투 자세가 바뀌면 새 몸체 영역을 기억합니다. 이번 프레임의 피격 갱신이 이미 끝났어도 서리를 즉시 맞춥니다.</summary>
    /// <param name="pose">Animator 대신 표시할 스프라이트입니다. null이면 Animator의 현재 자세로 돌아갑니다.</param>
    /// <param name="outerUv">투명 여백을 뺀 영역의 최소 및 최대 UV입니다. 영벡터이면 기본 영역을 사용합니다.</param>
    internal void SetCombatFrostFrame(Sprite pose, Vector4 outerUv)
    {
        _combatPose = pose;
        _combatPoseUv = outerUv;
        if (!_supportsCryoFrost || _cryoSlowEndsAt <= 0d || _flashRenderer == null) return;

        // 감염핵과 피격 변형 등 다른 연출이 같은 프레임에 기록한 값도 보존합니다.
        _flashRenderer.GetPropertyBlock(_flashProperties);
        ApplyCryoFrostProperties(FieldSimulationTime.Seconds(this));
        _flashRenderer.SetPropertyBlock(_flashProperties);
    }

    /// <summary>표시할 자세의 UV를 발에서 머리로 정규화하고 첫 냉각 타격 이후의 진행률을 기록합니다.</summary>
    /// <param name="now">감속 종료 시각과 같은 기준의 필드 시각입니다. 단위는 초입니다.</param>
    private void ApplyCryoFrostProperties(double now)
    {
        Sprite sprite = FrostSprite;
        bool flipY = _flashRenderer.flipY;
        if (_cryoFrostSprite != sprite || _cryoFrostFlipY != flipY)
        {
            _cryoFrostSprite = sprite;
            _cryoFrostFlipY = flipY;
            Vector4 uvTransform = Vector4.zero;
            if (sprite != null)
            {
                Vector4 outerUv = _combatPose != null && _combatPoseUv != Vector4.zero
                    ? _combatPoseUv : DataUtility.GetOuterUV(sprite);
                float width = outerUv.z - outerUv.x;
                float height = outerUv.w - outerUv.y;
                if (width > 0f && height > 0f)
                {
                    bool atlasFlipsY = sprite.packingRotation is SpritePackingRotation.FlipVertical or SpritePackingRotation.Rotate180;
                    bool reverseY = flipY ^ atlasFlipsY;
                    uvTransform = new Vector4(outerUv.x, reverseY ? outerUv.w : outerUv.y,
                        1f / width, (reverseY ? -1f : 1f) / height);
                }
            }
            _flashProperties.SetVector(CryoFrostUvTransformId, uvTransform);
        }

        _cryoFrostProgress = Mathf.Clamp01((float)(now - _cryoFrostStartedAt) / CryoFrostSweepDuration);
        _flashProperties.SetFloat(CryoFrostProgressId, _cryoFrostProgress);
    }

    private static Color ApplyCryoTint(Color color, float amount)
    {
        float luminance = color.r * 0.2126f + color.g * 0.7152f + color.b * 0.0722f;
        Color tint = Color.Lerp(CryoShadowTint, CryoHighlightTint, Mathf.SmoothStep(0f, 0.75f, luminance));
        float blend = CryoTintStrength * Mathf.Clamp01(amount);
        color.r = Mathf.Lerp(color.r, tint.r, blend);
        color.g = Mathf.Lerp(color.g, tint.g, blend);
        color.b = Mathf.Lerp(color.b, tint.b, blend);
        return color;
    }

    internal bool IsHitDeforming => Time.time < _hitDeformationStartedAt + HitDeformationDuration;

    /// <summary>충돌 위치를 유지하면서 본체의 눌림과 기울기, 화면상 위치를 조절한다.</summary>
    internal void SetAttackBodyPose(Vector2 squash, float lean, Vector2 worldOffset = default)
    {
        if (!_usesRendererSpaceHitDeformation || _flashRenderer == null)
            return;
        if (_isDying)
        {
            squash = Vector2.zero;
            lean = 0f;
            worldOffset = Vector2.zero;
        }
        if (squash == Vector2.zero && lean == 0f && worldOffset == Vector2.zero &&
            _attackSquash == Vector2.zero && _attackLean == 0f && BodyOffset == Vector2.zero)
            return;

        _attackSquash = squash;
        _attackLean = lean;
        BodyOffset = worldOffset;
        _flashProperties ??= new MaterialPropertyBlock();
        _flashRenderer.GetPropertyBlock(_flashProperties);
        WriteBodyDeformationProperties();
        _flashRenderer.SetPropertyBlock(_flashProperties);
    }

    /// <summary>공격 자세와 피격 반동을 반영해 본체 변형 값을 셰이더에 전달한다.</summary>
    private void WriteBodyDeformationProperties()
    {
        float lean = 0f;
        Vector4 squash = !_isDying && (_attackSquash != Vector2.zero || _attackLean != 0f ||
            (IsHitDeforming && (_bodyDetection == null || _bodyDetection.IsDetected)))
            ? GetBodyDeformation(out lean)
            : Vector4.zero;
        _flashProperties.SetVector(HitSquashId, squash);
        _flashProperties.SetFloat(HitLeanId, lean);
        if (!_usesRendererSpaceHitDeformation)
            return;

        bool hasDeformation = squash.x != 0f || squash.y != 0f || lean != 0f || BodyOffset != Vector2.zero;
        _flashProperties.SetFloat(UseRendererSpaceHitDeformationId, hasDeformation ? 1f : 0f);
        if (hasDeformation)
        {
            // 이동과 도약의 표시 변위만 월드 변환에 더한다. 물리 루트는 이동시키지 않는다.
            var toWorld = _flashRenderer.localToWorldMatrix;
            toWorld.m03 += BodyOffset.x;
            toWorld.m13 += BodyOffset.y;
            _flashProperties.SetMatrix(HitRendererLocalToWorldId, toWorld);
            _flashProperties.SetMatrix(HitRendererWorldToLocalId, _flashRenderer.worldToLocalMatrix);
        }
    }

    private void StopHitDeformation()
    {
        _hitDeformationStartedAt = float.NegativeInfinity;
        _hitBodyReaction = BodyReaction.None;
    }

    private Vector4 GetBodyDeformation(out float lean)
    {
        lean = 0f;
        var sprite = _flashRenderer.sprite;
        if (sprite == null)
            return Vector4.zero;

        var vertices = sprite.GetVertexAttribute<Vector3>(VertexAttribute.Position);
        if (vertices.Length == 0)
            return Vector4.zero;

        float left = float.PositiveInfinity;
        float right = float.NegativeInfinity;
        float bottom = float.PositiveInfinity;
        foreach (Vector3 vertex in vertices)
        {
            left = Mathf.Min(left, vertex.x);
            right = Mathf.Max(right, vertex.x);
            bottom = Mathf.Min(bottom, _flashRenderer.flipY ? -vertex.y : vertex.y);
        }

        float center = (left + right) * 0.5f;
        // 슬라임의 공격 프레임은 가시와 파편이 발 피벗 아래까지 내려온다.
        if (_slimeVisual != null)
            bottom = 0f;
        if (_flashRenderer.flipX)
            center = -center;

        if (_attackSquash != Vector2.zero || _attackLean != 0f)
        {
            lean = _attackLean;
            return new Vector4(_attackSquash.x, _attackSquash.y, center, bottom);
        }

        float duration = HitDeformationDuration;
        float hold = Mathf.Min(HitDeformationHoldDuration, duration * 0.5f);
        float elapsed = hitDeformationDuration > 0f ? Time.time - _hitDeformationStartedAt : _hitReactionElapsed;
        float remaining = 1f - Mathf.InverseLerp(hold, duration, elapsed);
        float strength = remaining * remaining;
        if (_slimeVisual != null)
            strength = remaining * Mathf.Cos((1f - remaining) * 2f * Mathf.PI);
        float squash = _hitBodyReaction == BodyReaction.LeanOnly ? 0f : hitSquashStrength * strength;
        float pitch = 0f;
        if (_hitBodyReaction != BodyReaction.SquashOnly)
        {
            float leanMultiplier = _usesLargeEnemyHitFeedback ? LargeEnemyLeanMultiplier : 1f;
            lean = _hitLeanDirection * (hitPitchStrength > 0f ? 1f - Mathf.Abs(_hitPitchDirection) : 1f) *
                hitLeanStrength * strength * leanMultiplier;
            pitch = -_hitPitchDirection * hitPitchStrength * strength * leanMultiplier;
        }
        return new Vector4(squash * 0.75f, pitch - squash, center, bottom);
    }

    /// <summary>사망 경과 시간에 따라 모든 자식 스프라이트의 투명도를 낮춘다.</summary>
    private void ApplyDeathFade()
    {
        float fadeElapsed = _deathElapsed - DeathPoseDuration;
        float progress = deathFadeDuration <= 0f
            ? (fadeElapsed >= 0f ? 1f : 0f)
            : Mathf.Clamp01(fadeElapsed / deathFadeDuration);

        for (int i = 0; i < _spriteRenderers.Length; i++)
        {
            SpriteRenderer spriteRenderer = _spriteRenderers[i];
            if (spriteRenderer == null)
                continue;

            Color color = _originalColors[i];
            color.a *= 1f - progress;
            spriteRenderer.color = color;
        }
    }

    /// <summary>피격과 사망 연출 이전에 저장한 색상을 복원한다.</summary>
    private void RestoreOriginalColors()
    {
        for (int i = 0; i < _spriteRenderers.Length; i++)
        {
            if (_spriteRenderers[i] != null)
                _spriteRenderers[i].color = _originalColors[i];
        }
    }
}
