// 적의 이동과 공격에서 능력 조건을 확인할 때 직전에 성공한 위치부터 현재 콜라이더의 거리를 검사합니다.
// 사거리 판정 결과는 매번 새로 계산하여 이동 여부와 능력 발동 판단에 전달합니다.
using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Serialization;
/// <summary>
/// 적의 능력 실행 조건과 쿨타임을 관리합니다.
/// 범위 효과의 후보를 검사할 때는 공격자의 매치 정보를 확인해 공통 대상 판정 규칙에 전달합니다.
/// </summary>
public abstract partial class EnemyAbility : MonoBehaviour
{
    // Inspector 설정과 제작 참조

    [Header("능력 설정")]
    [FormerlySerializedAs("attackCooldown")]
    [SerializeField, Min(0f)] private float cooldown = 1f;

    [Header("사거리 판정")]
    [SerializeField] protected Collider2D _bodyCollider;
    [FormerlySerializedAs("attackRange")]
    [SerializeField] protected float activationRange = 0.4f;

    // 실행 중 참조와 상태
    private EnemyNetworkController _networkController;
    private double _nextUseTime;
    // 처음에는 0번부터 검사하고 성공할 때만 갱신합니다. 다른 타깃의 콜라이더 참조는 보관하지 않습니다.
    private int _lastInRangeIndex;

    internal void ResetCooldown() => _nextUseTime = 0d;
    /// <summary>같은 어셈블리의 컨트롤러가 다음 공격을 고를 때 능력 실행과 같은 필드 시각으로 대기 여부를 확인합니다.</summary>
    protected internal bool IsOnCooldown => FieldSimulationTime.Seconds(this) < _nextUseTime;
    internal virtual bool UsesAttackTrigger => true;

    /// <summary>능력 모션이나 지연 실행으로 행동이 잠겨 있는지 반환한다.</summary>
    public virtual bool IsExecuting => false;
    protected virtual float AttackCooldown => cooldown;

    /// <summary>능력이 실행 중 이동·제동을 직접 처리하는지 반환한다.</summary>
    public virtual bool ControlsMovement => false;

    internal virtual bool UsesSingleShotAnimation => false;

    /// <summary>
    /// 능력 사용 시 바라볼 대상. 없으면 컨트롤러에 배정된 타깃을 사용한다.
    /// </summary>
    public virtual Transform FacingTarget => null;

    /// <summary>
    /// 네트워크 실행 중에는 서버만 능력을 사용하도록 확인한다.
    /// </summary>
    protected bool HasAbilityAuthority
    {
        get
        {
            // 독립 테스트에서 컴포넌트가 나중에 추가되는 경우도 지원한다.
            if (_networkController == null)
                TryGetComponent(out _networkController);

            if (_networkController == null)
                return true;

            var manager = _networkController.NetworkManager;

            return manager == null ||
                   !manager.IsListening ||
                   (_networkController.IsSpawned && _networkController.IsServer);
        }
    }

    /// <summary>컴포넌트 활성 상태·실행 권한·필드 시계가 능력 실행을 허용하는지 반환한다.</summary>
    protected bool CanAdvanceAbility => isActiveAndEnabled && HasAbilityAuthority && FieldSimulationTime.CanAdvance(this);

    /// <summary>범위 탐색에서 수집한 콜라이더가 같은 필드의 공격 가능한 플레이어에게 속하는지 확인합니다.</summary>
    /// <param name="hit">탐색에서 찾은 콜라이더입니다.</param>
    /// <param name="player">콜라이더의 상위 대상입니다. 반환값이 true일 때만 플레이어로 사용합니다.</param>
    /// <returns>공격할 수 있는 플레이어가 필드 참여 조건을 충족하면 true를 반환합니다.</returns>
    internal bool TryGetFieldPlayer(Collider2D hit, out TargetableComponent player)
    {
        player = hit != null ? hit.GetComponentInParent<TargetableComponent>() : null;
        return player != null && player.TargetType == TargetType.Player && player.CanBeTargeted &&
               IsEligibleFieldTarget(player);
    }

    /// <summary>호출한 능력의 탐색 필터로 후보를 찾고, 발 피벗이 반경 안에 있는 가장 가까운 플레이어를 고른다.</summary>
    protected bool TryFindNearestFieldPlayer(float radius, ContactFilter2D filter, List<Collider2D> hits,
        out TargetableComponent nearest)
    {
        Vector2 origin = transform.position;
        float closestSquared = radius * radius;
        nearest = null;
        hits.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(origin, radius, filter, hits);
        foreach (var hit in hits)
        {
            if (!TryGetFieldPlayer(hit, out var player)) continue;
            float distanceSquared = ((Vector2)player.transform.position - origin).sqrMagnitude;
            if (distanceSquared > closestSquared) continue;
            closestSquared = distanceSquared;
            nearest = player;
        }
        return nearest != null;
    }

    /// <summary>네트워크 또는 필드 시계에서 공격자의 매치 ID를 읽어 범위 효과의 대상 조건을 검사합니다.</summary>
    /// <param name="target">능력이 탐색한 플레이어 또는 시설입니다.</param>
    /// <returns>연결된 필드 시계를 읽을 수 없거나 대상이 필드 조건을 충족하지 않으면 false를 반환합니다.</returns>
    protected bool IsEligibleFieldTarget(ITargetable target)
    {
        string matchId = _networkController != null && _networkController.IsSpawned
            ? _networkController.SimulationMatchId : null;
        // 네트워크 생성 전에도 필드 시계가 연결된 개체는 해당 매치로 제한합니다.
        if (string.IsNullOrEmpty(matchId) && TryGetComponent<FieldSimulationActor>(out var actor) &&
            actor.TimeSource != null)
        {
            if (!actor.TimeSource.IsAvailable) return false;
            matchId = actor.TimeSource.Snapshot.MatchId.Value;
        }
        return EnemyAreaTargetRules.IsEligibleFieldTarget(target, gameObject.scene, matchId);
    }

    // Unity 생명주기

    /// <summary>능력 실행 권한과 몸통 콜라이더 참조를 초기화한다.</summary>
    protected virtual void Awake()
    {
        _networkController = GetComponent<EnemyNetworkController>();

        // 명시적으로 연결한 콜라이더는 Trigger 여부와 관계없이 사용한다.
        if (_bodyCollider != null)
            return;

        _bodyCollider = FindBodyCollider();
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 능력별 발동 조건을 확인한다. 쿨타임은 포함하지 않는다.
    /// </summary>
    public abstract bool CheckCondition();

    /// <summary>
    /// 컨트롤러가 계산한 전투 타깃의 거리 결과를 받아 조건을 검사한다.
    /// 별도 대상을 사용하는 능력은 기존 검사를 수행한다.
    /// </summary>
    public virtual bool CheckCondition(bool isInTargetRange)
    {
        return CheckCondition();
    }

    /// <summary>발동 조건과 공통 쿨타임을 검사한 뒤 능력 사용을 시도한다.</summary>
    public bool TryUse()
    {
        return TryUse(false);
    }

    /// <summary>
    /// 같은 행동 실행에서 조건을 통과했다면 중복 검사를 생략한다.
    /// 권한·실행 상태·쿨타임은 계속 확인한다.
    /// </summary>
    internal bool TryUse(bool conditionAlreadyChecked)
    {
        if (!CanAdvanceAbility ||
            IsExecuting ||
            IsOnCooldown)
        {
            return false;
        }

        if (!conditionAlreadyChecked)
        {
            if (!CheckCondition())
                return false;
        }

        if (!Activate())
            return false;

        _nextUseTime = FieldSimulationTime.Seconds(this) + AttackCooldown;
        return true;
    }

    /// <summary>
    /// 현재 능력의 범위 안에 대상 콜라이더가 있는지 확인한다.
    /// </summary>
    public virtual bool IsInRange(Collider2D[] targetColliders)
    {
        return IsInRange(targetColliders, activationRange);
    }

    // 파생 클래스 공통 처리

    /// <summary>
    /// Inspector 참조가 없으면 Trigger 여부와 관계없이 HitBox 자식의 콜라이더를 찾고,
    /// 구형 프리팹을 위해 루트의 비-Trigger 콜라이더도 확인한다.
    /// </summary>
    protected Collider2D FindBodyCollider()
    {
        Transform hitBox = transform.Find("HitBox");
        if (hitBox != null &&
            hitBox.TryGetComponent(out Collider2D hitBoxCollider))
        {
            return hitBoxCollider;
        }

        // 구형 프리팹은 루트에 몸통 콜라이더를 가지고 있다.
        foreach (Collider2D collider in GetComponents<Collider2D>())
        {
            if (collider.isTrigger)
                continue;

            return collider;
        }

        return null;
    }

    /// <summary>
    /// 실제 능력을 실행하고 성공 여부를 반환한다. 성공 시에만 공통 쿨타임을 소비한다.
    /// </summary>
    protected abstract bool Activate();

    /// <summary>
    /// 직전 성공 위치를 먼저 검사하고, 실패하면 나머지 후보의 현재 표면 거리를 확인합니다.
    /// </summary>
    /// <param name="targetColliders">현재 대상의 콜라이더 목록입니다. 검사 중 목록 순서는 변경하지 않습니다.</param>
    /// <param name="range">몸체와 대상 표면 사이에 허용되는 최대 월드 거리입니다.</param>
    /// <returns>활성 비트리거 콜라이더 중 하나라도 사거리 안에 있으면 true를 반환합니다.</returns>
    protected bool IsInRange(
        Collider2D[] targetColliders,
        float range)
    {
        if (_bodyCollider == null ||
            targetColliders == null ||
            targetColliders.Length == 0 ||
            range < 0f)
        {
            return false;
        }

        Bounds bodyBounds = _bodyCollider.bounds;
        Vector3 bodyExtents = bodyBounds.extents;

        // 비활성 상태이거나 유효한 영역이 없는 본인 콜라이더는 제외한다.
        if (bodyExtents.sqrMagnitude == 0f)
            return false;

        Vector3 bodyCenter = bodyBounds.center;
        float rangeSquared = range * range;

        // 타깃이 바뀌거나 회복 후보 배열이 재사용돼도 현재 배열 안의 항목만 검사합니다.
        // 우선 위치가 2라면 2, 0, 1, 3 순서로 방문해 누락이나 중복을 방지합니다.
        int first = _lastInRangeIndex < targetColliders.Length ? _lastInRangeIndex : 0;
        for (int i = 0; i < targetColliders.Length; i++)
        {
            int index = i == 0 ? first : i <= first ? i - 1 : i;
            Collider2D targetCollider = targetColliders[index];
            // 직전 성공 후보도 트리거 전환이나 비활성화가 가능하므로 같은 조건으로 다시 검사합니다.
            if (targetCollider == null ||
                targetCollider.isTrigger ||
                !targetCollider.enabled)
            {
                continue;
            }

            Bounds targetBounds = targetCollider.bounds;
            Vector3 targetExtents = targetBounds.extents;

            if (targetExtents.sqrMagnitude == 0f)
                continue;

            Vector3 targetCenter = targetBounds.center;

            // 두 Bounds 사이의 X·Y 간격을 구한다.
            // 해당 축에서 겹치면 간격은 0이다.
            float gapX = Mathf.Max(
                0f,
                Mathf.Abs(bodyCenter.x - targetCenter.x) -
                bodyExtents.x -
                targetExtents.x);

            float gapY = Mathf.Max(
                0f,
                Mathf.Abs(bodyCenter.y - targetCenter.y) -
                bodyExtents.y -
                targetExtents.y);

            // Bounds부터 사거리 밖이면 실제 콜라이더도 사거리 밖이다.
            if (gapX * gapX + gapY * gapY > rangeSquared)
                continue;

            ColliderDistance2D distance =
                _bodyCollider.Distance(targetCollider);

            if (distance.isValid && distance.distance <= range)
            {
                _lastInRangeIndex = index;
                return true;
            }
        }

        return false;
    }

    /// <summary>발동에 사용한 몸통 표면 거리를 타격 순간의 후보에도 적용한다.</summary>
    protected void CollectBodyHits(float range, ContactFilter2D filter, List<Collider2D> hits)
    {
        hits.Clear();
        if (_bodyCollider == null || !_bodyCollider.isActiveAndEnabled) return;

        Bounds bounds = _bodyCollider.bounds;
        Vector2 size = (Vector2)bounds.size + Vector2.one * (2f * range);
        gameObject.scene.GetPhysicsScene2D().OverlapBox(bounds.center, size, 0f, filter, hits);
        for (int i = hits.Count - 1; i >= 0; i--)
        {
            ColliderDistance2D gap = _bodyCollider.Distance(hits[i]);
            if (!gap.isValid || gap.distance > range)
                hits.RemoveAt(i);
        }
    }

    // 에디터 표시

    /// <summary>몸통 크기와 발동 거리를 합친 참고 범위를 표시한다.</summary>
    private void OnDrawGizmosSelected()
    {
        Collider2D bodyCollider =
            _bodyCollider != null ? _bodyCollider : FindBodyCollider();

        if (bodyCollider == null)
            return;

        Bounds bounds = bodyCollider.bounds;
        float bodyRadius = Mathf.Max(bounds.extents.x, bounds.extents.y);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(bounds.center, bodyRadius + activationRange);
    }
}
