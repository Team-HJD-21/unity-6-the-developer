using UnityEngine;

/// <summary>
/// 이동 기반을 재사용하고 보스가 선택한 능력의 시작과 실행 잠금을 관리한다.
/// 구체적인 능력 선택은 각 보스 컨트롤러가 담당한다.
/// </summary>
public class BossEnemyController : MovingEnemyController
{
    // 실행 중 참조와 상태
    private EnemyAbility _executingAbility;

    /// <summary>능력이 끝나기를 기다리며 이동과 다음 능력을 잠그고 있는지 반환한다.</summary>
    public bool IsExecutingAbility =>
        _executingAbility != null && _executingAbility.IsExecuting;

    // Unity 생명주기
    /// <summary>분대 대표 갱신과 함께 비활성화 전 능력 실행 참조를 정리한다.</summary>
    protected override void OnDisable()
    {
        _executingAbility = null;
        base.OnDisable();
    }

    // 외부 호출과 상태 변경
    /// <summary>진행 중인 능력을 기다리거나 다음 능력을 선택해 추적 또는 실행한다.</summary>
    public override void ExecuteBehavior()
    {
        if (_executingAbility != null)
        {
            if (_executingAbility.isActiveAndEnabled && _executingAbility.IsExecuting)
            {
                if (!_executingAbility.ControlsMovement) StopMoving();
                return;
            }

            OnAbilityCompleted(ReleaseExecutingAbility());
        }

        EnemyAbility ability = SelectAbility();
        if (ability == null || !ability.isActiveAndEnabled)
        {
            StopMoving();
            return;
        }

        if (ability.IsExecuting)
        {
            _executingAbility = ability;
            if (!ability.ControlsMovement) StopMoving();
            return;
        }

        bool isInTargetRange =
            enemyTargeting.Target != null &&
            ability.IsInRange(enemyTargeting.TargetColliders);

        if (!ability.CheckCondition(isInTargetRange))
        {
            OnAbilityConditionFailed(ability, isInTargetRange);
            return;
        }

        // 이동 제어는 능력이 실제로 시작된 뒤에만 넘긴다. 쿨타임 중에는 추적도 멈춘다.
        StopMoving();
        FaceAbilityTarget(ability);

        // 조건 검사는 위의 결과를 재사용하고 권한·쿨타임은 능력에서 다시 확인한다.
        if (!ability.TryUse(conditionAlreadyChecked: true))
            return;

        _executingAbility = ability;
        PlaySelectedAbilityAnimation(ability);
    }

    // 파생 클래스 공통 처리
    /// <summary>실행 잠금을 한 번만 회수한다. 취소한 능력은 다음 행동에서 완료 처리하지 않는다.</summary>
    protected EnemyAbility ReleaseExecutingAbility()
    {
        var ability = _executingAbility;
        _executingAbility = null;
        return ability;
    }

    /// <summary>기본 보스는 연결된 능력을 사용하고 개별 보스는 선택 규칙을 재정의한다.</summary>
    protected virtual EnemyAbility SelectAbility() => enemyAbility;

    /// <summary>능력의 실행 조건을 만족하지 못하면 대상과의 거리에 따라 이동한다.</summary>
    protected virtual void OnAbilityConditionFailed(EnemyAbility ability, bool isInTargetRange) =>
        MoveToTarget(isInTargetRange);

    /// <summary>실행 중이던 능력이 끝나면 개별 보스가 다음 패턴으로 진행한다.</summary>
    protected virtual void OnAbilityCompleted(EnemyAbility ability)
    {
    }

    /// <summary>선택한 능력이 요청하는 공격 상태를 재생한다.</summary>
    protected virtual void PlaySelectedAbilityAnimation(EnemyAbility ability)
    {
        if (!ability.UsesAttackTrigger) return;
        enemyAnimation.PlayAbilityAnimation(ability.UsesSingleShotAnimation);
    }

    /// <summary>능력이 바라볼 대상을 우선 사용하고 없으면 현재 전투 타깃을 사용한다.</summary>
    private void FaceAbilityTarget(EnemyAbility ability)
    {
        Transform target = ability.FacingTarget != null
            ? ability.FacingTarget
            : enemyTargeting.Target;

        if (target == null)
            return;

        Vector2 direction = (Vector2)target.position - (Vector2)transform.position;
        if (direction.sqrMagnitude > 0.0001f)
            enemyAnimation.SetFacingDirection(direction);
    }
}
