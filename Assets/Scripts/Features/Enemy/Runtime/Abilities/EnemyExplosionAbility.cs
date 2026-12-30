// 1. 이동 컨트롤러가 추적 여부를 결정할 때 봄버의 폭발 원에 배정된 타깃이 들어왔는지 검사합니다.
// 2. 능력 실행 직전에 같은 기준으로 대상을 다시 수집하고, 타깃이 남아 있으면 각 대상에게 한 번씩 피해를 전달합니다.
// 3. 폭발 모션이 끝나면 애니메이션 이벤트를 통해 제거를 요청합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

/// <summary>
/// 봄버의 이동 정지와 자폭에 동일한 지면 공격 규칙을 적용합니다.
/// 실행 권한과 쿨타임은 EnemyAbility가 관리하고 피해 전달은 EnemyDamage에 맡깁니다.
/// </summary>
public sealed partial class EnemyExplosionAbility : EnemyAbility
{
    // [폭발 설정]

    [Header("참조")]
    [SerializeField] private EnemyTargeting enemyTargeting;

    [Header("폭발 설정")]
    [SerializeField, Min(1)] private int explosionDamage = 20;
    [Tooltip("몸통 중심에서 자폭 발동과 범위 피해에 함께 사용하는 월드 반경입니다. 봄버는 Activation Range를 사용하지 않습니다.")]
    [SerializeField, Min(0.01f)] private float explosionRadius = 1f;

    // [실행 중 참조와 상태]
    // 조회할 때마다 두 컬렉션을 비웁니다. 타깃이 여러 콜라이더로 겹쳐도 피해는 한 번만 전달합니다.
    private readonly List<Collider2D> _overlapResults = new(32);
    private readonly HashSet<ITargetable> _explosionTargets = new();
    private EnemyHealth _enemyHealth;
    private bool _hasExploded;
    private bool _completionReported;
    private bool _removalDeferred;

    public override bool IsExecuting => _hasExploded;

    /// <summary>
    /// 폭발 애니메이션 종료 후 자신의 제거를 요청합니다.
    /// </summary>
    public event Action RemovalRequested;

    // [Unity 생명주기]

    /// <summary>능력 초기화 시 몸통, 타깃, 체력 참조를 준비합니다.</summary>
    protected override void Awake()
    {
        base.Awake();

        if (enemyTargeting == null)
            enemyTargeting = GetComponent<EnemyTargeting>();

        _enemyHealth = GetComponent<EnemyHealth>();
    }

    /// <summary>필드 정지 중 보류한 폭발 종료 이벤트를 재개 시 처리합니다.</summary>
    private void Update()
    {
        if (_removalDeferred && CanAdvanceAbility)
            OnExplosionAnimationFinished();
    }

    // [이동 정지와 자폭 발동]

    /// <summary>컨트롤러가 이동을 멈추기 전에 현재 타깃이 실제 폭발 대상에 포함되는지 검사합니다.</summary>
    /// <param name="targetColliders">타깃 배정 시 저장한 콜라이더입니다. 멀리 있는 시설을 미리 제외할 때 사용합니다.</param>
    /// <returns>현재 타깃이 폭발 원에 적중할 때만 true를 반환합니다. 주변 대상만 겹치면 추적을 유지합니다.</returns>
    public override bool IsInRange(Collider2D[] targetColliders)
    {
        if (targetColliders == null || targetColliders.Length == 0 || !TryGetAssignedTarget(out var target))
            return false;

        // 추적 중에는 먼 타깃마다 주변 전체를 조회하지 않습니다. 시설은 피벗이 멀어도 가장자리가 닿을 수 있습니다.
        Vector2 center = GetExplosionCenter();
        float radiusSquared = explosionRadius * explosionRadius;
        if (target.TargetType == TargetType.Player)
        {
            return ((Vector2)target.TargetTransform.position - center).sqrMagnitude <= radiusSquared &&
                   CollectExplosionTargets(center, target);
        }

        foreach (Collider2D collider in targetColliders)
        {
            if (collider != null && collider.isActiveAndEnabled &&
                (collider.ClosestPoint(center) - center).sqrMagnitude <= radiusSquared)
                return CollectExplosionTargets(center, target);
        }

        return false;
    }

    /// <summary>
    /// 직접 능력을 사용할 때도 이동 컨트롤러와 같은 거리 판정을 수행합니다.
    /// </summary>
    /// <returns>현재 타깃을 상대로 자폭할 수 있으면 true를 반환합니다.</returns>
    public override bool CheckCondition()
    {
        return enemyTargeting != null && IsInRange(enemyTargeting.TargetColliders);
    }

    /// <summary>컨트롤러가 이번 행동에서 계산한 사거리 결과를 재사용합니다.</summary>
    /// <param name="isInTargetRange">현재 타깃이 폭발 원에 적중하는지 나타냅니다.</param>
    /// <returns>폭발 전이고 타깃이 여전히 유효하면 true를 반환합니다.</returns>
    public override bool CheckCondition(bool isInTargetRange)
    {
        return isInTargetRange && TryGetAssignedTarget(out _);
    }

    /// <summary>폭발 전에는 배정 시 저장한 타깃을 사용하고, 다른 구현체도 공통 타깃 계약으로 확인합니다.</summary>
    /// <param name="target">현재 배정된 플레이어 또는 시설입니다.</param>
    /// <returns>아직 자폭하지 않았고 공격할 수 있는 대상이 있으면 true를 반환합니다.</returns>
    private bool TryGetAssignedTarget(out ITargetable target)
    {
        target = null;
        if (_hasExploded || enemyTargeting == null || enemyTargeting.Target == null)
            return false;

        target = enemyTargeting.TargetComponent;
        if (target == null)
            target = enemyTargeting.Target.GetComponent<ITargetable>();
        return IsValidTarget(target);
    }

    /// <summary>
    /// 봄버 폭발 클립 마지막의 Animation Event에서 호출합니다.
    /// </summary>
    public void OnExplosionAnimationFinished()
    {
        if (!_hasExploded || _completionReported || !isActiveAndEnabled || !HasAbilityAuthority)
            return;

        if (!CanAdvanceAbility)
        {
            _removalDeferred = true;
            return;
        }

        _removalDeferred = false;
        _completionReported = true;
        RemovalRequested?.Invoke();
    }

    // [자폭 확정과 피해 전달]

    /// <summary>
    /// 실행 권한과 쿨타임 검사를 마친 직후 적중 대상을 다시 수집합니다.
    /// 추적 대상이 사라지거나 원을 벗어났다면 체력과 폭발 상태를 유지해 다음 행동에서 다시 추적할 수 있게 합니다.
    /// </summary>
    /// <returns>피해 전달을 시작하고 폭발 애니메이션을 재생해야 하면 true를 반환합니다.</returns>
    protected override bool Activate()
    {
        if (!TryGetAssignedTarget(out var target) || !CollectExplosionTargets(GetExplosionCenter(), target))
            return false;

        _hasExploded = true;

        // 피해 콜백에서 추가 피격이 발생해도 폭발 모션이 중단되지 않도록 먼저 체력을 비활성화합니다.
        if (_enemyHealth != null)
            _enemyHealth.Deactivate();

        foreach (ITargetable victim in _explosionTargets)
            ApplyDamage(victim);

        return true;
    }

    /// <summary>사거리 검사와 자폭 직전에 같은 물리 씬에서 발 피벗과 시설 겹침 규칙을 적용합니다.</summary>
    /// <param name="center">이번 검사에 사용할 몸통 중심의 월드 좌표입니다.</param>
    /// <param name="assignedTarget">자폭을 발동할 수 있는 현재 추적 대상입니다.</param>
    /// <returns>중복을 제거한 피해 대상에 현재 추적 대상이 포함되면 true를 반환합니다.</returns>
    private bool CollectExplosionTargets(Vector2 center, ITargetable assignedTarget)
    {
        _overlapResults.Clear();
        _explosionTargets.Clear();
        float radiusSquared = explosionRadius * explosionRadius;
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(
            center, explosionRadius, EnemyAreaTargetRules.ExplosionFilter, _overlapResults);

        foreach (Collider2D hit in _overlapResults)
        {
            if (hit == null)
                continue;

            ITargetable target =
                hit.GetComponentInParent<ITargetable>();

            if (!IsValidTarget(target) ||
                !EnemyAreaTargetRules.IsHitByGroundCircle(target, hit, center, radiusSquared) ||
                !IsEligibleFieldTarget(target))
                continue;

            _explosionTargets.Add(target);
        }

        return _explosionTargets.Contains(assignedTarget);
    }

    /// <summary>공격할 수 있는 플레이어 또는 시설인지 확인합니다.</summary>
    /// <param name="target">추적 중이거나 폭발 원에서 찾은 대상입니다.</param>
    /// <returns>파괴되지 않았고 공격 가능한 유형과 위치를 가진 대상이면 true를 반환합니다.</returns>
    private static bool IsValidTarget(ITargetable target)
    {
        // 인터페이스로 참조한 Unity 오브젝트의 파괴 여부도 확인합니다.
        if (target is not UnityEngine.Object targetObject ||
            targetObject == null ||
            !target.CanBeTargeted || target.TargetTransform == null)
        {
            return false;
        }

        return target.TargetType == TargetType.Player ||
               target.TargetType == TargetType.Turret;
    }

    /// <summary>선택한 대상의 공통 피해 수신 계약으로 폭발 피해를 전달합니다.</summary>
    /// <param name="target">최종 범위 검사에서 적중한 플레이어 또는 시설입니다.</param>
    private void ApplyDamage(ITargetable target)
    {
        // 앞선 대상의 피해 콜백에서 제거된 대상은 건너뜁니다.
        if (!IsValidTarget(target))
            return;

        IDamageableTarget damageable = target.TargetTransform.GetComponentInParent<IDamageableTarget>();
        EnemyDamage.TryApply(damageable, explosionDamage, _enemyHealth);
    }

    /// <summary>
    /// 몸통 참조가 없으면 프리팹에서 다시 찾고, 몸통이 없으면 현재 위치를 사용합니다.
    /// </summary>
    /// <returns>사거리, 피해, 에디터 표시에서 함께 사용할 월드 좌표입니다.</returns>
    private Vector3 GetExplosionCenter()
    {
        Collider2D bodyCollider =
            _bodyCollider != null ? _bodyCollider : FindBodyCollider();

        if (bodyCollider != null)
            return bodyCollider.bounds.center;

        return transform.position;
    }

    // [에디터 표시]

    /// <summary>자폭 발동과 피해에 사용하는 폭발 원을 표시합니다.</summary>
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(GetExplosionCenter(), explosionRadius);
    }
}
