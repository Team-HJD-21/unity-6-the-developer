// 분대가 플레이어를 탐색할 때 개별 몬스터의 감지 원과 플레이어 몸체 사이의 거리를 검사합니다.
// 이동 판단과 어그로 유지 검사도 같은 감지 원을 사용하되 기존대로 타깃의 기준점을 비교합니다.
using UnityEngine;

/// <summary>프리팹의 감지 범위를 월드 좌표로 변환해 분대와 이동 컨트롤러에 판정 결과를 제공합니다.</summary>
// EnemyHitDeathVisual이 재사용할 충돌 상태를 저장하기 전에 설정용 원을 끕니다.
[DefaultExecutionOrder(-100)]
[DisallowMultipleComponent]
[RequireComponent(typeof(CircleCollider2D))]
public sealed class EnemyPlayerSensor : MonoBehaviour
{
    [SerializeField] private EnemyController enemyController;

    // 감지 원의 반경과 오프셋은 프리팹 설정을 그대로 읽고 물리 접촉은 생성하지 않습니다.
    private CircleCollider2D _sensorCollider;
    private Transform _sensorTransform;
    private EnemyNetworkController _networkController;

    /// <summary>에디터에서 센서를 추가하면 범위 설정용 원을 비활성화하고 소속 몬스터를 연결합니다.</summary>
    private void Reset()
    {
        GetComponent<CircleCollider2D>().enabled = false;
        enemyController = GetComponentInParent<EnemyController>();
    }

    /// <summary>기존 프리팹에서도 감지 트리거를 끄고 반복 검사에 필요한 참조를 저장합니다.</summary>
    private void Awake()
    {
        _sensorCollider = GetComponent<CircleCollider2D>();
        _sensorCollider.enabled = false;
        _sensorTransform = transform;
        _networkController = GetComponentInParent<EnemyNetworkController>();

        if (enemyController == null)
            enemyController = GetComponentInParent<EnemyController>();
    }

    /// <summary>분대 대표가 탐색할 때 행동 권한이 있는 구성원의 감지 원과 플레이어 몸체를 비교합니다.</summary>
    /// <param name="player">분대가 공격 가능 여부를 확인한 플레이어입니다.</param>
    /// <returns>같은 씬에서 감지 가능한 몸체의 가장자리가 원에 닿거나 겹치면 true입니다.</returns>
    internal bool CanDetectPlayer(TargetableComponent player)
    {
        if (!isActiveAndEnabled || _sensorCollider == null || enemyController == null ||
            !enemyController.isActiveAndEnabled || _networkController == null ||
            !_networkController.CanExecuteBehavior || player.gameObject.scene != gameObject.scene)
            return false;

        GetDetectionArea(out Vector2 center, out float radiusSquared);
        int sensorLayer = gameObject.layer;
        var bodies = player.PlayerColliders;
        for (int i = 0; i < bodies.Count; i++)
        {
            Collider2D body = bodies[i];
            // 발과 같은 레이어에 있는 은신 탐지용 트리거는 몸체가 아니므로 감지 거리에 포함하지 않습니다.
            if (body == null || !body.isActiveAndEnabled || body.isTrigger ||
                Physics2D.GetIgnoreLayerCollision(sensorLayer, body.gameObject.layer) ||
                (body.excludeLayers.value & (1 << sensorLayer)) != 0)
                continue;

            Rigidbody2D rigidbody = body.attachedRigidbody;
            if (rigidbody != null && (!rigidbody.simulated || (rigidbody.excludeLayers.value & (1 << sensorLayer)) != 0))
                continue;

            if ((body.ClosestPoint(center) - center).sqrMagnitude <= radiusSquared)
                return true;
        }

        return false;
    }

    /// <summary>이동 중 현재 타깃의 기준점이 감지 원 안에 있는지 확인합니다.</summary>
    public bool IsTargetInside(Transform target) => IsTargetInside(target, 1f);

    /// <summary>어그로를 유지할 수 있도록 타깃 기준점이 감지 반경의 두 배 이내인지 확인합니다.</summary>
    public bool IsTargetInsideAggroRange(Transform target) => IsTargetInside(target, 2f);

    /// <summary>감지 중심과 월드 반경에 배율을 적용해 대상 위치를 비교합니다.</summary>
    private bool IsTargetInside(Transform target, float radiusMultiplier)
    {
        if (!isActiveAndEnabled || _sensorCollider == null || target == null)
            return false;

        GetDetectionArea(out Vector2 center, out float radiusSquared);
        Vector2 difference = (Vector2)target.position - center;

        return difference.sqrMagnitude <= radiusSquared * radiusMultiplier * radiusMultiplier;
    }

    /// <summary>센서의 오프셋과 현재 월드 스케일을 반영해 감지 원의 중심과 반경 제곱을 계산합니다.</summary>
    private void GetDetectionArea(out Vector2 center, out float radiusSquared)
    {
        center = _sensorTransform.TransformPoint(_sensorCollider.offset);
        Vector3 scale = _sensorTransform.lossyScale;
        float radius = _sensorCollider.radius *
            Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
        radiusSquared = radius * radius;
    }
}
