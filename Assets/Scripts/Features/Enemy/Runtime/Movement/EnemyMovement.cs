// 적 컨트롤러가 추적을 요청하면 NavMeshAgent로 이동하고, 돌진과 넉백 중에는 같은 물리 본체의 위치와 충돌 범위를 사용합니다.
using System.Collections.Generic;
using NavMeshPlus.Components;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

/// <summary>
/// 적의 추적 이동을 제어하고 NavMeshAgent와 물리 본체 사이의 이동 제어권을 전환합니다.
/// </summary>
public partial class EnemyMovement : MonoBehaviour
{
    // Inspector 설정과 제작 참조
    [SerializeField] private int navMeshAgentTypeId;

    [Header("이동 설정")]
    [FormerlySerializedAs("rigidbody2D")]
    [SerializeField] private Rigidbody2D enemyBody;
    [SerializeField, Tooltip("일반 몬스터의 에이전트가 계산한 이동 좌표를 키네마틱 물리 본체에 직접 반영합니다. 보스 및 중간보스는 끕니다.")]
    private bool syncAgentToRigidbody;
    [SerializeField, Min(0f)] private float moveSpeed = 1.5f;
    [SerializeField, Min(0f)] private float moveAcceleration = 10f;
    [SerializeField, Min(0f), Tooltip("기본 슬라임 스케일에서의 최대 넉백 거리")]
    private float knockbackDistance;

    // 실행 중 참조와 상태
    private const float KnockbackDuration = 0.12f;
    private const float KnockbackRecoveryDuration = 0.08f;
    private const float KnockbackRetriggerInterval = 0.32f;
    private const float KnockbackClearance = 0.002f;
    private const float SlimeKnockbackReferenceScale = 5f;
    private const float ControlUnitProjectionDistance = 10f;
    private NavMeshAgent _agent;
    private bool _isAgentInitialized;
    private int _configuredAgentTypeId;
    private bool _physicsOwnsMovement;
    private Collider2D _knockbackFoot;
    private Collider2D _knockbackBody;
    private ContactFilter2D _knockbackFootFilter;
    private ContactFilter2D _knockbackBodyFilter;
    private List<RaycastHit2D> _knockbackHits;
    private Vector2 _knockbackDirection;
    private float _scaledKnockbackDistance;
    private float _knockbackTimeRemaining;
    private double _chaseResumeTime;
    private double _nextKnockbackTime;
    private static readonly Unity.Profiling.ProfilerMarker BrakeMarker = new("EnemyMovement.Brake");

    /// <summary>감속 효과를 적용하기 전의 설정 이동속도다.</summary>
    public float BaseMoveSpeed => Mathf.Max(0f, moveSpeed);

    /// <summary>현재 감속을 반영한 최대 이동속도다.</summary>
    public float MoveSpeed => (MoveSpeedOverride ?? BaseMoveSpeed) * SlowSpeedMultiplier;

    internal float? MoveSpeedOverride { get; set; }

    internal bool UsesNavMeshAgent => GetOrEnsureNavMeshAgent() != null;

    private NavMeshAgent GetOrEnsureNavMeshAgent()
    {
        if (!_isAgentInitialized)
        {
            _isAgentInitialized = true;
            if (TryGetComponent(out _agent))
                _configuredAgentTypeId = _agent.agentTypeID;
        }

        return _agent;
    }

    private bool AgentReady =>
        _agent != null && _agent.isActiveAndEnabled && _agent.isOnNavMesh;

    private bool IsPositionFrozen =>
        (enemyBody.constraints & RigidbodyConstraints2D.FreezePosition) != 0;

    /// <summary>추적에 사용할 경로가 있거나 Agent가 경로를 계산 중인지 반환한다.</summary>
    public bool HasPath => AgentReady && (_agent.pathPending ||
        (_agent.hasPath && _agent.pathStatus == NavMeshPathStatus.PathComplete));

    // Unity 생명주기

    /// <summary>프리팹에 지정되지 않은 물리 본체를 연결하고 에이전트를 사용하는 적의 이동 설정을 초기화합니다.</summary>
    private void Awake()
    {
        if (enemyBody == null)
            enemyBody = GetComponent<Rigidbody2D>();
        _slowHealth = GetComponent<EnemyHealth>();
        _slowNetwork = GetComponent<EnemyNetworkController>();

        if (!UsesNavMeshAgent)
            return;

        _agent.enabled = false;
        if (enemyBody != null)
            enemyBody.bodyType = RigidbodyType2D.Kinematic;
        _agent.updatePosition = !syncAgentToRigidbody;
        _agent.updateRotation = false;
        _agent.updateUpAxis = false;
        _agent.acceleration = moveAcceleration;
        // 공격 정지는 실제 대상 콜라이더까지의 거리로 결정한다.
        _agent.stoppingDistance = 0f;
    }

    /// <summary>
    /// 네트워크 컨트롤러가 에이전트 이동 후 매 프레임 호출합니다.
    /// 일반 몬스터의 본체와 연결된 콜라이더를 함께 이동합니다. 물리 이동 중이거나 소환 등으로 위치가 고정되면 건너뜁니다.
    /// </summary>
    internal void SyncAgentPosition()
    {
        if (!syncAgentToRigidbody || _physicsOwnsMovement || !AgentReady || enemyBody == null ||
            !enemyBody.simulated || enemyBody.bodyType != RigidbodyType2D.Kinematic || IsPositionFrozen)
            return;

        Vector2 position = _agent.nextPosition;
        if (enemyBody.position.Equals(position))
            return;

        // position만 쓰면 다음 물리 스텝까지 Transform이 뒤처집니다. Slide의 즉시 이동으로 두 좌표를 함께 갱신합니다.
        // 이미 경로 탐색과 넉백 검사로 정한 위치이므로 추가 이동이나 충돌 보정이 생기지 않게 합니다.
        var movement = new Rigidbody2D.SlideMovement
        {
            useSimulationMove = false,
            maxIterations = 1,
            gravity = Vector2.zero,
            surfaceUp = Vector2.up,
            surfaceAnchor = Vector2.zero
        };
        movement.SetLayerMask(0);
        movement.SetStartPosition(position);
        // 속도와 중력이 모두 0이므로 양수인 시간 인수는 이동량에 영향을 주지 않습니다.
        enemyBody.Slide(Vector2.zero, 1f, movement);
    }

    internal void EnableAgentMovement()
    {
        if (!isActiveAndEnabled || !UsesNavMeshAgent || _physicsOwnsMovement || _agent.enabled)
            return;

        _agent.agentTypeID = GetNavMeshAgentTypeId(gameObject.scene);
        _agent.enabled = true;
        if (AgentReady)
            _agent.isStopped = true;
    }

    /// <summary>순간이동에 성공하면 기존 경로와 넉백을 지우고 물리 위치를 맞춘다.</summary>
    internal bool TryWarp(Vector3 destination)
    {
        if (!AgentReady || _physicsOwnsMovement || IsPositionFrozen || !_agent.Warp(destination))
            return false;

        _agent.ResetPath();
        _agent.isStopped = true;
        enemyBody.position = transform.position;
        _knockbackTimeRemaining = 0f;
        _chaseResumeTime = 0d;
        return true;
    }

    internal void DisableAgentMovement()
    {
        _knockbackTimeRemaining = 0f;
        _chaseResumeTime = 0d;
        _nextKnockbackTime = 0d;
        if (_agent != null)
            _agent.enabled = false;
    }

    /// <summary>현재 이동을 제어하는 본체가 물리 이동으로 전환할 수 있는지 확인한다.</summary>
    internal bool CanHandMovementToPhysics(Rigidbody2D body) =>
        UsesNavMeshAgent && body != null && body == enemyBody && body.bodyType == RigidbodyType2D.Kinematic;

    /// <summary>돌진이나 도약 중에는 에이전트를 끄고 Rigidbody2D에 이동을 맡긴다.</summary>
    internal void BeginPhysicsMovement(Rigidbody2D body, RigidbodyType2D bodyType = RigidbodyType2D.Dynamic)
    {
        if (!CanHandMovementToPhysics(body))
            return;

        _physicsOwnsMovement = true;
        DisableAgentMovement();
        body.bodyType = bodyType;
    }

    /// <summary>물리 이동을 마치면 다음 행동에서 에이전트를 다시 연결할 수 있도록 본체를 복구한다.</summary>
    internal void EndPhysicsMovement()
    {
        if (!_physicsOwnsMovement)
            return;

        _physicsOwnsMovement = false;
        if (enemyBody != null)
            enemyBody.bodyType = RigidbodyType2D.Kinematic;
        // 권위 행동 루프가 재개될 때 현재 위치에 Agent를 다시 붙인다.
    }

    internal Vector2 FollowAgentPath()
    {
        if (!AgentReady || _knockbackTimeRemaining > 0f)
            return Vector2.zero;

        if (_chaseResumeTime > 0d)
        {
            if (FieldSimulationTime.Seconds(this) < _chaseResumeTime)
                return Vector2.zero;

            _chaseResumeTime = 0d;
        }

        _agent.speed = MoveSpeed;
        if (!_agent.pathPending)
        {
            bool shouldStop = !_agent.hasPath ||
                              _agent.pathStatus != NavMeshPathStatus.PathComplete;
            if (_agent.isStopped != shouldStop)
                _agent.isStopped = shouldStop;
        }

        return _agent.isStopped ? Vector2.zero : (Vector2)_agent.velocity;
    }

    internal void TryStartKnockback(Vector2 direction)
    {
        if (knockbackDistance <= 0f || _agent == null || enemyBody == null ||
            !isActiveAndEnabled || _physicsOwnsMovement || IsPositionFrozen ||
            _knockbackTimeRemaining > 0f || !float.IsFinite(direction.x) || !float.IsFinite(direction.y))
            return;

        double now = FieldSimulationTime.Seconds(this);
        if (now < _nextKnockbackTime || direction.sqrMagnitude < 0.0001f)
            return;

        if (_knockbackHits == null)
        {
            _knockbackFoot = transform.Find("Foot")?.GetComponent<Collider2D>();
            _knockbackBody = transform.Find("TurretBodyCollider")?.GetComponent<Collider2D>();
            int facilityLayerMask = LayerMask.GetMask("CU", "Turret", "TurretBase", "PlayerFieldDevice");
            _knockbackBodyFilter.SetLayerMask(facilityLayerMask);
            _knockbackFootFilter.SetLayerMask(facilityLayerMask | LayerMask.GetMask("Default", "Water", "Forest", "WorldGeometry"));
            _knockbackHits = new List<RaycastHit2D>(4);
        }

        _knockbackDirection = direction.normalized;
        Vector3 worldScale = transform.lossyScale;
        float maxWorldScaleXY = Mathf.Max(Mathf.Abs(worldScale.x), Mathf.Abs(worldScale.y));
        _scaledKnockbackDistance = knockbackDistance *
            (SlimeKnockbackReferenceScale / Mathf.Max(SlimeKnockbackReferenceScale, maxWorldScaleXY));
        _knockbackTimeRemaining = KnockbackDuration;
        _nextKnockbackTime = now + KnockbackRetriggerInterval;
    }

    internal void TickKnockback()
    {
        if (_knockbackTimeRemaining <= 0f)
            return;

        if (!AgentReady || IsPositionFrozen)
        {
            _knockbackTimeRemaining = 0f;
            return;
        }

        float stepDuration = Mathf.Min(_knockbackTimeRemaining, FieldSimulationTime.FixedDeltaTime(this));
        if (stepDuration <= 0f)
            return;

        Brake();
        Vector3 agentPosition = _agent.nextPosition;
        float timeRemainingAfterStep = _knockbackTimeRemaining - stepDuration;
        float remainingRatioBeforeStep = _knockbackTimeRemaining / KnockbackDuration;
        float remainingRatioAfterStep = timeRemainingAfterStep / KnockbackDuration;
        // 남은 시간 비율의 제곱으로 이동량을 계산해 피격 직후 가장 빠르게 밀린다.
        float requestedDistance = _scaledKnockbackDistance *
            (remainingRatioBeforeStep * remainingRatioBeforeStep - remainingRatioAfterStep * remainingRatioAfterStep);
        Vector3 direction = _knockbackDirection;
        float allowedDistance = requestedDistance;
        if (_agent.Raycast(agentPosition + direction * allowedDistance, out NavMeshHit navMeshHit))
            allowedDistance = Mathf.Clamp(Vector3.Dot(navMeshHit.position - agentPosition, direction) - KnockbackClearance, 0f, allowedDistance);

        allowedDistance = GetKnockbackClearance(_knockbackFoot, _knockbackFootFilter, agentPosition, allowedDistance);
        allowedDistance = GetKnockbackClearance(_knockbackBody, _knockbackBodyFilter, agentPosition, allowedDistance);
        if (allowedDistance > 0f)
            _agent.Move(direction * allowedDistance);

        if (allowedDistance < requestedDistance || Mathf.Approximately(stepDuration, _knockbackTimeRemaining))
        {
            if (allowedDistance > 0f || _knockbackTimeRemaining < KnockbackDuration)
                _chaseResumeTime = FieldSimulationTime.Seconds(this) + KnockbackRecoveryDuration;
            _knockbackTimeRemaining = 0f;
        }
        else
            _knockbackTimeRemaining = timeRemainingAfterStep;
    }

    private float GetKnockbackClearance(Collider2D sourceCollider, ContactFilter2D filter, Vector2 castOrigin, float maxDistance)
    {
        if (sourceCollider == null || !sourceCollider.enabled || maxDistance <= 0f)
            return maxDistance;

        sourceCollider.Cast(castOrigin, enemyBody.rotation, _knockbackDirection, filter, _knockbackHits, maxDistance + KnockbackClearance);
        foreach (RaycastHit2D hit in _knockbackHits)
        {
            if (hit.distance == 0f)
            {
                // 처음부터 시설에 닿아 있으면 바깥으로 밀리는 경우만 허용한다.
                Vector2 sourceCenter = (Vector2)sourceCollider.bounds.center + (castOrigin - enemyBody.position);
                Vector2 awayFromObstacle = sourceCenter - hit.collider.ClosestPoint(sourceCenter);
                if (Vector2.Dot(awayFromObstacle, _knockbackDirection) > 0f)
                    continue;
            }

            return Mathf.Clamp(hit.distance - KnockbackClearance, 0f, maxDistance);
        }

        return maxDistance;
    }

    internal int GetNavMeshAgentTypeId(Scene scene)
    {
        int requestedType = navMeshAgentTypeId;
        if (requestedType == 0 && UsesNavMeshAgent)
            requestedType = _configuredAgentTypeId;

        if (requestedType != 0)
        {
            foreach (var surface in NavMeshSurface.activeSurfaces)
                if (surface.gameObject.scene == scene && surface.agentTypeID == requestedType && surface.navMeshData != null)
                    return requestedType;
        }
        return 0;
    }

    internal NavMeshQueryFilter GetNavigationFilter(Scene scene) => new()
    {
        agentTypeID = GetNavMeshAgentTypeId(scene),
        areaMask = UsesNavMeshAgent ? _agent.areaMask : NavMesh.AllAreas
    };

    internal static float GetTargetProjectionDistance(int agentTypeId)
    {
        // 시설 중심에서 주변 보행면을 찾는다. 대형 Agent의 보행면은 시설에서 더 멀다.
        const float baseDistance = 4f;
        if (agentTypeId == 0)
            return baseDistance;

        return baseDistance + Mathf.Max(0f, NavMesh.GetSettingsByID(agentTypeId).agentRadius -
            NavMesh.GetSettingsByID(0).agentRadius);
    }

    /// <summary>실제 추적과 Editor 스폰 검사에서 같은 보행 지점을 찾는다.</summary>
    internal static bool TryProjectTarget(Transform target, NavMeshQueryFilter filter, out NavMeshHit destination)
    {
        Vector3 goal = target.position;
        goal.z = 0f;
        float distance = GetTargetProjectionDistance(filter.agentTypeID);
        if (NavMesh.SamplePosition(goal, out destination, distance, filter))
            return true;

        // CU는 장애물 폭이 커서 중심에서 첫 보행면을 못 찾을 때만 탐색 범위를 넓힌다.
        return distance < ControlUnitProjectionDistance && target.TryGetComponent<ControlUnitHealth>(out _) &&
               NavMesh.SamplePosition(goal, out destination, ControlUnitProjectionDistance, filter);
    }

    /// <summary>타깃 변경 시 이전 경로를 비우고 Agent에 새 경로를 요청한다.</summary>
    public void SetDestination(Transform target)
    {
        if (!AgentReady)
            return;

        _agent.ResetPath();
        _agent.isStopped = true;
        TryUpdatePath(target);
    }

    /// <summary>목표를 보행면에 투영해 Agent에 새 경로를 요청한다.</summary>
    public bool TryUpdatePath(Transform target)
    {
        if (target == null || !AgentReady)
            return false;

        var filter = new NavMeshQueryFilter
        {
            agentTypeID = _agent.agentTypeID,
            areaMask = _agent.areaMask
        };
        return TryProjectTarget(target, filter, out NavMeshHit destination) &&
               _agent.SetDestination(destination.position);
    }

    /// <summary>추적 이동을 멈춘다.</summary>
    public void Brake()
    {
        using var profile = BrakeMarker.Auto();
        if (AgentReady && !_agent.isStopped)
            _agent.isStopped = true;
    }
}
