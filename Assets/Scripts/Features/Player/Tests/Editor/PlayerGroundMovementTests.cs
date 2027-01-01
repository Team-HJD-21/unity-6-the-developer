using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

public sealed class PlayerGroundMovementTests
{
    private GameObject _grid;
    private Tilemap _ground;
    private Tile _tile;

    [SetUp]
    public void SetUp()
    {
        _grid = new GameObject("Ground movement grid", typeof(Grid));
        var map = new GameObject("Land", typeof(Tilemap));
        map.transform.SetParent(_grid.transform, false);
        _ground = map.GetComponent<Tilemap>();
        _tile = ScriptableObject.CreateInstance<Tile>();
        for (int y = -3; y <= 3; y++)
        for (int x = -3; x <= 3; x++) _ground.SetTile(new Vector3Int(x, y), _tile);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_grid);
        Object.DestroyImmediate(_tile);
    }

    [Test]
    public void LandMovementIsUnchangedAndFootprintStopsBeforeWater()
    {
        var feet = new Bounds(new Vector3(3.5f, .5f, -15), new Vector3(.8f, .4f));
        Assert.That(PlayerGroundMovement.ConstrainVelocity(_ground, feet, Vector2.right, .05f), Is.EqualTo(Vector2.right));
        Vector2 velocity = PlayerGroundMovement.ConstrainVelocity(_ground, feet, Vector2.right * 5, .1f);
        Assert.That(velocity.x, Is.InRange(.9f, 1.01f));
        feet.center += (Vector3)(velocity * .1f);
        Assert.That(feet.max.x, Is.LessThan(4));
        Assert.That(PlayerTurretPlacementRules.IsOnGround(_ground, feet), Is.True);
    }

    [Test]
    public void DashCannotSkipWaterEvenWhenItsDestinationIsLand()
    {
        for (int y = -3; y <= 3; y++) _ground.SetTile(new Vector3Int(1, y), null);
        var feet = new Bounds(new Vector3(.5f, .5f), new Vector3(.4f, .4f));
        var velocity = PlayerGroundMovement.ConstrainVelocity(_ground, feet, Vector2.right * 30, .1f);
        Assert.That(velocity.x, Is.InRange(2.9f, 3.01f));
        Assert.That(feet.max.x + velocity.x * .1f, Is.LessThan(1));
    }

    [Test]
    public void DiagonalMovementCanSlideAlongTheShore()
    {
        var feet = new Bounds(new Vector3(3.79f, .5f), new Vector3(.4f, .4f));
        var velocity = PlayerGroundMovement.ConstrainVelocity(_ground, feet, new Vector2(5, 5), .1f);
        Assert.That(velocity.x, Is.Zero);
        Assert.That(velocity.y, Is.EqualTo(5));
    }

    [Test]
    public void DiagonalCannotCutAcrossAMissingCorner()
    {
        _ground.SetTile(new Vector3Int(1, 0), null);
        _ground.SetTile(new Vector3Int(0, 1), null);
        var feet = new Bounds(new Vector3(.5f, .5f), new Vector3(.2f, .2f));
        var velocity = PlayerGroundMovement.ConstrainVelocity(_ground, feet, new Vector2(10, 10), .1f);
        Assert.That(velocity.x, Is.LessThan(4.01f));
        Assert.That(velocity.y, Is.LessThan(4.01f));
    }

    [Test]
    public void ScaledGridAndNegativeCellsUseWorldFootPosition()
    {
        _grid.transform.position = new Vector3(-20, 10);
        _grid.transform.localScale = new Vector3(2, 2, 1);
        var feet = new Bounds(new Vector3(-25.5f, 10.5f), new Vector3(.4f, .4f));
        var velocity = PlayerGroundMovement.ConstrainVelocity(_ground, feet, Vector2.left * 30, .1f);
        Assert.That(velocity.x, Is.InRange(-3.01f, -2.9f));
    }

    [Test]
    public void SceneWithoutGroundKeepsExistingMovement()
    {
        Assert.That(PlayerGroundMovement.ConstrainVelocity(null, new Bounds(), new Vector2(4, 2), .02f),
            Is.EqualTo(new Vector2(4, 2)));
    }

    [Test]
    public void AdjacentMapsSupportBothFeetAcrossTheSeamButNotARealGap()
    {
        _grid.transform.position = new Vector3(1000, 1000);
        _ground.gameObject.AddComponent<WalkableGround>();
        var deck = new GameObject("Deck", typeof(Tilemap), typeof(WalkableGround)).GetComponent<Tilemap>();
        deck.transform.SetParent(_grid.transform, false);
        deck.SetTile(Vector3Int.zero, _tile);
        deck.transform.localPosition = new Vector3(4, .16f, 3);
        var ground = PlayerGroundMovement.Find(_grid.scene);
        var feet = new Bounds(new Vector3(1004, 1000.5f, -15), new Vector3(.8f, .4f));
        Assert.That(ground.Contains(feet), Is.True);
        Assert.That(PlayerTurretPlacementRules.IsOnGround(_ground, feet), Is.False);
        Assert.That(PlayerTurretPlacementRules.IsOnGround(deck, feet), Is.False);
        deck.transform.localPosition += Vector3.right * .05f;
        Assert.That(ground.Contains(feet), Is.False, "양 끝이 지면 위여도 가운데 물이 있으면 막습니다.");
        deck.transform.localPosition -= Vector3.right * .12f;
        Assert.That(ground.Contains(feet), Is.True);
        deck.SetTile(Vector3Int.zero, null);
        Assert.That(ground.Contains(feet), Is.False);
    }

    [Test]
    public void StageTwoMarkedGroundAllowsBothDirectionsOnAllThreeBridges()
    {
        var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/Gameplay/Stage_2.unity");
        try
        {
            var grid = scene.GetRootGameObjects().Single(root => root.name == "Core").transform.Find("Grid");
            var land = grid.Find("Field_Map_Base").GetComponent<Tilemap>();
            var deck = grid.Find("Field_Map_Bridge/Bridge_Deck").GetComponent<Tilemap>();
            Assert.That(land.TryGetComponent<WalkableGround>(out _), Is.True);
            Assert.That(deck.TryGetComponent<WalkableGround>(out _), Is.True);
            var ground = PlayerGroundMovement.Find(scene);
            var passages = land.transform.Find("Bridge_Passage_Colliders").GetComponentsInChildren<BoxCollider2D>();
            Assert.That(passages.Length, Is.EqualTo(3));
            foreach (var passage in passages)
            {
                var middle = passage.transform.TransformPoint(passage.offset);
                var feet = new Bounds(middle, new Vector3(.8f, .4f));
                Assert.That(PlayerTurretPlacementRules.IsOnGround(land, feet), Is.False, passage.name);
                Assert.That(ground.Contains(feet), Is.True, passage.name);
                var across = Vector3.right * passage.size.x;
                feet.center = middle - across * .5f;
                Assert.That(PlayerTurretPlacementRules.IsOnGround(land, feet), Is.True, passage.name);
                Assert.That(ground.ConstrainVelocity(feet, across, 1f), Is.EqualTo((Vector2)across), passage.name);
                feet.center = middle + across * .5f;
                Assert.That(PlayerTurretPlacementRules.IsOnGround(land, feet), Is.True, passage.name);
                Assert.That(ground.ConstrainVelocity(feet, -across, 1f), Is.EqualTo((Vector2)(-across)), passage.name);
                feet.center = middle + Vector3.up * 6;
                Assert.That(ground.Contains(feet), Is.False, passage.name);
            }
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
        }
    }

    [Test]
    public void BossRoomUsesTheFloorAndAllowsMovementFromBothArrivalPoints()
    {
        const string path = "Assets/Scenes/Gameplay/BossRoom/Stage_1_BossRoom.unity";
        var scene = SceneManager.GetSceneByPath(path);
        bool openedHere = !scene.isLoaded;
        if (openedHere) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            var ground = PlayerTurretPlacementRules.FindGround(scene);
            Assert.That(ground, Is.Not.Null);
            Assert.That(ground.name, Is.EqualTo("BossRoom_Base"));
            var layout = scene.GetRootGameObjects().Select(root => root.GetComponent<FinalBattleSceneLayout>())
                .Single(component => component != null);
            Assert.That(layout.playerStarts.Length, Is.EqualTo(2));
            foreach (var start in layout.playerStarts)
            {
                var feet = new Bounds(start.position, new Vector3(.4f, .4f));
                Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet), Is.True);
                Assert.That(PlayerGroundMovement.ConstrainVelocity(ground, feet, Vector2.right, .1f),
                    Is.EqualTo(Vector2.right));
            }
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
    }
}
