using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 몬스터의 공통 참조와 타깃 지정 기능을 제공하고, 행동 실행은 자식 클래스에 맡긴다.
/// </summary>
public abstract class EnemyController : MonoBehaviour
{
    // Inspector 설정과 제작 참조

    [Header("참조")]
    [SerializeField] protected EnemyTargeting enemyTargeting;
    [SerializeField] protected EnemyAnimation enemyAnimation;

    [Header("능력")]
    [FormerlySerializedAs("enemyCombat")]
    [SerializeField] protected EnemyAbility enemyAbility;

    // 실행 중 참조와 상태
    private EnemySquad _squad;

    /// <summary>
    /// 다른 미사일이 이미 이 적을 목표로 삼았는지 나타낸다.
    /// 미사일 시스템은 중복 목표 배정을 막기 위해 이 값을 확인하고 설정한다.
    /// </summary>
    public bool IsTargeted { get; set; }

    /// <summary>Definition에서 최초 등록 시 전달받은 공격 인원 집계 여부를 반환한다.</summary>
    public bool IsIncludedInAttackerLimit { get; private set; } = true;

    /// <summary>분대의 타깃 재검색 갱신을 담당하는 구성원인지 반환한다.</summary>
    public bool IsSquadRepresentative { get; internal set; }

    /// <summary>분대의 거리 검사에서 재조회 없이 사용할 개체별 플레이어 감지 센서다.</summary>
    internal EnemyPlayerSensor PlayerSensor { get; private set; }

    // Unity 생명주기

    /// <summary>
    /// 자식 클래스가 공유하는 타깃·애니메이션·능력 참조를 초기화한다.
    /// </summary>
    protected virtual void Awake()
    {
        if (enemyTargeting == null)
            enemyTargeting = GetComponent<EnemyTargeting>();
        if (enemyAnimation == null)
            enemyAnimation = GetComponent<EnemyAnimation>();
        if (enemyAbility == null)
            enemyAbility = GetComponent<EnemyAbility>();
        PlayerSensor = GetComponentInChildren<EnemyPlayerSensor>(true);
    }

    /// <summary>활성 구성원 중에서 분대 대표를 다시 정한다.</summary>
    protected virtual void OnEnable()
    {
        _squad?.RefreshRepresentative();
    }

    /// <summary>비활성화되는 자신을 제외해 분대 갱신을 이어갈 대표를 정한다.</summary>
    protected virtual void OnDisable()
    {
        // 비활성화되는 자신을 제외하고 다음 대표를 정한다.
        _squad?.RefreshRepresentative(this);
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 몬스터 유형에 맞는 행동을 실행한다.
    /// </summary>
    public abstract void ExecuteBehavior();

    /// <summary>최초 분대 등록 시 공격 인원 집계 설정을 적용한다.</summary>
    /// <param name="squad">소속될 분대. 이미 다른 분대에 소속되어 있으면 등록하지 않는다.</param>
    /// <param name="isIncludedInAttackerLimit">이 몬스터를 타깃별 인원에 포함할지 여부.</param>
    /// <returns>등록에 성공했거나 이미 같은 분대이면 true.</returns>
    public bool JoinSquad(EnemySquad squad, bool isIncludedInAttackerLimit = true)
    {
        if (squad == null)
            return false;
        // 소속 중에는 분대와 집계 설정을 바꾸지 않아 기존 배정과 불일치하지 않게 한다.
        if (_squad != null)
            return _squad == squad;

        IsIncludedInAttackerLimit = isIncludedInAttackerLimit;
        if (!squad.AddMember(this))
            return false;

        _squad = squad;
        return true;
    }

    /// <summary>분대 갱신을 요청하며 실제 검색은 대표 구성원만 실행한다.</summary>
    public void RefreshTarget()
    {
        _squad?.RefreshTarget(this);
    }

    /// <summary>감지한 플레이어를 소속 분대에 전달한다.</summary>
    public void NotifyPlayerDetected(ITargetable player)
    {
        if (!isActiveAndEnabled)
            return;

        _squad?.TryPrioritizePlayer(this, player);
    }

    /// <summary>
    /// 현재 분대의 구성원과 배정 인원을 정리하고 소속 참조를 비운다.
    /// </summary>
    public void LeaveSquad()
    {
        _squad?.RemoveMember(this);
        _squad = null;
    }

    /// <summary>체력으로 사망했을 때 네트워크 제거 전에 고유 반응을 실행한다.</summary>
    public virtual void OnDeath()
    {
    }

    /// <summary>
    /// 타깃을 지정하고 자식 클래스의 후속 처리를 호출한다.
    /// </summary>
    /// <param name="target">배정할 타깃. null이면 기존 타깃을 해제한다.</param>
    public void AssignTarget(Transform target)
    {
        enemyTargeting.SetTarget(target);
        OnTargetChanged(enemyTargeting.Target);
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// 능력 발동에 성공하면 해당 능력이 요청한 공격 트리거만 전달한다.
    /// 같은 행동 실행에서 조건을 통과한 경우 중복 검사를 생략한다.
    /// </summary>
    protected bool TryUseAbility(bool conditionAlreadyChecked = false)
    {
        if (enemyAbility == null || !enemyAbility.TryUse(conditionAlreadyChecked))
            return false;

        if (enemyAbility.UsesAttackTrigger)
            enemyAnimation.PlayAbilityAnimation(enemyAbility.UsesSingleShotAnimation);
        return true;
    }

    /// <summary>
    /// 타깃 지정 후 몬스터 유형에 필요한 후속 처리를 수행한다.
    /// </summary>
    /// <param name="target">배정된 타깃. 해제된 경우 null.</param>
    protected abstract void OnTargetChanged(Transform target);
}
