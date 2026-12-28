// 제작자가 지정한 실제 생성기와 환경 정책을 현재 Scene의 실행 구성으로 전달합니다.
// App의 consumer가 유지돼도 Scene 재로드 뒤에는 새 제작 참조를 사용합니다.
using System;
using TeamHJD.Game.Contracts;
using UnityEngine;
/// <summary>
/// 현재 씬의 생성 실행기와 환경 설정, 점유율별 중간보스 분대를 Encounter 연결부에 전달합니다.
/// </summary>
public sealed class EncounterSceneConfiguration : MonoBehaviour, IEncounterSceneConfiguration
{
    [SerializeField] private EnemySpawnExecutor spawnExecutor;
    [SerializeField] private EncounterEnvironmentProfile environmentProfile;
    [SerializeField] private Sprite additionalSpawnWarning;
    [Header("중간보스 분대 설정")]
    [Tooltip("33% 이벤트에서 일반 스폰 지점에 한 세트 전원을 생성할 분대입니다. 비워 두면 분대 요청을 거절합니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad33;
    [Tooltip("66% 이벤트에 사용할 분대입니다. 비워 두면 33% 분대나 일반 적으로 대체하지 않습니다.")]
    [SerializeField] private EnemySquadPreset fieldBossSquad66;
    [Header("기존 단일 개체 요청 설정")]
    [SerializeField] private EnemyDefinition fieldBoss33;
    [SerializeField] private EnemyDefinition fieldBoss66;
    [Tooltip("같은 Scene의 복수 진입점. RegionSceneBinding의 점유 제외 영역 안에 배치합니다.")]
    [SerializeField] private Transform[] fieldBossEntrances = Array.Empty<Transform>();
    public EnemySpawnExecutor SpawnExecutor => spawnExecutor;
    /// <summary>
    /// 매치 시작 전에 현재 씬의 제작 참조를 연결합니다. 단일 개체 계약과 분대 설정은 독립적으로 전달합니다.
    /// </summary>
    public void ConfigureEncounter(IEncounterMatchConsumer consumer)
    {
        if (spawnExecutor == null || !spawnExecutor.isActiveAndEnabled || spawnExecutor.gameObject.scene != gameObject.scene)
            throw new InvalidOperationException("Assign one active Enemy executor owned by this Scene.");
        if (!(consumer is EncounterSceneBinding launcher))
            throw new ArgumentException("The current Enemy consumer does not support this configuration.", nameof(consumer));
        launcher.ConfigureScene(spawnExecutor, environmentProfile, additionalSpawnWarning);
        launcher.ConfigureFieldBosses(fieldBoss33, fieldBoss66, fieldBossEntrances, fieldBossSquad33, fieldBossSquad66);
    }
}
