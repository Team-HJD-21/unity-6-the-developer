// 스폰 시 서버의 탐지 상태와 이후 변화를 동기화하고, 암살자가 접근할 때는 눈빛 시작만 별도로 알립니다.
// 원격 화면은 추적 대상이나 거리를 받지 않아도 StealthEnemyVisual에서 같은 길이의 눈빛을 재생합니다.
using Unity.Netcode;
using UnityEngine;

/// <summary>서버가 정한 탐지 상태와 접근 연출을 각각 EnemyDetection과 StealthEnemyVisual에 전달합니다.</summary>
[RequireComponent(typeof(NetworkObject), typeof(EnemyDetection))]
public sealed class EnemyNetworkDetection : NetworkBehaviour
{

    [Header("참조")]
    [SerializeField] private EnemyDetection enemyDetection;
    private readonly NetworkVariable<bool> _isDetected = new(
        false,
        NetworkVariableReadPermission.Everyone,
        NetworkVariableWritePermission.Server);

    // Unity 생명주기

    /// <summary>동기화할 로컬 탐지 상태 컴포넌트를 연결한다.</summary>
    private void Awake()
    {
        if (enemyDetection == null)
            enemyDetection = GetComponent<EnemyDetection>();
    }

    /// <summary>
    /// 서버는 탐지 변화를 발행하고 클라이언트는 동기화된 현재 상태와 이후 변화를 반영한다.
    /// </summary>
    public override void OnNetworkSpawn()
    {
        if (IsServer)
        {
            enemyDetection.DetectionChanged += OnDetectionChanged;
            PublishDetectionState(enemyDetection.IsDetected);
        }
        else
        {
            _isDetected.OnValueChanged += OnNetworkDetectionChanged;
            enemyDetection.ApplyDetectionState(_isDetected.Value);
        }
    }

    /// <summary>
    /// 탐지 이벤트와 NetworkVariable 구독을 해제한다.
    /// </summary>
    public override void OnNetworkDespawn()
    {
        enemyDetection.DetectionChanged -= OnDetectionChanged;
        _isDetected.OnValueChanged -= OnNetworkDetectionChanged;
        base.OnNetworkDespawn();
    }

    /// <summary>서버에서 포착 연출을 시작할 때만 원격 화면에 알립니다. 뒤늦게 접속한 플레이어에게는 재생하지 않습니다.</summary>
    internal void NotifyApproachGlint()
    {
        if (IsSpawned && IsServer)
            PlayApproachGlintRpc();
    }

    // [내부 처리]

    /// <summary>호스트는 이미 재생했으므로 원격 화면에서만 눈빛을 켭니다. 탐지 여부는 바꾸지 않습니다.</summary>
    [Rpc(SendTo.NotServer, InvokePermission = RpcInvokePermission.Server)]
    private void PlayApproachGlintRpc()
    {
        if (TryGetComponent(out StealthEnemyVisual visual) && visual.isActiveAndEnabled)
            visual.PlayApproachGlint();
    }

    /// <summary>서버에서 관측한 탐지 변화를 동기화 값에 전달한다.</summary>
    private void OnDetectionChanged(bool detected)
    {
        PublishDetectionState(detected);
    }

    /// <summary>서버의 탐지 상태가 바뀐 경우에만 네트워크 값을 갱신한다.</summary>
    private void PublishDetectionState(bool detected)
    {
        if (!IsSpawned || !IsServer)
            return;

        if (_isDetected.Value != detected)
            _isDetected.Value = detected;
    }

    /// <summary>클라이언트가 수신한 탐지 상태를 로컬 탐지 컴포넌트에 적용한다.</summary>
    private void OnNetworkDetectionChanged(bool previous, bool current)
    {
        enemyDetection.ApplyDetectionState(current);
    }
}
