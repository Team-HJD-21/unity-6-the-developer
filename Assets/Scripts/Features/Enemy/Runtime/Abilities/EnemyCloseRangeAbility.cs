// 이동 컨트롤러의 요청으로 EnemyAbility가 사거리 조건과 쿨타임을 통과한 일반 근접 공격을 실행합니다.
// 피격 무적 중인 플레이어에게는 피해 요청을 생략하고 모션과 쿨타임을 진행하도록 발동 성공을 반환합니다.
// 그 외의 타깃은 기존 공통 피해 수신자의 처리 결과를 사용합니다.
using UnityEngine;

/// <summary>
/// 사거리 안에서 일반 근접 공격을 실행하고 지연 공격을 사용하는 파생 능력에 피해 전달 기능을 제공합니다.
/// </summary>
public class EnemyCloseRangeAbility : EnemyAbility
{
    [SerializeField] private EnemyTargeting enemyTargeting;

    [Header("공격 설정")]
    [SerializeField] private int attackDamage = 5;
    protected virtual int AttackDamage => attackDamage;

    // Unity 생명주기

    /// <summary>공통 능력 초기화 후 배정 타깃을 읽을 참조를 연결한다.</summary>
    protected override void Awake()
    {
        base.Awake();

        if (enemyTargeting == null)
            enemyTargeting = GetComponent<EnemyTargeting>();
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 유효한 타깃의 콜라이더가 근접 범위 안에 있는지 확인한다.
    /// </summary>
    public override bool CheckCondition()
    {
        return enemyTargeting != null &&
               CheckCondition(IsInRange(enemyTargeting.TargetColliders));
    }

    /// <summary>이번 행동에서 계산한 거리 결과로 근접 발동 조건을 확인한다.</summary>
    public override bool CheckCondition(bool isInTargetRange)
    {
        return isInTargetRange &&
               attackDamage > 0 &&
               TryGetTarget(out _);
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// 일반 근접 공격을 실행합니다. 무적 중에도 공격 주기를 유지해 매 물리 스텝의 재시도를 막습니다.
    /// </summary>
    /// <returns>플레이어의 피격 무적으로 막혔거나 피해 수신자가 공격을 처리했으면 true입니다.</returns>
    protected override bool Activate()
    {
        if (!TryGetTarget(out TargetableComponent target) || !target.CanBeTargeted)
            return false;

        // 무적 종료 시각은 플레이어가 관리합니다. 보호막 소모와 다른 피해 거절은 기존 수신자가 판정합니다.
        if (target.TargetType == TargetType.Player &&
            target.TryGetComponent(out PlayerInfo player) && player.IsHitInvulnerable)
            return true;

        return ApplyDamage(target);
    }

    /// <summary>일반 근접 공격과 파생 능력의 명중 시점에 공통 수신자로 피해를 전달합니다.</summary>
    /// <param name="target">현재 명중을 판정할 대상입니다.</param>
    /// <returns>유효한 대상의 피해 수신자가 요청을 처리하면 true입니다.</returns>
    protected bool ApplyDamage(TargetableComponent target)
    {
        return target != null && target.CanBeTargeted &&
               target.TryApplyDamage(AttackDamage, GetComponentInParent<EnemyHealth>());
    }

    /// <summary>
    /// 현재 배정된 타깃에서 공격 가능한 피해 수신 컴포넌트를 찾는다.
    /// </summary>
    protected bool TryGetTarget(out TargetableComponent target)
    {
        target = enemyTargeting != null
            ? enemyTargeting.TargetComponent
            : null;

        return target != null;
    }
}
