// 정식 Encounter 연결이 네트워크 개설·테스트 UI·자동 생산을 암묵적으로 시작하지 않는지 검사합니다.
// 격리된 Preview Scene을 사용하며 실제 게임 Scene을 수정하거나 저장하지 않습니다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using TeamHJD.Game.Infrastructure;
using Unity.Netcode;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public sealed class EncounterRuntimeSeparationTests
{
    private Scene _scene;
    private GameObject _root;
    private EncounterSceneBinding _binding;
    private EnemyCatalog _enemies;
    private EnemySquadPresetCatalog _squads;
    private NetworkStatus _network;

    [SetUp]
    public void SetUp()
    {
        _scene = EditorSceneManager.NewPreviewScene();
        _root = new GameObject("Isolated Encounter binding");
        _root.SetActive(false);
        SceneManager.MoveGameObjectToScene(_root, _scene);
        _binding = _root.AddComponent<EncounterSceneBinding>();
        _root.AddComponent<NetworkObject>();
        var executor = _root.AddComponent<EnemySpawnExecutor>();
        _enemies = ScriptableObject.CreateInstance<EnemyCatalog>();
        _squads = ScriptableObject.CreateInstance<EnemySquadPresetCatalog>();
        typeof(EnemySpawnExecutor).GetField("enemyList", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(executor, _enemies);
        _network = new NetworkStatus();
        _binding.SetNetworkConnection(_network);
        Set("_spawnExecutor", executor);
        Set("_squadCatalog", _squads);
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_root);
        Object.DestroyImmediate(_enemies);
        Object.DestroyImmediate(_squads);
        EditorSceneManager.ClosePreviewScene(_scene);
    }

    [Test]
    public void BindAndUnbind_DoNotStartConnectionOrReadWorldWithoutARequest()
    {
        int reads = 0;
        var match = new MatchId("passive-runtime-binding");
        _binding.BindMatch(match, () => { reads++; return null; });
        Assert.That(_binding.BoundMatchId, Is.EqualTo(match));
        Assert.That(_binding.IsListening, Is.False);
        Assert.That(reads, Is.Zero);
        Assert.That(_binding.RecentDiagnostics.Select(e => e.Kind),
            Is.EqualTo(new[] { GameDiagnosticKind.MatchStarted }));

        _binding.UnbindMatch(match);
        Assert.That(_binding.BoundMatchId.IsEmpty, Is.True);
        Assert.That(_binding.IsListening, Is.False);
        Assert.That(reads, Is.Zero);
        Assert.That(_binding.RecentDiagnostics.Last().Kind, Is.EqualTo(GameDiagnosticKind.MatchEnded));
    }

    /// <summary>
    /// 일반 자동 편성은 매치별 시야를 한 번만 수집하고, 수집 직후 원본이 바뀌어도 같은 경계로 지점을 제외합니다.
    /// 시야 제한을 요청하지 않은 다음 편성에는 이전 화면을 재사용하거나 시야를 추가로 조회하지 않습니다.
    /// </summary>
    [Test]
    public void CollectAndProcess_ReadViewsOnceAndKeepExclusionsLocalToRequest()
    {
        var match = new MatchId("spawn-visibility");
        var grid = new BattlefieldGridBuilder().Build(
            new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 20, 20, 10, 10),
            BattlefieldSpatialInput.Empty, BattlefieldDynamicSpatialInput.Empty);
        var battlefield = BattlefieldSpatialSnapshot.CreateMatchSnapshot(
            new BattlefieldTopologyBuilder().Build(BattlefieldSpatialInput.Empty), match, 1, grid);
        var region = RegionGridSnapshot.FromCapturedCells(match, Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(grid.Configuration), Array.Empty<int>());
        var pointObject = new GameObject("Covered point");
        SceneManager.MoveGameObjectToScene(pointObject, _scene);
        pointObject.transform.position = new Vector3(5f, 5f, 0f);
        var point = pointObject.AddComponent<SpawnPoint>();
        var views = new[] { new Rect(4.5f, 4.5f, 1f, 1f) };
        int reads = 0;
        var pipeline = new EncounterPipeline(match, _root.GetComponent<EnemySpawnExecutor>(), _squads,
            new EncounterBudgetSettings(), getPlayerViewBounds: requestedMatch =>
            {
                Assert.That(requestedMatch, Is.EqualTo(match));
                reads++;
                return views;
            });

        // 호스트를 시작하지 않고 실제 파이프라인에 연결된 수집과 후보 가공 단계만 실행합니다.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var collector = typeof(EncounterPipeline).GetField("_collector", flags).GetValue(pipeline);
        var processor = typeof(EncounterPipeline).GetField("_processor", flags).GetValue(pipeline);
        IReadOnlyList<SpawnDecisionSnapshot.Candidate> CollectExcludedPoints(float? margin)
        {
            var collection = collector.GetType().GetMethod("Collect").Invoke(collector,
                new object[] { battlefield, region, 0d, false, 8d, margin });
            views[0] = default;
            var situation = processor.GetType().GetMethod("Process").Invoke(processor, new[] { collection });
            var excluded = situation.GetType().GetProperty("ExcludedPoints").GetValue(situation);
            return (IReadOnlyList<SpawnDecisionSnapshot.Candidate>)excluded;
        }

        // 반경 1인 지점을 화면과 여유 거리 0.5가 경계까지 덮을 때 예산 배분 전에 제외해야 합니다.
        Assert.That(reads, Is.Zero);
        var blocked = CollectExcludedPoints(.5f).Single();
        Assert.That(blocked.Id, Is.EqualTo(point.SpawnPointId));
        Assert.That(blocked.Reason, Is.EqualTo("InsidePlayerView"));
        Assert.That(blocked.AssignedSets, Is.Zero);
        Assert.That(reads, Is.EqualTo(1));
        Assert.That(CollectExcludedPoints(null), Is.Empty);
        Assert.That(reads, Is.EqualTo(1));
    }

    [Test]
    public void AppOwnership_IsExplicitAndCannotBeTransferredAfterStandaloneBinding()
    {
        var match = new MatchId("ownership-boundary");
        _binding.BindMatch(match, () => null);
        Assert.Throws<InvalidOperationException>(() => _binding.UseAppNetworkOwnership(_network));
        _binding.UnbindMatch(match);
        _binding.UseAppNetworkOwnership(_network);
        _binding.BindAuthorityMatch(match, new PlayerId("host"), () => null);
        _binding.UseAppNetworkOwnership(_network);
        _binding.UnbindMatch(match);
        Assert.That(_binding.IsAppNetworkOwned, Is.True);
        Assert.That(_binding.IsListening, Is.False);
    }

    [Test]
    public void RuntimeBinding_HasNoTestLauncherOrAutomaticStartupHooks()
    {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
        Assert.That(typeof(EncounterSceneBinding).GetFields(flags)
            .Any(field => field.FieldType.Name == "EnemyNetworkTestLauncher"), Is.False);
        Assert.That(typeof(EncounterSceneBinding).GetMethod("OnGUI", flags), Is.Null);
        Assert.That(typeof(EncounterSceneBinding).GetMethod("Start", flags), Is.Null);
        Assert.That(typeof(EncounterSceneBinding).GetMethod("Awake", flags), Is.Null);
        Assert.That(_root.GetComponents<MonoBehaviour>().Any(component =>
            component.GetType().Name == "EnemyNetworkTestControls"), Is.False,
            "정식 바인딩에 옛 테스트 조작기가 추가되면 안 됩니다.");
    }

    [Test]
    public void NetworkStatus_IsInjectedWithoutAddingANetworkManagerAndRemainsLive()
    {
        Assert.That(_root.GetComponent<NetworkManager>(), Is.Null,
            "정식 Encounter를 추가해도 SDK 관리자가 같은 객체에 자동 추가되면 안 됩니다.");
        _network.IsListening = true;
        _network.IsServer = true;
        _network.IsClient = true;
        Assert.That(_binding.IsListening && _binding.IsServer && _binding.IsClient, Is.True);
        _network.IsListening = false;
        _network.IsServer = false;
        _network.IsClient = false;
        Assert.That(_binding.IsListening || _binding.IsServer || _binding.IsClient, Is.False);
    }

    [Test]
    public void BoundConnection_CannotBeReplacedAndOnlyAppCanRebindAfterRelease()
    {
        var match = new MatchId("network-state-generation");
        var replacement = new NetworkStatus();
        _binding.UseAppNetworkOwnership(_network);
        _binding.BindAuthorityMatch(match, new PlayerId("host"), () => null);
        Assert.Throws<InvalidOperationException>(() => _binding.SetNetworkConnection(replacement));
        Assert.Throws<InvalidOperationException>(() => _binding.UseAppNetworkOwnership(replacement));
        _binding.UnbindMatch(match);
        Assert.Throws<InvalidOperationException>(() => _binding.SetNetworkConnection(replacement));
        _binding.UseAppNetworkOwnership(replacement);
        replacement.IsListening = true;
        Assert.That(_binding.IsListening, Is.True);
    }

    [TestCase(3)]
    [TestCase(4)]
    public void OldCheckpoint_TestStartupSlotsRemainReadableButAreNotSavedAsRuntimeState(int legacyVersion)
    {
        _binding.BindMatch(new MatchId("legacy-test-slots"), () => null);
        var type = typeof(EncounterSceneBinding);
        var write = type.GetMethod("WriteEncounter", BindingFlags.NonPublic | BindingFlags.Static);
        var read = type.GetMethod("ReadEncounter", BindingFlags.NonPublic | BindingFlags.Instance);
        var codec = new BinaryCheckpointPayloadCodec();
        var legacy = codec.Write("world/encounter", legacyVersion, CheckpointSectionKind.World, writer =>
        {
            writer.Write(true); // 폐기된 테스트 시작 예약
            writer.Write(9d);
            writer.Write(false); // 빈 분산 이력의 Grid, 셀, 지점
            writer.Write(0);
            writer.Write(0);
            writer.Write(20); // 예산
            writer.Write(12d); // 기존 내부 추가 스폰 대기 시간
            writer.Write(0); // 예약 개수
        });
        var decoded = codec.Read(legacy, legacyVersion,
            reader => read.Invoke(_binding, new object[] { reader, codec, legacyVersion }));
        int currentVersion = ((ICheckpointParticipant)_binding).Version;
        var rewritten = codec.Write(legacy.Key, currentVersion, legacy.Kind,
            writer => write.Invoke(null, new[] { writer, decoded, codec }));

        codec.Read(rewritten, currentVersion, reader =>
        {
            Assert.That(reader.ReadBoolean(), Is.False);
            Assert.That(reader.ReadDouble(), Is.Zero);
            Assert.That(reader.ReadBoolean(), Is.False);
            Assert.That(reader.ReadInt32(), Is.Zero);
            Assert.That(reader.ReadInt32(), Is.Zero);
            Assert.That(reader.ReadInt32(), Is.EqualTo(20));
            Assert.That(reader.ReadDouble(), Is.EqualTo(12d));
            Assert.That(reader.ReadDouble(), Is.Zero, "이전 저장의 늑대 기습 대기 시간은 기본값으로 복원합니다.");
            Assert.That(reader.ReadInt32(), Is.Zero);
            return true;
        });
    }

    private void Set(string name, object value) => typeof(EncounterSceneBinding)
        .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_binding, value);
    private sealed class NetworkStatus : INetworkConnectionStatus
    {
        public bool IsListening { get; set; }
        public bool IsServer { get; set; }
        public bool IsClient { get; set; }
        public bool IsHost { get; set; }
        public int ConnectedClientCount { get; set; }
    }
}
