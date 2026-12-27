// Unity가 개체를 활성화할 때 탐지 상태를 읽고, 상태가 바뀌면 Update에서 본체의 은신 강도를 보간합니다.
// LateUpdate에서 접근 중 한 번 켜지는 눈빛과 공격 후 재은신 진행도를 구해 본체와 지면에 함께 전달합니다.
// 공격과 탐지 판정은 변경하지 않으며, 사망 시 본체의 표시를 EnemyHitDeathVisual에 맡깁니다.
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>EnemyDetection의 탐지 상태에 맞춰 본체와 지면에 같은 은신 강도를 적용합니다.</summary>
[DefaultExecutionOrder(10)]
[RequireComponent(typeof(SpriteRenderer), typeof(EnemyDetection))]
public sealed class StealthEnemyVisual : MonoBehaviour
{
    // [상수와 공통 식별자]
    private static readonly int StealthAmountId =
        Shader.PropertyToID("_StealthAmount");
    private static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
    private static readonly int CryoHitId = Shader.PropertyToID("_CryoHit");
    private static readonly int HitSquashId = Shader.PropertyToID("_HitSquash");
    private static readonly int GroundRefractionId = Shader.PropertyToID("_GroundRefraction");
    private static readonly int WarpMotionId = Shader.PropertyToID("_WarpMotion");
    private static readonly int StalkVisualId = Shader.PropertyToID("_StalkVisual");
    private static readonly int HuntVisualId = Shader.PropertyToID("_HuntVisual");
    private static readonly int AttackVisualId = Shader.PropertyToID("_AttackVisual");
    private static readonly int MoveStateHash = Animator.StringToHash("Move");
    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");
    private static readonly int AttackStateHash = Animator.StringToHash("Attack");
    private static readonly int WarpSpriteRectId = Shader.PropertyToID("_WarpSpriteRect");
    private static readonly int ProtectedRectId = Shader.PropertyToID("_ProtectedRect");
    private const float MaximumWarpWidthFraction = 0.3f;
    // 월드 거리 경계에서 반복 점멸하지 않도록 재진입을 허용하는 거리를 더 넓게 둡니다.
    private const float GlintDistance = 8f;
    private const float GlintResetDistance = 10f;
    private const float GlintDurationSeconds = 0.22f;

    // [Inspector 설정과 제작 참조]

    [Header("참조")]
    [SerializeField] private SpriteRenderer spriteRenderer;
    [SerializeField] private EnemyDetection enemyDetection;

    [Header("전환 시간")]
    [SerializeField, Min(0f)] private float revealDuration = 1f;
    [SerializeField, Min(0f)] private float stealthDuration = 2f;
    [SerializeField, Range(0f, 1f)]
    private float detectedStealthAmount = 0.6f;
    [SerializeField, Range(0f, 1f)]
    private float undetectedStealthAmount = 0.95f;

    // [실행 중 참조와 상태]
    private MaterialPropertyBlock _propertyBlock;
    private MaterialPropertyBlock _groundProperties;
    private SpriteRenderer _groundRenderer;
    private EnemyHealth _health;
    private EnemyHitDeathVisual _hitDeathVisual;
    private EnemyMovement _movement;
    private EnemyTargeting _targeting;
    private EnemyNetworkDetection _networkDetection;
    private EnemyAssassinAbility _assassinAbility;
    private Animator _animator;
    private Vector2 _previousPosition;
    // 물리 갱신 사이에 속도가 0으로 튀지 않도록 보간한 초당 월드 이동량입니다. 재활성화할 때 초기화합니다.
    private Vector2 _smoothedVelocity;
    // 같은 대상을 계속 쫓을 때는 보폭이나 공격 횟수에 관계없이 한 번만 눈을 밝힙니다.
    private Transform _glintTarget;
    private bool _hasFlashed;
    private float _glintTimeRemaining;
    private readonly List<SpriteRenderer> _mapFacilityRenderers = new();
    private bool _mapFacilitiesDirty;
    private float _currentStealthAmount;
    private float _targetStealthAmount;
    private float _transitionStartAmount;
    private float _transitionElapsed;

    // [Unity 생명주기]

    /// <summary>스프라이트·탐지 참조와 개체별 셰이더 값 전달용 블록을 준비합니다.</summary>
    private void Awake()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        if (enemyDetection == null)
            enemyDetection = GetComponent<EnemyDetection>();

        _propertyBlock = new MaterialPropertyBlock();
        _health = GetComponent<EnemyHealth>();
        _hitDeathVisual = GetComponent<EnemyHitDeathVisual>();
        _movement = GetComponent<EnemyMovement>();
        _targeting = GetComponent<EnemyTargeting>();
        _networkDetection = GetComponent<EnemyNetworkDetection>();
        _assassinAbility = GetComponent<EnemyAssassinAbility>();
        _animator = GetComponent<Animator>();
    }

    /// <summary>탐지 이벤트를 구독하고 현재 탐지 상태에 맞춰 은신값을 초기화합니다.</summary>
    private void OnEnable()
    {
        enemyDetection.DetectionChanged += OnDetectionChanged;
        FieldTurretInstanceRegistry.Registered += OnTurretChanged;
        FieldTurretInstanceRegistry.Unregistered += OnTurretChanged;
        _previousPosition = spriteRenderer.transform.position;
        _smoothedVelocity = Vector2.zero;
        _glintTarget = null;
        _hasFlashed = false;
        _glintTimeRemaining = 0f;
        _mapFacilitiesDirty = true;

        _currentStealthAmount = enemyDetection.IsDetected ? detectedStealthAmount : undetectedStealthAmount;
        _targetStealthAmount = _currentStealthAmount;
        _transitionStartAmount = _currentStealthAmount;
        _transitionElapsed = 0f;
        ApplyStealthAmount(_currentStealthAmount);
    }

    /// <summary>탐지 전환을 보간합니다. LateUpdate에서 공격 연출과 함께 렌더러에 전달합니다.</summary>
    private void Update()
    {
        if (Mathf.Approximately(_currentStealthAmount, _targetStealthAmount))
            return;

        float duration = _targetStealthAmount < _transitionStartAmount
            ? revealDuration
            : stealthDuration;

        if (duration <= 0f)
        {
            _currentStealthAmount = _targetStealthAmount;
        }
        else
        {
            _transitionElapsed += Time.deltaTime;

            float progress = Mathf.Clamp01(_transitionElapsed / duration);
            _currentStealthAmount = Mathf.Lerp(
                _transitionStartAmount,
                _targetStealthAmount,
                progress);
        }
    }

    /// <summary>이벤트 구독을 해제하고 비활성화 직전의 눈빛과 그림자를 지웁니다.</summary>
    private void OnDisable()
    {
        enemyDetection.DetectionChanged -= OnDetectionChanged;
        FieldTurretInstanceRegistry.Registered -= OnTurretChanged;
        FieldTurretInstanceRegistry.Unregistered -= OnTurretChanged;
        if (spriteRenderer != null) ApplyStealthAmount(0f);
        if (_groundRenderer != null) _groundRenderer.enabled = false;
    }

    // [내부 처리]

    /// <summary>
    /// 애니메이션 갱신 후 본체와 지면에 같은 보폭과 공격 시점을 전달하고, 지면에는 실제 이동 방향도 전달합니다.
    /// 사망하거나 본체를 표시할 수 없으면 그림자와 공격 예고를 함께 끕니다.
    /// </summary>
    private void LateUpdate()
    {
        Vector2 position = spriteRenderer.transform.position;
        Vector2 motion = position - _previousPosition;
        _previousPosition = position;
        float deltaTime = Time.deltaTime;
        if (deltaTime > 0f)
            _smoothedVelocity = Vector2.Lerp(_smoothedVelocity, motion / deltaTime, 1f - Mathf.Exp(-14f * deltaTime));

        // 클라이언트는 체력 갱신과 별도로 사망 연출을 시작할 수 있습니다.
        // 은신을 풀어 EnemyHitDeathVisual이 조절하는 본체 알파로 사라지게 합니다.
        bool isDying = (_hitDeathVisual != null && _hitDeathVisual.IsDeathFading) || (_health != null && _health.IsDead);
        if (isDying || _currentStealthAmount <= 0f || !spriteRenderer.enabled || spriteRenderer.sprite == null)
        {
            _glintTimeRemaining = 0f;
            ApplyStealthAmount(isDying ? 0f : _currentStealthAmount);
            if (_groundRenderer != null) _groundRenderer.enabled = false;
            return;
        }

        if (_groundRenderer == null && !TryCreateGroundRenderer())
        {
            // 굴절 레이어가 없는 씬에서는 은신한 적이 완전히 사라지지 않도록 본체를 표시합니다.
            ApplyStealthAmount(0f);
            return;
        }
        _groundRenderer.sprite = spriteRenderer.sprite;
        _groundRenderer.flipX = spriteRenderer.flipX;
        _groundRenderer.flipY = spriteRenderer.flipY;
        _groundRenderer.color = spriteRenderer.color;
        _groundRenderer.enabled = true;

        Bounds shape = spriteRenderer.bounds;
        // 감속 상태에서는 굴절도 약해지도록 감속 전 기본 속도를 기준으로 사용합니다.
        float baseSpeed = _movement != null ? _movement.BaseMoveSpeed : 0f;
        float speedRatio = baseSpeed > 0f ? Mathf.Clamp01(_smoothedVelocity.magnitude / baseSpeed) : 0f;
        Vector2 direction = _smoothedVelocity.normalized;
        Transform target = _targeting != null ? _targeting.Target : null;
        // 타깃이 없으면 탐지 시 1, 미탐지 시 0을 접근 강도로 사용해 착지 반사광과 지면의 그늘, 굴절 가시성, 밝기 차이 강조를 조절합니다.
        // 원격 클라이언트에서 한 번 밝아지는 포착 눈빛은 서버가 보낸 알림으로 시작합니다.
        float distance = target != null ? Vector2.Distance(position, target.position) : float.PositiveInfinity;
        float approach = target != null ? Mathf.InverseLerp(12f, 5f, distance) : (enemyDetection.IsDetected ? 1f : 0f);
        AnimatorStateInfo state = _animator != null && _animator.isActiveAndEnabled && _animator.isInitialized
            ? _animator.GetCurrentAnimatorStateInfo(0)
            : default;
        Vector4 stalk = GetStalkVisual(state, speedRatio, approach);
        Vector4 attack = GetAttackVisual(state);
        float glint = UpdateApproachGlint(target, distance, state.shortNameHash == MoveStateHash && speedRatio > 0.05f);
        Vector4 hunt = new(glint, GetShadowPhase(), 0f, 0f);
        // 공격 후 꼬리부터 사라지는 위치를 일치시키기 위해 두 렌더러가 본체의 같은 월드 경계를 사용합니다.
        Vector4 spriteRect = new(shape.center.x, shape.center.y, shape.extents.x, shape.extents.y);
        ApplyStealthAmount(_currentStealthAmount, attack, stalk, hunt, spriteRect);
        _groundProperties.SetVector(StalkVisualId, stalk);
        _groundProperties.SetVector(HuntVisualId, hunt);
        _groundProperties.SetVector(AttackVisualId, attack);
        _groundProperties.SetFloat(HitFlashId, _propertyBlock.GetFloat(HitFlashId));
        _groundProperties.SetFloat(CryoHitId, _propertyBlock.GetFloat(CryoHitId));
        _groundProperties.SetVector(HitSquashId, _propertyBlock.GetVector(HitSquashId));
        _groundProperties.SetFloat(StealthAmountId, _currentStealthAmount);
        _groundProperties.SetVector(WarpMotionId, new Vector4(direction.x, direction.y, speedRatio, approach));
        _groundProperties.SetVector(WarpSpriteRectId, spriteRect);
        _groundProperties.SetVector(ProtectedRectId, GetProtectedMapRect(shape));
        _groundRenderer.SetPropertyBlock(_groundProperties);
    }

    /// <summary>서버가 처음 근접하거나 원격 화면이 EnemyNetworkDetection의 알림을 받으면 눈빛 재생을 시작합니다.</summary>
    internal void PlayApproachGlint()
    {
        _glintTimeRemaining = GlintDurationSeconds;
    }

    /// <summary>LateUpdate에서 서버와 로컬 테스트 개체만 포착 여부를 결정하고, 각 화면은 눈빛을 보간합니다.</summary>
    /// <param name="target">현재 추적 대상입니다. 타깃을 동기화하지 않는 클라이언트에서는 null입니다.</param>
    /// <param name="distance">대상까지의 월드 거리입니다. 타깃이 없으면 양의 무한대입니다.</param>
    /// <param name="isMoving">이동 동작을 재생하며 실제로 이동 중인지 나타냅니다.</param>
    /// <returns>포착 순간의 호박색 밝기입니다. 정지하거나 공격으로 넘어가면 즉시 0이 됩니다.</returns>
    private float UpdateApproachGlint(Transform target, float distance, bool isMoving)
    {
        bool isRemote = _networkDetection != null && _networkDetection.IsSpawned && !_networkDetection.IsServer;
        if (!isRemote)
        {
            if (target != _glintTarget || distance >= GlintResetDistance)
            {
                _glintTarget = target;
                _hasFlashed = false;
                _glintTimeRemaining = 0f;
            }
            if (isMoving && !_hasFlashed && distance <= GlintDistance)
            {
                _hasFlashed = true;
                PlayApproachGlint();
                if (_networkDetection != null) _networkDetection.NotifyApproachGlint();
            }
        }

        if (_glintTimeRemaining <= 0f) return 0f;

        // 원격에서는 이동 상태보다 알림이 먼저 도착할 수 있어 재생 시간은 흘려보내되 정지·공격 중에는 표시하지 않습니다.
        _glintTimeRemaining = Mathf.Max(0f, _glintTimeRemaining - Time.deltaTime);
        if (!isMoving) return 0f;
        float progress = 1f - _glintTimeRemaining / GlintDurationSeconds;
        return Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.22f, progress))
            * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.36f, 1f, progress));
    }

    /// <summary>게임 난수 상태를 바꾸지 않고 개체 식별자로 그림자 무늬와 호박색 밝기를 정합니다.</summary>
    /// <returns>함께 생성된 개체의 연속된 식별자를 0~1 범위에 분산한 값입니다.</returns>
    private float GetShadowPhase()
    {
        // 스폰된 개체는 모든 화면에서 같은 무늬가 나오도록 네트워크 식별자를 사용합니다.
        int id = _networkDetection != null && _networkDetection.IsSpawned
            ? _networkDetection.NetworkObjectId.GetHashCode()
            : GetInstanceID();
        return (unchecked((uint)id * 2654435761u) >> 16) / 65536f;
    }

    /// <summary>
    /// 이동 애니메이션에서 발이 땅에 닿는 구간을 구해 그늘과 접근 중 눈빛을 같은 보폭에 맞춥니다.
    /// 대각선 이동 중에도 그림자가 앞발을 따라가도록 원화가 바라보는 네 방향 중 하나를 사용합니다.
    /// </summary>
    /// <param name="state">이번 프레임의 애니메이션 상태입니다. Animator를 사용할 수 없으면 기본값입니다.</param>
    /// <param name="speedRatio">기본 속도에 대한 현재 이동 속도의 비율입니다.</param>
    /// <param name="approach">추적 대상과 가까워질수록 1에 가까워지는 접근 강도입니다.</param>
    /// <returns>앞의 두 성분은 자세 방향이고 나머지는 착지 강도와 호박색 눈빛의 밝기입니다.</returns>
    private Vector4 GetStalkVisual(AnimatorStateInfo state, float speedRatio, float approach)
    {
        if (state.shortNameHash != MoveStateHash && state.shortNameHash != AttackStateHash)
            return Vector4.zero;

        // 클라이언트에서는 EnemyNetworkAnimator가 방향을 Animator에 직접 쓰므로 현재 재생 중인 방향을 읽습니다.
        Vector2 facing = new(_animator.GetFloat(MoveXHash), _animator.GetFloat(MoveYHash));
        if (state.shortNameHash != MoveStateHash)
            return new Vector4(facing.x, facing.y, 0f, 0f);

        // BlackWolf의 여섯 장짜리 이동 동작은 첫 장에서 착지하고 중간에 몸을 띄웁니다.
        // 재생 속도가 바뀌어도 발과 어긋나지 않도록 경과 시간 대신 한 주기 안의 위치를 사용합니다.
        float contact = Mathf.SmoothStep(1f, 0f, Mathf.PingPong(state.normalizedTime * 2f, 1f));
        float glint = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 0.95f, contact))
            * Mathf.InverseLerp(0.25f, 0.9f, approach) * Mathf.Clamp01(speedRatio * 2f);
        return new Vector4(facing.x, facing.y, contact, glint);
    }

    /// <summary>
    /// 서버와 클라이언트가 함께 재생하는 Attack 상태에서만 공격 예고와 타격 순간을 계산합니다.
    /// Animator의 상태 길이에는 재생 속도가 반영되므로 준비 시간과 같은 초 단위로 비교합니다.
    /// </summary>
    /// <param name="state">착지 연출과 같은 시점에 읽은 애니메이션 상태입니다.</param>
    /// <returns>붉은 눈의 강도, 본체 노출량, 몸을 낮출 비율과 재은신 진행도입니다. 공격이 취소되면 모두 0입니다.</returns>
    private Vector4 GetAttackVisual(AnimatorStateInfo state)
    {
        if (_assassinAbility == null || state.shortNameHash != AttackStateHash)
            return Vector4.zero;

        float elapsed = state.normalizedTime * state.length;
        float windup = _assassinAbility.AttackWindupSeconds;
        float progress = windup > 0f ? Mathf.Clamp01(elapsed / windup) : 1f;
        // 기본 배율에서도 준비 동작을 알아보도록 초반 12% 안에 눈을 밝히고 타격 직전에만 끕니다.
        // 본체 노출과 별도로 계산해 눈빛을 늘려도 타격 시점과 은신 복귀 시간은 유지합니다.
        float eyes = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.12f, progress))
            * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.84f, 1f, progress));
        // 타격 후 0.06초간 선명하게 유지하고 남은 공격 동작 안에서 원래 탐지 상태로 돌아갑니다.
        float recovery = Mathf.InverseLerp(windup + 0.06f, state.length, elapsed);
        float reveal = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.60f, 0.95f, progress))
            * Mathf.SmoothStep(1f, 0f, recovery);
        // 준비 초반에 몸을 최대 10% 낮추고 도약할 때 원래 높이로 돌아옵니다. 발 위치와 충돌체는 유지합니다.
        float crouch = Mathf.SmoothStep(0f, 0.1f, Mathf.InverseLerp(0f, 0.25f, progress))
            * Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.25f, 0.6f, progress));
        return new Vector4(eyes, reveal, crouch, recovery);
    }

    /// <summary>Map 캡처 뒤에 굴절을 그려 플레이어와 다른 개체가 배경에 섞이지 않도록 합니다.</summary>
    /// <returns>Territory 레이어가 없으면 굴절 생성을 건너뛰고 false를 반환합니다.</returns>
    private bool TryCreateGroundRenderer()
    {
        int layer = SortingLayer.NameToID("Territory");
        if (layer == 0) return false;

        var ground = new GameObject("Assassin Ground Refraction");
        ground.transform.SetParent(spriteRenderer.transform, false);
        _groundRenderer = ground.AddComponent<SpriteRenderer>();
        _groundRenderer.sharedMaterial = spriteRenderer.sharedMaterial;
        _groundRenderer.sortingLayerID = layer;
        _groundRenderer.sortingOrder = -1;
        _groundProperties = new MaterialPropertyBlock();
        _groundProperties.SetFloat(GroundRefractionId, 1f);
        return true;
    }

    private void OnTurretChanged(FieldTurretBase turret)
    {
        if (turret != null && turret.gameObject.scene == gameObject.scene)
            _mapFacilitiesDirty = true;
    }

    /// <summary>시설이 굴절에 복제되지 않도록 주변 터렛과 CU의 지면 영역을 합칩니다.</summary>
    /// <param name="shape">현재 프레임의 월드 경계입니다.</param>
    /// <returns>셰이더가 원래 위치와 굴절 위치에서 모두 제외할 영역입니다. 시설이 없으면 빈 영역입니다.</returns>
    private Vector4 GetProtectedMapRect(Bounds shape)
    {
        if (_mapFacilitiesDirty)
        {
            _mapFacilityRenderers.Clear();
            int mapLayer = SortingLayer.NameToID("Map");
            foreach (FieldTurretBase turret in FieldTurretInstanceRegistry.RegisteredInstances.Values)
                CollectMapRenderers(turret, mapLayer);
            foreach (ControlUnitHealth controlUnit in FindObjectsByType<ControlUnitHealth>(FindObjectsSortMode.None))
                CollectMapRenderers(controlUnit, mapLayer);
            _mapFacilitiesDirty = false;
        }

        float margin = shape.size.x * MaximumWarpWidthFraction + 0.15f;
        shape.Expand(new Vector3(margin * 2f, margin * 2f, 0f));
        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
        foreach (SpriteRenderer renderer in _mapFacilityRenderers)
        {
            if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer.sprite == null) continue;
            Bounds bounds = renderer.bounds;
            if (bounds.min.x > shape.max.x || bounds.max.x < shape.min.x ||
                bounds.min.y > shape.max.y || bounds.max.y < shape.min.y) continue;
            min = Vector2.Min(min, bounds.min);
            max = Vector2.Max(max, bounds.max);
        }
        return min.x <= max.x ? new Vector4(min.x, min.y, max.x, max.y) : new Vector4(1f, 1f, -1f, -1f);
    }

    private void CollectMapRenderers(Component facility, int mapLayer)
    {
        if (facility == null || facility.gameObject.scene != gameObject.scene) return;
        foreach (SpriteRenderer renderer in facility.GetComponentsInChildren<SpriteRenderer>(true))
        {
            var group = renderer.GetComponentInParent<SortingGroup>();
            int layer = group != null && group.isActiveAndEnabled ? group.sortingLayerID : renderer.sortingLayerID;
            if (layer == mapLayer) _mapFacilityRenderers.Add(renderer);
        }
    }

    /// <summary>전환 도중 상태가 바뀌어도 현재 은신값에서 새 전환을 시작합니다.</summary>
    /// <param name="isDetected">탐지자가 한 명 이상 남아 있으면 true입니다.</param>
    private void OnDetectionChanged(bool isDetected)
    {
        _transitionStartAmount = _currentStealthAmount;
        _targetStealthAmount = isDetected ? detectedStealthAmount : undetectedStealthAmount;
        _transitionElapsed = 0f;
    }

    /// <summary>기존 피격 속성을 유지하면서 본체에 은신, 추적과 공격 연출을 전달합니다.</summary>
    /// <param name="amount">0이면 본체를 표시하고 1이면 완전히 은신하는 강도입니다.</param>
    /// <param name="attack">붉은 눈빛과 본체 노출, 몸을 낮추는 비율과 재은신 진행도입니다.</param>
    /// <param name="stalk">자세 방향과 착지 강도, 접근 중의 눈빛입니다. 이동을 멈추면 눈빛을 끕니다.</param>
    /// <param name="hunt">포착 순간의 눈빛과 개체별 그림자 위상입니다. 사망과 비활성화 시 기본값으로 초기화합니다.</param>
    /// <param name="spriteRect">재은신 방향을 계산할 때 기준이 되는 본체의 월드 중심과 반쪽 크기입니다.</param>
    private void ApplyStealthAmount(float amount, Vector4 attack = default, Vector4 stalk = default,
        Vector4 hunt = default, Vector4 spriteRect = default)
    {
        spriteRenderer.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetFloat(StealthAmountId, amount);
        _propertyBlock.SetVector(StalkVisualId, stalk);
        _propertyBlock.SetVector(HuntVisualId, hunt);
        _propertyBlock.SetVector(WarpSpriteRectId, spriteRect);
        _propertyBlock.SetVector(AttackVisualId, attack);
        spriteRenderer.SetPropertyBlock(_propertyBlock);
    }
}
