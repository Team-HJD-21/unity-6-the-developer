// 생성 전 귀속 준비가 NGO 경고를 내지 않는지 검사합니다.
// 실제 UTP 호스트와 클라이언트에서 최초 생성과 재생성 시 적의 매치 정보 및 점액탄의 발사자 ID를 대조합니다.
// 전원 생성 명령의 첫 시도를 회수한 뒤 두 보스가 시설을 목표로 삼고 확정된 분대만 클라이언트에 공개되는지 검사합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>호스트의 생성 시점에 정해진 귀속 정보와 분대 공개 범위를 실제 클라이언트의 수신 결과와 대조합니다.</summary>
public sealed class EnemySimulationSpawnTests
{
    private List<GameObject> _objects;
    private List<string> _initializationWarnings;
    private List<(bool Server, string Match, ulong Owner)> _observations;
    private NetworkManager _host, _client;
    private string _prefabPath;
    private const string PrefabSessionKey = "EnemySimulationSpawnTests.Prefab";
    private Action<EnemyNetworkController> _observer;
    private static readonly BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly EventInfo Spawned = typeof(EnemyNetworkController).GetEvent(
        "SpawnedInMatch", BindingFlags.Static | BindingFlags.NonPublic);

    [SetUp]
    public void SetUp()
    {
        // EnterPlayMode의 domain reload 후 테스트 fixture의 비직렬화 자료도 다시 준비합니다.
        _objects = new List<GameObject>();
        _initializationWarnings = new List<string>();
        _observations = new List<(bool Server, string Match, ulong Owner)>();
        Application.logMessageReceived -= CaptureWarning;
        if (_observer != null) Spawned.GetRemoveMethod(true).Invoke(null, new object[] { _observer });
        Application.logMessageReceived += CaptureWarning;
        _observer = enemy => _observations.Add((enemy.IsServer,
            Read<string>(enemy, "SimulationMatchId"), Read<ulong>(enemy, "SimulationOwnerId")));
        Spawned.GetAddMethod(true).Invoke(null, new object[] { _observer });
    }

    [Test]
    public void PreparingUnspawnedEnemyDoesNotWriteNetworkVariablesOrWarn()
    {
        var enemy = CreateEnemy();
        Prepare(enemy, "before-spawn", 42);
        Assert.That(Read<string>(enemy, "SimulationMatchId"), Is.Empty);
        Assert.That(Read<ulong>(enemy, "SimulationOwnerId"), Is.EqualTo(ulong.MaxValue));
        Assert.That(_initializationWarnings, Is.Empty);
        Assert.That(_observations, Is.Empty);
    }

    [UnityTest]
    public IEnumerator ActualHostAndClientObserveIdentityOnFirstSpawnAndRespawn()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        Assert.That(Object.FindObjectsByType<NetworkManager>(FindObjectsSortMode.None), Is.Empty);
        var template = CreateEnemy().gameObject;
        _prefabPath = AssetDatabase.GenerateUniqueAssetPath("Assets/__EnemySimulationSpawnTest.prefab");
        PrefabUtility.SaveAsPrefabAsset(template, _prefabPath);
        SessionState.SetString(PrefabSessionKey, _prefabPath);
        Object.DestroyImmediate(template);
        // NGO의 메시지 등록도 Runtime 초기화에 포함되므로 실제 Play Mode에서 접속합니다.
        yield return new EnterPlayMode();
        // EnterPlayMode 뒤에는 이전 NUnit fixture 참조를 사용하지 않습니다.
        var runtime = new EnemySimulationSpawnTests();
        runtime.SetUp();
        yield return runtime.VerifyHostAndClient();
        yield return runtime.TearDown();
    }

    /// <summary>첫 지점에서 킹을 회수한 뒤 두 번째 지점의 킹과 퀸이 시설을 목표로 삼고 이 둘만 클라이언트에 공개되는지 검사합니다.</summary>
    /// <returns>로컬 UTP 연결과 실제 생성 메시지 수신을 기다립니다. 같은 프레임에 제거된 개체도 최초 생성 통지로 검사합니다.</returns>
    [UnityTest]
    public IEnumerator ActualClient_OnlyObservesTheCommittedSquad()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene);
        yield return new EnterPlayMode();
        SetUp();
        ushort port;
        using (var socket = new UdpClient(0)) port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        var root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Spawning/EnemySpawnRoot.prefab");
        _host = Manager("Squad host", port, root);
        _client = Manager("Squad client", port, root);
        foreach (string name in new[] { "SlimeKing", "SlimeQueen" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Enemies/Runtime/Boss/{name}.prefab");
            _host.AddNetworkPrefab(prefab);
            _client.AddNetworkPrefab(prefab);
        }
        Assert.That(_host.StartHost(), Is.True);
        Assert.That(_client.StartClient(), Is.True);
        float deadline = Time.realtimeSinceStartup + 20;
        while (!_client.IsConnectedClient && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(_client.IsConnectedClient, Is.True);

        var executor = Object.Instantiate(root).GetComponent<EnemySpawnExecutor>();
        _objects.Add(executor.gameObject);
        executor.NetworkObject.Spawn();
        var surface = SpawnVisibilityPolicyTests.AddTestNavMesh(Vector3.zero, out var data);
        var first = Point("first");
        var fallback = Point("fallback");
        var hostIds = new List<ulong>();
        var clientIds = new List<ulong>();
        void Observe(EnemyNetworkController enemy)
        {
            if (enemy.IsServer)
            {
                hostIds.Add(enemy.NetworkObjectId);
                if (hostIds.Count == 1) first.SetEnemySpawnEnabled(false);
            }
            else clientIds.Add(enemy.NetworkObjectId);
        }

        EnemyNetworkController.SpawnedInMatch += Observe;
        try
        {
            // PlayerOrTurret 분대는 생성 시 시설만 검색하므로 빈 씬에 두 보스가 함께 선택할 수 있는 시설을 준비합니다.
            var turret = new GameObject("Squad target").AddComponent<TargetableComponent>();
            _objects.Add(turret.gameObject);
            turret.transform.position = Vector3.right * 10f;
            turret.SetTargetType(TargetType.Turret);
            turret.SetHealth(100f, 100f);

            executor.RefreshSpawnPoints();
            var placement = typeof(EnemySpawnExecutor).GetField("_placement", Instance).GetValue(executor);
            placement.GetType().GetField("Source", Instance).SetValue(placement, new SpawnVisibilityPolicyTests.AlternatingOffsetRandom());
            var order = new SpawnInstruction("MidbossSlimePair",
                new[] { new EnemySpawnEntry("SlimeKing", 1), new EnemySpawnEntry("SlimeQueen", 1) },
                new[] { first.SpawnPointId, fallback.SpawnPointId }, EnemyTargetRule.PlayerOrTurret, SpawnCompletionPolicy.RequireAll);
            var context = new EncounterExecutionContext(new MatchId("squad-test"), 1, 1, EncounterRequestSource.StageProgression);
            Assert.That(executor.Execute(order, context), Is.EqualTo(2));
            Assert.That(hostIds.Count, Is.EqualTo(3));
            // 첫 번째 ID는 회수된 킹입니다. 다음 프레임에 재탐색하기 전에 확정된 두 개체의 초기 목표를 검사합니다.
            for (int i = 1; i < hostIds.Count; i++)
            {
                var enemy = _host.SpawnManager.SpawnedObjects[hostIds[i]];
                Assert.That(enemy.GetComponent<EnemyTargeting>().TargetComponent, Is.SameAs(turret), enemy.name);
            }

            deadline = Time.realtimeSinceStartup + 10;
            while (!clientIds.Contains(hostIds[2]) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(clientIds, Is.EquivalentTo(new[] { hostIds[1], hostIds[2] }));
        }
        finally
        {
            EnemyNetworkController.SpawnedInMatch -= Observe;
            surface.Remove();
            Object.Destroy(data);
        }

        SpawnPoint Point(string name)
        {
            var point = new GameObject(name).AddComponent<SpawnPoint>();
            _objects.Add(point.gameObject);
            var settings = new SerializedObject(point);
            settings.FindProperty("spawnRadius").floatValue = 2f;
            settings.ApplyModifiedPropertiesWithoutUndo();
            return point;
        }
    }

    private IEnumerator VerifyHostAndClient()
    {
        _prefabPath = SessionState.GetString(PrefabSessionKey, "");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(_prefabPath);
        Assert.That(prefab, Is.Not.Null, "Editor에서 만든 임시 prefab이 Play Mode에도 존재해야 합니다.");
        ushort port;
        using (var socket = new UdpClient(0)) port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        _host = Manager("Identity host", port, prefab);
        _client = Manager("Identity client", port, prefab);
        var gelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Projectile/SlimeQueenGel.prefab");
        Assert.That(gelPrefab, Is.Not.Null);
        _host.AddNetworkPrefab(gelPrefab);
        _client.AddNetworkPrefab(gelPrefab);
        Assert.That(_host.StartHost(), Is.True);
        Assert.That(_client.StartClient(), Is.True);
        float deadline = Time.realtimeSinceStartup + 20;
        while (!_client.IsConnectedClient && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(_client.IsConnectedClient, Is.True);

        var actor = Object.Instantiate(prefab);
        _objects.Add(actor);
        var enemy = actor.GetComponent<EnemyNetworkController>();
        var network = actor.GetComponent<NetworkObject>();
        Assert.That(NetworkManager.Singleton, Is.SameAs(_host));
        for (int cycle = 0; cycle < 2; cycle++)
        {
            string match = "spawn-cycle-" + cycle;
            ulong owner = (ulong)(42 + cycle);
            _observations.Clear();
            Prepare(enemy, match, owner);
            network.Spawn();
            var mutation = Assert.Throws<TargetInvocationException>(() => Prepare(enemy, "forbidden", 999));
            Assert.That(mutation.InnerException, Is.TypeOf<InvalidOperationException>());
            deadline = Time.realtimeSinceStartup + 20;
            while (_observations.Count < 2 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(_observations.Count, Is.EqualTo(2), "Host/Client 모두 최초 Spawn 통지가 필요합니다.");
            Assert.That(_observations.Exists(item => item.Server), Is.True);
            Assert.That(_observations.Exists(item => !item.Server), Is.True);
            foreach (var item in _observations)
            {
                Assert.That(item.Match, Is.EqualTo(match));
                Assert.That(item.Owner, Is.EqualTo(owner));
            }
            yield return VerifyProjectileOwner(gelPrefab, network);
            network.Despawn(false);
            deadline = Time.realtimeSinceStartup + 20;
            while (_client.SpawnManager.SpawnedObjects.Count > 0 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(_client.SpawnManager.SpawnedObjects, Is.Empty);
        }
        Assert.That(_initializationWarnings, Is.Empty);
        TestContext.WriteLine("UTP host/client: first identity notifications correct for two spawn cycles; initialization warnings=0.");
    }

    /// <summary>실제 발사 순서로 생성한 점액탄이 첫 복제부터 적의 네트워크 ID를 가지고 있는지 검사합니다.</summary>
    /// <param name="prefab">호스트와 클라이언트 모두에 등록한 퀸의 점액탄 프리팹입니다.</param>
    /// <param name="source">이번 생성 주기에서 발사자로 사용할 적입니다. 매치 실행기와는 다른 ID를 사용합니다.</param>
    /// <returns>클라이언트에 투사체가 처음 나타날 때까지 기다리는 검사 과정입니다.</returns>
    private IEnumerator VerifyProjectileOwner(GameObject prefab, NetworkObject source)
    {
        var projectile = Object.Instantiate(prefab).GetComponent<SlimeQueenGelProjectile>();
        _objects.Add(projectile.gameObject);
        projectile.BindOwner(source);
        projectile.Initialize(1, Vector2.right);
        projectile.NetworkObject.Spawn();

        float deadline = Time.realtimeSinceStartup + 5f;
        var objects = _client.SpawnManager.SpawnedObjects;
        ulong id = projectile.NetworkObjectId;
        while (!objects.ContainsKey(id) && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(objects.TryGetValue(id, out var replica), Is.True, "클라이언트에 퀸의 점액탄이 생성되어야 합니다.");
        var ownerId = (NetworkVariable<ulong>)typeof(EnemyProjectile).GetField("_ownerId", Instance)
            .GetValue(replica.GetComponent<SlimeQueenGelProjectile>());
        Assert.That(ownerId.Value, Is.EqualTo(source.NetworkObjectId));
        projectile.NetworkObject.Despawn();
    }

    private EnemyNetworkController CreateEnemy()
    {
        var go = new GameObject("Enemy identity fixture");
        _objects.Add(go);
        go.AddComponent<NetworkObject>();
        var enemy = go.AddComponent<EnemyNetworkController>();
        // 귀속·직렬화만 검사하는 fixture입니다. AI/체력은 실제 Stage 통합 검사에서 확인합니다.
        enemy.enabled = false;
        return enemy;
    }

    private NetworkManager Manager(string name, ushort port, GameObject prefab)
    {
        var go = new GameObject(name);
        _objects.Add(go);
        var manager = go.AddComponent<NetworkManager>();
        var transport = go.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false };
        manager.AddNetworkPrefab(prefab);
        return manager;
    }

    private static void Prepare(EnemyNetworkController enemy, string match, ulong owner) =>
        typeof(EnemyNetworkController).GetMethod("SetSimulationMatch", Instance)
            .Invoke(enemy, new object[] { new MatchId(match), owner });

    private static T Read<T>(EnemyNetworkController enemy, string property) =>
        (T)typeof(EnemyNetworkController).GetProperty(property, Instance).GetValue(enemy);

    private void CaptureWarning(string message, string stack, LogType kind)
    {
        if (message.Contains("NetworkVariable is written to, but doesn't know its NetworkBehaviour yet"))
            _initializationWarnings.Add(message + "\n" + stack);
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_observer != null) Spawned.GetRemoveMethod(true).Invoke(null, new object[] { _observer });
        Application.logMessageReceived -= CaptureWarning;
        if (_client != null) _client.Shutdown();
        if (_host != null) _host.Shutdown();
        float deadline = Time.realtimeSinceStartup + 20;
        while (((_host != null && _host.ShutdownInProgress) || (_client != null && _client.ShutdownInProgress)) &&
            Time.realtimeSinceStartup < deadline) yield return null;
        if (_objects != null) foreach (var go in _objects) if (go != null) Object.DestroyImmediate(go);
        _objects?.Clear();
        _observations?.Clear();
        _initializationWarnings?.Clear();
        if (!string.IsNullOrEmpty(_prefabPath)) AssetDatabase.DeleteAsset(_prefabPath);
        string retainedPath = SessionState.GetString(PrefabSessionKey, "");
        if (!string.IsNullOrEmpty(retainedPath)) AssetDatabase.DeleteAsset(retainedPath);
        SessionState.EraseString(PrefabSessionKey);
        if (EditorApplication.isPlaying) yield return new ExitPlayMode();
    }
}
