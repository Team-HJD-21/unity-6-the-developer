// SpawnPoint 복제/추가/비활성/제거와 Scene 경계를 검증합니다.
// 실제 적 생성 없이 등록과 ID 정책만 좁게 확인합니다.
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Domain;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 씬을 다시 탐색할 때 등록 목록과 ID 조회 결과가 일치하는지 검사합니다.
/// </summary>
public sealed class SpawnPointRegistrationTests
{
    private Scene _scene;

    [SetUp]
    public void SetUp()
    {
        // Test Runner의 이름 없는 초기 씬에는 기본 카메라가 있어도 다른 씬을 추가할 수 없습니다.
        // 수정되지 않은 초기 씬만 교체하고, 저장된 씬은 그대로 유지합니다.
        var current = SceneManager.GetActiveScene();
        bool isUntitledScene = SceneManager.sceneCount == 1 && string.IsNullOrEmpty(current.path) && !current.isDirty;
        _scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,
            isUntitledScene ? NewSceneMode.Single : NewSceneMode.Additive);
    }

    [TearDown]
    public void TearDown()
    {
        if (!_scene.IsValid() || !_scene.isLoaded) return;
        if (SceneManager.sceneCount == 1)
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        else
            EditorSceneManager.CloseScene(_scene, true);
    }

    [Test]
    public void Registry_RepairsDuplicateAndEmptyIds_WithoutChangingValidOriginal()
    {
        SpawnPoint original = Point("Original", "EncounterLeft");
        SpawnPoint duplicate = Object.Instantiate(original);
        SceneManager.MoveGameObjectToScene(duplicate.gameObject, _scene);
        SpawnPoint empty = Point("Empty", "");
        var registry = new SpawnPointRegistry();
        registry.Initialize(new[] { original, duplicate, empty, original, null });
        Assert.That(registry.GetRegisteredSpawnPoints().Count, Is.EqualTo(3));
        Assert.That(original.SpawnPointId, Is.EqualTo("EncounterLeft"));
        string duplicateId = duplicate.SpawnPointId;
        string emptyId = empty.SpawnPointId;
        Assert.That(new[] { original.SpawnPointId, duplicateId, emptyId }.Distinct().Count(), Is.EqualTo(3));
        registry.Initialize(new[] { empty, duplicate, original });
        Assert.That(duplicate.SpawnPointId, Is.EqualTo(duplicateId));
        Assert.That(empty.SpawnPointId, Is.EqualTo(emptyId));
        Assert.That(registry.TryGetSpawnPoint(duplicateId, out SpawnPoint resolved), Is.True);
        Assert.That(resolved, Is.SameAs(duplicate));
    }

    [Test]
    public void Executor_DiscoversAllSceneRootsAndLateCopies_WithoutForeignScene()
    {
        var ownerObject = new GameObject("Executor");
        SceneManager.MoveGameObjectToScene(ownerObject, _scene);
        EnemySpawnExecutor executor = ownerObject.AddComponent<EnemySpawnExecutor>();
        SpawnPoint first = Point("First", "First");
        first.transform.SetParent(ownerObject.transform);
        SpawnPoint standalone = Point("Standalone", "Standalone");
        SpawnPoint inactive = Point("Inactive", "Inactive");
        inactive.gameObject.SetActive(false);
        Assert.That(executor.SpawnPointList.GetRegisteredSpawnPoints().Count, Is.EqualTo(3));
        Assert.That(executor.SpawnPointList.GetAvailableSpawnPoints().Count, Is.EqualTo(2));

        SpawnPoint clone = Object.Instantiate(first);
        clone.transform.SetParent(null);
        SceneManager.MoveGameObjectToScene(clone.gameObject, _scene);
        Assert.That(executor.SpawnPointList.GetRegisteredSpawnPoints().Count, Is.EqualTo(4));
        Assert.That(clone.SpawnPointId, Is.Not.EqualTo(first.SpawnPointId));
        inactive.gameObject.SetActive(true);
        Assert.That(executor.SpawnPointList.GetAvailableSpawnPoints().Count, Is.EqualTo(4));
        Object.DestroyImmediate(standalone.gameObject);
        Assert.That(executor.SpawnPointList.GetRegisteredSpawnPoints().Count, Is.EqualTo(3));

        var otherOwnerObject = new GameObject("Other Executor");
        SceneManager.MoveGameObjectToScene(otherOwnerObject, _scene);
        otherOwnerObject.AddComponent<EnemySpawnExecutor>();
        SpawnPoint owned = Point("Other owned", "OtherOwned");
        owned.transform.SetParent(otherOwnerObject.transform);
        Assert.That(executor.SpawnPointList.GetRegisteredSpawnPoints(), Has.Member(owned));

        Scene otherScene = EditorSceneManager.NewPreviewScene();
        try
        {
            SceneManager.MoveGameObjectToScene(clone.gameObject, otherScene);
            Assert.That(executor.SpawnPointList.GetRegisteredSpawnPoints(), Has.No.Member(clone));
        }
        finally { EditorSceneManager.ClosePreviewScene(otherScene); }
    }

    [Test]
    public void Authoring_NormalizesCopiedIds_PreservesOriginalAndSerializesNewId()
    {
        SpawnPoint original = Point("Original", "EncounterRight");
        SpawnPointAuthoringIds.NormalizeScene(_scene);
        SpawnPoint clone = Object.Instantiate(original);
        SceneManager.MoveGameObjectToScene(clone.gameObject, _scene);
        Assert.That(SpawnPointAuthoringIds.NormalizeScene(_scene), Is.EqualTo(1));
        Assert.That(original.SpawnPointId, Is.EqualTo("EncounterRight"));
        Assert.That(clone.SpawnPointId, Is.Not.EqualTo(original.SpawnPointId));
        Assert.That(new SerializedObject(clone).FindProperty("spawnPointId").stringValue,
            Is.EqualTo(clone.SpawnPointId));
        Assert.That(SpawnPointAuthoringIds.NormalizeScene(_scene), Is.Zero);
    }

    /// <summary>목록과 순서가 같아도 제작자가 변경한 ID가 임시 ID를 대체해야 합니다.</summary>
    [Test]
    public void AuthoringEdit_OverridesTemporaryRegistrationId()
    {
        SpawnPoint original = Point("Original", "Repeated");
        SpawnPoint clone = Object.Instantiate(original);
        SceneManager.MoveGameObjectToScene(clone.gameObject, _scene);
        var registry = new SpawnPointRegistry();
        registry.Initialize(new[] { original, clone });
        string previousId = clone.SpawnPointId;
        SetId(clone, "AuthoredClone");
        Assert.That(clone.SpawnPointId, Is.EqualTo("AuthoredClone"));
        Assert.That(registry.TryGetSpawnPoint(previousId, out _), Is.False);
        registry.Initialize(new[] { original, clone });
        Assert.That(registry.TryGetSpawnPoint(previousId, out _), Is.False);
        Assert.That(registry.TryGetSpawnPoint("AuthoredClone", out var resolved), Is.True);
        Assert.That(resolved, Is.SameAs(clone));
    }

    /// <summary>대소문자가 다른 ID를 구분하며 비활성 지점도 조회합니다. 교체와 등록 해제 후에는 이전 지점을 반환하지 않습니다.</summary>
    [Test]
    public void Registry_IndexesInactivePointsAndReplacesRemovedEntries()
    {
        var registry = new SpawnPointRegistry();
        var first = Point("First", "Lane");
        var inactive = Point("Inactive", "lane");
        inactive.gameObject.SetActive(false);
        registry.Initialize(new[] { first, inactive });
        Assert.That(registry.TryGetSpawnPoint("Lane", out var resolved), Is.True);
        Assert.That(resolved, Is.SameAs(first));
        Assert.That(registry.TryGetSpawnPoint("lane", out resolved), Is.True);
        Assert.That(resolved, Is.SameAs(inactive));
        Assert.That(resolved.CanSpawnEnemies, Is.False);

        var replacement = Point("Replacement", "Lane");
        registry.Initialize(new[] { replacement });
        Assert.That(registry.TryGetSpawnPoint("Lane", out resolved), Is.True);
        Assert.That(resolved, Is.SameAs(replacement));
        Assert.That(registry.TryGetSpawnPoint("lane", out resolved), Is.False);
        Assert.That(resolved, Is.Null);
        registry.Initialize(null);
        Assert.That(registry.TryGetSpawnPoint("Lane", out _), Is.False);
    }

    /// <summary>지점이 파괴된 직후에는 다음 씬 탐색 전이라도 파괴된 Unity 객체를 호출자에게 전달하지 않습니다.</summary>
    [Test]
    public void Registry_RejectsDestroyedPointsAndInvalidIds()
    {
        var registry = new SpawnPointRegistry();
        var point = Point("Destroyed", "Lane");
        registry.Initialize(new[] { point });
        Object.DestroyImmediate(point.gameObject);
        Assert.That(registry.TryGetSpawnPoint("Lane", out var resolved), Is.False);
        Assert.That(resolved, Is.Null);
        Assert.That(registry.TryGetSpawnPoint(null, out _), Is.False);
        Assert.That(registry.TryGetSpawnPoint("", out _), Is.False);
    }

    private SpawnPoint Point(string name, string id)
    {
        var pointObject = new GameObject(name);
        SceneManager.MoveGameObjectToScene(pointObject, _scene);
        SpawnPoint point = pointObject.AddComponent<SpawnPoint>();
        SetId(point, id);
        return point;
    }

    private static void SetId(SpawnPoint point, string id)
    {
        var serialized = new SerializedObject(point);
        serialized.FindProperty("spawnPointId").stringValue = id;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }
}
