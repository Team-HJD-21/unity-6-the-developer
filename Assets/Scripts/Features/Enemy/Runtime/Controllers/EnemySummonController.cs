// 이동 중인 소환형 적이 사거리 안에 들어오면 변태를 시작하고, 애니메이션이 끝나면 물리 본체를 고정해 소환을 실행합니다.
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>소환형 적의 추적과 변태를 제어하고 변태 후 소환 능력을 실행합니다.</summary>
[RequireComponent(typeof(EnemySummonAbility))]
public sealed class EnemySummonController : MovingEnemyController
{
    private enum SummonState
    {
        Mobile,
        Transforming,
        Transformed
    }

    // 기존 소환형 프리팹이 변태 완료 시 고정할 본체 참조를 유지합니다.
    [FormerlySerializedAs("rigidbody2D")]
    [SerializeField] private Rigidbody2D enemyBody;

    // 실행 중 참조와 상태
    private SummonState _state = SummonState.Mobile;
    private bool _deathHandled;

    internal bool IsTransformed => _state == SummonState.Transformed;

    // Unity 생명주기

    /// <summary>공통 이동 초기화 후 프리팹에 본체가 지정되지 않았으면 같은 오브젝트에서 찾습니다.</summary>
    protected override void Awake()
    {
        base.Awake();

        if (enemyBody == null)
            enemyBody = GetComponent<Rigidbody2D>();
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 이동·변태 대기·위치 고정 상태에 따라 추적 또는 소환 능력을 실행한다.
    /// </summary>
    public override void ExecuteBehavior()
    {
        if (_deathHandled || enemyAbility == null || !enemyAbility.isActiveAndEnabled)
        {
            StopMoving();
            return;
        }

        switch (_state)
        {
            case SummonState.Mobile:
                bool isInTargetRange =
                    enemyTargeting != null &&
                    enemyTargeting.Target != null &&
                    enemyAbility.IsInRange(enemyTargeting.TargetColliders);

                if (TryTransform(isInTargetRange))
                {
                    StopMoving();
                    enemyAnimation.PlayAbilityAnimation();
                }
                else
                {
                    MoveToTarget(isInTargetRange);
                }
                break;

            case SummonState.Transforming:
                StopMoving();
                break;

            case SummonState.Transformed:
                StopMoving();
                TryUseAbility();
                break;
        }
    }

    /// <summary>변태 중에만 애니메이션 완료 통지를 받아 이동 속도를 지우고 위치를 고정한 뒤 소환 상태로 전환합니다.</summary>
    public void OnTransformationAnimationFinished()
    {
        if (_deathHandled || _state != SummonState.Transforming)
            return;

        enemyBody.linearVelocity = Vector2.zero;
        enemyBody.constraints |= RigidbodyConstraints2D.FreezePosition;
        _state = SummonState.Transformed;
    }

    /// <summary>
    /// 중복 사망 처리를 막고 변태를 완료한 경우에만 사망 소환을 실행한다.
    /// </summary>
    public override void OnDeath()
    {
        if (_deathHandled)
            return;

        _deathHandled = true;
        StopMoving();

        if (_state != SummonState.Transformed)
            return;

        EnemySummonAbility summonAbility = enemyAbility as EnemySummonAbility;
        if (summonAbility != null)
            summonAbility.SummonOnDeath();
    }

    // 내부 처리

    /// <summary>
    /// 유효한 타깃이 범위에 들어오면 소환 쿨타임을 소비하지 않고 변태를 시작한다.
    /// </summary>
    private bool TryTransform(bool isInTargetRange)
    {
        if (!isInTargetRange || enemyTargeting == null || enemyTargeting.Target == null)
            return false;

        ITargetable target =
            enemyTargeting.Target.GetComponent<ITargetable>();

        if (target == null || !target.CanBeTargeted)
        {
            return false;
        }

        _state = SummonState.Transforming;
        return true;
    }
}
