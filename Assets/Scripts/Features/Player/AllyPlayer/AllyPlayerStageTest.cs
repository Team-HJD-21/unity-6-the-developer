using System.Collections;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>Stage 1 테스트 사본에만 기존 Match와 함께 움직이는 AI를 추가합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(InitialStageCompositionRoot))]
// 전술 HUD가 지도 설정을 읽기 전에 테스트 씬용 스타일을 연결합니다.
[DefaultExecutionOrder(-251)]
public sealed class AllyPlayerStageTest : MonoBehaviour
{
    [SerializeField] private AllyPlayerBrain _allyPrefab;
    [SerializeField] private PlayerStart _allyStart;
    private LocalPlayerActorSpawner _spawner;
    private AllyPlayerBrain _ally;
    private IRandomSource _combatRandom;
    private System.IDisposable _combatRandomBinding;
    private TacticalHudStyle _testHudStyle;

    private void Awake()
    {
        var scene = gameObject.scene;
        foreach (var root in scene.GetRootGameObjects())
        {
            var tactical = root.GetComponentInChildren<TacticalCommandController>(true);
            if (tactical == null || tactical.Style == null) continue;

            // Stage 1의 최신 지도 텍스처와 좌표는 공유하고 씬 경로만 테스트 사본에 맞춥니다.
            _testHudStyle = Instantiate(tactical.Style);
            _testHudStyle.TerrainScene = scene.path;
            tactical.Style = _testHudStyle;
            break;
        }
    }

    private IEnumerator Start()
    {
        if (_allyPrefab == null)
        {
            Debug.LogError("스테이지 테스트에 아군 플레이어 프리팹을 연결하세요.", this);
            yield break;
        }

        var stage = GetComponent<InitialStageCompositionRoot>();
        var regions = stage.RegionBinding;
        // AI는 조립이 끝난 Host의 필드 시계와 점유 상태를 읽습니다.
        while (stage.MatchCoordinator?.IsGameplayRunning != true || stage.FieldTime == null ||
               regions?.Source?.Snapshot == null) yield return null;

        var app = FindFirstObjectByType<AppRoot>();
        _spawner = new LocalPlayerActorSpawner(_allyPrefab.gameObject, transform, app.PresentationRandom);
        var actor = _spawner.Spawn(new PlayerId("stage-1-ally-test"), _allyStart);
        actor.name = "Ally Player";
        FieldSimulationActor.Attach(actor, stage.FieldTime, stage.MatchCoordinator.GameplayCancellation,
            destroyOnCompletion: true);
        if (stage.Random?.IsAvailable == true)
            _combatRandomBinding = RandomBinding.Bind(stage.Random, "player/ally-strafe", ref _combatRandom);
        _ally = actor.GetComponent<AllyPlayerBrain>();
        _ally.BindStage(regions.Source, regions.ControlUnit, _allyStart.transform, _combatRandom);
    }

    private void OnGUI()
    {
        if (_ally == null) return;
        GUI.Box(new Rect(12, 12, 220, 28), $"ALLY AI  /  {_ally.CurrentGoal}");
        var camera = CameraManager.Current?.OutputCamera ?? Camera.main;
        if (camera == null) return;
        Vector3 position = camera.WorldToScreenPoint(_ally.transform.position + Vector3.up * 1.45f);
        if (position.z > 0 && position.x >= 0 && position.x <= Screen.width && position.y >= 0 && position.y <= Screen.height)
            GUI.Box(new Rect(position.x - 36, Screen.height - position.y - 20, 72, 20), "ALLY AI");
    }

    private void OnDestroy()
    {
        _combatRandomBinding?.Dispose();
        _spawner?.Dispose();
        if (_testHudStyle != null) Destroy(_testHudStyle);
    }
}
