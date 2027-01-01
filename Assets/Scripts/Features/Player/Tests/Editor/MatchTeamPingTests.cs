using System;
using System.Collections;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class MatchTeamPingTests
{
    [TestCase(PointerEventData.InputButton.Right)]
    [TestCase(PointerEventData.InputButton.Middle)]
    public void MinimapAltClickFollowsPingAvailabilityWithoutRebuildingTheHud(PointerEventData.InputButton other)
    {
        var go = new GameObject("Minimap", typeof(RectTransform), typeof(LocalMinimapGraphic));
        var keyboard = InputSystem.AddDevice<Keyboard>();
        try
        {
            var map = go.GetComponent<LocalMinimapGraphic>();
            map.rectTransform.sizeDelta = new Vector2(120, 120);
            bool canPlace = false;
            int opened = 0, sent = 0;
            map.Configure(42, null, () => opened++, _ => sent++, () => canPlace);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.LeftAlt));
            InputSystem.Update();
            Assert.That(GameInput.TeamPingModifierPressed, Is.True);
            void DoubleClick()
            {
                var click = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left, clickCount = 2,
                    position = RectTransformUtility.WorldToScreenPoint(null, map.rectTransform.position)
                };
                map.OnPointerDown(click);
                map.OnPointerDown(new PointerEventData(null) { button = other });
                map.OnPointerClick(click);
            }

            DoubleClick();
            Assert.That((opened, sent), Is.EqualTo((1, 0)));
            canPlace = true;
            DoubleClick();
            Assert.That((opened, sent), Is.EqualTo((1, 1)));
            canPlace = false;
            DoubleClick();
            Assert.That((opened, sent), Is.EqualTo((2, 1)));
        }
        finally
        {
            InputSystem.RemoveDevice(keyboard);
            Object.DestroyImmediate(go);
        }
    }

    [Test]
    public void SoloPingStaysLocalAndEndsWithTheMatch()
    {
        var grid = new RegionGridDefinition(BattlefieldGridConfiguration.Default);
        using var pings = (MatchTeamPings)Activator.CreateInstance(typeof(MatchTeamPings),
            BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { grid }, null);
        Vector2 point = new((float)((grid.Geometry.MinimumX + grid.Geometry.MaximumX) * .5),
            (float)((grid.Geometry.MinimumY + grid.Geometry.MaximumY) * .5));

        Assert.That(pings.CanPlace, Is.True);
        Assert.That(pings.CanShare, Is.False);
        Assert.That(pings.TrySend(new Vector2(float.NaN, point.y)), Is.False);
        Assert.That(pings.TrySend(new Vector2((float)grid.Geometry.MaximumX + 1, point.y)), Is.False);
        Assert.That(pings.TrySend(point, (TeamPingKind)255), Is.False);
        Assert.That(pings.TrySend(point, TeamPingKind.Retreat), Is.True);
        Assert.That(pings.TrySend(point + Vector2.up), Is.False);
        Assert.That(pings.TryLatest(true, out _, out _), Is.False);
        Assert.That(pings.TryLatest(false, out var local, out float remaining, out var kind), Is.True);
        Assert.That(kind, Is.EqualTo(TeamPingKind.Retreat));
        Assert.That(local, Is.EqualTo(point));
        Assert.That(remaining, Is.GreaterThan(0).And.LessThanOrEqualTo(MatchTeamPings.VisibleSeconds));
        pings.Dispose();
        Assert.That(pings.CanPlace || pings.TryLatest(false, out _, out _) || pings.TrySend(point), Is.False);
    }

    [TestCase(0, 0, TeamPingKind.Location)]
    [TestCase(0, 60, TeamPingKind.Attack)]
    [TestCase(-56, -32, TeamPingKind.Defend)]
    [TestCase(56, -32, TeamPingKind.OnMyWay)]
    [TestCase(0, -64, TeamPingKind.Retreat)]
    [TestCase(32, -56, TeamPingKind.Retreat)]
    [TestCase(64, 0, TeamPingKind.OnMyWay)]
    [TestCase(8, 20, TeamPingKind.Location)]
    public void WheelMapsDirectionsAndKeepsSmallMovementsNeutral(int x, int y, TeamPingKind expected)
    {
        var pick = typeof(TacticalPingWheel).GetMethod("Pick", BindingFlags.Static | BindingFlags.NonPublic);
        var delta = new Vector2(x, y);
        Assert.That(pick.Invoke(null, new object[] { delta, delta }), Is.EqualTo(expected));
        // 가장자리에서 휠만 안쪽으로 이동해도 가만히 누른 입력은 위치 표식입니다.
        Assert.That(pick.Invoke(null, new object[] { Vector2.zero, delta }), Is.EqualTo(TeamPingKind.Location));
    }

    [Test]
    public void OnlyRetreatFlagMovesBrieflyAndRespectsReducedMotion()
    {
        var art = typeof(TacticalPingWheel).Assembly.GetType("TacticalPingArt");
        var frame = art.GetMethod("FlagFrame", BindingFlags.Static | BindingFlags.NonPublic);
        int Frame(TeamPingKind kind, float age, bool reduced = false) =>
            (int)frame.Invoke(null, new object[] { kind, age, reduced });

        Assert.That(Frame(TeamPingKind.Retreat, .26f), Is.GreaterThan(0));
        Assert.That(Frame(TeamPingKind.Retreat, .26f, true), Is.Zero);
        Assert.That(Frame(TeamPingKind.Retreat, 1), Is.Zero);
        Assert.That(Frame(TeamPingKind.OnMyWay, .26f), Is.Zero);
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator HostAndRemoteClientSharePingsAndDropThemAtMatchEnd()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return ExercisePeers();
    }

    private static IEnumerator ExercisePeers()
    {
        ushort port;
        using (var socket = new UdpClient(0)) port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
        var host = CreatePeer("Ping Host", port);
        var client = CreatePeer("Ping Client", port);
        try
        {
            Assert.That(host.StartHost(), Is.True);
            Assert.That(client.StartClient(), Is.True);
            float connectBy = Time.realtimeSinceStartup + 12;
            while (!client.IsConnectedClient && Time.realtimeSinceStartup < connectBy) yield return null;
            Assert.That(client.IsConnectedClient, Is.True);
            var hostPlayer = new PlayerId("ping-host");
            var clientPlayer = new PlayerId("ping-client");
            var config = new MatchConfig(new MatchId("team-ping-runtime"), MatchMode.Cooperative,
                new StageId("stage1"), new DefinitionId("normal"), "test", 1,
                new[] { new PlayerLoadoutSnapshot(hostPlayer, null), new PlayerLoadoutSnapshot(clientPlayer, null) });
            var grid = new RegionGridDefinition(BattlefieldGridConfiguration.Default);
            var descriptor = new NetworkMatchDescriptor(Guid.NewGuid(), 1, config, RegionPolicyMode.Static, grid,
                new[] { new MatchParticipantBinding(host.LocalClientId, hostPlayer, true), new MatchParticipantBinding(client.LocalClientId, clientPlayer, false) });
            using var hostPings = CreatePings(host, descriptor);
            using var clientPings = CreatePings(client, descriptor);
            // 사람 간 패킷이 로컬 동료에게도 전달되지 않는지 실제 NGO 연결에서 확인합니다.
            var intents = new System.Collections.Generic.List<AllyPingKind>();
            Action<AllyPingKind, BattlefieldPoint> record = (kind, _) => intents.Add(kind);
            var subscribe = typeof(MatchTeamPings).GetEvent("LocalIntentAccepted",
                BindingFlags.Instance | BindingFlags.NonPublic).GetAddMethod(true);
            subscribe.Invoke(hostPings, new object[] { record });
            subscribe.Invoke(clientPings, new object[] { record });
            Vector2 center = new((float)((grid.Geometry.MinimumX + grid.Geometry.MaximumX) * .5),
                (float)((grid.Geometry.MinimumY + grid.Geometry.MaximumY) * .5));
            var hostTarget = center + Vector2.down;
            Assert.That(clientPings.TrySend(new Vector2(float.NaN, 0)), Is.False);
            Assert.That(clientPings.TrySend(center, TeamPingKind.OnMyWay), Is.True);
            Assert.That(clientPings.TrySend(hostTarget), Is.False);
            float deadline = Time.realtimeSinceStartup + 5;
            while (!hostPings.TryLatest(true, out _, out _) && Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings, clientPings);
                yield return null;
            }
            Assert.That(hostPings.TryLatest(true, out var fromClient, out _, out var fromClientKind), Is.True);
            Assert.That(fromClientKind, Is.EqualTo(TeamPingKind.OnMyWay));
            Assert.That(fromClient, Is.EqualTo(center));
            Assert.That(hostPings.TrySend(hostTarget, TeamPingKind.Attack), Is.True);
            deadline = Time.realtimeSinceStartup + 5;
            while (!clientPings.TryLatest(true, out _, out _) && Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings, clientPings);
                yield return null;
            }
            Assert.That(clientPings.TryLatest(true, out var fromHost, out float remaining, out var fromHostKind), Is.True);
            Assert.That(fromHostKind, Is.EqualTo(TeamPingKind.Attack));
            Assert.That(fromHost, Is.EqualTo(hostTarget));
            Assert.That(remaining, Is.GreaterThan(0).And.LessThanOrEqualTo(MatchTeamPings.VisibleSeconds));
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(clientPings.TrySend(hostTarget, TeamPingKind.Defend), Is.True);
            deadline = Time.realtimeSinceStartup + 5;
            while (Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings, clientPings);
                if (hostPings.TryLatest(true, out _, out _, out fromClientKind) && fromClientKind == TeamPingKind.Defend)
                    break;
                yield return null;
            }
            Assert.That(fromClientKind, Is.EqualTo(TeamPingKind.Defend));
            Assert.That(intents, Is.Empty);
            clientPings.Dispose();
            Assert.That(clientPings.TryLatest(true, out _, out _), Is.False);
            client.Shutdown();
            deadline = Time.realtimeSinceStartup + 5;
            while (host.ConnectedClientsIds.Count > 1 && Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings);
                yield return null;
            }
            Assert.That(host.ConnectedClientsIds.Count, Is.EqualTo(1));
            Assert.That(hostPings.TryLatest(true, out _, out _), Is.False);
            Assert.That(hostPings.CanPlace, Is.True);
            Assert.That(hostPings.CanShare, Is.False);
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(hostPings.TrySend(center), Is.True);
            Assert.That(hostPings.TryLatest(false, out var soloPoint, out _, out var soloKind), Is.True);
            Assert.That(soloKind, Is.EqualTo(TeamPingKind.Location));
            Assert.That(soloPoint, Is.EqualTo(center));
            Assert.That(intents, Is.Empty);
            yield return new WaitForSecondsRealtime(1.1f);
            Assert.That(hostPings.TrySend(center, TeamPingKind.Retreat), Is.True);
            Assert.That(intents, Is.EqualTo(new[] { AllyPingKind.Retreat }));
            Assert.That(hostPings.TryLatest(true, out _, out _), Is.False);
        }
        finally
        {
            client.Shutdown();
            host.Shutdown();
            Object.DestroyImmediate(client.gameObject);
            Object.DestroyImmediate(host.gameObject);
        }
    }

    private static NetworkManager CreatePeer(string name, ushort port)
    {
        var instance = new GameObject(name);
        var manager = instance.AddComponent<NetworkManager>();
        var transport = instance.AddComponent<UnityTransport>();
        transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
        manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false };
        return manager;
    }

    private static MatchTeamPings CreatePings(NetworkManager manager, NetworkMatchDescriptor descriptor) =>
        (MatchTeamPings)Activator.CreateInstance(typeof(MatchTeamPings), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { manager, descriptor }, null);

    private static void Pump(params MatchTeamPings[] sessions)
    {
        var pump = typeof(MatchTeamPings).GetMethod("Pump", BindingFlags.Instance | BindingFlags.NonPublic);
        foreach (var item in sessions) pump.Invoke(item, null);
    }
}
