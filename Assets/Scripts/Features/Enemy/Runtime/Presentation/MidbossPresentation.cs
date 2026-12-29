using TMPro;
using Unity.Netcode;
using UnityEngine;

/// <summary>본체의 자세가 확정된 뒤 중간보스의 이름과 체력바를 배치하고 생존 중의 불티를 관리합니다.</summary>
[DefaultExecutionOrder(100)]
public sealed class MidbossPresentation : NetworkBehaviour
{
    private const float HealthBarTrackWidth = 76f;

    // 상수와 공통 식별자
    private const float HealthBarToBodyWidth = 0.92f;
    private const float MinimumHealthBarWorldWidth = 2.2f;

    // Inspector 설정과 제작 참조
    [SerializeField] private string displayName;
    [SerializeField, Min(0.1f)] private float healthBarScale = 1f;
    [SerializeField] private Color accentColor = Color.white;
    [SerializeField] private Canvas healthBarPrefab;
    [SerializeField] private ParticleSystem sparkSource;
    [SerializeField] private ParticleSystem emberSource;

    // 네트워크 상태
    private readonly NetworkVariable<float> _healthFraction = new();

    private readonly NetworkVariable<GoblinMageBossAbility.Orbit> _mageOrbit = new();
    private readonly NetworkVariable<GoblinMageBossAbility.MageCirclePatternState> _mageCircles = new();
    private readonly NetworkVariable<GoblinMageBossAbility.EnrageState> _mageEnrage = new();
    internal GoblinMageBossAbility.EnrageState MageEnrage => _mageEnrage.Value;
    internal GoblinMageBossAbility.Orbit MageOrbit => _mageOrbit.Value;
    internal GoblinMageBossAbility.MageCirclePatternState MageCircles => _mageCircles.Value;
    internal float MageBarLift { get; set; }

    // [메이지 주문 동기화]
    /// <summary>메이지의 마법구 수와 발사 순서를 각 화면에 전달합니다.</summary>
    internal void SyncMageOrbit(GoblinMageBossAbility.Orbit orbit)
    {
        if (IsSpawned && IsServer) _mageOrbit.Value = orbit;
    }

    /// <summary>메이지가 예고한 마법진 위치와 폭발 시각을 공유합니다.</summary>
    internal void SyncMageCircles(GoblinMageBossAbility.MageCirclePatternState circles)
    {
        if (IsSpawned && IsServer) _mageCircles.Value = circles;
    }

    /// <summary>메이지의 광폭화 단계와 전환 종료 시각을 공유합니다.</summary>
    internal void SyncMageEnrage(GoblinMageBossAbility.EnrageState state)
    {
        if (IsSpawned && IsServer) _mageEnrage.Value = state;
    }

    // 실행 중 참조와 상태
    private EnemyHealth _health;
    private SpriteRenderer _body;
    private GameObject _effects;
    private UnityEngine.UI.Image _healthFill;
    private ParticleSystem _particles;
    private ParticleSystem _sparks;
    private ParticleSystem _embers;
    private Transform _healthBar;
    private Vector2 _healthBarOffset;

    /// <summary>연출에서 지정한 발 피벗 기준 로컬 높이입니다. 지정하지 않으면 생성 시 측정한 높이를 사용합니다.</summary>
    internal float? LocalHealthBarHeight { get; set; }

    private bool _networkSpawnedBefore;
    private SlimeMidbossEnrage _enrage;
    private EnemyHitDeathVisual _bodyVisual;
    private bool _showingEnrage;
    private Vector2 _sparkOffset;
    private Vector2 _sparkRadii;
    private bool ShowEmbers => _enrage != null && _enrage.IsEnraged &&
        _enrage.EnrageElapsed >= SlimeMidbossEnrage.BurstTime;

    // Unity 생명주기
    /// <summary>중간보스의 체력과 본체, 광폭화 상태를 확인할 참조를 준비한다.</summary>
    private void Awake()
    {
        _health = GetComponent<EnemyHealth>();
        TryGetComponent(out _enrage);
        TryGetComponent(out _bodyVisual);
        _body = GetComponent<SpriteRenderer>();
    }

    /// <summary>네트워크 생성이 끝나면 서버에서 첫 체력 비율을 기록한다.</summary>
    protected override void OnNetworkPostSpawn()
    {
        _networkSpawnedBefore = true;
        if (IsServer)
            _healthFraction.Value = ReadHealthFraction();
    }

    /// <summary>네트워크에서 제거할 때 머리 위 표시와 입자를 숨긴다.</summary>
    public override void OnNetworkDespawn()
    {
        SetEffectsVisible(false);
        base.OnNetworkDespawn();
    }

    /// <summary>비활성화된 보스의 표시를 숨긴다.</summary>
    private void OnDisable() => SetEffectsVisible(false);

    /// <summary>동기화된 체력과 본체의 실제 화면 위치에 맞춰 체력바와 입자를 갱신한다.</summary>
    private void LateUpdate()
    {
        var manager = Unity.Netcode.NetworkManager.Singleton;
        if (!IsSpawned && (_networkSpawnedBefore || (manager != null && manager.IsListening)))
            return;

        float fraction = IsSpawned && !IsServer ? _healthFraction.Value : ReadHealthFraction();
        if (IsSpawned && IsServer && _healthFraction.Value != fraction)
            _healthFraction.Value = fraction;

        bool visible = fraction > 0f && _body != null && _body.enabled && _body.sprite != null;
        if (!visible)
        {
            SetEffectsVisible(false);
            return;
        }

        if (_effects == null)
            CreateEffects();

        _healthFill.fillAmount = fraction;
        // 점프와 피격 변위는 한 번만 반영합니다. 이름과 체력바의 높이 보정은 불티와 충돌 판정에 영향을 주지 않습니다.
        Vector3 offset = _bodyVisual != null ? (Vector3)_bodyVisual.BodyOffset : Vector3.zero;
        Vector3 bodyPosition = transform.position + offset;
        Vector2 barOffset = _healthBarOffset;
        if (LocalHealthBarHeight is float height)
            barOffset.y = height * Mathf.Abs(transform.lossyScale.y);
        _healthBar.position = bodyPosition + (Vector3)barOffset + Vector3.up * MageBarLift;
        if (_showingEnrage != ShowEmbers)
            ConfigureSparks(ShowEmbers);
        _particles.transform.position = _showingEnrage
            ? bodyPosition + (Vector3)_sparkOffset
            : _body.bounds.center + offset;
        SetEffectsVisible(true);
    }

    // 체력바와 효과 생성
    /// <summary>최대 체력에 대한 현재 체력의 비율을 구한다.</summary>
    private float ReadHealthFraction() =>
        _health != null && _health.MaxHealth > 0
            ? Mathf.Clamp01((float)_health.CurrentHealth / _health.MaxHealth)
            : 0f;

    /// <summary>체력바와 보스 주변에 표시할 입자를 준비한다.</summary>
    private void CreateEffects()
    {
        _effects = new GameObject("MidbossEffects");
        _effects.transform.SetParent(transform, true);
        _effects.SetActive(false);
        CreateHealthBar();
        ConfigureSparks(ShowEmbers);
    }

    /// <summary>프리팹의 본체 너비에 맞춰 이름과 체력바를 배치한다.</summary>
    private void CreateHealthBar()
    {
        var canvas = Instantiate(healthBarPrefab, _effects.transform);
        canvas.sortingLayerID = _body.sortingLayerID;
        var rect = (RectTransform)canvas.transform;
        _healthBar = rect;
        _healthFill = rect.Find("Current").GetComponent<UnityEngine.UI.Image>();
        rect.Find("BossName").GetComponent<TextMeshProUGUI>().text = displayName;
        var bodyBounds = _body.bounds;
        float left = bodyBounds.min.x;
        float right = bodyBounds.max.x;
        float top = bodyBounds.max.y;
        float bottom = bodyBounds.min.y;
        var vertices = _body.sprite.vertices;
        if (vertices.Length != 0)
        {
            left = float.PositiveInfinity;
            right = float.NegativeInfinity;
            top = float.NegativeInfinity;
            bottom = float.PositiveInfinity;
            foreach (Vector2 vertex in vertices)
            {
                var point = _body.transform.TransformPoint(
                    _body.flipX ? -vertex.x : vertex.x, _body.flipY ? -vertex.y : vertex.y, 0f);
                left = Mathf.Min(left, point.x);
                right = Mathf.Max(right, point.x);
                top = Mathf.Max(top, point.y);
                bottom = Mathf.Min(bottom, point.y);
            }
        }
        float barWidth = Mathf.Max(MinimumHealthBarWorldWidth, (right - left) * HealthBarToBodyWidth);
        rect.localScale = Vector3.one * (barWidth / HealthBarTrackWidth * healthBarScale);
        _healthBarOffset = new Vector2(
            (left + right) * 0.5f - transform.position.x,
            top - transform.position.y + 0.12f);
        // Pack 57의 투명 여백을 제외한 몸통 크기로 불티의 타원과 중심을 고정한다.
        _sparkOffset = new Vector2(_healthBarOffset.x, Mathf.Lerp(bottom, top, .44f) - transform.position.y);
        _sparkRadii = new Vector2((right - left) * .55f, (top - bottom) * .41f);
    }

    // 불티와 광폭화 연출
    /// <summary>본체 크기와 광폭화 여부에 맞춰 불티의 방출 위치와 모양을 설정한다.</summary>
    private void ConfigureSparks(bool enraged)
    {
        if (_particles != null)
        {
            _particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            _particles.gameObject.SetActive(false);
        }

        _showingEnrage = enraged;
        if (enraged)
        {
            if (_embers == null)
            {
                _embers = CreateSparks(emberSource);
                // 공유 재질은 유지하고 광폭화 불씨에서만 시트 대신 흰 텍스처를 사용한다.
                var properties = new MaterialPropertyBlock();
                properties.SetTexture("_BaseMap", Texture2D.whiteTexture);
                properties.SetColor("_BaseColor", new Color(2f, 1f, 1f, 1f));
                _embers.GetComponent<ParticleSystemRenderer>().SetPropertyBlock(properties);
            }
            _particles = _embers;
        }
        else
        {
            if (_sparks == null)
            {
                _sparks = CreateSparks(sparkSource);
                _sparks.GetComponent<ParticleSystemRenderer>().SetPropertyBlock(null);
            }
            var main = _sparks.main;
            main.startColor = accentColor;
            _particles = _sparks;
        }

        var shape = _particles.shape;
        shape.scale = enraged
            ? new Vector3(_sparkRadii.x, _sparkRadii.y, 1f)
            : new Vector3(_body.bounds.size.x, _body.bounds.size.y * .65f, .01f);
        _particles.gameObject.SetActive(true);
        if (_effects.activeInHierarchy) _particles.Play(false);
    }

    /// <summary>중간보스에 사용할 입자를 프리팹에서 생성한다.</summary>
    private ParticleSystem CreateSparks(ParticleSystem prefab)
    {
        var particles = Instantiate(prefab, _effects.transform, false);
        particles.gameObject.layer = _body.gameObject.layer;
        var particleRenderer = particles.GetComponent<ParticleSystemRenderer>();
        particleRenderer.sortingLayerID = _body.sortingLayerID;
        particleRenderer.sortingOrder = _body.sortingOrder + 1;
        return particles;
    }

    /// <summary>광폭화 전환 시점에 본체 주변으로 불씨를 뿌린다.</summary>
    internal void EmitEnrageBurst()
    {
        if (_particles == null || !_effects.activeSelf) return;
        if (!_showingEnrage) ConfigureSparks(true);
        Vector3 center = transform.position + (Vector3)_sparkOffset;
        for (int i = 0; i < 32; i++)
        {
            float angle = i * (2f * Mathf.PI / 32f);
            Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
            Vector3 edge = center + (Vector3)Vector2.Scale(direction, _sparkRadii) * .88f;
            EmitEmber(edge, direction * (4f + i % 5) - Vector2.up * 1.6f, .16f + .03f * (i % 3));
        }
    }

    /// <summary>광폭화 상태로 착지하면 발밑에서 뒤쪽으로 불씨를 튀긴다.</summary>
    internal void EmitLandingEmbers(Vector3 foot, Vector2 backward)
    {
        if (!_showingEnrage || _particles == null || !_effects.activeSelf) return;
        for (int i = -1; i <= 1; i++)
            EmitEmber(foot, backward * 1.4f + new Vector2(i, -1f), .13f);
    }

    /// <summary>지정한 위치와 속도로 불씨 한 개를 방출한다.</summary>
    private void EmitEmber(Vector3 position, Vector2 velocity, float size)
    {
        _particles.Emit(new ParticleSystem.EmitParams
        {
            position = position, velocity = velocity, startSize = size, applyShapeToPosition = false
        }, 1);
    }

    /// <summary>머리 위 표시와 입자의 표시 여부를 함께 변경한다.</summary>
    private void SetEffectsVisible(bool visible)
    {
        if (_effects != null && _effects.activeSelf != visible)
        {
            _effects.SetActive(visible);
            if (visible)
                _particles.Play();
        }
    }
}
