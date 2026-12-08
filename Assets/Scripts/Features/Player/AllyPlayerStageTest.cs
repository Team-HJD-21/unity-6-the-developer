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
public sealed class AllyPlayerStageTest : MonoBehaviour
{
    [SerializeField] private AllyPlayerBrain _allyPrefab;
    [SerializeField] private PlayerStart _allyStart;
    private LocalPlayerActorSpawner _spawner;
    private AllyPlayerBrain _ally;
    private IRandomSource _combatRandom;
    private System.IDisposable _combatRandomBinding;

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
        GUI.Box(new Rect(Screen.width - 232, 72, 220, 28), $"ALLY AI  /  {_ally.CurrentGoal}");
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
    }
}
