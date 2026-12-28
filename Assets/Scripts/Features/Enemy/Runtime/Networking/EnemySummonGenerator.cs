// 소환 능력이 정한 위치와 수량, 대상을 매치 공통 생성기에 전달한다.
// 소환한 적도 일반 적처럼 매치에서 위치와 사망, 통계, 저장과 종료를 관리한다.
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 소환형 몬스터가 요청한 적을 생성하고 타깃을 전달한다.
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
        if (!IsSpawned || !IsServer ||
            definition == null ||
            definition.Prefab == null ||
            count <= 0)
        {
            return 0;
        }

        if (maxAliveSummons > 0)
        {
            count = Mathf.Min(count, Mathf.Max(0, maxAliveSummons - AliveSummonCount));
            if (count == 0)
                return 0;
        }

        // 부모를 생성한 실행기에 소환수도 등록하고 종류와 수량, 배치는 능력에서 정한다.
        var parent = GetComponent<EnemyNetworkController>();
        if (parent == null || NetworkManager?.SpawnManager == null ||
            !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(parent.SimulationOwnerId, out var owner) ||
            !owner.TryGetComponent<EnemySpawnExecutor>(out var executor))
        {
            Debug.LogWarning("소환 부모의 Match 생성기를 찾지 못했습니다. 소환은 실행하지 않습니다.", this);
            return 0;
        }
        var positions = new Vector3[count];
        for (int i = 0; i < count; i++) positions[i] = GetSpawnPosition(target, i, count);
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

    /// <summary>타깃 방향의 정면에 생성하고 여러 마리는 좌우로 간격을 둔다.</summary>
    private Vector3 GetSpawnPosition(Transform target, int index, int count)
    {
        Vector2 direction = target != null
            ? (Vector2)target.position - (Vector2)transform.position
            : Vector2.down;

        if (direction.sqrMagnitude < 0.0001f)
            direction = Vector2.down;

        direction.Normalize();
        Vector2 side = new Vector2(-direction.y, direction.x);
        float sideOffset = (index - (count - 1) * 0.5f) * spawnSpacing;
        Vector2 offset = direction * spawnDistance + side * sideOffset;

        return transform.position + new Vector3(offset.x, offset.y, 0f);
    }
}
