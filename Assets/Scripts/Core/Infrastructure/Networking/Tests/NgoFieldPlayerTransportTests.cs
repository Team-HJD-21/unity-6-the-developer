using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;

namespace TeamHJD.Game.Infrastructure.Tests
{
    public sealed class NgoFieldPlayerTransportTests
    {
        private readonly PlayerId _owner = new PlayerId("host");
        private NetworkManager _host, _guest;
        private NgoFieldPlayerTransport _authority, _replica;

        [TestCase(0, false)]
        [TestCase(1, true)]
        [TestCase(4, true)]
        [TestCase(5, false)]
        public void OnlyExistingWeaponSlotsCanBeRequested(int slot, bool valid)
        {
            Assert.That(new FieldCombatAction(FieldCombatKind.Equip, 0, 0, (byte)slot).IsValid, Is.EqualTo(valid));
            Assert.That(new FieldCombatAction(FieldCombatKind.Fire, float.NaN, 0).IsValid, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.SkillE, 0, float.PositiveInfinity).IsValid, Is.False);
            Assert.That(new FieldCombatAction((FieldCombatKind)99, 0, 0).IsValid, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.SkillQ, 2, 3).IsRequest, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.PlaceSkillQ, 2, 3).IsRequest, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.PlaceSkillQ, 2, 3, 1).IsRequest, Is.True);
            Assert.That(new FieldCombatAction(FieldCombatKind.SkillQ, 2, 3, 1).IsValid, Is.True);
        }

        [TestCase(FieldCombatKind.PrecisionFire)]
        [TestCase(FieldCombatKind.TravelPortal)]
        [TestCase(FieldCombatKind.RecoverDevice)]
        public void ContextActionsDoNotAcceptAnExplicitSlot(FieldCombatKind kind)
        {
            Assert.That(new FieldCombatAction(kind, 1, 2).IsRequest, Is.True);
            Assert.That(new FieldCombatAction(kind, 1, 2, 1).IsRequest, Is.False);
        }

        [Test]
        public void TurretStatusAndShotsRequireAnExistingSlotAndValidState()
        {
            Assert.That(new FieldCombatAction(FieldCombatKind.DeployTurretQ, 0, 0, 2).IsRequest, Is.True);
            Assert.That(new FieldCombatAction(FieldCombatKind.DeployTurretE, 0, 0, 3).IsRequest, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.TurretFire, 0, 0, 0).IsRequest, Is.False);
            Assert.That(new FieldCombatAction(FieldCombatKind.TurretFire, 0, 0, 3).IsValid, Is.False);
            Assert.That(new FieldTurretSlot(FieldTurretPhase.Available, 101, 100).IsValid, Is.False);
            Assert.That(new FieldTurretSlot(FieldTurretPhase.Deployed, 0, 100).IsValid, Is.False);
            Assert.That(new FieldTurretSlot(FieldTurretPhase.Deployed, 50, 100, heading: float.NaN).IsValid, Is.False);
            Assert.That(new FieldTurretSlot(FieldTurretPhase.Rebuilding, remaining: -1).IsValid, Is.False);
        }

        [Test]
        public void PortalStateRequiresFiniteCoordinatesAndTwoKnownSlots()
        {
            Assert.That(new FieldPortalState(4, 0, 0, 0, 0).IsValid, Is.False);
            Assert.That(new FieldPortalState(2, 0, 0, 1, float.NaN).IsValid, Is.False);
            Assert.That(new FieldPortalState(1, 0, 0, 0, 0).IsValid, Is.True);
        }

        [UnityTest]
        public IEnumerator TwoPeersExchangeActionsOnceAndClearAbsentPartner()
        {
            ushort port;
            using (var socket = new UdpClient(0)) port = (ushort)((IPEndPoint)socket.Client.LocalEndPoint).Port;
            _host = Create("Host", port);
            _guest = Create("Guest", port);
            Assert.That(_host.StartHost(), Is.True);
            Assert.That(_guest.StartClient(), Is.True);
            yield return WaitFor(() => _guest.IsConnectedClient && _host.ConnectedClients.Count == 2);

            Guid descriptor = Guid.NewGuid();
            _authority = new NgoFieldPlayerTransport(_host, descriptor, _owner);
            _replica = new NgoFieldPlayerTransport(_guest, Guid.NewGuid(), _owner);
            var requests = new List<FieldCombatKind>();
            var results = new List<ulong>();
            var senders = new List<ulong>();
            _authority.RequestReceived += (sender, action) =>
            {
                requests.Add(action.Kind);
                senders.Add(sender);
            };
            var fire = new FieldCombatAction(FieldCombatKind.Fire, 5, -2);
            // 이전 세대 입력은 유효한 첫 요청보다 먼저 도착해도 순번을 차지하지 않습니다.
            Assert.That(_replica.SendRequest(9, fire), Is.True);
            _replica.Dispose();
            _replica = new NgoFieldPlayerTransport(_guest, descriptor, _owner);
            _replica.ConfirmationReceived += (actor, action) => results.Add(actor);
            Assert.That(_authority.SendRequest(1, fire), Is.False);
            Assert.That(_replica.SendConfirmation(0, 0, 1, fire), Is.False);
            Assert.That(_replica.SendRequest(0, fire), Is.False);
            Assert.That(_replica.SendRequest(1, new FieldCombatAction(FieldCombatKind.SkillQ, 2, 3)), Is.False);
            Assert.That(_replica.SendRequest(1, new FieldCombatAction(FieldCombatKind.Equip, 0, 0, 2)), Is.True);
            Assert.That(_replica.SendRequest(2, fire), Is.True);
            _replica.SendRequest(2, fire);
            _replica.SendRequest(1, fire);
            _replica.SendRequest(3, new FieldCombatAction(FieldCombatKind.SkillQ, -2, 3, 9));
            _replica.SendRequest(4, new FieldCombatAction(FieldCombatKind.SkillE, 12, -3, 6));
            _replica.SendRequest(5, new FieldCombatAction(FieldCombatKind.TravelPortal, 0, 0));
            _replica.SendRequest(6, new FieldCombatAction(FieldCombatKind.RecoverDevice, 0, 0));
            _replica.SendRequest(7, new FieldCombatAction(FieldCombatKind.PrecisionFire, 3, 4));
            yield return WaitFor(() => requests.Count >= 7);
            Assert.That(requests, Is.EqualTo(new[] { FieldCombatKind.Equip, FieldCombatKind.Fire, FieldCombatKind.SkillQ,
                FieldCombatKind.SkillE, FieldCombatKind.TravelPortal, FieldCombatKind.RecoverDevice, FieldCombatKind.PrecisionFire }));
            ulong guest = _guest.LocalClientId;
            Assert.That(senders, Is.All.EqualTo(guest));
            Assert.That(results, Is.Empty, "요청 수신만으로 수행을 확정하면 안 됩니다.");
            Assert.That(_authority.SendConfirmation(guest, guest + 1, 1, fire), Is.False);
            Assert.That(_authority.SendConfirmation(guest, guest, 1, fire), Is.True);
            _authority.SendConfirmation(guest, guest, 1, fire);
            _authority.SendConfirmation(guest, _host.LocalClientId, 2, fire);
            yield return WaitFor(() => results.Count >= 2);
            Assert.That(results, Is.EqualTo(new[] { guest, _host.LocalClientId }));
            FieldCombatAction cast = default;
            _replica.ConfirmationReceived += (_, action) => cast = action;
            var bomb = new FieldCombatAction(FieldCombatKind.SkillE, -2, 3, 1);
            Assert.That(_authority.SendConfirmation(guest, guest, 3, bomb), Is.True);
            yield return WaitFor(() => cast.Kind == FieldCombatKind.SkillE);
            Assert.That(cast, Is.EqualTo(bomb));
            var turretFire = new FieldCombatAction(FieldCombatKind.TurretFire, -4, 8, 2);
            Assert.That(_replica.SendRequest(8, turretFire), Is.False);
            Assert.That(_authority.SendConfirmation(guest, guest, 4, turretFire), Is.True);
            yield return WaitFor(() => cast.Kind == FieldCombatKind.TurretFire);
            Assert.That(cast, Is.EqualTo(turretFire));

            var rescueInput = new List<bool>();
            _authority.InputReceived += (sender, seq, move, dash, held) =>
            {
                if (sender == guest) rescueInput.Add(held);
            };
            _replica.SendInput(1, Vector2.zero, 0, true);
            yield return WaitFor(() => rescueInput.Count == 1);
            _replica.SendInput(2, Vector2.zero, 0, false);
            yield return WaitFor(() => rescueInput.Count == 2);
            Assert.That(rescueInput, Is.EqualTo(new[] { true, false }));
            byte rescue = 0;
            ushort remaining = 0;
            FieldPartnerState? partner = null;
            uint latest = 0;
            (float Speed, bool Rooted) movement = default;
            _replica.StateReceived += (sequence, position, health, max, speed, rooted, other, availability, tenths) =>
            {
                partner = other;
                rescue = availability;
                remaining = tenths;
                movement = (speed, rooted);
                latest = sequence;
            };
            _authority.SendState(guest, 1, Vector2.right, 80, 100, .85f, true,
                new FieldPartnerState(_owner, new BattlefieldPoint(5, -6), 0, 150), 128, 547);
            yield return WaitFor(() => latest == 1);
            Assert.That(partner.Value.Player, Is.EqualTo(_owner));
            Assert.That(partner.Value.Health, Is.Zero);
            Assert.That(rescue, Is.EqualTo(128));
            Assert.That(remaining, Is.EqualTo(547));
            Assert.That(partner.Value.Position, Is.EqualTo(new BattlefieldPoint(5, -6)));
            Assert.That(movement, Is.EqualTo((.85f, true)));
            _authority.SendState(guest, 2, Vector2.right, 80, 100, 1f, false, null);
            yield return WaitFor(() => latest == 2);
            Assert.That(partner.HasValue, Is.False);
            Assert.That(rescue, Is.Zero);
            Assert.That(movement, Is.EqualTo((1f, false)));

            Vector2 aim = Vector2.zero;
            _authority.AimReceived += (_, direction) => aim = direction;
            _replica.SendAim(1, Vector2.left);
            yield return WaitFor(() => aim == Vector2.left);
            FieldCombatStatus confirmed = default;
            FieldActorPose pose = default;
            _replica.CombatStatusReceived += (state, peer) => { confirmed = state; pose = peer; };
            var turrets = new FieldTurretSlots(
                new FieldTurretSlot(FieldTurretPhase.Deployed, 60, 115, x: -10, y: 4, heading: 270),
                new FieldTurretSlot(FieldTurretPhase.Available, 85, 100),
                new FieldTurretSlot(FieldTurretPhase.Rebuilding, remaining: 17.5f));
            var ownWalls = new FieldBarrierSlots(new FieldBarrier(0, 0, 2, 4, 255), default,
                new FieldBarrier(-8, 1, 2, 1, 1));
            var peerWalls = new FieldBarrierSlots(default, new FieldBarrier(1, -2, 3, 4, 127), default);
            var status = new FieldCombatStatus(2, 14, 15, .5f, new FieldSkillStatus(1, 2, 1f, 3f, isReady: true),
                new FieldSkillStatus(2, 1, 0f, 3f, isReady: false),
                0, 1, FieldSkillPose.CryoCharge, turrets, new FieldPortalState(3, -4, 3, 7, -8), ownWalls);
            var partnerTurrets = new FieldTurretSlots(
                new FieldTurretSlot(FieldTurretPhase.Deployed, 270, 300, x: 3, y: 8, heading: 20), default,
                new FieldTurretSlot(FieldTurretPhase.Deployed, 10, 100, x: -2, y: 9, heading: 90));
            var partnerPose = new FieldActorPose(-1, 0, 3, .85f, true, peerWalls, partnerTurrets);
            _authority.SendCombatStatus(guest, 2, status, partnerPose);
            yield return WaitFor(() => confirmed.Weapon == 2);
            Assert.That(confirmed, Is.EqualTo(status));
            Assert.That(pose, Is.EqualTo(partnerPose));
            _authority.SendCombatStatus(guest, 1, new FieldCombatStatus(1, 0, 0, -1, default, default, 0, 0), partnerPose);
            yield return null;
            yield return null;
            Assert.That(confirmed, Is.EqualTo(status));
            var cleared = new FieldActorPose(0, -1, 2, 1, false);
            _authority.SendCombatStatus(guest, 3, status, cleared);
            yield return WaitFor(() => pose.Weapon == 2);
            Assert.That(pose, Is.EqualTo(cleared));
        }

        private static NetworkManager Create(string name, ushort port)
        {
            var go = new GameObject(name);
            var manager = go.AddComponent<NetworkManager>();
            var transport = go.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, EnableSceneManagement = false };
            return manager;
        }

        private static IEnumerator WaitFor(Func<bool> condition)
        {
            float until = Time.realtimeSinceStartup + 10;
            while (!condition() && Time.realtimeSinceStartup < until) yield return null;
            Assert.That(condition(), Is.True);
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            _replica?.Dispose();
            _authority?.Dispose();
            if (_guest != null) _guest.Shutdown();
            if (_host != null) _host.Shutdown();
            yield return null;
            if (_guest != null) UnityEngine.Object.Destroy(_guest.gameObject);
            if (_host != null) UnityEngine.Object.Destroy(_host.gameObject);
            yield return null;
        }
    }
}
