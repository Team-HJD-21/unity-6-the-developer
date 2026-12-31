using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;

public sealed class PlayerGroundRuntimeTests
{
    private const System.Reflection.BindingFlags PrivateInstance =
        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    private static readonly System.Reflection.MethodInfo FixedStep = typeof(PlayerMovement).GetMethod("FixedUpdate", PrivateInstance);
    private static readonly System.Reflection.MethodInfo CorrectPosition = typeof(PlayerMovement).GetMethod("LateUpdate", PrivateInstance);

    private Scene _scene;
    private Keyboard _keyboard;
    private Tile _tile;

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_scene.IsValid()) yield return SceneManager.UnloadSceneAsync(_scene);
        if (_tile != null) Object.DestroyImmediate(_tile);
        if (_keyboard != null) InputSystem.RemoveDevice(_keyboard);
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator ExternalForceCannotLeaveShoreWhileMovementInputIsLocked()
    {
        yield return new EnterPlayMode();
        var player = CreateIsolatedShorePlayer(out Tilemap ground);
        player.GetComponent<PlayerMovement>().CanMove = false;
        yield return null;
        yield return null;
        var body = player.GetComponent<Rigidbody2D>();
        var feet = player.GetComponent<PlayerDirectionalColliders>();
        float z = player.transform.position.z;
        body.AddForce(Vector2.right * body.mass * 10000);
        _scene.GetPhysicsScene2D().Simulate(.02f);
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet.GroundBounds), Is.False,
            "The force must actually push the physics body beyond land before correction.");
        yield return null;
        yield return null;
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet.GroundBounds), Is.True);
        Assert.That(feet.GroundBounds.max.x, Is.LessThan(17002));
        Assert.That(player.transform.position.z, Is.EqualTo(z));
    }

    [UnityTest]
    public IEnumerator CollisionSeparationCannotPushPlayerOffLand()
    {
        yield return new EnterPlayMode();
        var player = CreateIsolatedShorePlayer(out Tilemap ground);
        player.GetComponent<PlayerMovement>().CanMove = false;
        yield return null;
        yield return null;
        var feet = player.GetComponent<PlayerDirectionalColliders>();
        var pusher = new GameObject("Enemy shore pusher", typeof(Rigidbody2D), typeof(BoxCollider2D));
        SceneManager.MoveGameObjectToScene(pusher, _scene);
        pusher.layer = LayerMask.NameToLayer("EnemyFeetBox");
        var body = pusher.GetComponent<Rigidbody2D>();
        body.bodyType = RigidbodyType2D.Kinematic;
        var shape = pusher.GetComponent<BoxCollider2D>();
        shape.size = new Vector2(2, 4); // 발이 위아래가 아닌 해안 방향으로 밀리게 합니다.
        shape.includeLayers = LayerMask.GetMask("PlayerFeetBox");
        shape.layerOverridePriority = 100;
        body.position = (Vector2)feet.GroundBounds.center + Vector2.left * .25f;
        Physics2D.SyncTransforms();
        for (int i = 0; i < 5; i++) _scene.GetPhysicsScene2D().Simulate(.02f);
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet.GroundBounds), Is.False,
            "The overlapping enemy body must reproduce collision-driven displacement.");
        yield return null;
        yield return null;
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet.GroundBounds), Is.True);
    }

    [UnityTest]
    public IEnumerator ValidWarpAcrossWaterIsAcceptedAndHubDoesNotReuseFieldAnchor()
    {
        yield return new EnterPlayMode();
        var player = CreateIsolatedShorePlayer(out Tilemap ground);
        player.GetComponent<PlayerMovement>().CanMove = false;
        var body = player.GetComponent<Rigidbody2D>();
        var feet = player.GetComponent<PlayerDirectionalColliders>();
        yield return null;
        yield return null;
        // 도착점 검증을 마친 포털처럼 물 건너 육지에 직접 배치합니다.
        body.position += Vector2.right * 8;
        Physics2D.SyncTransforms();
        Vector2 destination = body.position;
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground, feet.GroundBounds), Is.True);
        yield return null;
        yield return null;
        Assert.That(body.position, Is.EqualTo(destination));
        using var inputLocks = new TeamHJD.Game.Application.InputLockService();
        player.GetComponent<PlayerControlState>().BindHub(inputLocks);
        body.position += Vector2.right * 20;
        Physics2D.SyncTransforms();
        destination = body.position;
        yield return null;
        yield return null;
        Assert.That(body.position, Is.EqualTo(destination), "Hub movement must bypass the field boundary guard.");
    }

    private GameObject CreateIsolatedShorePlayer(out Tilemap ground)
    {
        _scene = SceneManager.CreateScene("Player external push shore test",
            new CreateSceneParameters(LocalPhysicsMode.Physics2D));
        var grid = new GameObject("Shore grid", typeof(Grid));
        SceneManager.MoveGameObjectToScene(grid, _scene);
        grid.transform.position = new Vector3(17000, 17000);
        var map = new GameObject("Land", typeof(Tilemap), typeof(TilemapCollider2D));
        map.transform.SetParent(grid.transform, false);
        ground = map.GetComponent<Tilemap>();
        _tile = ScriptableObject.CreateInstance<Tile>();
        _tile.colliderType = Tile.ColliderType.None;
        for (int y = -4; y <= 4; y++)
        for (int x = -4; x <= 12; x++)
            if (x <= 1 || x >= 8) ground.SetTile(new Vector3Int(x, y), _tile);
        var player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"));
        SceneManager.MoveGameObjectToScene(player, _scene);
        player.GetComponent<Rigidbody2D>().position = new Vector2(17001.4f, 17000);
        Physics2D.SyncTransforms();
        Assert.That(PlayerTurretPlacementRules.IsOnGround(ground,
            player.GetComponent<PlayerDirectionalColliders>().GroundBounds), Is.True);
        return player;
    }

    [UnityTest]
    public IEnumerator BridgeAcceptsDashAndCorrectsSidewaysPushOnTheDeck()
    {
        yield return new EnterPlayMode();
        _keyboard = InputSystem.AddDevice<Keyboard>();
        var player = CreateIsolatedShorePlayer(out var land);
        land.gameObject.AddComponent<WalkableGround>();
        var deck = new GameObject("Deck", typeof(Tilemap), typeof(WalkableGround)).GetComponent<Tilemap>();
        deck.transform.SetParent(land.transform.parent, false);
        deck.transform.localPosition = new Vector3(-.07f, .16f);
        for (int y = -2; y < 2; y++)
        for (int x = 1; x <= 8; x++) deck.SetTile(new Vector3Int(x, y), _tile);

        var body = player.GetComponent<Rigidbody2D>();
        var movement = player.GetComponent<PlayerMovement>();
        var feet = player.GetComponent<PlayerDirectionalColliders>();
        var input = player.GetComponent<PlayerInputHandler>();
        HoldRight(input);
        Assert.That(player.GetComponent<PlayerDash>().TryDash(), Is.True);
        for (int step = 0; step < Mathf.RoundToInt(.08f / Time.fixedDeltaTime); step++)
        {
            HoldRight(input);
            FixedStep.Invoke(movement, null);
            Assert.That(_scene.GetPhysicsScene2D().Simulate(Time.fixedDeltaTime), Is.True);
            CorrectPosition.Invoke(movement, null);
        }
        Assert.That(PlayerTurretPlacementRules.IsOnGround(land, feet.GroundBounds), Is.False);
        Assert.That(PlayerTurretPlacementRules.IsOnGround(deck, feet.GroundBounds), Is.True);
        float deckX = body.position.x;
        Assert.That(deckX, Is.InRange(17003f, 17007f));
        movement.CanMove = false;
        body.position += Vector2.up * 4;
        Physics2D.SyncTransforms();
        Assert.That(PlayerTurretPlacementRules.IsOnGround(deck, feet.GroundBounds), Is.False);
        CorrectPosition.Invoke(movement, null);
        Physics2D.SyncTransforms();
        Assert.That(body.position.x, Is.EqualTo(deckX).Within(.01f));
        Assert.That(PlayerTurretPlacementRules.IsOnGround(deck, feet.GroundBounds), Is.True);
    }

    [UnityTest]
    public IEnumerator ActualPlayerWalkingAndDashStayOnLandAndHubMovementIsUnaffected()
    {
        yield return new EnterPlayMode();
        _keyboard = InputSystem.AddDevice<Keyboard>();
        var player = CreateIsolatedShorePlayer(out _);
        var body = player.GetComponent<Rigidbody2D>();
        body.position = new Vector2(17000, 17000);
        Physics2D.SyncTransforms();
        var feet = player.GetComponent<PlayerDirectionalColliders>();
        var input = player.GetComponent<PlayerInputHandler>();
        var movement = player.GetComponent<PlayerMovement>();
        // 고립 물리 Scene에서 실제 입력 수집→이동 갱신→물리→위치 보정을 순서대로 진행합니다.
        // 에디터 테스트 루프와 게임 입력 루프의 스케줄 차이를 이동 실패로 오인하지 않습니다.
        Move(80);
        Assert.That(body.position.x, Is.GreaterThan(17001), "Walking must advance to the shore.");
        Assert.That(feet.GroundBounds.max.x, Is.LessThanOrEqualTo(17002), "Walking must stop before water.");
        body.position = new Vector2(17000, 17000);
        body.linearVelocity = Vector2.zero;
        Physics2D.SyncTransforms();
        HoldRight(input);
        Assert.That(player.GetComponent<PlayerDash>().TryDash(), Is.True);
        Move(50);
        Assert.That(body.position.x, Is.GreaterThan(17001), "Dash must advance toward the shore.");
        Assert.That(feet.GroundBounds.max.x, Is.LessThanOrEqualTo(17002), "Dash must obey the same shoreline.");
        // Core hub binding intentionally leaves walking enabled while disabling field actions.
        using var inputLocks = new TeamHJD.Game.Application.InputLockService();
        player.GetComponent<PlayerControlState>().BindHub(inputLocks);
        Move(80);
        Assert.That(body.position.x, Is.GreaterThan(17002), "The field constraint must not trap the hub actor.");
        void Move(int steps)
        {
            for (int i = 0; i < steps; i++)
            {
                HoldRight(input);
                FixedStep.Invoke(movement, null);
                Assert.That(_scene.GetPhysicsScene2D().Simulate(Time.fixedDeltaTime), Is.True);
                CorrectPosition.Invoke(movement, null);
            }
        }
    }

    private void HoldRight(PlayerInputHandler input)
    {
        InputSystem.EnableDevice(_keyboard);
        _keyboard.MakeCurrent();
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState(Key.D));
        InputSystem.Update();
        Assert.That(GameInput.Move, Is.EqualTo(Vector2.right), "The synthetic keyboard must supply movement input.");
        // 합성 입력 직후 수집 단계를 진행하여 에디터/게임 루프의 입력 갱신 순서에 의존하지 않습니다.
        typeof(PlayerInputHandler).GetMethod("Update", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(input, null);
        Assert.That(input.MoveInput, Is.EqualTo(Vector2.right));
    }
}
