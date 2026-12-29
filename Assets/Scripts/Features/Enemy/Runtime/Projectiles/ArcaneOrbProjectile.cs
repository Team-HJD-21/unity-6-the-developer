using UnityEngine;
using TeamHJD.Game.Enemy.Contracts;

/// <summary>
/// 직격 피해를 준 뒤 투사체 설정에 따라 감속 또는 속박을 전달한다.
/// </summary>
public class ArcaneOrbProjectile : EnemyProjectileWithImpactEffect
{
    // 상수와 공통 식별자
    private const float StreamAmplitude = 0.085f;
    private const float StreamFrequency = 6f;

    // Inspector 설정과 제작 참조
    [SerializeField, Range(0.05f, 1f)]
    private float slowMultiplier = 0.8f;

    [SerializeField, Min(0.01f)]
    private float slowDuration = 2f;

    [SerializeField, Min(0f)] private float rootDurationSeconds;
    [SerializeField, Min(0f)] private float rootImmunitySeconds;

    [SerializeField] private TrailRenderer flightTrail;
    [SerializeField] private TrailRenderer streamTrail;

    // Unity 생명주기
    /// <summary>구체 뒤쪽의 발광점이 좌우로 흔들리며 이동 경로에 가는 빛을 남긴다.</summary>
    private void Update()
    {
        if (streamTrail == null || !streamTrail.emitting)
            return;

        Transform stream = streamTrail.transform;
        Vector3 position = stream.localPosition;
        float phase = Time.time * StreamFrequency * (2f * Mathf.PI);
        position.y = Mathf.Sin(phase) * StreamAmplitude;
        stream.localPosition = position;
    }

    // 파생 클래스 공통 처리
    /// <summary>오른쪽을 향하는 비행 스프라이트를 발사 방향에 맞춰 회전한다.</summary>
    protected override void ApplyAnimationDirection(Vector2 direction)
    {
        if (ProjectileAnimator == null)
            return;

        float angleDegrees = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        ProjectileAnimator.transform.rotation = Quaternion.Euler(0f, 0f, angleDegrees);
        if (flightTrail != null && streamTrail != null)
        {
            flightTrail.Clear();
            flightTrail.emitting = true;
            streamTrail.Clear();
            streamTrail.emitting = true;
        }
    }

    /// <summary>
    /// 기본 직격 피해를 적용한 뒤 해당 탄의 추가 효과를 전달한다.
    /// </summary>
    protected override void OnHit(ITargetable target)
    {
        bool damageAccepted = ApplyDamage(target);
        if (SuppressesSecondaryEffects ||
            target == null ||
            !target.CanBeTargeted ||
            target.TargetTransform == null)
            return;

        if (rootDurationSeconds > 0f)
        {
            if (damageAccepted && target.TargetType == TargetType.Player)
            {
                var receiver = target.TargetTransform.GetComponentInParent<IMovementEffectReceiver>();
                receiver?.TryApplyRoot(rootDurationSeconds, rootImmunitySeconds);
            }
            return;
        }

        target.TargetTransform.GetComponentInParent<ISlowEffectReceiver>()?.ApplySlow(slowMultiplier, slowDuration);
    }
}
