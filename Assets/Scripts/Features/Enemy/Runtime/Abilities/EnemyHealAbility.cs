// 이동 컨트롤러가 회복 조건을 검사할 때 기존 대상을 먼저 확인합니다.
// 다음 검색 시각이 되면 부상자가 있는 경우에만 주변을 검색해 회복 구슬의 대상을 정합니다.
using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 자신을 제외한 회복 가능한 아군을 찾아 회복 구슬 생성을 요청합니다.
/// </summary>
public class EnemyHealAbility : EnemyAbility
{
    // Inspector 설정과 제작 참조

    [Header("참조")]
    [SerializeField] private HealingOrbProjectile projectilePrefab;
    [SerializeField] private EnemyProjectileGenerator projectileSpawner;

    [Header("회복 설정")]
    [SerializeField, Min(1)] private int healAmount = 10;

    [Header("아군 검색")]
    [SerializeField] private LayerMask allyHitboxLayers;
    [SerializeField, Min(0f)] private float targetSearchInterval = 0.2f;

    // 실행 중 참조와 상태
    // 후보 검사 중에도 현재 최선의 대상 목록이 덮어써지지 않도록 두 배열을 교대로 사용합니다.
    private readonly List<Collider2D> _candidateColliders = new(8);
    private Collider2D[] _candidateBuffer = new Collider2D[8];
    private Collider2D[] _targetBuffer = new Collider2D[8];
    private double _nextSearchTime;
    private readonly HashSet<EnemyHealth> _checkedTargets = new();
    private EnemyHealth _selfHealth;
    private EnemyHealth _healTarget;
    private readonly List<Collider2D> _overlapResults = new(32);

    public override Transform FacingTarget =>
        _healTarget != null ? _healTarget.transform : null;

    // Unity 생명주기

    /// <summary>자신을 치료 후보에서 제외할 체력 참조와 회복 구슬 생성기를 연결한다.</summary>
    protected override void Awake()
    {
        base.Awake();

        _selfHealth = GetComponent<EnemyHealth>();

        if (projectileSpawner == null)
            projectileSpawner = GetComponent<EnemyProjectileGenerator>();
    }

    /// <summary>치료 대상과 검색 기록을 비워 다음 활성화 때 다시 선택한다.</summary>
    private void OnDisable()
    {
        ClearHealTarget();

        _nextSearchTime = 0;
        _overlapResults.Clear();
        _checkedTargets.Clear();
        _candidateColliders.Clear();
        System.Array.Clear(_candidateBuffer, 0, _candidateBuffer.Length);
        System.Array.Clear(_targetBuffer, 0, _targetBuffer.Length);
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 유효한 치료 대상은 유지하고 대상을 잃으면 즉시 한 번, 이후에는 설정한 간격으로 검색합니다.
    /// </summary>
    /// <returns>현재 회복할 수 있는 대상이 사거리 안에 있으면 true를 반환합니다.</returns>
    public override bool CheckCondition()
    {
        if (projectilePrefab == null ||
            projectileSpawner == null ||
            healAmount <= 0 ||
            _bodyCollider == null ||
            _selfHealth == null ||
            allyHitboxLayers.value == 0)
        {
            ClearHealTarget();
            return false;
        }

        if (_healTarget != null &&
            _healTarget != _selfHealth &&
            _healTarget.CanBeHealed &&
            IsInRange(_targetBuffer, activationRange))
        {
            return true;
        }

        // 기존 대상을 잃었을 때는 검색 간격을 기다리지 않고 한 번 재선택한다.
        if (!ReferenceEquals(_healTarget, null))
        {
            ClearHealTarget();
            _nextSearchTime = 0;
        }

        double now = FieldSimulationTime.Seconds(this);

        if (now < _nextSearchTime)
            return false;

        _nextSearchTime = now + targetSearchInterval;

        // 빈 검색도 한 번의 검색으로 처리해야 다음 피격 직후 회복 시점이 앞당겨지지 않습니다.
        // 재생 모드 밖에서는 등록 수명 주기가 보장되지 않으므로 기존 물리 검색을 사용합니다.
        if (Application.isPlaying && !EnemyHealth.HasHealableEnemies)
            return false;

        return TryFindHealTarget(out _healTarget);
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// 선택한 아군이 여전히 회복 가능하면 회복 구슬 생성을 요청한다.
    /// </summary>
    protected override bool Activate()
    {
        if (_healTarget == null ||
            _healTarget == _selfHealth ||
            !_healTarget.CanBeHealed)
        {
            return false;
        }

        return projectileSpawner.TrySpawn(
            projectilePrefab,
            transform.position,
            _healTarget,
            healAmount);
    }

    // 내부 처리

    /// <summary>
    /// 피격 레이어의 조회 순서대로 회복 가능한 아군을 검사하고 사거리 안에서 가장 가까운 대상을 선택합니다.
    /// 같은 거리에서는 먼저 발견한 대상을 유지하고, 선택한 콜라이더 목록을 다음 검사에도 사용합니다.
    /// </summary>
    /// <param name="target">선택한 회복 대상이며, 적합한 대상이 없으면 null입니다.</param>
    /// <returns>회복 대상을 찾으면 true를 반환합니다.</returns>
    private bool TryFindHealTarget(out EnemyHealth target)
    {
        target = null;

        _overlapResults.Clear();
        _checkedTargets.Clear();

        ContactFilter2D filter = new ContactFilter2D
        {
            useLayerMask = true,
            layerMask = allyHitboxLayers,
            useDepth = false,
            useTriggers = true
        };

        Bounds bounds = _bodyCollider.bounds;

        // 원형 조회는 후보만 모으고, 실제 발동 범위는 아래 콜라이더 간격으로 다시 확인한다.
        float searchRadius = bounds.extents.magnitude + activationRange;

        Physics2D.OverlapCircle(
            bounds.center,
            searchRadius,
            filter,
            _overlapResults);

        Vector2 selfPosition = transform.position;
        float closestDistance = float.PositiveInfinity;
        bool playing = Application.isPlaying;
        int remaining = playing ? EnemyHealth.HealableEnemyCount : int.MaxValue;

        foreach (Collider2D hit in _overlapResults)
        {
            if (hit == null)
                continue;

            EnemyHealth health = playing
                ? EnemyHealth.ResolveHitOwner(hit)
                : hit.GetComponentInParent<EnemyHealth>();

            if (health == null ||
                !health.CanBeHealed ||
                !_checkedTargets.Add(health))
            {
                continue;
            }

            // 자신도 부상자 수에 포함되지만 회복 대상으로는 선택하지 않습니다.
            if (health != _selfHealth)
            {
                float distance = ((Vector2)health.transform.position - selfPosition).sqrMagnitude;
                if (distance < closestDistance && IsCandidateInRange(health))
                {
                    closestDistance = distance;
                    target = health;
                    (_targetBuffer, _candidateBuffer) = (_candidateBuffer, _targetBuffer);
                }
            }

            // 한 적의 여러 피격체를 한 번만 세고 마지막 후보까지 검사한 뒤에 종료합니다.
            // 범위 밖에 부상자가 남아 있으면 기존처럼 물리 검색 결과를 끝까지 확인합니다.
            if (--remaining == 0)
                break;
        }

        return target != null;
    }

    /// <summary>활성 자식의 현재 콜라이더를 수집하고 기존 표면 간 거리 판정을 적용합니다.</summary>
    /// <param name="health">현재 최선의 대상보다 가까운 부상자입니다.</param>
    /// <returns>후보가 사거리 안에 있으면 true를 반환하고 해당 배열을 선택할 수 있게 합니다.</returns>
    private bool IsCandidateInRange(EnemyHealth health)
    {
        health.GetComponentsInChildren(false, _candidateColliders);
        int count = _candidateColliders.Count;
        if (_candidateBuffer.Length < count)
            _candidateBuffer = new Collider2D[count];

        _candidateColliders.CopyTo(_candidateBuffer);
        // 이전 후보의 콜라이더가 더 많았으면 남은 참조를 지워 다른 적의 몸체로 통과하지 않게 합니다.
        System.Array.Clear(_candidateBuffer, count, _candidateBuffer.Length - count);
        return IsInRange(_candidateBuffer, activationRange);
    }

    /// <summary>기존 대상을 해제하고 다음 검색에서 선택한 배열만 거리 검사에 사용합니다.</summary>
    private void ClearHealTarget() => _healTarget = null;
}
