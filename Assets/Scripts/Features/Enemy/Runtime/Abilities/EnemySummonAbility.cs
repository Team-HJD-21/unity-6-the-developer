// 서버의 소환 모션과 방출 이벤트를 연결합니다.
// 1. 보스가 포효할 때 지정한 간격으로 트렌트가 땅을 파기 시작하는 위치를 확정합니다.
// 2. 방출 시 예약을 한 번만 소비해 EnemySummonGenerator에 전달합니다. 취소하면 예약을 버립니다.
using UnityEngine;

/// <summary>소환 요청을 방출 시점까지 관리하고 사망 소환은 예약 없이 생성기에 전달합니다.</summary>
public class EnemySummonAbility : EnemyAbility
{
    // Inspector 설정과 제작 참조

    [Header("참조")]
    [SerializeField] private EnemyTargeting enemyTargeting;
    [SerializeField] private EnemyHealth enemyHealth;
    [SerializeField] private EnemySummonGenerator summonSpawner;
    [SerializeField] private EnemyDefinition summonDefinition;

    [Header("소환 설정")]
    [SerializeField, Min(1)] private int summonCount = 1;
    [SerializeField, Min(0)] private int deathSummonCount = 5;

    // 실행 중 참조와 상태
    private bool _isSummoning;
    private bool _summonPending;
    // 각성은 서버 시계만 사용합니다. 이전 포효의 늦은 클립 이벤트가 새 예약을 소비하지 못하게 합니다.
    private bool _usesServerTiming;

    // 미리 소환 위치를 표시하는 능력만 사용합니다. 방출과 취소 중 먼저 도착하는 이벤트가 한 번 소비합니다.
    private Vector3[] _plannedPositions;
    // 플레이어가 이동하거나 사라져도 처음 땅을 판 지점과 같은 기준으로 통행 가능 여부를 다시 검사합니다.
    private Vector3? _plannedFlankOrigin;
    // 3페이즈 포효에서 플레이어 양옆으로 벌릴 월드 거리입니다. 방출하거나 취소하면 0으로 되돌립니다.
    private float _flankSpacing;

    /// <summary>방출 전에 컨트롤러가 비활성화되면 고정 위치와 측면 배치 예약을 모두 취소할 수 있도록 알립니다.</summary>
    internal bool HasPlannedSummons => _plannedPositions != null || _flankSpacing > 0f;

    public override bool IsExecuting => _isSummoning;

    // Unity 생명주기

    /// <summary>소환에 필요한 타깃·체력·생성기 참조를 연결한다.</summary>
    protected override void Awake()
    {
        base.Awake();

        if (enemyTargeting == null)
            enemyTargeting = GetComponent<EnemyTargeting>();
        if (enemyHealth == null)
            enemyHealth = GetComponent<EnemyHealth>();
        if (summonSpawner == null)
            summonSpawner = GetComponent<EnemySummonGenerator>();
    }

    /// <summary>소환 모션의 실행 상태와 미처리 방출 요청을 해제한다.</summary>
    private void OnDisable() => FinishSummoning();

    // 외부 호출과 상태 변경

    /// <summary>다음 소환 모션의 수량을 지정한다. 진행 중인 소환의 수량은 바꾸지 않는다.</summary>
    public void SetSummonCount(int count)
    {
        if (!_isSummoning)
            summonCount = Mathf.Max(1, count);
    }

    /// <summary>
    /// 생성기와 소환 정의가 준비되어 있는지 확인한다. 변태와 거리 판단은 컨트롤러가 담당한다.
    /// </summary>
    public override bool CheckCondition()
    {
        return summonSpawner != null &&
               summonDefinition != null &&
               summonDefinition.Prefab != null &&
               summonCount > 0;
    }

    /// <summary>첫 각성 또는 반복 포효에서 트렌트가 땅을 짚기 직전에 좌표를 한 번만 확정합니다.</summary>
    /// <param name="frontSpacing">정면 소환의 좌우 간격입니다. 단위는 월드 유닛이며 생략하면 생성기 설정을 따릅니다.</param>
    /// <returns>예고할 월드 좌표입니다. 자리가 없으면 빈 배열, 예약할 수 없으면 null입니다.</returns>
    internal Vector3[] PlanSummons(float? frontSpacing)
    {
        if (!_summonPending || summonSpawner == null) return null;
        if (_plannedPositions != null) return _plannedPositions;

        var target = enemyTargeting != null ? enemyTargeting.Target : null;
        _plannedFlankOrigin = FlankOrigin(target);
        _plannedPositions = summonSpawner.PlanSpawnPositions(summonDefinition, summonCount, target,
            _plannedFlankOrigin.HasValue ? _flankSpacing : frontSpacing, _plannedFlankOrigin);
        return _plannedPositions;
    }

    /// <summary>플레이어를 겨냥하는 3페이즈 포효만 양옆을 포위합니다. 시설을 겨냥하면 정면에 배치합니다.</summary>
    /// <param name="target">예약할 때의 대상입니다. 별도 예고가 없으면 방출할 때의 대상입니다.</param>
    /// <returns>측면 배치의 기준 월드 좌표입니다. 정면 배치에는 null을 반환합니다.</returns>
    private Vector3? FlankOrigin(Transform target) =>
        _flankSpacing > 0f && target != null && enemyTargeting.TargetComponent?.TargetType == TargetType.Player
            ? target.position : null;

    /// <summary>3페이즈 포효를 시작할 때 측면 배치 간격을 지정합니다. 위치는 등장 예고를 시작할 때 확정합니다.</summary>
    /// <param name="spacing">플레이어와 각 측면 사이의 월드 거리입니다. 0이면 기존 정면 배치를 사용합니다.</param>
    internal void PrepareFlankingSummons(float spacing)
    {
        if (_summonPending) _flankSpacing = Mathf.Max(0f, spacing);
    }

    /// <summary>보스가 각성을 시작할 때 방출과 종료를 서버의 각성 시각으로만 처리하도록 전환합니다.</summary>
    internal void UseServerTiming() => _usesServerTiming = true;

    /// <summary>일반 포효 클립의 방출 이벤트만 전달합니다.</summary>
    public void OnSummonAnimationEvent()
    {
        if (!_usesServerTiming) ReleaseSummons();
    }

    /// <summary>일반 포효 클립이 끝나면 소환을 종료합니다. 각성 종료는 서버가 직접 처리합니다.</summary>
    public void OnSummonAnimationFinished()
    {
        if (!_usesServerTiming) FinishSummoning();
    }

    /// <summary>방출 이벤트에서 예약 좌표를 한 번만 소비합니다. 등장 시트를 사용할 수 없을 때만 현재 대상을 기준으로 배치합니다.</summary>
    internal void ReleaseSummons()
    {
        // 실행을 예약하지 않은 클라이언트와 중복 이벤트는 무시합니다.
        if (!isActiveAndEnabled ||
            !_isSummoning || !_summonPending)
        {
            return;
        }

        _summonPending = false;
        var positions = _plannedPositions;
        var target = enemyTargeting != null ? enemyTargeting.Target : null;
        var origin = positions == null ? FlankOrigin(target) : _plannedFlankOrigin;
        float spacing = _flankSpacing;
        ClearSummonPlan();

        if (summonSpawner != null && summonDefinition != null)
            summonSpawner.SpawnAtPositions(summonDefinition, summonCount, target, positions, spacing, origin);
    }

    /// <summary>방출 또는 취소 후에 이전 포효의 배치 기준과 좌표가 다음 소환으로 넘어가지 않게 합니다.</summary>
    private void ClearSummonPlan()
    {
        _plannedPositions = null;
        _plannedFlankOrigin = null;
        _flankSpacing = 0f;
    }

    /// <summary>모션이 끝나거나 탈진 등으로 취소되면 미방출 위치를 버리고 다음 능력 사용을 허용합니다.</summary>
    internal void FinishSummoning()
    {
        _usesServerTiming = false;
        _isSummoning = false;
        _summonPending = false;
        ClearSummonPlan();
    }

    /// <summary>파괴 시 쿨타임과 모션 대기 없이 추가 몬스터를 생성한다.</summary>
    public void SummonOnDeath()
    {
        FinishSummoning();

        if (summonSpawner == null ||
            summonDefinition == null ||
            summonDefinition.Prefab == null ||
            deathSummonCount <= 0)
        {
            return;
        }

        summonSpawner.Spawn(
            summonDefinition,
            deathSummonCount,
            enemyTargeting != null ? enemyTargeting.Target : null);
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// 소환 실행을 잠그고 애니메이션 방출 이벤트에서 사용할 생성 요청을 예약한다.
    /// </summary>
    protected override bool Activate()
    {
        _isSummoning = true;
        _summonPending = true;
        return true;
    }
}
