// EnemyTest 창에 시험 구역을 제공하고 에디터에서 로컬 플레이어가 생성될 때 보스전 기준 속도를 적용합니다.
using UnityEngine;
#if UNITY_EDITOR
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
#endif

/// <summary>출현 지점과 표적을 묶어 표시하고 EnemyTest의 로컬 플레이어에만 시험 조건을 설정합니다.</summary>
[DisallowMultipleComponent]
public sealed class EnemyTestArea : MonoBehaviour
#if UNITY_EDITOR
    , ILocalPlayerActorConsumer
#endif
{
    [SerializeField] private SpawnPoint spawnPoint;
    [SerializeField] private TargetableComponent initialTarget;
    [SerializeField] private Vector2 areaSize = new(28f, 20f);
    public SpawnPoint SpawnPoint => spawnPoint;
    public TargetableComponent InitialTarget => initialTarget;

#if UNITY_EDITOR
    // 스탯과 감속 효과가 적용되기 전의 기본 이동 속도입니다. 단위는 초당 월드 유닛입니다.
    private const float TestPlayerMoveSpeed = 14.5f;

    /// <summary>씬 조립부가 생성한 로컬 플레이어의 기본 속도만 변경하고 공용 프리팹은 유지합니다.</summary>
    /// <param name="matchId">씬 조립부에서 확인한 매치 식별자입니다.</param>
    /// <param name="playerId">로컬 참가자의 식별자입니다.</param>
    /// <param name="actor">이번 매치에서 생성한 로컬 플레이어 인스턴스입니다.</param>
    void ILocalPlayerActorConsumer.BindLocalActor(MatchId matchId, PlayerId playerId, GameObject actor)
    {
        if (!Application.isPlaying || gameObject.scene.path != "Assets/Scenes/Tests/EnemyTest.unity" ||
            actor == null || actor.scene != gameObject.scene ||
            !actor.TryGetComponent<PlayerMovement>(out var movement) || movement.BaseMoveSpeed == TestPlayerMoveSpeed)
            return;

        // 모든 시험 구역이 같은 플레이어를 전달받으므로 첫 구역에서만 인스턴스 값을 바꿉니다.
        using var serializedMovement = new SerializedObject(movement);
        var speed = serializedMovement.FindProperty("moveSpeed");
        if (speed == null)
        {
            Debug.LogWarning("플레이어 이동 속도 필드를 찾지 못해 기존 속도로 시험을 계속합니다.", movement);
            return;
        }
        speed.floatValue = TestPlayerMoveSpeed;
        serializedMovement.ApplyModifiedPropertiesWithoutUndo();
    }

    // 플레이어 참조를 보관하지 않으며 매치 종료 시 인스턴스는 씬 조립부에서 정리합니다.
    void ILocalPlayerActorConsumer.PrepareLocalActor(MatchId matchId, PlayerId playerId) { }
    void ILocalPlayerActorConsumer.UnbindLocalActor(MatchId matchId) { }
#endif

    private void OnDrawGizmos()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireCube(transform.position, new Vector3(areaSize.x, areaSize.y, 0f));
        if (spawnPoint != null && initialTarget != null)
            Gizmos.DrawLine(spawnPoint.Position, initialTarget.transform.position);
#if UNITY_EDITOR
        UnityEditor.Handles.Label(transform.position + Vector3.up * (areaSize.y * 0.5f), name);
#endif
    }
}
