// Player 필드 장치의 실제 소유권·남은 수명·제거를 관리합니다.
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

public enum PlayerFieldDeviceKind { Barrier = 0, Beacon = 1, PlayerTurret = 2 }

/// <summary>장비의 체력과 수명을 관리하고 표현·검색·충돌 판정을 연결합니다.</summary>
[DisallowMultipleComponent]
public sealed partial class PlayerFieldDevice : MonoBehaviour, IPlayerFieldTarget, TeamHJD.Game.Contracts.IEntityIdentity
{
    [SerializeField] private PlayerFieldDeviceKind _kind;
    [Header("Visuals")]
    [SerializeField] private SpriteRenderer _firstEmitter;
    [SerializeField] private SpriteRenderer _secondEmitter;
    [SerializeField] private LineRenderer _membrane;
    [SerializeField, Min(.1f)] private float _visualScale = 1;
    [Header("Collision")]
    [SerializeField] private BoxCollider2D _blocker;
    [SerializeField] private PlayerDeviceBodyCollision _bodyCollision;
    [SerializeField] private PlayerDeviceSortingOrder _depth;
    private Vector2 _start, _end;
    private float _width, _maxHealth, _health, _remaining, _radius, _hitFlash;
    private bool _initialized;
    private PlayerFieldDeviceVisual _visual;
    private PlayerDeviceContactQuery _collision;
    private readonly PlayerFieldEnemyScanner _scanner = new();
    public PlayerFieldDeviceKind Kind => _kind;
    public float Health => _health;
    public float MaxHealth => _maxHealth;
    public float Radius => _radius;
    public Vector3 Position => transform.position;
    public bool IsAlive => this != null && _initialized && isActiveAndEnabled && _health > 0 && _remaining > 0;
    public static bool HasActiveDevices => PlayerFieldDeviceRegistry.HasActiveDevices;
    public Sprite EmitterSprite => _firstEmitter != null ? _firstEmitter.sprite : null;
    public Vector3 EmitterScale => _firstEmitter != null ? _firstEmitter.transform.localScale : Vector3.one;
    public float VisualScale => Mathf.Max(.1f, _visualScale);
    internal Vector2 BarrierStart => _start;
    internal Vector2 BarrierEnd => _end;

    // 게스트는 방벽의 외형만 사용합니다. 장치 등록과 충돌, 피해, 수명 계산은 호스트가 맡습니다.
    internal void ShowReplicaBarrier(FieldBarrier wall, float width, Transform owner)
    {
        if (_visual == null)
        {
            foreach (var collider in GetComponentsInChildren<Collider2D>(true)) collider.enabled = false;
            if (_bodyCollision != null) _bodyCollision.enabled = false;
            _start = new Vector2(wall.AX, wall.AY);
            _end = new Vector2(wall.BX, wall.BY);
            _visual = new PlayerFieldDeviceVisual(transform, _firstEmitter, _secondEmitter, _membrane, VisualScale);
            _visual.Initialize(PlayerFieldDeviceKind.Barrier, _start, _end, width, 0);
            _depth?.Bind(owner);
            GetComponent<PlayerPlacementPresentation>()?.Play();
        }
        _visual.Refresh(PlayerFieldDeviceKind.Barrier, wall.Health / 255f, false, 0);
    }

    /// <summary>양끝 본체와 구분해 아군 탄환이 통과할 연결 장벽 Collider인지 확인합니다.</summary>
    public bool IsBarrierMembrane(Collider2D collider) =>
        _kind == PlayerFieldDeviceKind.Barrier && collider != null && collider == _blocker;
    public void Initialize(PlayerFieldDeviceKind kind, Vector3 start, Vector3 end,
        float width, float health, float duration, float radius = 0, Transform owner = null)
    {
        if (_initialized) return;
        TeamHJD.Game.Presentation.Scene.CheckpointActorFactory.EnsureIdentity(gameObject);
        _kind = kind; _start = start; _end = end;
        _width = Mathf.Max(.1f, width);
        _health = _maxHealth = Mathf.Max(1, health);
        _remaining = Mathf.Max(.1f, duration); _radius = Mathf.Max(0, radius);
        transform.position = kind == PlayerFieldDeviceKind.Barrier ? (start + end) * .5f : start;
        if (kind == PlayerFieldDeviceKind.Barrier)
        {
            transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(end.y - start.y, end.x - start.x) * Mathf.Rad2Deg);
            int layer = LayerMask.NameToLayer("PlayerFieldDevice");
            if (layer >= 0) gameObject.layer = layer;
            if (_blocker != null)
            {
                _blocker.size = new Vector2(Vector2.Distance(start, end), _width);
                _blocker.enabled = true;
            }
        }
        _visual = new PlayerFieldDeviceVisual(transform, _firstEmitter, _secondEmitter, _membrane, VisualScale);
        _visual.Initialize(kind, start, end, _width, _radius);
        _bodyCollision?.AllowInitialExit();
        _collision = new PlayerDeviceContactQuery(_blocker, _bodyCollision != null ? _bodyCollision.Bodies : null);
        _depth?.Bind(owner);
        _initialized = true;
        PlayerFieldDeviceRegistry.Register(this);
    }
    private void Update()
    {
        if (!FieldSimulationTime.CanAdvance(this)) return;
        if (!_initialized) return;
        _remaining -= FieldSimulationTime.DeltaTime(this);
        _hitFlash = Mathf.Max(0, _hitFlash - FieldSimulationTime.DeltaTime(this));
        if (_remaining <= 0) { Retire(); return; }
        float scanRadius = _kind == PlayerFieldDeviceKind.Beacon ? _radius + 1 : Vector2.Distance(_start, _end) * .5f + 2;
        _scanner.Tick(transform.position, scanRadius, FieldSimulationTime.DeltaTime(this));
        _visual.Refresh(_kind, _health / _maxHealth, _hitFlash > 0, _radius);
    }
    public void TakeDamage(float damage)
    {
        if (!IsAlive || damage <= 0 || float.IsNaN(damage) || float.IsInfinity(damage)) return;
        _health = Mathf.Max(0, _health - damage);
        _hitFlash = .12f;
        if (_health <= 0) Retire();
    }
    private void Retire()
    {
        PlayerFieldDeviceRegistry.Unregister(this);
        if (_blocker != null) _blocker.enabled = false;
        gameObject.SetActive(false);
        Dispose(gameObject);
    }
    public Vector2 ApproachPoint(Vector2 origin)
    {
        Vector2 point = _bodyCollision != null ? _bodyCollision.ClosestPoint(origin) : (Vector2)transform.position;
        if (_kind != PlayerFieldDeviceKind.Barrier || _blocker == null) return point;
        Vector2 membranePoint = _blocker.ClosestPoint(origin);
        return (membranePoint - origin).sqrMagnitude < (point - origin).sqrMagnitude ? membranePoint : point;
    }
    public bool TryGetContact(Collider2D body, out ColliderDistance2D contact)
    {
        contact = default;
        return _collision != null && _collision.TryGetContact(body, out contact);
    }
    public bool Intersects(Vector2 origin, Vector2 goal, out float fraction, Collider2D body = null)
    {
        if (_collision != null && _collision.HasColliders)
            return _collision.Intersects(origin, goal, out fraction, body);
        // 콜라이더 없이 조립한 기존 테스트 장비의 선분 계약을 유지합니다.
        return PlayerBarrierGeometry.Intersects(transform, _start, _end, _width, origin, goal, out fraction);
    }
    public static PlayerFieldDevice Resolve(Vector2 origin, Vector2 originalGoal) => PlayerFieldDeviceRegistry.Resolve(origin, originalGoal);
    public static void Dispose(Object value)
    {
        if (value == null) return;
        if (Application.isPlaying) Destroy(value);
        else DestroyImmediate(value);
    }
    private void OnEnable() { if (_initialized) PlayerFieldDeviceRegistry.Register(this); }
    private void OnDisable() => PlayerFieldDeviceRegistry.Unregister(this);
    private void OnDestroy() { PlayerFieldDeviceRegistry.Unregister(this); _visual?.Dispose(); }
}
