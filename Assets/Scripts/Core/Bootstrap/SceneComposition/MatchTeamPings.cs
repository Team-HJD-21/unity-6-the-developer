using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>플레이어가 표시할 의도입니다. 값은 네트워크 메시지에 그대로 기록됩니다.</summary>
    public enum TeamPingKind : byte { Location = 0, Attack = 1, Defend = 2, Retreat = 3, OnMyWay = 4 }

    /// <summary>현재 매치의 위치 표식을 관리합니다. 동료가 접속해 있으면 Host가 좌표를 확인한 뒤 공유합니다.</summary>
    public sealed class MatchTeamPings : IDisposable
    {
        private const string MessageName = "teamhjd.core.match-ping.v2";
        private const byte Request = byte.MaxValue;
        private const int PayloadBytes = 26; // 매치 16 + 슬롯 1 + 좌표 8 + 종류 1
        private const double SendInterval = 1;
        public const float VisibleSeconds = 7;

        private readonly RegionGridDefinition _grid;
        private readonly NetworkManager _manager;
        private readonly NetworkMatchDescriptor _descriptor;
        private readonly NgoMessageChannel _channel;
        private readonly Ping[] _pings;
        private readonly double[] _nextAllowed;
        private double _nextLocal;
        private bool _disposed;
        internal event Action<AllyPingKind, BattlefieldPoint> LocalIntentAccepted;

        private struct Ping
        {
            public Vector2 Position;
            public TeamPingKind Kind;
            public double ShowUntil;
        }

        internal MatchTeamPings(RegionGridDefinition grid) : this(grid, 1) { }

        private MatchTeamPings(RegionGridDefinition grid, int slots)
        {
            _grid = grid;
            _pings = new Ping[slots];
            _nextAllowed = new double[slots];
        }

        internal MatchTeamPings(NetworkManager manager, NetworkMatchDescriptor descriptor)
            : this(descriptor.RegionGrid, descriptor.Participants.Count)
        {
            // 단독 출격은 로컬 표식만 필요합니다. Ally는 네트워크 수신자가 아닙니다.
            if (descriptor.Participants.Count == 1) return;
            _manager = manager;
            _descriptor = descriptor;
            _channel = new NgoMessageChannel(manager, MessageName, PayloadBytes);
            _channel.MessageReceived += Receive;
            _manager.OnClientDisconnectCallback += Forget;
        }

        public bool CanShare => !_disposed && _manager != null && _manager.IsListening &&
            (_manager.IsServer ? _manager.ConnectedClientsIds.Count > 1 : _manager.IsConnectedClient);

        // Guest 퇴장 후에도 남은 Host는 자기 위치 표식을 계속 사용할 수 있습니다.
        public bool CanPlace => !_disposed && (_channel == null || CanShare ||
            (_manager != null && _manager.IsListening && _manager.IsServer));

        /// <summary>검증된 표식을 남깁니다. 로컬 요청 중 행동 의도가 있는 종류만 동료 판단에 전달합니다.</summary>
        public bool TrySend(Vector2 position, TeamPingKind kind = TeamPingKind.Location)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (!CanPlace || now < _nextLocal || !IsValid(kind) || !IsWithinBattlefield(position)) return false;
            int slot = 0;
            if (_channel != null && !_descriptor.TryGetSlot(_manager.LocalClientId, out slot)) return false;
            if (!CanShare)
            {
                Remember(slot, position, kind, now);
                _nextLocal = now + SendInterval;
                // 사람 간 공유 메시지나 Guest가 남긴 표식을 새 동료의 요청으로 재생하지 않습니다.
                AllyPingKind? intent = kind switch
                {
                    TeamPingKind.Attack => AllyPingKind.Attack,
                    TeamPingKind.Defend => AllyPingKind.Defend,
                    TeamPingKind.Retreat => AllyPingKind.Retreat,
                    _ => null
                };
                if (intent.HasValue)
                    LocalIntentAccepted?.Invoke(intent.Value, new BattlefieldPoint(position.x, position.y));
                return true;
            }
            bool sent = _manager.IsServer
                ? Confirm(slot, position, kind, now)
                : _channel.TrySend(NetworkManager.ServerClientId, Encode(Request, position, kind));
            if (sent) _nextLocal = now + SendInterval;
            return sent;
        }

        public bool TryLatest(bool teammatesOnly, out Vector2 position, out float remainingSeconds)
            => TryLatest(teammatesOnly, out position, out remainingSeconds, out _);

        public bool TryLatest(bool teammatesOnly, out Vector2 position, out float remainingSeconds, out TeamPingKind kind)
        {
            kind = default;
            position = default;
            remainingSeconds = 0;
            if (_disposed) return false;
            double now = Time.realtimeSinceStartupAsDouble;
            int local = 0;
            if (_channel != null && (_manager == null || !_descriptor.TryGetSlot(_manager.LocalClientId, out local)))
                return false;
            for (int i = 0; i < _pings.Length; i++)
            {
                if (teammatesOnly && i == local) continue;
                float remaining = (float)(_pings[i].ShowUntil - now);
                if (remaining <= remainingSeconds) continue;
                remainingSeconds = remaining;
                position = _pings[i].Position;
                kind = _pings[i].Kind;
            }
            return remainingSeconds > 0;
        }

        private void Receive(ulong sender, byte[] payload)
        {
            if (_disposed || payload.Length != PayloadBytes || new Guid(payload.AsSpan(0, 16)) != _descriptor.DescriptorId) return;
            byte slot = payload[16];
            var position = new Vector2(BitConverter.ToSingle(payload, 17), BitConverter.ToSingle(payload, 21));
            var kind = (TeamPingKind)payload[25];
            if (!IsValid(kind) || !IsWithinBattlefield(position)) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (_manager.IsServer)
            {
                // 송신자가 본문에 적은 슬롯이 아닌 접속 정보에서 참가자를 확인합니다.
                if (slot == Request && _descriptor.TryGetSlot(sender, out int verifiedSlot))
                    Confirm(verifiedSlot, position, kind, now);
            }
            else if (sender == NetworkManager.ServerClientId && slot < _pings.Length)
                Remember(slot, position, kind, now);
        }

        private static bool IsValid(TeamPingKind kind) => kind is TeamPingKind.Location or TeamPingKind.Attack
            or TeamPingKind.Defend or TeamPingKind.Retreat or TeamPingKind.OnMyWay;

        private bool Confirm(int slot, Vector2 position, TeamPingKind kind, double now)
        {
            if (now < _nextAllowed[slot] || _manager.ConnectedClientsIds.Count < 2) return false;
            _nextAllowed[slot] = now + SendInterval;
            Remember(slot, position, kind, now);
            var payload = Encode((byte)slot, position, kind);
            foreach (var participant in _descriptor.Participants)
                if (participant.ConnectionId != _manager.LocalClientId)
                    _channel.TrySend(participant.ConnectionId, payload);
            return true;
        }

        private bool IsWithinBattlefield(Vector2 position)
        {
            if (!float.IsFinite(position.x) || !float.IsFinite(position.y)) return false;
            var grid = _grid.Geometry;
            return position.x >= grid.MinimumX && position.x <= grid.MaximumX &&
                position.y >= grid.MinimumY && position.y <= grid.MaximumY;
        }

        private byte[] Encode(byte slot, Vector2 position, TeamPingKind kind)
        {
            var payload = new byte[PayloadBytes];
            _descriptor.DescriptorId.TryWriteBytes(payload.AsSpan(0, 16));
            payload[16] = slot;
            BitConverter.TryWriteBytes(payload.AsSpan(17, 4), position.x);
            BitConverter.TryWriteBytes(payload.AsSpan(21, 4), position.y);
            payload[25] = (byte)kind;
            return payload;
        }

        private void Remember(int slot, Vector2 position, TeamPingKind kind, double now) =>
            _pings[slot] = new Ping { Position = position, Kind = kind, ShowUntil = now + VisibleSeconds };

        private void Forget(ulong connectionId)
        {
            if (_descriptor.TryGetSlot(connectionId, out int slot)) _pings[slot] = default;
        }

        internal void Pump() => _channel?.Pump();
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            LocalIntentAccepted = null;
            if (_channel == null) return;
            _manager.OnClientDisconnectCallback -= Forget;
            _channel.MessageReceived -= Receive;
            _channel.Dispose();
        }
    }
}
