using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Map;
using NUnit.Framework;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Tilemaps;

public sealed class FieldEnvironmentAuthoringTests
{
    [Test]
    public void Stage1ResolvesFieldComponentsAndTheirSceneReferences()
    {
        if (Application.isBatchMode) // 이전 테스트가 남긴 전역 조명과 검사할 씬을 분리합니다.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Gameplay/Stage_1.unity");
        try
        {
            var roots = scene.GetRootGameObjects();
            var occlusion = roots.SelectMany(root => root.GetComponentsInChildren<FieldPlayerOcclusion>(true)).Single();
            var shadows = roots.SelectMany(root => root.GetComponentsInChildren<FieldTileShadows>(true)).Single();

            using var occlusionFields = new SerializedObject(occlusion);
            using var shadowFields = new SerializedObject(shadows);
            Assert.That(occlusionFields.FindProperty("_cameraFollow").objectReferenceValue, Is.InstanceOf<MatchCameraFollow>());
            Assert.That(shadowFields.FindProperty("_tilemap").objectReferenceValue, Is.SameAs(occlusion.GetComponent<Tilemap>()));
            Assert.That(shadowFields.FindProperty("_sun").objectReferenceValue, Is.InstanceOf<Light2D>());
            Assert.That(shadowFields.FindProperty("_timeSource").objectReferenceValue, Is.Not.Null);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    [Test]
    public void ExtinguishedTotemSurvivesParentDeactivationWithoutEvaluatingAnInactiveAnimator()
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var warnings = new List<string>();
        void Record(string message, string stack, LogType type)
        {
            if (type == LogType.Warning) warnings.Add(message);
        }

        Application.logMessageReceived += Record;
        try
        {
            var root = new GameObject("Totem", typeof(SpriteRenderer), typeof(Animator));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, scene);
            var animator = root.GetComponent<Animator>();
            var glow = new GameObject("Glow");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(glow, scene);
            glow.transform.SetParent(root.transform);
            var light = glow.AddComponent<FireTotemLight>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FireTotemLight).GetField("strength", flags).SetValue(light, 0f);
            typeof(FireTotemLight).GetField("target", flags).SetValue(light, 0f);
            var enable = typeof(FireTotemLight).GetMethod("OnEnable", flags);
            enable.Invoke(light, null); // 편집 모드에서 소등된 토템의 활성화 순서를 재현합니다.
            Assert.That(animator.enabled, Is.False);
            root.SetActive(false);
            typeof(FireTotemLight).GetMethod("OnDisable", flags).Invoke(light, null);
            Assert.That(animator.enabled, Is.True);
            root.SetActive(true);
            enable.Invoke(light, null);
            Assert.That(animator.enabled, Is.False);
            Assert.That(warnings, Is.Empty);
        }
        finally
        {
            Application.logMessageReceived -= Record;
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    [Test]
    public void InspectorShowsBuiltinSpritesFromBothSheets()
    {
        var defaults = FieldPlayerOcclusionEditor.LoadDefaultSprites();
        var names = defaults.Select(sprite => sprite.name).ToArray();
        Assert.That(names, Does.Contain("Overworld_Trees_0"));
        Assert.That(names, Does.Contain("Overworld_Trees_16"));
        Assert.That(names, Does.Contain("Overworld_Objects_22"));
        Assert.That(names, Does.Contain("Overworld_Objects_51"));
        Assert.That(names, Does.Not.Contain("Overworld_Objects_32"));
        Assert.That(defaults, Is.Unique);
    }

    [Test]
    public void AdditionalOccluderAndBuiltinTilesFadeWhileOtherSpritesStayOpaque()
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var generated = new List<Object>();
        try
        {
            var grid = new GameObject("Grid", typeof(Grid));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(grid, scene);
            var tiles = new GameObject("Tiles", typeof(Tilemap), typeof(TilemapRenderer));
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(tiles, scene);
            tiles.transform.SetParent(grid.transform, false);
            var tilemap = tiles.GetComponent<Tilemap>();
            var texture = new Texture2D(8, 8);
            generated.Add(texture);

            Sprite Place(int x, string name)
            {
                var sprite = Sprite.Create(texture, new Rect(0, 0, 8, 8), Vector2.one * .5f, 8f, 0, SpriteMeshType.FullRect);
                generated.Add(sprite);
                sprite.name = name;
                var tile = ScriptableObject.CreateInstance<Tile>();
                generated.Add(tile);
                tile.sprite = sprite;
                tilemap.SetTile(new Vector3Int(x, 0), tile);
                return sprite;
            }

            Place(0, "Overworld_Trees_test");
            Place(1, "Overworld_Objects_22");
            Sprite extra = Place(2, "NewScenery");
            Place(3, "NewScenery");

            var effect = tiles.AddComponent<FieldPlayerOcclusion>();
            using var fields = new SerializedObject(effect);
            var additional = fields.FindProperty("_additionalOccluders");
            additional.arraySize = 1;
            additional.GetArrayElementAtIndex(0).objectReferenceValue = extra;
            fields.ApplyModifiedPropertiesWithoutUndo();
            const BindingFlags methods = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FieldPlayerOcclusion).GetMethod("Awake", methods).Invoke(effect, null);
            typeof(FieldPlayerOcclusion).GetMethod("CollectOccludingTiles", methods)
                .Invoke(effect, new object[] { new Vector2(2f, .5f), new Vector2(2f, .5f), 1f });
            typeof(FieldPlayerOcclusion).GetMethod("UpdateFades", methods).Invoke(effect, new object[] { 1f });

            for (int x = 0; x < 3; x++)
                Assert.That(tilemap.GetColor(new Vector3Int(x, 0)).a, Is.EqualTo(.23f).Within(.01f));
            Assert.That(tilemap.GetColor(new Vector3Int(3, 0)).a, Is.EqualTo(1f));
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            for (int i = generated.Count - 1; i >= 0; i--)
                Object.DestroyImmediate(generated[i]);
        }
    }
}
