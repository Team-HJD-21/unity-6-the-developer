using TeamHJD.Game.Presentation.Scene;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

// 분열탄이 남긴 점액 지대의 수명과 감속을 관리한다.
public sealed partial class SlimeQueenSplitGel
{
    // 상수와 공통 식별자
    internal const int MaxPools = 3;
    internal const float PoolRadius = 2.5f;

    /// <summary>점액 지대 한 곳의 중심과 소멸 시각을 보관한다.</summary>
    internal struct Pool
    {
        public Vector2 Center;
        public double EndsAt;
    }

    /// <summary>현재 남아 있는 점액 지대 목록을 각 화면에 전달한다.</summary>
    internal struct PoolState : INetworkSerializeByMemcpy
    {
        public FixedList128Bytes<Pool> Areas;
    }

    // 실행 중 참조와 상태
    private readonly NetworkVariable<PoolState> _sharedPools = new();
    private PoolState _pools;
    private readonly MeshRenderer[] _poolViews = new MeshRenderer[MaxPools];

    // Inspector 설정과 제작 참조
    [Header("점액 지대")]
    [SerializeField] private MeshRenderer poolPrefab;
    [SerializeField, Range(.1f, 4f)] private float poolDuration = 3f;
    [SerializeField, Range(.1f, 4f)] private float enragedPoolDuration = 4f;
    [SerializeField, Range(.05f, 1f)] private float poolSpeedMultiplier = .8f;
    private AreaSlowTracker _poolSlow;

    // 점액 지대 생성과 감속
    /// <summary>분열 지점에 점액 지대를 남기고 한도에 도달하면 가장 오래된 지대를 교체한다.</summary>
    internal void AddPool(Vector2 center, bool enraged)
    {
        if (_pools.Areas.Length == MaxPools) _pools.Areas.RemoveAt(0);
        _pools.Areas.Add(new Pool { Center = center, EndsAt = FieldSimulationTime.Seconds(this) + (enraged ? enragedPoolDuration : poolDuration) });
        if (IsSpawned) _sharedPools.Value = _pools;
    }

    /// <summary>만료된 점액 지대를 제거하고 남은 지대를 합쳐 감속 대상을 갱신한다.</summary>
    private void FixedUpdate()
    {
        if ((IsSpawned && !IsServer) || _pools.Areas.Length == 0 || !FieldSimulationTime.CanAdvance(this)) return;
        double now = FieldSimulationTime.Seconds(this);
        int before = _pools.Areas.Length;
        _poolSlow ??= new AreaSlowTracker(GetComponent<SlimeQueenVolleyAbility>(), GetInstanceID());
        for (int i = before - 1; i >= 0; i--)
        {
            Pool pool = _pools.Areas[i];
            if (now >= pool.EndsAt)
            {
                _pools.Areas.RemoveAt(i);
                continue;
            }
            _poolSlow.Collect(pool.Center, PoolRadius, poolSpeedMultiplier);
        }
        if (before != _pools.Areas.Length && IsSpawned) _sharedPools.Value = _pools;
        // 겹친 웅덩이 사이를 이동해도 감속이 끊기지 않도록 모든 웅덩이를 모은 뒤 한 번만 이탈을 판정한다.
        _poolSlow.FinishStep();
    }

    // 점액 지대 표시
    /// <summary>점액 지대마다 남은 시간에 맞춰 바닥에 표시한다.</summary>
    private void DrawPools()
    {
        var areas = IsSpawned ? _sharedPools.Value.Areas : _pools.Areas;
        double now = FieldSimulationTime.Seconds(this);
        for (int i = 0; i < MaxPools; i++)
        {
            var view = _poolViews[i];
            if (i >= areas.Length || now >= areas[i].EndsAt)
            {
                if (view != null) view.enabled = false;
                continue;
            }
            if (view == null)
            {
                view = _poolViews[i] = Instantiate(poolPrefab, transform, false);
                view.name = "Slime Gel Pool";
            }
            view.enabled = true;
            view.transform.position = areas[i].Center;
            Vector3 scale = transform.lossyScale;
            view.transform.localScale = new Vector3(PoolRadius / scale.x, PoolRadius / scale.y, 1f);
        }
    }

    // 체크포인트 저장과 복원
    /// <summary>남아 있는 점액 지대의 위치와 남은 시간을 저장한다.</summary>
    internal PoolState CapturePools()
    {
        double now = FieldSimulationTime.Seconds(this);
        PoolState snapshot = default;
        foreach (var pool in _pools.Areas)
            if (pool.EndsAt > now) snapshot.Areas.Add(new Pool { Center = pool.Center, EndsAt = pool.EndsAt - now });
        return snapshot;
    }

    /// <summary>저장한 위치에 점액 지대를 복원하고 소멸 시각을 다시 계산한다.</summary>
    internal void RestorePools(PoolState snapshot)
    {
        ClearPools();
        double now = FieldSimulationTime.Seconds(this);
        foreach (var pool in snapshot.Areas)
            _pools.Areas.Add(new Pool { Center = pool.Center, EndsAt = now + pool.EndsAt });
        if (IsSpawned) _sharedPools.Value = _pools;
    }

    // 점액 지대 정리
    /// <summary>비활성화할 때 남은 점액 지대를 정리한다.</summary>
    private void OnDisable() => ClearPools();

    /// <summary>점액 지대를 모두 지우고 해당 지대가 적용한 감속을 해제한다.</summary>
    internal void ClearPools()
    {
        _poolSlow?.Clear();
        _pools = default;
        if (IsSpawned && IsServer) _sharedPools.Value = default;
        foreach (var view in _poolViews)
            if (view != null) view.enabled = false;
    }
}
