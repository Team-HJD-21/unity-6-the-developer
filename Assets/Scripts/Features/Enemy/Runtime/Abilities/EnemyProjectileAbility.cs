using UnityEngine;

/// <summary>
/// 타깃 방향으로 투사체를 발사하고 애니메이션 이벤트 발사를 지원한다.
/// </summary>
public partial class EnemyProjectileAbility : EnemyAbility
{
    // Inspector 설정과 제작 참조

    [Header("참조")]
    [SerializeField] private EnemyTargeting enemyTargeting;
    [SerializeField] private EnemyDamageProjectile projectilePrefab;
    [SerializeField] private EnemyProjectileGenerator projectileSpawner;

    [Header("공격 설정")]
    [SerializeField, Min(1)] private int attackDamage = 5;
    [SerializeField, Min(0f)] private float fireOffset = 0.3f;

    [Header("발사 타이밍")]
    [Tooltip("공격 클립의 발사·종료 Animation Event를 사용하는 프리팹에서만 켠다.")]
    [SerializeField] private bool fireOnAnimationEvent;

    // 실행 중 참조와 상태
    private bool _isExecuting;
    private bool _shotPending;
    private Vector2 _pendingDirection;
    private bool _fireEventDeferred;
    private bool _finishEventDeferred;

    internal EnemyDamageProjectile CheckpointProjectilePrefab => projectilePrefab;
    protected EnemyProjectileGenerator ProjectileSpawner => projectileSpawner;

    public override bool IsExecuting => _isExecuting;

    // Unity 생명주기

    /// <summary>배정 타깃과 투사체 생성기 참조를 연결한다.</summary>
    protected override void Awake()
    {
        base.Awake();

        if (enemyTargeting == null)
            enemyTargeting = GetComponent<EnemyTargeting>();
        if (projectileSpawner == null)
            projectileSpawner = GetComponent<EnemyProjectileGenerator>();
    }

    /// <summary>필드가 재개되면 보류한 발사와 공격 종료 이벤트를 순서대로 처리한다.</summary>
    protected virtual void Update()
    {
        if (!CanAdvanceAbility)
            return;
        if (_fireEventDeferred)
            OnProjectileFireAnimationEvent();
        if (_finishEventDeferred)
            OnProjectileAttackAnimationFinished();
    }

    /// <summary>아직 실행하지 않은 발사 요청과 공격 잠금을 해제한다.</summary>
    protected virtual void OnDisable()
    {
        CancelPendingAttack();
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 발사 구성이 유효하고 현재 타깃이 발동 범위 안에 있는지 확인한다.
    /// </summary>
    public override bool CheckCondition()
    {
        return enemyTargeting != null &&
               CheckCondition(IsInRange(enemyTargeting.TargetColliders));
    }

    /// <summary>이번 행동에서 계산한 거리 결과로 발사 조건을 확인한다.</summary>
    public override bool CheckCondition(bool isInTargetRange)
    {
        return isInTargetRange &&
               projectileSpawner != null &&
               projectilePrefab != null &&
               attackDamage > 0 &&
               TryGetTarget(out _);
    }

    /// <summary>공격 모션의 발사 프레임에서 예약된 투사체를 한 번 생성한다.</summary>
    public void OnProjectileFireAnimationEvent()
    {
        // 클라이언트의 연출 이벤트와 중복 이벤트는 새 투사체를 만들지 않는다.
        if (!isActiveAndEnabled || !HasAbilityAuthority || !fireOnAnimationEvent || !_isExecuting || !_shotPending)
            return;

        // 정지 전환 프레임에 도착한 이벤트는 재개 후 한 번만 실행한다.
        if (!CanAdvanceAbility)
        {
            _fireEventDeferred = true;
            return;
        }

        _fireEventDeferred = false;
        _shotPending = false;
        ReleaseQueuedShot(_pendingDirection);
    }

    /// <summary>공격 모션이 끝나면 이동과 다음 능력 사용을 허용한다.</summary>
    public void OnProjectileAttackAnimationFinished()
    {
        if (!fireOnAnimationEvent || !_isExecuting || !isActiveAndEnabled || !HasAbilityAuthority)
            return;
        if (!CanAdvanceAbility)
        {
            _finishEventDeferred = true;
            return;
        }
        // 같은 정지 구간에 발사와 종료 이벤트가 모두 도착하면 발사를 먼저 처리한다.
        if (_fireEventDeferred)
            OnProjectileFireAnimationEvent();
        CancelPendingAttack();
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// 타깃 방향을 정해 즉시 발사하거나 공격 애니메이션의 발사 이벤트를 예약한다.
    /// </summary>
    protected override bool Activate()
    {
        if (projectilePrefab == null || !TryGetAimPosition(out Vector2 targetPosition))
            return false;

        Vector2 direction = (targetPosition - (Vector2)transform.position).normalized;
        if (fireOnAnimationEvent)
        {
            if (direction == Vector2.zero)
                return false;
            // 공격 방향을 고정하고, 실제 생성은 공격 모션의 발사 프레임에 맡긴다.
            _shotPending = true;
            _isExecuting = true;
            _pendingDirection = PrepareQueuedDirection(direction, targetPosition);
            return true;
        }

        return TryFireCenterShot(GetShotOrigin(direction), direction);
    }

    /// <summary>발사 이벤트까지 유지할 조준 방향을 정한다.</summary>
    protected virtual Vector2 PrepareQueuedDirection(Vector2 direction, Vector2 targetPosition) => direction;

    /// <summary>발사 이벤트에서 미리 정한 방향으로 투사체를 발사한다.</summary>
    protected virtual void ReleaseQueuedShot(Vector2 direction) =>
        TryFireCenterShot(GetShotOrigin(direction), direction);

    /// <summary>발사 방향으로 설정한 거리만큼 떨어진 생성 위치를 구한다.</summary>
    protected Vector3 GetShotOrigin(Vector2 direction) => transform.position + (Vector3)(direction * fireOffset);

    /// <summary>기본 공격력을 적용한 중앙 투사체를 발사한다.</summary>
    protected bool TryFireCenterShot(Vector3 origin, Vector2 direction, float speedMultiplier = 1f) =>
        TryFireProjectile(origin, direction, attackDamage, speedMultiplier: speedMultiplier);

    /// <summary>능력을 진행할 수 있을 때 피해량과 부가 효과 여부, 속도 배율을 생성기에 전달한다.</summary>
    protected bool TryFireProjectile(Vector3 origin, Vector2 direction, int damage,
        bool suppressesSecondaryEffects = false, float speedMultiplier = 1f) =>
        CanAdvanceAbility && projectilePrefab != null && projectileSpawner != null &&
        projectileSpawner.TrySpawn(projectilePrefab, origin, direction, damage, this, suppressesSecondaryEffects, speedMultiplier);

    /// <summary>현재 공격할 수 있는 대상의 조준 위치를 구한다.</summary>
    protected bool TryGetAimPosition(out Vector2 position)
    {
        position = default;
        if (!TryGetTarget(out TargetableComponent target) || !target.CanBeTargeted)
            return false;

        position = target.transform.position;
        return true;
    }

    // 내부 처리

    /// <summary>
    /// 예약된 발사와 정지 중 지연된 이벤트를 비우고 다음 행동을 허용한다.
    /// </summary>
    private void CancelPendingAttack()
    {
        _shotPending = false;
        _isExecuting = false;
        _fireEventDeferred = false;
        _finishEventDeferred = false;
        OnQueuedShotFinished();
    }

    /// <summary>예약한 공격이 끝나면 파생 능력의 발사 상태를 정리한다.</summary>
    protected virtual void OnQueuedShotFinished() { }

    /// <summary>타깃 지정 시 저장한 컴포넌트 참조를 반환한다.</summary>
    protected bool TryGetTarget(out TargetableComponent target)
    {
        target = enemyTargeting != null
            ? enemyTargeting.TargetComponent
            : null;

        return target != null;
    }
}
