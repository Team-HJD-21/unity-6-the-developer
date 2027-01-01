// 서버가 소환을 방출할 때 EnemySummonAbility의 수량과 배치 요청을 처리합니다.
// 1. 생존 상한을 적용하고 보스 포효는 보행면 보정 후에도 발과 이동 에이전트가 겹치지 않는지 확인합니다.
// 2. 확정한 위치를 매치의 EnemySpawnExecutor에 전달하고 생성에 성공한 소환수만 생존 목록에 등록합니다.
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

/// <summary>
/// 소환 위치와 생존 수를 관리하고 생성 및 사망 결과를 소환 주체와 공유합니다.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
public sealed class EnemySummonGenerator : NetworkBehaviour
{
    [Header("소환 위치")]
    [FormerlySerializedAs("spawnRadius")]
    [SerializeField, Min(0f)] private float spawnDistance = 1f;
    [SerializeField, Min(0f)] private float spawnSpacing = 0.5f;

    [Header("생존 소환수 제한")]
    [SerializeField, Min(0)] private int maxAliveSummons;

    // 직접 소환에 성공한 개체만 기록한다. 0 상한은 기존 소환사처럼 제한 없음이다.
    private readonly Dictionary<ulong, EnemyNetworkController> _aliveSummons = new();
    public int AliveSummonCount => _aliveSummons.Count;
    internal event System.Action LastSummonDied;
    internal Dictionary<ulong, EnemyNetworkController>.KeyCollection AliveSummonIds => _aliveSummons.Keys;
    internal Dictionary<ulong, EnemyNetworkController>.ValueCollection AliveSummons => _aliveSummons.Values;

    /// <summary>
    /// 서버에서 소환 정의의 몬스터를 생성하고 분대 규칙에 맞게 등록한 실제 수를 반환한다.
    /// </summary>
    /// <param name="definition">생성 프리팹과 분대·집계 설정을 제공하는 정의.</param>
    /// <param name="count">요청한 소환 수.</param>
    /// <param name="target">생성 직후 분대가 공유할 초기 타깃.</param>
    /// <returns>네트워크 생성과 분대 등록에 성공한 수.</returns>
    public int Spawn(
        EnemyDefinition definition,
        int count,
        Transform target)
    {
        return SpawnAtPositions(definition, count, target, null);
    }

    /// <summary>생존 수를 반영해 지금 요청할 수 있는 수량을 구합니다. 상한이 0이면 수량을 제한하지 않습니다.</summary>
    private int AvailableCount(int count) => maxAliveSummons > 0
        ? Mathf.Min(count, Mathf.Max(0, maxAliveSummons - AliveSummonCount)) : count;

    /// <summary>부모와 같은 매치의 생성기를 찾아 위치 예고와 실제 생성에 동일한 보행면 규칙을 적용합니다.</summary>
    private bool TryGetExecutor(out EnemyNetworkController parent, out EnemySpawnExecutor executor)
    {
        executor = null;
        parent = GetComponent<EnemyNetworkController>();
        return parent != null && NetworkManager?.SpawnManager != null &&
               NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(parent.SimulationOwnerId, out var owner) &&
               owner.TryGetComponent(out executor);
    }

    /// <summary>등장을 예고할 때 서버가 남은 자리만큼 소환 위치를 확정합니다. 이 단계에서는 적을 생성하거나 보호막에 등록하지 않습니다.</summary>
    /// <param name="definition">보행 가능한 영역을 정할 소환수의 정의입니다.</param>
    /// <param name="count">이번 모션의 요청 수량입니다.</param>
    /// <param name="target">트렌트가 땅을 파기 시작할 때 소환 방향을 정하는 대상입니다.</param>
    /// <param name="spacing">좌우 간격입니다. 단위는 월드 유닛이며 null이면 기본 간격을 사용합니다.</param>
    /// <param name="flankOrigin">측면 배치의 기준이 되는 플레이어 위치입니다. 정면 배치는 null입니다.</param>
    /// <returns>연출과 방출 이벤트가 공유할 월드 좌표입니다. 배치 가능한 곳이 없으면 빈 배열, 예약할 수 없으면 null입니다.</returns>
    internal Vector3[] PlanSpawnPositions(EnemyDefinition definition, int count, Transform target, float? spacing,
        Vector3? flankOrigin)
    {
        if (!IsSpawned || !IsServer || definition == null || definition.Prefab == null ||
            !TryGetExecutor(out _, out var executor)) return null;
        count = AvailableCount(count);
        // 생존 상한에 걸린 포효는 빈 예약으로 확정합니다. 방출 직전에 자리가 생겨도 예고 없이 생성하지 않습니다.
        if (count <= 0) return System.Array.Empty<Vector3>();

        return ResolveBossPositions(definition.Prefab, target, count, spacing ?? spawnSpacing,
            executor.GetAgentSpawnFilter(definition), flankOrigin);
    }

    /// <summary>소환 모션의 방출 이벤트에서 생존 상한을 다시 확인하고, 기존 매치 생성 절차로 소환합니다.</summary>
    /// <param name="definition">실제로 생성할 적의 정의입니다.</param>
    /// <param name="count">능력에서 지정한 최대 요청 수량입니다.</param>
    /// <param name="target">생성된 분대가 추적할 현재 대상입니다.</param>
    /// <param name="positions">이미 예고한 월드 위치입니다. null이면 방출 시점에 배치를 정합니다.</param>
    /// <param name="flankSpacing">플레이어 양옆으로 벌릴 월드 거리입니다.</param>
    /// <param name="flankOrigin">측면 배치의 기준 월드 좌표입니다. 정면 배치는 null입니다.</param>
    /// <returns>공통 생성기가 실제로 생성한 수량입니다. 보스와 겹치지 않는 위치가 없으면 0입니다.</returns>
    internal int SpawnAtPositions(EnemyDefinition definition, int count, Transform target, Vector3[] positions,
        float flankSpacing = 0f, Vector3? flankOrigin = null)
    {
        if (!IsSpawned || !IsServer || definition == null || definition.Prefab == null) return 0;
        count = AvailableCount(positions == null ? count : Mathf.Min(count, positions.Length));
        if (count <= 0) return 0;
        if (!TryGetExecutor(out var parent, out var executor))
        {
            Debug.LogWarning("소환 부모의 Match 생성기를 찾지 못했습니다. 소환은 실행하지 않습니다.", this);
            return 0;
        }

        if (positions != null || flankOrigin.HasValue || TryGetComponent<Stage1BossController>(out _))
        {
            // 등장 시트가 없거나 포효 도중 플레이어를 잃어도 보스의 최소 간격은 유지합니다.
            positions = ResolveBossPositions(definition.Prefab, target, count, flankOrigin.HasValue ? flankSpacing : spawnSpacing,
                executor.GetAgentSpawnFilter(definition), flankOrigin, positions);
            if (positions.Length == 0) return 0;
        }
        else
        {
            // 다른 소환사의 정면 배치와 사망 소환은 기존 거리 및 간격을 사용합니다.
            positions = new Vector3[count];
            for (int i = 0; i < count; i++)
                positions[i] = GetSpawnPosition(target, i, count, spawnSpacing, spawnDistance);
        }

        return executor.SpawnSummoned(parent, definition, positions, target, RegisterSummon);
    }

    /// <summary>생성 또는 복원된 소환수를 등록한다. 중복 등록 없이 사망·제거 알림도 다시 연결한다.</summary>
    internal void RegisterSummon(EnemyNetworkController summoned)
    {
        if (summoned == null || !summoned.IsSpawned ||
            !_aliveSummons.TryAdd(summoned.NetworkObjectId, summoned))
            return;

        summoned.DeathConfirmed += OnSummonDied;
        summoned.Despawned += UnregisterSummon;
    }

    /// <summary>직접 소환한 마지막 개체가 사망하면 보스에 알린다.</summary>
    private void OnSummonDied(ulong id)
    {
        // 씬 정리·복원에 의한 제거는 처치로 집계하지 않는다.
        if (!_aliveSummons.ContainsKey(id)) return;
        UnregisterSummon(id);
        if (_aliveSummons.Count == 0) LastSummonDied?.Invoke();
    }

    /// <summary>사망 페이드가 끝나기 전에도 생존 수에서 즉시 제외한다. 중복 알림은 무시한다.</summary>
    private void UnregisterSummon(ulong id)
    {
        if (!_aliveSummons.TryGetValue(id, out var summoned))
            return;

        _aliveSummons.Remove(id);
        if (summoned == null)
            return;

        summoned.DeathConfirmed -= OnSummonDied;
        summoned.Despawned -= UnregisterSummon;
    }

    /// <summary>서버가 페이즈를 바꿀 때 직접 소환한 생존 개체만 처치 보상과 전멸 알림 없이 제거합니다.</summary>
    internal void DespawnSummons()
    {
        if (_aliveSummons.Count == 0 || (IsSpawned && !IsServer)) return;
        // 디스폰 도중 추적 목록이 바뀔 수 있으므로 전환 시점의 식별자만 순회하고 이벤트부터 해제합니다.
        foreach (ulong id in new List<ulong>(_aliveSummons.Keys))
        {
            if (!_aliveSummons.TryGetValue(id, out var summon)) continue;
            UnregisterSummon(id);
            if (summon != null && summon.IsSpawned && summon.IsServer)
                summon.NetworkObject.Despawn(true);
        }
    }

    /// <summary>소환 주체 제거 시 구독만 정리한다. 살아 있는 소환수를 함께 제거하지 않는다.</summary>
    public override void OnNetworkDespawn()
    {
        foreach (var summoned in _aliveSummons.Values)
        {
            if (summoned == null)
                continue;
            summoned.DeathConfirmed -= OnSummonDied;
            summoned.Despawned -= UnregisterSummon;
        }
        _aliveSummons.Clear();
        base.OnNetworkDespawn();
    }

    // [보스 포효 배치]
    // 생성 직후 같은 자리를 차지한 에이전트가 서로를 밀어내지 않도록 외곽 사이에 남기는 월드 거리입니다.
    private const float SpawnClearance = .5f;

    /// <summary>포효 위치를 정할 때 보스와 소환수가 각각 차지하는 범위 바깥에 여유를 둡니다.</summary>
    /// <param name="prefab">생성할 소환수의 원본입니다.</param>
    /// <returns>보행면 보정 뒤에 확보해야 할 두 루트 사이의 최소 월드 거리입니다.</returns>
    private float GetMinimumSummonDistance(GameObject prefab) =>
        GetSpawnRadius(gameObject) + GetSpawnRadius(prefab) + SpawnClearance;

    /// <summary>베이크 반경과 별개로 실제 에이전트와 발 상자를 모두 포함하는 반경을 구합니다.</summary>
    /// <param name="actor">씬의 보스 또는 아직 생성하지 않은 소환수 프리팹입니다.</param>
    /// <returns>루트에서 발의 가장 먼 모서리와 에이전트 외곽 중 더 먼 쪽까지의 월드 거리입니다.</returns>
    private static float GetSpawnRadius(GameObject actor)
    {
        Vector3 scale = actor.transform.lossyScale;
        float radius = actor.TryGetComponent(out NavMeshAgent agent)
            ? agent.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y)) : 0f;

        // 생성 전 프리팹은 물리 월드에 없어 bounds를 사용할 수 없습니다. 발 피벗과 상자 중심의 차이도 포함합니다.
        var foot = actor.transform.Find("Foot");
        if (foot == null || !foot.TryGetComponent(out BoxCollider2D box)) return radius;
        Vector2 offset = box.offset - (Vector2)foot.InverseTransformPoint(actor.transform.position);
        Vector2 corner = box.size * .5f + new Vector2(Mathf.Abs(offset.x), Mathf.Abs(offset.y));
        return Mathf.Max(radius, foot.TransformVector(corner).magnitude);
    }

    /// <summary>
    /// 서버가 포효 예고와 방출에 같은 보행면과 점유 규칙을 적용합니다.
    /// 이미 표시한 위치가 막히면 그 자리만 취소하고, 예고하지 않은 다른 곳에 소환하지 않습니다.
    /// </summary>
    /// <param name="prefab">소환수의 발과 이동 에이전트 크기를 제공하는 프리팹입니다.</param>
    /// <param name="target">정면 방향이나 측면 배치의 중심을 정할 대상입니다.</param>
    /// <param name="count">현재 생존 상한을 적용한 요청 수량입니다.</param>
    /// <param name="spacing">정면 배치의 좌우 간격 또는 플레이어와 측면 사이의 월드 거리입니다.</param>
    /// <param name="spawnFilter">공통 생성기가 보행면 보정에 사용하는 필터입니다.</param>
    /// <param name="flankOrigin">예고 시점의 플레이어 위치입니다. 정면 소환은 보스 위치를 사용합니다.</param>
    /// <param name="planned">이미 예고한 좌표입니다. null이면 지금 위치를 결정합니다.</param>
    /// <returns>실제 생성 가능한 월드 좌표만 담은 배열입니다. 가능한 자리가 없으면 빈 배열입니다.</returns>
    private Vector3[] ResolveBossPositions(GameObject prefab, Transform target, int count, float spacing,
        NavMeshQueryFilter? spawnFilter, Vector3? flankOrigin = null, Vector3[] planned = null)
    {
        var filter = spawnFilter ?? new NavMeshQueryFilter { areaMask = NavMesh.AllAreas };
        // 방출 시점의 플레이어가 다른 위치에 있더라도 예고를 시작한 지점에서 보행면과 벽을 다시 검사합니다.
        if (flankOrigin.HasValue && planned == null && (target == null || target.gameObject.scene != gameObject.scene))
            return System.Array.Empty<Vector3>();
        Vector3 origin = flankOrigin ?? transform.position;
        origin.z = 0f;
        float projection = EnemyMovement.GetTargetProjectionDistance(filter.agentTypeID);
        bool hasOrigin = NavMesh.SamplePosition(origin, out var destination, projection, filter);
        Vector3 bossOrigin = transform.position;
        bossOrigin.z = 0f;
        NavMeshHit bossDestination = default;
        bool hasBossOrigin = flankOrigin.HasValue && NavMesh.SamplePosition(bossOrigin, out bossDestination, projection, filter);
        if (!hasOrigin && !hasBossOrigin) return System.Array.Empty<Vector3>();

        var physics = gameObject.scene.GetPhysicsScene2D();
        var terrain = new ContactFilter2D { useTriggers = false };
        terrain.SetLayerMask(LayerMask.GetMask("Default", "Water", "Forest", "WorldGeometry", "TurretBase", "CU"));
        var occupied = new ContactFilter2D { useTriggers = false };
        occupied.SetLayerMask(terrain.layerMask.value | LayerMask.GetMask("PlayerFieldDevice", "PlayerFeetBox", "EnemyFeetBox"));
        var walls = new List<RaycastHit2D>();
        var bodies = new List<Collider2D>();
        float minimumDistance = GetMinimumSummonDistance(prefab);
        float radius = Mathf.Max(GetSpawnRadius(prefab), NavMesh.GetSettingsByID(filter.agentTypeID).agentRadius);
        float separation = radius * 2f + SpawnClearance;
        // 공통 생성기의 보행면 보정이 최대 0.5유닛 안쪽으로 이동해도 최소 간격은 남깁니다.
        float distance = Mathf.Max(spawnDistance, minimumDistance + .5f);
        var positions = new Vector3[count];
        int placed = 0;
        if (planned != null)
        {
            // 방출 시에는 막힌 자리를 다른 곳으로 옮기지 않고 예고한 위치만 다시 검사합니다.
            foreach (var point in planned)
            {
                if (placed == count) break;
                TryPlace(point);
            }
        }
        else if (flankOrigin.HasValue)
        {
            // 정해진 포위 위치가 먼저 자리를 차지합니다. 벽에 막힌 쪽만 플레이어 주변과 방 안쪽에서 보충합니다.
            for (int i = 0; i < 6 && placed < count && hasOrigin; i++)
                TryPlace(GetFlankingSpawnPosition(target, i, spacing));

            Vector2 forward = GetSpawnDirection(target);
            for (int i = 0; i < 8 && placed < count && hasOrigin; i++)
                TryPlace(Around(origin, i, 8, spacing));

            // 플레이어가 외벽에 붙으면 발 위치에서 시작하는 모든 경로가 벽에 걸릴 수 있습니다.
            // 보스에서 직접 닿는 자리만 추가하고 앞서 예약한 자리와의 거리도 그대로 검사합니다.
            for (int i = 0; i < 12 && placed < count && hasBossOrigin; i++)
                TryPlace(Around(bossOrigin, i, 12, Mathf.Max(spacing, distance)), true);

            // 외벽을 등진 보스는 첫 원의 절반을 사용할 수 없으므로 한 줄 간격만 더 넓혀 봅니다.
            for (int i = 0; i < 8 && placed < count && hasBossOrigin; i++)
                TryPlace(Around(bossOrigin, i, 8, Mathf.Max(spacing, distance) + separation), true);

            Vector3 Around(Vector3 center, int index, int slots, float ringRadius)
            {
                float angle = index * (2f * Mathf.PI / slots);
                Vector2 offset = forward * Mathf.Cos(angle) + Vector2.Perpendicular(forward) * Mathf.Sin(angle);
                return center + (Vector3)(offset * ringRadius);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                // 포효 전에 정면부터 검사하고, 벽이나 기존 소환수에 막힌 자리만 양옆과 뒤에서 찾습니다.
                var point = GetSpawnPosition(target, i, count, Mathf.Max(spacing, separation), distance);
                if (TryPlace(point)) continue;
                Vector3 side = Vector2.Perpendicular(point - transform.position);
                if (!TryPlace(transform.position + side) && !TryPlace(transform.position - side))
                    TryPlace(2f * transform.position - point);
            }
        }
        if (placed < positions.Length) System.Array.Resize(ref positions, placed);
        return positions;

        bool HasClearPath(Vector3 from, NavMeshHit start, Vector3 point)
        {
            if (NavMesh.Raycast(start.position, new Vector3(point.x, point.y, 0f), out _, filter)) return false;
            physics.Linecast(from, point, terrain, walls);
            foreach (var wall in walls)
                if (wall.collider.gameObject.scene == gameObject.scene) return false;
            return true;
        }

        bool TryPlace(Vector3 requested, bool fromBoss = false)
        {
            if (!EnemySpawnExecutor.TryResolveSummonPosition(requested, out var point, spawnFilter) ||
                (planned != null && (point - requested).sqrMagnitude > .0001f) ||
                ((Vector2)(point - transform.position)).sqrMagnitude < minimumDistance * minimumDistance)
                return false;

            // 예고 당시 허용한 두 경로 중 하나가 남아 있어야 같은 좌표에 방출할 수 있습니다.
            bool reachable = !fromBoss && hasOrigin && HasClearPath(origin, destination, point);
            if (!reachable && !((fromBoss || planned != null) && hasBossOrigin && HasClearPath(bossOrigin, bossDestination, point)))
                return false;

            // 기존 소환수와 플레이어의 발, 아직 생성되지 않은 같은 파동의 예약 자리도 피합니다.
            physics.OverlapCircle(point, radius, occupied, bodies);
            foreach (var body in bodies)
                if (body.gameObject.scene == gameObject.scene) return false;
            for (int i = 0; i < placed; i++)
                if ((positions[i] - point).sqrMagnitude < separation * separation) return false;

            positions[placed++] = point;
            return true;
        }
    }

    /// <summary>플레이어의 양옆을 번갈아 고르고, 두 자리마다 보스 쪽으로 한 줄 이동합니다.</summary>
    /// <param name="target">처음 측면 후보를 결정할 때의 플레이어입니다.</param>
    /// <param name="index">0부터 시작하는 후보 번호입니다. 4번부터는 막힌 자리를 대신할 후보입니다.</param>
    /// <param name="spacing">측면 거리와 앞뒤 줄 사이의 간격입니다. 단위는 월드 유닛입니다.</param>
    /// <returns>소환 주체와 같은 깊이에 놓을 보행면 보정 전 월드 좌표입니다.</returns>
    private Vector3 GetFlankingSpawnPosition(Transform target, int index, float spacing)
    {
        Vector2 direction = GetSpawnDirection(target);
        Vector2 side = Vector2.Perpendicular(direction) * (index % 2 == 0 ? 1f : -1f);
        Vector2 point = (Vector2)target.position + (side + direction * (.5f - index / 2)) * spacing;
        return new Vector3(point.x, point.y, transform.position.z);
    }

    /// <summary>정면과 측면 배치의 기준 방향을 구합니다. 대상이 없거나 발이 겹치면 아래쪽을 기준으로 합니다.</summary>
    private Vector2 GetSpawnDirection(Transform target)
    {
        Vector2 direction = target != null ? (Vector2)(target.position - transform.position) : Vector2.down;
        return direction.sqrMagnitude < .0001f ? Vector2.down : direction.normalized;
    }

    /// <summary>소환 주체 앞에서 대상 방향과 직각을 이루는 선에 소환 위치를 배치합니다.</summary>
    /// <param name="target">소환 방향을 정하는 대상입니다.</param>
    /// <param name="index">왼쪽부터 0으로 시작하는 순번입니다.</param>
    /// <param name="count">같은 줄에 배치할 수량입니다.</param>
    /// <param name="spacing">인접한 두 자리 사이의 월드 거리입니다.</param>
    /// <param name="distance">소환 주체에서 앞쪽 배치 선까지의 월드 거리입니다.</param>
    /// <returns>보행면 보정 전의 월드 위치입니다.</returns>
    private Vector3 GetSpawnPosition(Transform target, int index, int count, float spacing, float distance)
    {
        Vector2 direction = GetSpawnDirection(target);
        Vector2 side = Vector2.Perpendicular(direction);
        float sideOffset = (index - (count - 1) * 0.5f) * spacing;
        Vector2 offset = direction * distance + side * sideOffset;

        return transform.position + new Vector3(offset.x, offset.y, 0f);
    }
}
