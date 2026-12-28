// Core가 매치 시작 전에 호출하면 이 씬의 생성기와 환경 설정을 연결하고 스테이지별 분대를 조회합니다.
// 씬 전환 후에도 같은 연결부를 사용할 수 있으므로 설정이 없으면 이전 분대 참조를 지웁니다.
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
    [Header("기존 단일 개체 요청 설정")]
    [SerializeField] private EnemyDefinition fieldBoss33;
    [SerializeField] private EnemyDefinition fieldBoss66;
    [Tooltip("같은 Scene의 복수 진입점. RegionSceneBinding의 점유 제외 영역 안에 배치합니다.")]
    [SerializeField] private Transform[] fieldBossEntrances = Array.Empty<Transform>();
    public EnemySpawnExecutor SpawnExecutor => spawnExecutor;

    // 추가 로드 중에는 활성 씬이 이전 스테이지일 수 있습니다. Core가 고유 StageId를 전달하면 이 키만 교체합니다.
    private string StageSettingsKey => gameObject.scene.name;

    /// <summary>
    /// 기존 단일 개체 요청에는 씬의 적 정의와 진입점을 전달하고 분대 요청에는 스테이지 설정을 전달합니다.
    /// </summary>
    /// <param name="consumer">현재 매치의 생성기와 분대 설정을 받을 Encounter 연결부입니다.</param>
    /// <exception cref="InvalidOperationException">현재 씬에 활성화된 생성기가 지정되지 않았습니다.</exception>
    /// <exception cref="ArgumentException">요청을 받은 연결부가 Enemy 씬 설정을 지원하지 않습니다.</exception>
    public void ConfigureEncounter(IEncounterMatchConsumer consumer)
    {
        if (spawnExecutor == null || !spawnExecutor.isActiveAndEnabled || spawnExecutor.gameObject.scene != gameObject.scene)
            throw new InvalidOperationException("Assign one active Enemy executor owned by this Scene.");
        if (!(consumer is EncounterSceneBinding launcher))
            throw new ArgumentException("The current Enemy consumer does not support this configuration.", nameof(consumer));
        var settings = StageEncounterSettings.Load(StageSettingsKey);
        launcher.ConfigureScene(spawnExecutor, environmentProfile, additionalSpawnWarning);
        launcher.ConfigureFieldBosses(fieldBoss33, fieldBoss66, fieldBossEntrances,
            settings?.FieldBossSquad33, settings?.FieldBossSquad66);
    }
}
