// Unity EditMode 테스트에서 Stage_1 프리뷰를 한 번 열어 네트워크·스폰·날씨·전술 지도 참조를 검사합니다.
// 배치 실행에서는 이전 씬의 조명을 먼저 제거하고, 검사가 끝나면 프리뷰를 저장하지 않고 닫습니다.
using System.Linq;
using Map;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Stage_1에 저장된 컴포넌트와 각 시스템이 사용하는 씬 참조가 일치하는지 검사합니다.</summary>
public sealed class Stage1EncounterAuthoringTests
{
    private Scene _scene;
    private MonoBehaviour[] _components;

    /// <summary>첫 검사 전에 프리뷰를 열고 비활성 오브젝트를 포함한 검사 대상 컴포넌트를 수집합니다.</summary>
    [OneTimeSetUp]
    public void OpenScene()
    {
        // 이전 검사가 열어 둔 씬과 프리뷰의 전역 조명이 중복 등록되지 않도록 배치 실행에서만 빈 씬으로 교체합니다.
        // 일반 에디터에서는 저장하지 않은 작업을 보존하기 위해 사용자가 열어 둔 씬을 닫지 않습니다.
        if (Application.isBatchMode)
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        _scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Gameplay/Stage_1.unity");
        _components = _scene.GetRootGameObjects()
            .SelectMany(root => root.GetComponentsInChildren<MonoBehaviour>(true))
            .Where(component => component != null).ToArray();
    }

    /// <summary>준비 도중 오류가 발생해도 이 테스트에서 연 프리뷰가 남아 있을 때만 닫습니다.</summary>
    [OneTimeTearDown]
    public void CloseScene()
    {
        if (_scene.IsValid() && _scene.isLoaded)
            EditorSceneManager.ClosePreviewScene(_scene);
    }

    [Test]
    public void Runtime_HasOneExplicitExecutorAndSeparateNetworkOwner()
    {
        var manager = _components.OfType<NetworkManager>().Single();
        var encounter = _components.OfType<EncounterSceneBinding>().Single();
        var executor = _components.OfType<EnemySpawnExecutor>().Single();
        var network = _components.OfType<InitialStageNetworkBinding>().Single();
        var root = _components.OfType<InitialStageCompositionRoot>().Single();
        var config = _components.OfType<EncounterSceneConfiguration>().Single();
        Assert.That(config.SpawnExecutor, Is.SameAs(executor));
        Assert.That(Reference(network, "_manager"), Is.SameAs(manager));
        Assert.That(Reference(root, "_encounterConsumerBehaviour"), Is.SameAs(encounter));
        Assert.That(encounter.gameObject, Is.Not.SameAs(manager.gameObject));
    }

    [Test]
    public void SpawnPoints_PreserveUniqueIdsAndBelongToTheFormalRoot()
    {
        var executor = _components.OfType<EnemySpawnExecutor>().Single();
        var points = _components.OfType<SpawnPoint>().ToArray();
        Assert.That(points, Is.Not.Empty);
        Assert.That(points.All(point => point.transform.IsChildOf(executor.transform)), Is.True);
        Assert.That(points.All(point => !string.IsNullOrWhiteSpace(point.SpawnPointId)), Is.True);
        Assert.That(points.Select(point => point.SpawnPointId).Distinct().Count(), Is.EqualTo(points.Length));
        Assert.That(points.All(point => point.name == "Spawn_" + point.SpawnPointId), Is.True);
        // 지점을 추가해도 개수 제한 없이 발견되어야 하므로 현재 제작 개수를 고정하지 않습니다.
    }

    [Test]
    public void SpawnPoints_CoverTheLastAuthoredRegionBeforeItIsSecured()
    {
        var binding = _components.OfType<RegionSceneBinding>().Single();
        var definition = binding.CaptureInitialDefinition();
        int last = definition.RegionIds.Max();
        var available = _components.OfType<SpawnPoint>().Where(point => point.CanSpawnEnemies);
        Assert.That(available.Any(point => definition.TryGetCellIndex(
            new TeamHJD.Game.Domain.BattlefieldPoint(point.Position.x, point.Position.y), out int cell) &&
            definition.RegionIds[cell] == last), Is.True,
            "이전 구역을 모두 확보해도 마지막 구역에 정규 스폰 후보가 남아야 합니다.");
    }

    [Test]
    public void CameraEffects_KeepAnIntermediateColorTargetAcrossReentry()
    {
        var feature = ScriptableObject.CreateInstance<StageCameraEffectsFeature>();
        try
        {
            feature.Create();
            var pass = typeof(StageCameraEffectsFeature).GetField("_pass",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(feature);
            Assert.That(pass.GetType().GetProperty("requiresIntermediateTexture").GetValue(pass), Is.True,
                "Backbuffer 직접 렌더링으로 바뀌어도 날씨/낮밤 Blit이 생략되면 안 됩니다.");
        }
        finally { Object.DestroyImmediate(feature); }
    }

    [Test]
    public void Camera_HasTheDayNightConsumerAndItsRealSourceMaterial()
    {
        var dayNight = _components.OfType<DayNightShaderApply>().Single();
        var weather = _components.OfType<WeatherManager>().Single();
        Assert.That(dayNight.GetComponent<Camera>().CompareTag("MainCamera"), Is.True);
        Assert.That(Reference(dayNight, "_weatherManager"), Is.SameAs(weather));
        Assert.That(Reference(dayNight, "_dayNightMaterial"),
            Is.SameAs(AssetDatabase.LoadAssetAtPath<Material>("Assets/Shader/DayNight/DayNight.mat")));
    }

    [Test]
    public void Presentation_HasSpawnWarningAndExplicitMapScenery()
    {
        var config = _components.OfType<EncounterSceneConfiguration>().Single();
        var tactical = _components.OfType<TacticalCommandController>().Single();
        Assert.That(Reference(config, "additionalSpawnWarning"), Is.Not.Null);
        Assert.That(tactical.SceneryRenderers, Is.Not.Empty);
        Assert.That(tactical.SceneryRenderers.All(renderer => renderer != null && renderer.gameObject.scene == _scene), Is.True);
        // 옛 카메라 마커를 재생성하지 않고 기존 Grid bounds fallback을 사용합니다.
    }

    private static Object Reference(Object owner, string field)
        => new SerializedObject(owner).FindProperty(field).objectReferenceValue;
}
