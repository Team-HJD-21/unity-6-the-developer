// EncounterSceneConfiguration이 매치를 연결하기 전에 현재 스테이지의 중간보스와 일반 분대 설정을 조회합니다.
// 스테이지마다 같은 이름의 에셋을 하나씩 두고, 설정이 없는 씬은 다른 스테이지의 분대를 사용하지 않습니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using UnityEngine;

/// <summary>중간보스 분대와 단계별 일반 분대를 지정합니다. 처치 이력은 Core의 매치 진행 상태에서만 읽습니다.</summary>
[CreateAssetMenu(fileName = "StageEncounterSettings", menuName = "The Developer/Enemy/Stage Encounter Settings")]
public sealed class StageEncounterSettings : ScriptableObject
{
    private const string ResourcesFolder = "Spawning/StageSettings";

    [Header("중간보스 분대 설정")]
    [Tooltip("33% 이벤트에서 일반 스폰 지점에 한 세트 전원을 생성할 분대입니다. 비워 두면 분대 요청을 거절합니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad33;
    [Tooltip("66% 이벤트에 사용할 분대입니다. 비워 두면 33% 분대나 일반 적으로 대체하지 않습니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad66;

    [Header("일반 자동 편성 해금")]
    [Tooltip("처음부터 허용할 일반 분대입니다. 세 목록이 모두 비어 있으면 카탈로그의 일반 분대를 제한하지 않습니다.")]
    [SerializeField] private EnemySquadPreset[] startingSquads = Array.Empty<EnemySquadPreset>();
    [Tooltip("33% 중간보스 분대를 전원 처치한 뒤 시작 목록에 추가할 분대입니다.")]
    [SerializeField] private EnemySquadPreset[] afterFirstBossSquads = Array.Empty<EnemySquadPreset>();
    [Tooltip("66% 중간보스 분대를 전원 처치한 뒤 이전 목록에 추가할 분대입니다.")]
    [SerializeField] private EnemySquadPreset[] afterSecondBossSquads = Array.Empty<EnemySquadPreset>();

    /// <summary>자동 편성 요청마다 현재 진행 상태로 허용 목록을 다시 만들어 체크포인트 복원 결과도 반영합니다.</summary>
    /// <param name="progress">현재 매치에서 각 중간보스 분대를 전원 처치했는지 나타냅니다. 없으면 시작 목록만 사용합니다.</param>
    /// <returns>중복을 제거한 누적 분대 목록입니다. 세 목록 모두 미설정인 경우에만 제한이 없음을 뜻하는 null을 반환합니다.</returns>
    public IReadOnlyCollection<EnemySquadPreset> GetUnlockedSquads(StageProgressSnapshot progress)
    {
        if (startingSquads.Length == 0 && afterFirstBossSquads.Length == 0 && afterSecondBossSquads.Length == 0)
            return null;

        var unlocked = new HashSet<EnemySquadPreset>(startingSquads);
        if (progress?.FirstFieldBossDefeated == true)
            unlocked.UnionWith(afterFirstBossSquads);
        if (progress?.SecondFieldBossDefeated == true)
            unlocked.UnionWith(afterSecondBossSquads);
        return unlocked;
    }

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
