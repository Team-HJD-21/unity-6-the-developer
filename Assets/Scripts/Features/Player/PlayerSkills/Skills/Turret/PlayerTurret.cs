// Player가 배치한 소형 터렛의 실행·수명과 원본 상태를 관리합니다.
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 회수 가능한 플레이어 터렛의 적 탐색, 조준 회전 및 탄환 자동 발사를 담당합니다.
/// </summary>
[RequireComponent(typeof(PlayerTurretHealth))]
public partial class PlayerTurret : MonoBehaviour
{
    [Header("Bullet Settings")]
    [Tooltip("플레이어 터렛 전용 실탄 프리팹 (PlayerTurretProjectile 컴포넌트 포함)")]
    [SerializeField] private GameObject bulletPrefab;

    [Tooltip("총알이 생성될 포구 위치")]
    [SerializeField] private Transform firePoint;

    [Tooltip("포탑 탄환 피해량")]
    [SerializeField, Min(0f)] private float damagePerShot = 6f;

    [Tooltip("포탑 탄환 색상")]
    [SerializeField] private Color bulletColor = Color.white;

    [Header("Turret Attributes")]
    [Tooltip("적 탐지 사거리 반경")]
    [SerializeField] private float attackRange = 21f;

    [Tooltip("발사 간격 (초당 약 3.3발)")]
    [SerializeField] private float fireRate = 0.3f;

    [Tooltip("회전할 포탑 헤드/배럴 트랜스폼 (미할당 시 본체 회전)")]
    [SerializeField] private Transform turretHead;

    [Header("Targeting")]
    [SerializeField] private string enemyTag = "Enemy";

    private Transform targetEnemy;
    private readonly System.Collections.Generic.List<Collider2D> _targetHits = new(32);
    private float fireTimer = 0f;
    private PlayerTurretSkill _owner;
    private bool _isReplica;
    private bool _recovered;
    private PlayerTurretHealth _health;
    [SerializeField] private PlayerDeviceSortingOrder _depth;
    public PlayerTurretHealth Health => _health;
    public int SlotIndex { get; private set; } = -1;
    internal float Heading => (turretHead != null ? turretHead : transform).eulerAngles.z;
    public float ShotDamage => damagePerShot * (_owner != null ? _owner.UpgradeMultiplier : 1f);
    private void Awake()
    {
        _health = GetComponent<PlayerTurretHealth>();
    }

    public void AssignOwner(PlayerTurretSkill owner, int slotIndex = -1)
    {
        _owner = owner;
        if (slotIndex >= 0) SlotIndex = slotIndex;
        _depth?.Bind(owner != null ? owner.transform : null);
    }

    internal void InitializeReplica(Transform player, int slot)
    {
        _isReplica = true;
        SlotIndex = slot;
        _health.InitializeReplica();
        _depth?.Bind(player);
    }

    internal void ApplyReplicaState(FieldTurretSlot slot)
    {
        _health.ApplyReplicaHealth(slot.Health, slot.MaxHealth);
        (turretHead != null ? turretHead : transform).rotation = Quaternion.Euler(0, 0, slot.Heading);
    }

    // 게스트는 호스트가 발사를 확정한 경우에만 같은 총구에서 탄환 연출을 재생합니다.
    internal void PresentReplicaShot(Vector2 target)
    {
        if (!_isReplica || bulletPrefab == null || firePoint == null || turretHead == null) return;
        AimAtPoint(target);
        var bullet = Instantiate(bulletPrefab, firePoint.position, Quaternion.identity);
        bullet.GetComponent<PlayerTurretProjectile>().InitializeReplica(target);
        FieldSimulationTime.BindSpawned(bullet, firePoint);
        if (bullet.TryGetComponent<SpriteRenderer>(out var display)) display.color = bulletColor;
    }

    internal void NotifyHealthChanged()
    { if (_owner != null && _health != null && _health.IsAlive) _owner.UpdateTurretHealth(this); }

    public bool TryRecover(PlayerTurretSkill owner) =>
        owner != null && gameObject.scene == owner.gameObject.scene && TryReturnToSlot(owner);

    // 씬 이동을 확정할 때는 소유자가 이미 다른 씬에 있으므로 수동 회수만 같은 씬을 요구합니다.
    internal bool TryReturnToSlot(PlayerTurretSkill owner)
    {
        if (_recovered || owner == null || _owner != owner ||
            _health == null || !_health.IsAlive ||
            !owner.ReleaseTurret(this, _health.HealthRatio)) return false;
        _recovered = true;
        _owner = null;
        gameObject.SetActive(false);
        if (Application.isPlaying) Destroy(gameObject);
        else DestroyImmediate(gameObject);
        return true;
    }

    private void Start()
    {
        if (firePoint == null) firePoint = transform;
        if (turretHead == null) turretHead = transform;

    }

    private void Update()
    {
        if (_isReplica || !FieldSimulationTime.CanAdvance(this)) return;
        FindClosestTarget();

        if (targetEnemy != null)
        {
            AimAtTarget();

            fireTimer += FieldSimulationTime.DeltaTime(this);
            if (fireTimer >= fireRate)
            {
                fireTimer = 0f;
                Shoot();
            }
        }
        else
        {
            fireTimer = 0f;
        }
    }

    /// <summary>
    /// 같은 전장의 공격 가능한 EnemyHurtbox만 탐색합니다.
    /// </summary>
    private void FindClosestTarget() => targetEnemy = PlayerTurretTargeting.FindClosest(transform.position, attackRange, enemyTag, this, _targetHits);

    /// <summary>
    /// 타겟 적을 향해 포탑 헤드 각도 회전
    /// </summary>
    private void AimAtTarget() => AimAtPoint(PlayerTurretTargeting.AimPoint(targetEnemy));

    private void AimAtPoint(Vector2 target)
    {
        Vector2 dir = target - (Vector2)turretHead.position;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        turretHead.rotation = Quaternion.Euler(0f, 0f, angle);
    }

    /// <summary>
    /// 설치된 캐논과 같은 외형의 전용 실탄을 실제 총구에서 발사합니다.
    /// </summary>
    private void Shoot()
    {
        var bullet = PlayerTurretWeapon.Fire(bulletPrefab, targetEnemy, firePoint, turretHead, ShotDamage, bulletColor);
        if (bullet == null || _owner == null) return;
        _owner.TrackProjectile(bullet);
        _owner.ConfirmTurretFire(SlotIndex, PlayerTurretTargeting.AimPoint(targetEnemy));
    }

    internal void ReleaseDestroyedOwner()
    { var owner = _owner; _owner = null; if (owner != null) owner.ReleaseTurret(this, 0); }
    private void OnDestroy() => ReleaseDestroyedOwner();

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, attackRange);
    }
}
