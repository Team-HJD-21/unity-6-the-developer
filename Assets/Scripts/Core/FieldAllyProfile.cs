using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEngine;

/// <summary>
/// AllyPlayerBrain과 같은 Assembly-CSharp에서만 구체 타입을 압니다.
/// Bootstrap은 기존 Ally 프리팹과 전장 연결만 요청하고 행동 정책은 Player가 소유합니다.
/// </summary>
public sealed class FieldAllyProfile : ScriptableObject, IFieldAllyProfile
{
    [SerializeField] private AllyPlayerBrain _prefab;

    public GameObject Prefab => _prefab.gameObject;
    public bool Supports(GameObject actor) => actor != null && actor.TryGetComponent<AllyPlayerBrain>(out _);

    public void Bind(GameObject actor, InitialStageCompositionRoot stage, Transform guard)
    {
        var regions = stage.RegionBinding;
        actor.GetComponent<AllyPlayerBrain>().BindStage(regions.Source, regions.ControlUnit, guard,
            stage.Random.GetStream("player/ally-strafe"));
    }
}
