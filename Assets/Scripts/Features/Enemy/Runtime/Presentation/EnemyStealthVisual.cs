using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>탐지 상태에 따라 개체별 은신 셰이더 값을 부드럽게 전환한다.</summary>
[DefaultExecutionOrder(10)]
[RequireComponent(typeof(SpriteRenderer), typeof(EnemyDetection))]
public sealed class EnemyStealthVisual : MonoBehaviour
{
    // 상수와 공통 식별자
    private static readonly int StealthAmountId =
        Shader.PropertyToID("_StealthAmount");
    private static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
    private static readonly int CryoHitId = Shader.PropertyToID("_CryoHit");
    private static readonly int HitSquashId = Shader.PropertyToID("_HitSquash");
    private static readonly int GroundRefractionId = Shader.PropertyToID("_GroundRefraction");
    private static readonly int WarpMotionId = Shader.PropertyToID("_WarpMotion");
    private static readonly int WarpSpriteRectId = Shader.PropertyToID("_WarpSpriteRect");
    private static readonly int ProtectedRectId = Shader.PropertyToID("_ProtectedRect");
    private const float MaximumWarpWidthFraction = 0.3f;

    // Inspector 설정과 제작 참조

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

    // 실행 중 참조와 상태
    private MaterialPropertyBlock _propertyBlock;
    private MaterialPropertyBlock _groundProperties;
    private SpriteRenderer _groundRenderer;
    private EnemyHealth _health;
    private Vector2 _previousPosition;
    private readonly List<SpriteRenderer> _mapFacilityRenderers = new();
    private bool _mapFacilitiesDirty;
    private float _currentStealthAmount;
    private float _targetStealthAmount;
    private float _transitionStartAmount;
    private float _transitionElapsed;

    // Unity 생명주기

    /// <summary>스프라이트·탐지 참조와 개체별 셰이더 값 전달용 블록을 준비한다.</summary>
    private void Awake()
    {
        if (spriteRenderer == null)
            spriteRenderer = GetComponent<SpriteRenderer>();

        if (enemyDetection == null)
            enemyDetection = GetComponent<EnemyDetection>();

        _propertyBlock = new MaterialPropertyBlock();
        _health = GetComponent<EnemyHealth>();
    }

    /// <summary>탐지 이벤트를 구독하고 현재 탐지 상태에 맞춰 은신값을 초기화한다.</summary>
    private void OnEnable()
    {
        enemyDetection.DetectionChanged += OnDetectionChanged;
        FieldTurretInstanceRegistry.Registered += OnTurretChanged;
        FieldTurretInstanceRegistry.Unregistered += OnTurretChanged;
        _previousPosition = spriteRenderer.transform.position;
        _mapFacilitiesDirty = true;

        _currentStealthAmount = enemyDetection.IsDetected ? detectedStealthAmount : undetectedStealthAmount;
        _targetStealthAmount = _currentStealthAmount;
        _transitionStartAmount = _currentStealthAmount;
        _transitionElapsed = 0f;
        ApplyStealthAmount();
    }

    /// <summary>전환 시작값에서 목표 은신값까지 설정된 시간 동안 보간한다.</summary>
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

        ApplyStealthAmount();
    }

    /// <summary>탐지 상태 이벤트 구독을 해제한다.</summary>
    private void OnDisable()
    {
        enemyDetection.DetectionChanged -= OnDetectionChanged;
        FieldTurretInstanceRegistry.Registered -= OnTurretChanged;
        FieldTurretInstanceRegistry.Unregistered -= OnTurretChanged;
        if (_groundRenderer != null) _groundRenderer.enabled = false;
    }

    // 내부 처리

    private void LateUpdate()
    {
        Vector2 position = spriteRenderer.transform.position;
        Vector2 motion = position - _previousPosition;
        _previousPosition = position;
        float speed = Time.deltaTime > 0f ? motion.magnitude / Time.deltaTime : 0f;
        if (speed <= 0.1f || _currentStealthAmount <= 0f || !spriteRenderer.enabled ||
            spriteRenderer.sprite == null || (_health != null && _health.IsDead))
        {
            if (_groundRenderer != null) _groundRenderer.enabled = false;
            return;
        }

        if (_groundRenderer == null && !TryCreateGroundRenderer()) return;
        _groundRenderer.sprite = spriteRenderer.sprite;
        _groundRenderer.flipX = spriteRenderer.flipX;
        _groundRenderer.flipY = spriteRenderer.flipY;
        _groundRenderer.color = spriteRenderer.color;
        _groundRenderer.enabled = true;

        Bounds shape = spriteRenderer.bounds;
        Vector2 direction = motion.normalized;
        spriteRenderer.GetPropertyBlock(_propertyBlock);
        _groundProperties.SetFloat(HitFlashId, _propertyBlock.GetFloat(HitFlashId));
        _groundProperties.SetFloat(CryoHitId, _propertyBlock.GetFloat(CryoHitId));
        _groundProperties.SetVector(HitSquashId, _propertyBlock.GetVector(HitSquashId));
        _groundProperties.SetFloat(StealthAmountId, _currentStealthAmount);
        _groundProperties.SetVector(WarpMotionId, new Vector4(direction.x, direction.y,
            Mathf.InverseLerp(0.1f, 1.5f, speed), 0f));
        _groundProperties.SetVector(WarpSpriteRectId,
            new Vector4(shape.center.x, shape.center.y, shape.extents.x, shape.extents.y));
        _groundProperties.SetVector(ProtectedRectId, GetProtectedMapRect(shape));
        _groundRenderer.SetPropertyBlock(_groundProperties);
    }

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

    /// <summary>전환 도중 상태가 바뀌어도 현재 은신값에서 새 전환을 시작한다.</summary>
    private void OnDetectionChanged(bool isDetected)
    {
        _transitionStartAmount = _currentStealthAmount;
        _targetStealthAmount = isDetected ? detectedStealthAmount : undetectedStealthAmount;
        _transitionElapsed = 0f;
    }

    /// <summary>공유 머티리얼을 복제하지 않고 이 개체의 은신값만 전달한다.</summary>
    private void ApplyStealthAmount()
    {
        spriteRenderer.GetPropertyBlock(_propertyBlock);
        _propertyBlock.SetFloat(StealthAmountId, _currentStealthAmount);
        spriteRenderer.SetPropertyBlock(_propertyBlock);
    }
}
