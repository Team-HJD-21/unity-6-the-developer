// Player 탄환의 비행·충돌·남은 수명을 관리하고 소유자의 Match 종료에 정리합니다.
using TeamHJD.Game.Presentation.Scene;
using TeamHJD.Game.Enemy.Contracts;
using System.Collections.Generic;
using UnityEngine;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;
using UnityEngine.Tilemaps;

/// <summary>설정된 고정 속도로 이동하며 수명과 충돌 피해를 처리하는 플레이어 탄환입니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
public sealed partial class PlayerBullet : MonoBehaviour
{
    [Header("References")]
    [FormerlySerializedAs("rb")]
    [SerializeField] private Rigidbody2D _body;
    [FormerlySerializedAs("spriteRenderer")]
    [SerializeField] private SpriteRenderer _spriteRenderer;

    [Header("Flight")]
    [FormerlySerializedAs("bulletSpeed")]
    [SerializeField, Min(0f)] private float _speed = 6f;
    [FormerlySerializedAs("lifeTime")]
    [SerializeField, Min(.01f)] private float _lifetime = 2f;
    [SerializeField] private bool _piercesEnemies;
    // 0은 기존 프리팹/체크포인트의 무제한 관통입니다. 무기고 발사에서 실제 한도를 주입합니다.
    private int _maximumEnemyTargets;
    public int MaximumEnemyTargets => _maximumEnemyTargets;
    internal void ConfigurePenetration(int maximumTargets)
    {
        if (maximumTargets < 1 || maximumTargets > 4096) throw new System.ArgumentOutOfRangeException(nameof(maximumTargets));
        _maximumEnemyTargets = maximumTargets;
    }

    [Header("Damage")]
    [FormerlySerializedAs("bulletDamage")]
    [SerializeField, Min(0f)] private float _damage = 13f;
    [FormerlySerializedAs("targetTag")]
    [SerializeField] private string _targetTag = "Enemy";
    private bool _hasHit;
    private double _expiresAt;
    private double GameSeconds => FieldSimulationTime.Seconds(this);
    internal WeaponType SourceWeapon { get; set; } = WeaponType.DefaultGun;
    public float FlightSpeed => _speed;
    public float FlightLifetime => _lifetime;
    private PlayerProjectileView _view;
    private readonly List<Collider2D> _hitboxes = new();
    private readonly List<RaycastHit2D> _flightHits = new(8);
    private ContactFilter2D _hitFilter;
    private Vector2 _flightDirection;
    private readonly HashSet<string> _piercedTargets = new();
    private static readonly Dictionary<int, Tilemap> SceneGrounds = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetSceneGroundCache()
    {
        SceneGrounds.Clear();
        SceneManager.sceneUnloaded -= ForgetSceneGround;
        SceneManager.sceneUnloaded += ForgetSceneGround;
    }

    private static void ForgetSceneGround(Scene scene) => SceneGrounds.Remove(scene.handle);

    private void Reset() => CacheReferences();
    private void Awake() => CacheReferences();

    private void CacheReferences()
    {
        if (_body == null || _body.gameObject != gameObject) _body = GetComponent<Rigidbody2D>();
        if (_spriteRenderer == null) _spriteRenderer = GetComponent<SpriteRenderer>();
        _view = GetComponent<PlayerProjectileView>();
        ConfigureHitboxes();
    }

    private void ConfigureHitboxes()
    {
        _hitboxes.Clear();
        int hitLayers = 0;
        foreach (Collider2D hitbox in GetComponentsInChildren<Collider2D>(true))
        {
            if (hitbox.attachedRigidbody != _body) continue;
            hitbox.isTrigger = true;
            _hitboxes.Add(hitbox);
            int included = Physics2D.GetLayerCollisionMask(hitbox.gameObject.layer) |
                hitbox.includeLayers.value | _body.includeLayers.value;
            hitLayers |= included & ~(hitbox.excludeLayers.value | _body.excludeLayers.value);
        }
        _hitFilter = new ContactFilter2D { useTriggers = true };
        _hitFilter.SetLayerMask(hitLayers);
    }

    // 아군은 실제 탄환을 생성하기 전에 프리팹의 물리 레이어 설정을 읽습니다.
    internal ContactFilter2D ReadFlightFilter()
    {
        var body = GetComponent<Rigidbody2D>();
        int hitLayers = 0;
        foreach (Collider2D hitbox in GetComponentsInChildren<Collider2D>(true))
        {
            // 프리팹에서는 계층에서 소유 Rigidbody를 찾습니다.
            if (hitbox.GetComponentInParent<Rigidbody2D>(true) != body) continue;
            int included = Physics2D.GetLayerCollisionMask(hitbox.gameObject.layer) |
                hitbox.includeLayers.value | body.includeLayers.value;
            hitLayers |= included & ~(hitbox.excludeLayers.value | body.excludeLayers.value);
        }

        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(hitLayers);
        return filter;
    }

    /// <summary>색상·피해량·월드 방향으로 초기화합니다. 발사자의 이동속도는 전달받지 않습니다.</summary>
    public bool Initialize(Color color, float damage, Vector2 direction)
        => Initialize(color, damage, direction, false);

    public bool Initialize(Color color, float damage, Vector2 direction, bool cryogenic)
    {
        if (_body == null || _hitboxes.Count == 0 || !PlayerAimUtility.IsValidDirection(direction) ||
            !IsFinite(_speed) || _speed < 0f || !IsFinite(_lifetime) || _lifetime <= 0f ||
            !IsFinite(damage) || damage < 0f)
        {
            Debug.LogWarning("[PlayerBullet] Rigidbody2D, attached Collider2D, finite direction, non-negative speed/damage and positive lifetime are required.", this);
            return false;
        }
        _launchColor = color;
        _cryogenic = cryogenic;
        _damage = damage;
        _hasHit = false;
        _piercedTargets.Clear();
        if (_spriteRenderer != null) _spriteRenderer.color = color;
        if (_view != null) _view.Configure(cryogenic, color);
        Launch(direction.normalized);
        return true;
    }

    private void Launch(Vector2 direction)
    {
        _flightDirection = direction;
#if UNITY_6000_0_OR_NEWER
        _body.linearVelocity = direction * FlightSpeed;
#else
        _body.velocity = direction * FlightSpeed;
#endif
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        transform.rotation = Quaternion.Euler(0f, 0f, angle);
        _expiresAt = GameSeconds + FlightLifetime;
    }

    /// <summary>총구가 장애물 안이나 뒤에 있어도 발사자 쪽에서 만난 첫 면에 적중시킵니다.</summary>
    internal bool StopAtObstructedMuzzle(Transform shooter)
    {
        Vector2 origin = shooter.position;
        Vector2 toMuzzle = _body.position - origin;
        float distance = toMuzzle.magnitude;
        if (distance <= .001f) return false;

        gameObject.scene.GetPhysicsScene2D().Raycast(origin, toMuzzle / distance, distance, _hitFilter, _flightHits);
        foreach (var hit in _flightHits)
            if (IsWorldObstacle(hit.collider, shooter.gameObject) && TryProcessHit(hit.collider, hit.point))
                return true;
        return false;
    }

    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    private void Update()
    {
        if (FieldSimulationTime.CanAdvance(this) && GameSeconds >= _expiresAt) Destroy(gameObject);
    }

    private void FixedUpdate()
    {
        if (!FieldSimulationTime.CanAdvance(this)) return;
        if (_hasHit || _flightDirection == Vector2.zero || _body == null) return;
        // 빠른 Trigger 탄환은 한 물리 틱 안에 얇은 본체를 지나칠 수 있어 이동 경로를 먼저 검사합니다.
        _body.Cast(_flightDirection, _hitFilter, _flightHits, FlightSpeed * Time.fixedDeltaTime);
        _flightHits.Sort((a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit2D hit in _flightHits)
        {
            if (!TryGetHitTarget(hit.collider, out _, out _)) continue;
            if (!TryProcessHit(hit.collider, _body.position + _flightDirection * hit.distance)) continue;
            return;
        }
    }

    private void OnTriggerEnter2D(Collider2D other) => ProcessHit(other);
    private void ProcessHit(Collider2D other) => TryProcessHit(other);

    private bool TryGetHitTarget(Collider2D hitbox, out GameObject target, out bool isEnemy)
    {
        target = null;
        isEnemy = false;
        if (hitbox == null || hitbox.attachedRigidbody == _body) return false;
        // 경로 Cast는 물리 접촉 제외와 별개로 장벽을 찾습니다. 양끝 본체는 계속 적중시킵니다.
        var device = hitbox.GetComponentInParent<PlayerFieldDevice>();
        if (device != null && device.IsBarrierMembrane(hitbox)) return false;
        // Rigidbody 소유자를 사용하되 자식 Collider와 부모의 태그도 함께 확인합니다.
        target = hitbox.attachedRigidbody != null ? hitbox.attachedRigidbody.gameObject : hitbox.gameObject;
        if (hitbox.CompareTag("Ground") || target.CompareTag("Ground") || IsSceneGround(hitbox)) return false;
        for (Transform ancestor = hitbox.transform; ancestor != null; ancestor = ancestor.parent)
        {
            if (ancestor.CompareTag("Player") || ancestor.CompareTag("Bullet")) return false;
            isEnemy |= ancestor.CompareTag(_targetTag);
        }
        // 적 피격 Trigger는 유지하고 포탑 사거리·상호작용 등 감지용 Trigger는 통과합니다.
        if (isEnemy) return hitbox.gameObject.layer == LayerMask.NameToLayer("EnemyHurtbox");
        return !hitbox.isTrigger;
    }

    private static bool IsSceneGround(Collider2D hitbox)
    {
        if (!hitbox.TryGetComponent(out Tilemap map)) return false;
        Scene scene = hitbox.gameObject.scene;
        if (!SceneGrounds.TryGetValue(scene.handle, out Tilemap ground) || ground == null || !ground.isActiveAndEnabled)
        {
            // 실제 Initial_Stage의 지면은 Default/Untagged입니다. 기존 설치 판정과 같은 지면만 제외합니다.
            ground = PlayerTurretPlacementRules.FindGround(scene);
            if (ground != null) SceneGrounds[scene.handle] = ground;
        }
        return map == ground;
    }

    private bool TryProcessHit(Collider2D other, Vector2? contactPosition = null)
    {
        if (!FieldSimulationTime.CanAdvance(this) || _hasHit || !TryGetHitTarget(other, out GameObject target, out bool isEnemy)) return false;
        var health = isEnemy ? other.GetComponentInParent<EnemyHealth>() : null;
        if (_piercesEnemies && isEnemy)
        {
            if (health == null) return false;
            string identity = CheckpointActorFactory.EnsureIdentity(health.gameObject).Value;
            if (!_piercedTargets.Add(identity)) return false;
            bool damaged = health.TryTakeDamage(Mathf.RoundToInt(_damage), AttackSourceType.Player);
            if (damaged && _view != null) _view.ShowImpact(contactPosition ?? (Vector2)transform.position);
            if (_maximumEnemyTargets > 0 && _piercedTargets.Count >= _maximumEnemyTargets)
            {
                _hasHit = true;
                _body.linearVelocity = Vector2.zero;
                foreach (var hitbox in _hitboxes) if (hitbox != null) hitbox.enabled = false;
                Destroy(gameObject);
                return true;
            }
            return false;
        }
        _hasHit = true;
        if (contactPosition.HasValue)
            transform.position = new Vector3(contactPosition.Value.x, contactPosition.Value.y, transform.position.z);
#if UNITY_6000_0_OR_NEWER
        _body.linearVelocity = Vector2.zero;
#else
        _body.velocity = Vector2.zero;
#endif
        foreach (Collider2D hitbox in _hitboxes)
            if (hitbox != null) hitbox.enabled = false;
        if (isEnemy)
        {
            if (health != null) health.TryTakeDamage(Mathf.RoundToInt(_damage), AttackSourceType.Player);
        }
        if (_view != null) _view.ShowImpact();
        Destroy(gameObject);
        return true;
    }

    /// <summary>분사와 탄환이 공통으로 제외하는 지면·감지 범위·아군/적 이동 본체입니다.</summary>
    internal static bool IsWorldObstacle(Collider2D hitbox, GameObject owner)
    {
        if (hitbox == null || hitbox.isTrigger || hitbox.gameObject.scene != owner.scene || hitbox.transform.IsChildOf(owner.transform) ||
            IsSceneGround(hitbox)) return false;
        var device = hitbox.GetComponentInParent<PlayerFieldDevice>();
        if (device != null && device.IsBarrierMembrane(hitbox)) return false;
        for (Transform node = hitbox.transform; node != null; node = node.parent)
            if (node.CompareTag("Ground") || node.CompareTag("Player") || node.CompareTag("Bullet") || node.CompareTag("Enemy")) return false;
        return hitbox.GetComponentInParent<EnemyHealth>() == null;
    }
}
