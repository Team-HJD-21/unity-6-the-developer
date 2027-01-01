using System.Linq;
using Map;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public sealed class StageWorldBindingTests
{
    [Test]
    public void StageOneKeepsTheFieldDoorAndWeatherSourceWithoutMissingScripts()
    {
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Gameplay/Stage_1.unity");
        try
        {
            var roots = scene.GetRootGameObjects();
            var door = roots.SelectMany(root => root.GetComponentsInChildren<SpaceshipEnter>(true)).Single();
            // 어댑터가 있던 부모와 출입을 처리하는 자식은 서로 다른 오브젝트다.
            var ship = door.GetComponentInParent<Animator>(true);
            Assert.That(ship, Is.Not.Null);
            Assert.That(door.GetComponent<BoxCollider2D>(), Is.Not.Null);
            AssertNoMissingScripts(ship.gameObject);

            var weather = roots.SelectMany(root => root.GetComponentsInChildren<WeatherManager>(true)).Single();
            AssertNoMissingScripts(weather.gameObject);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    [Test]
    public void TutorialLandedSpaceshipHasNoMissingScripts()
    {
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Gameplay/Stage_1_Tutorial.unity");
        try
        {
            // 튜토리얼의 착륙선은 출입구가 없는 별도 지형물이다.
            var ship = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                .Single(item => item.name == "Landed Spaceship");
            Assert.That(ship.GetComponent<PolygonCollider2D>(), Is.Not.Null);
            AssertNoMissingScripts(ship.gameObject);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    private static void AssertNoMissingScripts(GameObject root)
    {
        foreach (var item in root.GetComponentsInChildren<Transform>(true))
            Assert.That(GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(item.gameObject),
                Is.Zero, $"{item.gameObject.scene.path} / {item.name}");
    }
}
