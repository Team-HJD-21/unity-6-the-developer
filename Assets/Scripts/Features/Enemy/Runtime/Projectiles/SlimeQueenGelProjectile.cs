using UnityEngine;

/// <summary>점액탄의 비행 스프라이트를 실제 발사 벡터에 맞춘다.</summary>
public sealed class SlimeQueenGelProjectile : EnemyExplosionProjectile
{
    // 점액탄의 피해 대상과 비행 방향
    /// <summary>퀸 사망 후에도 남은 탄과 복원한 탄은 각자 연결된 매치의 필드 대상만 공격한다.</summary>
    protected override bool CanHitTarget(ITargetable target) =>
        EnemyAreaQuery.IsFieldTarget(target, gameObject.scene, _simulation?.TimeSource?.Snapshot.MatchId.Value);

    /// <summary>위쪽을 향한 원본 스프라이트를 실제 비행 방향으로 회전한다.</summary>
    protected override void ApplyAnimationDirection(Vector2 direction)
    {
        if (ProjectileAnimator == null || direction == Vector2.zero)
            return;

        float angleDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90f;
        ProjectileAnimator.transform.rotation = Quaternion.Euler(0f, 0f, angleDegrees);
    }
}
