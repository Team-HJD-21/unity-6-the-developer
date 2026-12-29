using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// 투사체가 명중하면 직격 대상에게 먼저 피해를 전달하고 폭발 반경 안의 다른 대상을 한 번씩 타격합니다.
/// 퀸의 점액탄은 주변 플레이어의 발 위치를 검사하고, 다른 폭발탄은 기존 콜라이더 겹침 판정을 유지합니다.
/// </summary>
public class EnemyExplosionProjectile : EnemyProjectileWithImpactEffect
{
    // Inspector 설정과 제작 참조

    [Header("폭발 설정")]
    [SerializeField, Min(0.01f)] private float explosionRadius = 1f;

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _overlapResults = new(32);
    private readonly HashSet<ITargetable> _damagedTargets = new();

    // 파생 클래스 공통 처리

    /// <summary>
    /// 명중이 확정되면 투사체의 현재 위치를 폭발 중심으로 사용합니다.
    /// </summary>
    /// <param name="target">투사체에 직접 맞은 대상입니다.</param>
    protected override void OnHit(ITargetable target)
    {
        ApplyExplosionDamage(target, transform.position);
    }

    // 내부 처리

    /// <summary>
    /// 명중 시 직격 대상을 먼저 기록하고 주변 후보의 적중 여부를 검사해 같은 폭발에서 중복 피해를 막습니다.
    /// </summary>
    /// <param name="directTarget">주변 피해 판정과 관계없이 직격 피해를 한 번 받는 대상입니다.</param>
    /// <param name="position">폭발 중심의 월드 좌표입니다.</param>
    private void ApplyExplosionDamage(
        ITargetable directTarget,
        Vector2 position)
    {
        _overlapResults.Clear();
        _damagedTargets.Clear();

        _damagedTargets.Add(directTarget);
        ApplyDamage(directTarget);

        float radiusSquared = explosionRadius * explosionRadius;
        // 점액탄의 주변 피해는 지면 기준이므로 상체 트리거가 폭발에 닿는 것만으로는 적중하지 않습니다.
        bool useFootPivot = this is SlimeQueenGelProjectile;
        if (useFootPivot)
        {
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(
                position, explosionRadius, EnemyAreaTargetRules.ExplosionFilter, _overlapResults);
        }
        else
        {
            ContactFilter2D filter = new ContactFilter2D
            {
                useLayerMask = false,
                useDepth = false,
                useTriggers = true
            };

            Physics2D.OverlapCircle(
                position,
                explosionRadius,
                filter,
                _overlapResults);
        }

        foreach (Collider2D hit in _overlapResults)
        {
            if (hit == null)
                continue;

            ITargetable target =
                hit.GetComponentInParent<ITargetable>();

            if (target is not UnityEngine.Object targetObject ||
                targetObject == null ||
                !target.CanBeTargeted)
            {
                continue;
            }

            if ((useFootPivot && !EnemyAreaTargetRules.IsHitByGroundCircle(target, hit, position, radiusSquared)) ||
                !CanHitTarget(target) || !_damagedTargets.Add(target))
                continue;

            ApplyDamage(target);
        }
    }

    // 에디터 표시

    /// <summary>투사체의 폭발 피해 반경을 표시한다.</summary>
    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position, explosionRadius);
    }
}
