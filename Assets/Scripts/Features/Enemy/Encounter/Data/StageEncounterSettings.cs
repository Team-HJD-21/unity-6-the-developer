// EncounterSceneConfiguration이 매치를 연결하기 전에 현재 스테이지의 중간보스 분대를 한 번 조회합니다.
// 스테이지마다 같은 이름의 에셋을 하나씩 두고, 설정이 없는 씬은 다른 스테이지의 분대를 사용하지 않습니다.
using UnityEngine;

/// <summary>스테이지별 점유율 이벤트에서 사용할 분대 참조입니다. 발생 조건과 생성 이력은 보관하지 않습니다.</summary>
[CreateAssetMenu(fileName = "StageEncounterSettings", menuName = "The Developer/Enemy/Stage Encounter Settings")]
public sealed class StageEncounterSettings : ScriptableObject
{
    private const string ResourcesFolder = "Spawning/StageSettings";

    [Header("중간보스 분대 설정")]
    [Tooltip("33% 이벤트에서 일반 스폰 지점에 한 세트 전원을 생성할 분대입니다. 비워 두면 분대 요청을 거절합니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad33;
    [Tooltip("66% 이벤트에 사용할 분대입니다. 비워 두면 33% 분대나 일반 적으로 대체하지 않습니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad66;

    public EnemySquadPreset FieldBossSquad33 => fieldBossSquad33;
    public EnemySquadPreset FieldBossSquad66 => fieldBossSquad66;

    /// <summary>전달받은 스테이지 키와 같은 이름의 설정만 조회합니다. 키를 결정하는 쪽에서 씬과 StageId를 구분합니다.</summary>
    /// <param name="stageKey">Resources/Spawning/StageSettings 아래에 있는 설정 에셋의 확장자를 제외한 이름입니다.</param>
    /// <returns>해당 스테이지의 설정입니다. 키가 비어 있거나 경로를 포함하거나 에셋이 없으면 null입니다.</returns>
    public static StageEncounterSettings Load(string stageKey)
    {
        if (string.IsNullOrWhiteSpace(stageKey) || stageKey.Contains('/') || stageKey.Contains('\\'))
            return null;

        return Resources.Load<StageEncounterSettings>($"{ResourcesFolder}/{stageKey}");
    }
}
