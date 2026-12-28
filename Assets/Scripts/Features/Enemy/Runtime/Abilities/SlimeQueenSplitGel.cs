using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

/// <summary>분열 전 점액탄의 경로와 시각을 공유한다. 분열탄 생성은 퀸의 공격 능력이 담당한다.</summary>
[DisallowMultipleComponent]
public sealed partial class SlimeQueenSplitGel : NetworkBehaviour
{
    internal const float MaxDistance = 22f;
    [SerializeField] private SpriteRenderer flightVisual;

    // 분열탄 비행 상태
    /// <summary>분열 전 점액탄의 출발점과 이동량, 분열 시각을 공유한다.</summary>
    private struct Flight : INetworkSerializeByMemcpy
    {
        public Vector3 Origin;
        public Vector2 Offset;
        public double BurstAt;
        public bool Enraged;
        public bool Active => Offset != Vector2.zero;
        public Vector3 Destination => Origin + (Vector3)Offset;
    }

    private readonly NetworkVariable<Flight> _replicated = new();
    private Flight _local;
    private SpriteRenderer _core;
    private TrailRenderer _trail;
    private Vector3 _normalScale;

    private Flight Current => IsSpawned ? _replicated.Value : _local;
    internal bool Active => Current.Active;

    /// <summary>분열 지점까지의 거리에 따라 비행 시간을 정한다.</summary>
    internal static float Duration(Vector2 offset) => Mathf.Clamp(offset.magnitude / 14f + .32f, .6f, 1.2f);

    // 외부 호출과 상태 변경
    /// <summary>점액탄의 경로를 고정하고 남은 비행 시간으로 분열 시각을 정한다.</summary>
    internal void Launch(Vector3 origin, Vector2 offset, double remaining, bool enraged)
    {
        _local = new Flight
        {
            Origin = origin,
            Offset = offset,
            Enraged = enraged,
            BurstAt = FieldSimulationTime.Seconds(this) + remaining
        };
        if (IsSpawned) _replicated.Value = _local;
    }

    /// <summary>롤백할 때만 비행 중인 탄과 점액 지대의 위치 및 만료 시각을 새 개체에 전달합니다.</summary>
    /// <returns>기존 장면의 참조 없이 값으로 복사한 상태를 서버와 클라이언트에 반영하는 동작입니다.</returns>
    internal System.Action<SlimeQueenSplitGel> CaptureRollback()
    {
        Flight flight = _local;
        PoolState pools = _pools;
        return gel =>
        {
            gel._local = flight;
            gel._pools = pools;
            if (!gel.IsSpawned) return;
            gel._replicated.Value = flight;
            gel._sharedPools.Value = pools;
        };
    }

    /// <summary>분열 시각에 도달하면 한 번만 분열 지점과 진행 방향을 반환한다.</summary>
    internal bool TryBurst(double now, out Vector3 center, out Vector2 direction)
    {
        center = _local.Destination;
        direction = _local.Offset.normalized;
        if (!_local.Active || now < _local.BurstAt) return false;
        Cancel();
        return true;
    }

    /// <summary>분열 전 점액탄의 비행 상태를 해제한다.</summary>
    internal void Cancel()
    {
        _local = default;
        if (IsSpawned && IsServer) _replicated.Value = default;
        Hide();
    }

    // 분열 연출
    /// <summary>점액탄이 분열한 위치에 파편 연출을 요청한다.</summary>
    internal void PlayBurst(Vector3 center)
    {
        if (IsSpawned) PlayBurstRpc(center);
        else ShowBurst(center);
    }

    /// <summary>서버가 전달한 분열 위치에서 파편 연출을 재생한다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayBurstRpc(Vector3 center) => ShowBurst(center);

    /// <summary>퀸의 점액 파편을 분열 지점에 표시한다.</summary>
    private void ShowBurst(Vector3 center)
    {
        Hide();
        GetComponent<SlimeMidbossVisual>().SplashOnSplit(center);
    }

    // 비행 연출과 정리
    /// <summary>분열 시각에 맞춰 점액탄의 비행 위치와 잔상을 갱신한다.</summary>
    private void LateUpdate()
    {
        DrawPools();
        Flight flight = Current;
        if (!flight.Active)
        {
            Hide();
            return;
        }
        if (_core == null) CreateVisuals();
        float remaining = (float)(flight.BurstAt - FieldSimulationTime.Seconds(this));
        // 분열 시각까지 계속 이동하고, 도착 직전에 진행 방향으로 살짝 눌린다.
        float travel = Mathf.InverseLerp(Duration(flight.Offset), 0f, remaining);
        float impact = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.1f, 0f, remaining));
        float angle = Mathf.Atan2(flight.Offset.y, flight.Offset.x) * Mathf.Rad2Deg;
        _core.transform.SetPositionAndRotation(Vector3.Lerp(flight.Origin, flight.Destination, travel),
            Quaternion.Euler(0f, 0f, angle - 90f));
        float size = flight.Enraged ? 2f : 1.35f;
        _core.transform.localScale = Vector3.Scale(_normalScale,
            new Vector3(1f + .55f * impact, 1f - .225f * impact, 1f) * size);
        if (!_core.gameObject.activeSelf)
        {
            _core.gameObject.SetActive(true);
            _trail.Clear();
        }
    }

    /// <summary>충돌 판정 없이 비행 모습을 그릴 본체와 잔상을 준비한다.</summary>
    private void CreateVisuals()
    {
        // 비행 스프라이트와 잔상만 복제해 분열 전에 충돌 피해가 발생하지 않도록 한다.
        _core = Instantiate(flightVisual, transform, false);
        _core.gameObject.SetActive(false);
        _core.GetComponent<Animator>().enabled = false;
        _trail = _core.GetComponentInChildren<TrailRenderer>(true);
        Vector3 scale = flightVisual.transform.lossyScale;
        Vector3 parent = transform.lossyScale;
        _normalScale = new Vector3(scale.x / parent.x, scale.y / parent.y, 1f);
        _core.sortingOrder++;
    }

    /// <summary>분열 전 점액탄과 잔상을 숨긴다.</summary>
    private void Hide()
    {
        if (_core != null && _core.gameObject.activeSelf) _core.gameObject.SetActive(false);
    }

    /// <summary>네트워크에서 제거될 때 비행과 점액 지대를 정리한다.</summary>
    public override void OnNetworkDespawn()
    {
        Cancel();
        ClearPools();
        base.OnNetworkDespawn();
    }
}
