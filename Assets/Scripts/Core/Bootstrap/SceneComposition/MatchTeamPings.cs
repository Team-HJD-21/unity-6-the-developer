using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>현재 협동 Match의 참가자끼리 잠깐 표시할 위치를 Host 확인 뒤 공유합니다.</summary>
    public sealed class MatchTeamPings : IDisposable
    {
        private const string MessageName = "teamhjd.core.match-ping.v1";
        private const byte Request = byte.MaxValue;
        private const int PayloadBytes = 25;
        private const double SendInterval = 1;
        public const float VisibleSeconds = 7;

        private readonly NetworkManager _manager;
        private readonly NetworkMatchDescriptor _descriptor;
        private readonly NgoMessageChannel _channel;
        private readonly Ping[] _pings;
        private readonly double[] _nextAllowed;
        private double _nextLocal;
        private bool _disposed;
        private struct Ping
        {
            public Vector2 Position;
            public double ShowUntil;
        }

        internal MatchTeamPings(NetworkManager manager, NetworkMatchDescriptor descriptor)
        {
            _manager = manager;
            _descriptor = descriptor;
            _pings = new Ping[descriptor.Participants.Count];
            _nextAllowed = new double[_pings.Length];
            _channel = new NgoMessageChannel(manager, MessageName, PayloadBytes);
            _channel.MessageReceived += Receive;
            _manager.OnClientDisconnectCallback += Forget;
        }

        public bool CanShare => !_disposed && _manager.IsListening &&
            _descriptor.Participants.Count > 1 && (_manager.IsServer
                ? _manager.ConnectedClientsIds.Count > 1 : _manager.IsConnectedClient);

        /// <summary>현재 협동 참가자에게 사용자가 찍은 월드 좌표를 공유합니다.</summary>
        public bool TrySend(Vector2 position)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!CanShare || now < _nextLocal || !IsWithinBattlefield(position) ||
                !_descriptor.TryGetSlot(_manager.LocalClientId, out int slot)) return false;
            bool sent = _manager.IsServer
                ? Confirm(slot, position, now)
                : _channel.TrySend(NetworkManager.ServerClientId, Encode(Request, position));
            if (sent) _nextLocal = now + SendInterval;
            return sent;
        }

        public bool TryLatest(bool teammatesOnly, out Vector2 position, out float remainingSeconds)
        {
            position = default;
            remainingSeconds = 0;
            if (_disposed) return false;
            double now = Time.realtimeSinceStartupAsDouble;
            _descriptor.TryGetSlot(_manager.LocalClientId, out int local);
            for (int i = 0; i < _pings.Length; i++)
            {
                if (teammatesOnly && i == local) continue;
                float remaining = (float)(_pings[i].ShowUntil - now);
                if (remaining <= remainingSeconds) continue;
                remainingSeconds = remaining;
                position = _pings[i].Position;
            }
            return remainingSeconds > 0;
        }

        private void Receive(ulong sender, byte[] payload)
        {
            if (_disposed || payload.Length != PayloadBytes || new Guid(payload.AsSpan(0, 16)) != _descriptor.DescriptorId) return;
            byte slot = payload[16];
            var position = new Vector2(BitConverter.ToSingle(payload, 17), BitConverter.ToSingle(payload, 21));
            if (!IsWithinBattlefield(position)) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_manager.IsServer)
            {
                // 송신자가 본문에 적은 슬롯이 아닌 접속 정보에서 참가자를 확인합니다.
                if (slot == Request && _descriptor.TryGetSlot(sender, out int verifiedSlot))
                    Confirm(verifiedSlot, position, now);
            }
            else if (sender == NetworkManager.ServerClientId && slot < _pings.Length)
                Remember(slot, position, now);
        }

        private bool Confirm(int slot, Vector2 position, double now)
        {
            if (now < _nextAllowed[slot] || _manager.ConnectedClientsIds.Count < 2) return false;
            _nextAllowed[slot] = now + SendInterval;
            Remember(slot, position, now);
            var payload = Encode((byte)slot, position);
            foreach (var participant in _descriptor.Participants)
                if (participant.ConnectionId != _manager.LocalClientId)
                    _channel.TrySend(participant.ConnectionId, payload);
            return true;
        }

        private bool IsWithinBattlefield(Vector2 position)
        {
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y)) return false;
            var grid = _descriptor.RegionGrid.Geometry;
            return position.x >= grid.MinimumX && position.x <= grid.MaximumX &&
                position.y >= grid.MinimumY && position.y <= grid.MaximumY;
        }

        private byte[] Encode(byte slot, Vector2 position)
        {
            var payload = new byte[PayloadBytes];
            _descriptor.DescriptorId.TryWriteBytes(payload.AsSpan(0, 16));
            payload[16] = slot;
            BitConverter.TryWriteBytes(payload.AsSpan(17, 4), position.x);
            BitConverter.TryWriteBytes(payload.AsSpan(21, 4), position.y);
            return payload;
        }

        private void Remember(int slot, Vector2 position, double now) =>
            _pings[slot] = new Ping { Position = position, ShowUntil = now + VisibleSeconds };

        private void Forget(ulong connectionId)
        {
            if (_descriptor.TryGetSlot(connectionId, out int slot)) _pings[slot] = default;
        }

        internal void Pump() => _channel.Pump();
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _manager.OnClientDisconnectCallback -= Forget;
            _channel.MessageReceived -= Receive;
            _channel.Dispose();
        }
    }
}
