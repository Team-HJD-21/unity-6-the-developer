// 미사일의 유도·예약·피해 처리와 Match 필드 시간 기준의 이동/기한을 관리합니다.
using TeamHJD.Game.Presentation.Scene;
using System;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;
using System.Collections.Generic;

#if UNITY_EDITOR
using UnityEditor;
#endif

[UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: null, sourceAssembly: "Assembly-CSharp", sourceClassName: "TowerMissile")]
public partial class FieldTurretMissile : MonoBehaviour
{
    [Header("References")] 
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private LayerMask enemyMask;
    [SerializeField] private Animator animator;
    [SerializeField] private GameObject explodePrefab;
    internal GameObject ExplosionEffect => explodePrefab;
    [SerializeField] private Transform explosionPosition;
    [SerializeField] private SpriteRenderer minimapMissile;

    [Header("Movement Settings")] 
    [SerializeField] private float initialSpeed = 10f;     // 초기 직진 속도
    [SerializeField] private float maxSpeed = 15f;         // 최대 속도
    [SerializeField] private float turnSpeed = 180f;       // 회전 속도 (도/초)
    [SerializeField] private float acceleration = 5f;      // 가속도
    [SerializeField] private float initialStraightTime = 1f; // 초기 직진 시간
    
    [Header("Combat Settings")]
    [SerializeField] private float explosionRange = 20f;
    [SerializeField, Range(0f, 1f)] private float fullDamageRadiusRatio = 0.5f;
    private const float EdgeDamageMultiplier = 0.5f;

    public LayerMask layerMask;
    private float _bulletDamage;
    private Transform _target;
    private MissileTargetReservation _targetReservation;
    private Vector2 _initialDirection;
    private SpriteRenderer _sr;
    private int _maxReassign;
    private float _currentSpeed;
    private Vector2 _lastTargetPosition;
    private Vector2 _targetVelocity;
    private bool _hasTargetSample;
    private bool _isHoming = false;
    private bool _isInitialized;
    private bool _isExploding;
    private bool _hasAppliedExplosion;
    private double _homingStartsAt;
    private double _expiresAt;
    private double _explosionDamageAt;
    
    public void Initialize(Transform target, float damage)
    {
        ValidateInitialization(damage);
        if (target == null)
            throw new ArgumentNullException(nameof(target));
        if (!MissileTargetReservation.TryAcquire(target, out var reservation))
            throw new InvalidOperationException("The missile target is unavailable or already reserved.");
        try
        {
            Initialize(reservation, damage);
        }
        finally
        {
            reservation.Dispose();
        }
    }

    private void ValidateInitialization(float damage)
    {
        if (_isInitialized)
            throw new InvalidOperationException("FieldTurretMissile has already been initialized.");
        if (!isActiveAndEnabled)
            throw new InvalidOperationException("FieldTurretMissile must be active before initialization.");
        if (damage < 0f)
            throw new ArgumentOutOfRangeException(nameof(damage));
        if (rb == null)
            throw new InvalidOperationException("FieldTurretMissile requires a Rigidbody2D reference.");
    }

    public void Initialize(MissileTargetReservation reservation, float damage)
    {
        ValidateInitialization(damage);
        if (reservation == null || !reservation.IsValid)
            throw new ArgumentException("A valid missile target reservation is required.", nameof(reservation));
        _targetReservation = reservation.Transfer();
        _target = _targetReservation.Target;
        _bulletDamage = damage;
        _initialDirection = transform.up;
        _currentSpeed = initialSpeed;
        rb.linearVelocity = _initialDirection * _currentSpeed;
        double now = FieldSimulationTime.Seconds(this);
        _homingStartsAt = now + initialStraightTime;
        _expiresAt = now + 10f;
        _isInitialized = true;
    }

    private void Awake()
    {
        _sr = gameObject.GetComponent<SpriteRenderer>();
    }
    private void FixedUpdate()
    {
        if (!FieldSimulationTime.CanAdvance(this)) return;
        if (!_isInitialized) return;
        double now = FieldSimulationTime.Seconds(this);
        if (_isExploding)
        {
            if (!_hasAppliedExplosion && now >= _explosionDamageAt)
                ApplyExplosionDamage();
            return;
        }
        if (now >= _expiresAt)
        {
            BeginExplosion();
            return;
        }

        _isHoming = now >= _homingStartsAt;
        SearchForNewTarget();
        AccelerateToTarget();
    }
    private void SearchForNewTarget()//목표하던 목표가 사라지면 호출
    {
        if (_target != null && _targetReservation != null && _targetReservation.IsValid &&
            _target.TryGetComponent(out EnemyController currentEnemy) && currentEnemy.isActiveAndEnabled &&
            FieldTurretTargetingUtility.CanAttackEnemy(_target))
            return;

        ReleaseTargetReservation();
        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, 300, enemyMask);
        foreach (Collider2D candidate in hits)
        {
            EnemyController enemy = candidate.GetComponentInParent<EnemyController>();
            if (enemy == null || !enemy.isActiveAndEnabled || !FieldTurretTargetingUtility.CanAttackEnemy(enemy.transform))
                continue;

            if (!MissileTargetReservation.TryAcquire(enemy.transform, out var reservation))
                continue;

            _targetReservation = reservation;
            _target = reservation.Target;
            break;
        }
    }

    private void ReleaseTargetReservation()
    {
        _hasTargetSample = false; // 재조준 시 이전 적의 이동 속도를 이어받지 않는다.
        _targetVelocity = Vector2.zero;
        _targetReservation?.Dispose();
        _targetReservation = null;
        _target = null;
    }

    private void OnDisable() => ReleaseTargetReservation();
    private void OnDestroy() => ReleaseTargetReservation();

    private void AccelerateToTarget()
    {
        if (!_isHoming || !_target) return;
        float dt = FieldSimulationTime.FixedDeltaTime(this);
        if (dt <= 0f) return;

        Vector2 targetPosition = _target.position;
        Vector2 offset = targetPosition - rb.position;
        float distance = offset.magnitude;
        Vector2 velocity = rb.linearVelocity;

        if (_hasTargetSample)
        {
            Vector2 measured = (targetPosition - _lastTargetPosition) / dt;
            if (measured.sqrMagnitude > maxSpeed * maxSpeed) measured = Vector2.zero; // 순간이동은 예측에서 제외한다.
            _targetVelocity = Vector2.Lerp(_targetVelocity, measured, dt / (0.08f + dt));
        }
        _lastTargetPosition = targetPosition;
        _hasTargetSample = true;

        float lead = Mathf.Min(0.4f, distance / Mathf.Max(_currentSpeed, 1f));
        Vector2 aim = offset + Vector2.ClampMagnitude(_targetVelocity * lead, distance * 0.5f);
        float heading = Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg;
        float error = Mathf.DeltaAngle(heading, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg);
        float bend = Mathf.InverseLerp(8f, 95f, Mathf.Abs(error));
        float near = 1f - Mathf.InverseLerp(0f, 16f, distance);

        float rate = turnSpeed * (1f + 2f * near + bend);
        float turn = Mathf.Clamp(error, -rate * dt, rate * dt);
        float cruise = Mathf.Lerp(maxSpeed, Mathf.Min(initialSpeed, maxSpeed), bend);
        float braking = Mathf.Max(acceleration, maxSpeed * 4f);
        _currentSpeed = Mathf.MoveTowards(_currentSpeed, cruise, (cruise < _currentSpeed ? braking : acceleration) * dt);
        if (Mathf.Abs(error) > 20f)
            _currentSpeed = Mathf.Min(_currentSpeed, Mathf.Max(1f, distance * rate * Mathf.Deg2Rad * 0.65f)); // 근접 시 선회 반경을 남은 거리 안으로 제한한다.
        float radians = (heading + turn) * Mathf.Deg2Rad;
        rb.linearVelocity = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * _currentSpeed;

        Vector2 actual = rb.linearVelocity;
        transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(actual.y, actual.x) * Mathf.Rad2Deg - 90f);
    }


    private void OnCollisionEnter2D(Collision2D other)
    {
        if (!_isInitialized || !isActiveAndEnabled || !FieldSimulationTime.CanAdvance(this)) return;
        Collider2D collider = other.collider;
        if (!FieldTurretTargetingUtility.IsEnemyHitBox(collider) && collider.GetComponentInParent<EnemyHealth>() != null) return;

        BeginExplosion();
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (!_isInitialized || !isActiveAndEnabled || !FieldSimulationTime.CanAdvance(this)) return;
        if (!FieldTurretTargetingUtility.IsEnemyHitBox(other)) return;

        BeginExplosion();
    }

    private void BeginExplosion()
    {
        if (_isExploding)
            return;
        _isExploding = true;
        // Release synchronously, before effects or delayed damage can be interrupted.
        ReleaseTargetReservation();
        _explosionDamageAt = FieldSimulationTime.Seconds(this) + 0.1f;
        rb.linearVelocity = Vector2.zero;
        if (_sr != null) _sr.enabled = false;
        if (minimapMissile != null) minimapMissile.enabled = false;
        if (explodePrefab != null)
        {
            Vector3 position = explosionPosition != null ? explosionPosition.position : transform.position;
            TurretCombatView.NotifyImpact(gameObject, position);
            GameObject explosion = Instantiate(explodePrefab, position, Quaternion.identity);
            FieldSimulationTime.BindSpawned(explosion, this);
            explosion.GetComponent<Explode>().TriggerExplosion();
        }
    }

    private void ApplyExplosionDamage()
    {
        _hasAppliedExplosion = true;
        try
        {
            Vector2 center = rb.position;
            Collider2D[] monsters = Physics2D.OverlapCircleAll(center, explosionRange, FieldTurretTargetingUtility.EnemyHitBoxMask);
            float fullDamageRadius = explosionRange * Mathf.Clamp01(fullDamageRadiusRatio);
            var closestHitByEnemy = new Dictionary<EnemyHealth, float>();
            foreach (Collider2D candidate in monsters)
            {
                EnemyHealth enemyHealth = candidate.GetComponentInParent<EnemyHealth>();
                if (enemyHealth == null) continue;

                float distanceSquared = (candidate.ClosestPoint(center) - center).sqrMagnitude;
                if (!closestHitByEnemy.TryGetValue(enemyHealth, out float previousDistance) || distanceSquared < previousDistance)
                    closestHitByEnemy[enemyHealth] = distanceSquared;
            }

            foreach (var hit in closestHitByEnemy)
            {
                if (hit.Key == null) continue;
                float distanceFraction = Mathf.InverseLerp(fullDamageRadius, explosionRange, Mathf.Sqrt(hit.Value));
                int damage = Mathf.RoundToInt(_bulletDamage * Mathf.Lerp(1f, EdgeDamageMultiplier, distanceFraction));
                hit.Key.TryTakeDamage(damage, AttackSourceType.Turret);
            }
        }
        finally
        {
            Destroy(gameObject);
        }
    }
    //for debug-------------------------------------------------------------
    private void OnDrawGizmosSelected()
    {
#if UNITY_EDITOR
        Handles.color = Color.cyan;
        Handles.DrawWireDisc(transform.position, transform.forward, explosionRange);
#endif

    }
}
