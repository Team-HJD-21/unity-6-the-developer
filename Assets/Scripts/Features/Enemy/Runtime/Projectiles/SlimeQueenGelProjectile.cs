using UnityEngine;

/// <summary>
/// 퀸이 점액탄을 발사하면 비행 방향에 맞춰 스프라이트를 회전합니다.
/// 직격과 폭발 피해를 판정할 때는 퀸이 사망하거나 탄이 복원된 뒤에도 투사체에 연결된 필드 정보를 사용합니다.
/// </summary>
public sealed class SlimeQueenGelProjectile : EnemyExplosionProjectile
{
    // [점액탄의 피해 대상과 비행 방향]
    /// <summary>직격 또는 폭발 후보가 점액탄의 씬과 필드 참여 조건을 충족하는지 확인합니다.</summary>
    /// <param name="target">직격 또는 폭발 범위에서 감지한 대상입니다.</param>
    /// <returns>공통 필드 조건을 충족하면 true를 반환합니다. 독립 시험에서는 매치 ID 비교를 생략합니다.</returns>
    protected override bool CanHitTarget(ITargetable target) =>
        EnemyAreaTargetRules.IsEligibleFieldTarget(
            target, gameObject.scene, _simulation?.TimeSource?.Snapshot.MatchId.Value);

    /// <summary>비행 방향이 바뀌면 위쪽을 향한 원본 스프라이트를 회전합니다. 애니메이터나 방향이 없으면 회전을 유지합니다.</summary>
    /// <param name="direction">월드 좌표계에서의 비행 방향입니다.</param>
    protected override void ApplyAnimationDirection(Vector2 direction)
    {
        if (ProjectileAnimator == null || direction == Vector2.zero)
            return;

        float angleDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f;
        ProjectileAnimator.transform.rotation = Quaternion.Euler(0f, 0f, angleDegrees);
    }
}
