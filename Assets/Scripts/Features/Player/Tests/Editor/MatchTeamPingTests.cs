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
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class MatchTeamPingTests
{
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
            Vector2 center = new((float)((grid.Geometry.MinimumX + grid.Geometry.MaximumX) * .5),
                (float)((grid.Geometry.MinimumY + grid.Geometry.MaximumY) * .5));
            var hostTarget = center + Vector2.down;
            Assert.That(clientPings.TrySend(new Vector2(float.NaN, 0)), Is.False);
            Assert.That(clientPings.TrySend(center), Is.True);
            Assert.That(clientPings.TrySend(hostTarget), Is.False);
            float deadline = Time.realtimeSinceStartup + 5;
            while (!hostPings.TryLatest(true, out _, out _) && Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings, clientPings);
                yield return null;
            }
            Assert.That(hostPings.TryLatest(true, out var fromClient, out _), Is.True);
            Assert.That(fromClient, Is.EqualTo(center));
            Assert.That(hostPings.TrySend(hostTarget), Is.True);
            deadline = Time.realtimeSinceStartup + 5;
            while (!clientPings.TryLatest(true, out _, out _) && Time.realtimeSinceStartup < deadline)
            {
                Pump(hostPings, clientPings);
                yield return null;
            }
            Assert.That(clientPings.TryLatest(true, out var fromHost, out float remaining), Is.True);
            Assert.That(fromHost, Is.EqualTo(hostTarget));
            Assert.That(remaining, Is.GreaterThan(0).And.LessThanOrEqualTo(MatchTeamPings.VisibleSeconds));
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
