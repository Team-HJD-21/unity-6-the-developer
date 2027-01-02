using System;
using System.Runtime.InteropServices;
using Steamworks;
using TeamHJD.Game.Contracts;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Infrastructure
{
    /// <summary>확정된 로비 상대 한 명만 NGO에 연결합니다. Steam 계정 번호는 게임의 연결 ID로 노출하지 않습니다.</summary>
    [DisallowMultipleComponent]
    public sealed class SteamLobbyTransport : NetworkTransport
    {
        private const int Port = 0;
        private readonly IntPtr[] _messages = new IntPtr[1];
        private SteamPlatformService _steam;
        private LobbyDeparture _pair;
        private Callback<SteamNetConnectionStatusChangedCallback_t> _callback;
        private HSteamListenSocket _listener;
        private HSteamNetConnection _connection;
        private NetworkEvent _pending = NetworkEvent.Nothing;
        private bool _connected;
        private long _latestUnreliable;
        private NetworkManager _manager;
        private NetworkTransport _previous;
        private byte[] _buffer = new byte[4096];

        public override ulong ServerClientId => 0;
        private ulong RemoteId => _pair.IsHost ? 1UL : ServerClientId;
        public bool IsPartnerConnected => _connected && PairIsCurrent;
        private bool PairIsCurrent => _steam != null && _steam.IsInitialized && _steam.CurrentUser != null &&
            _pair == _steam.Departure && _pair != null && _pair.Matches(_steam.CurrentLobby);

        public void Configure(SteamPlatformService steam, NetworkManager manager)
        {
            if (_callback != null) throw new InvalidOperationException("이미 Steam 연결을 사용하고 있습니다.");
            _steam = steam ?? throw new ArgumentNullException(nameof(steam));
            _pair = steam.Departure ?? throw new InvalidOperationException("출격할 로비가 필요합니다.");
            _manager = manager;
            _previous = manager.NetworkConfig.NetworkTransport;
            manager.NetworkConfig.NetworkTransport = this;
        }

        public override void Initialize(NetworkManager networkManager = null) { }

        private bool Begin(bool host)
        {
            if (_callback != null || !PairIsCurrent || _pair.IsHost != host) return false;
            _callback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionChanged);
            _steam.Stopping += Shutdown;
            SteamNetworkingUtils.InitRelayNetworkAccess();
            return true;
        }

        public override bool StartServer()
        {
            if (!Begin(true)) return false;
            _listener = SteamNetworkingSockets.CreateListenSocketP2P(Port, 0, null);
            if (_listener != HSteamListenSocket.Invalid) return true;
            Shutdown();
            return false;
        }

        public override bool StartClient()
        {
            if (!Begin(false)) return false;
            var remote = new SteamNetworkingIdentity();
            remote.SetSteamID64(_pair.PeerId);
            _connection = SteamNetworkingSockets.ConnectP2P(ref remote, Port, 0, null);
            if (_connection != HSteamNetConnection.Invalid) return true;
            Shutdown();
            return false;
        }

        private void OnConnectionChanged(SteamNetConnectionStatusChangedCallback_t change)
        {
            var info = change.m_info;
            var incoming = change.m_hConn;
            if (_callback == null) return;
            if (_pair.IsHost && info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting)
            {
                if (info.m_hListenSocket != _listener || _listener == HSteamListenSocket.Invalid) return;
                if (!PairIsCurrent || info.m_identityRemote.GetSteamID64() != _pair.PeerId ||
                    _connection != HSteamNetConnection.Invalid ||
                    SteamNetworkingSockets.AcceptConnection(incoming) != EResult.k_EResultOK)
                {
                    SteamNetworkingSockets.CloseConnection(incoming, 0, "Outside departure", false);
                    return;
                }
                _connection = incoming;
            }
            if (incoming != _connection) return;
            switch (info.m_eState)
            {
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected:
                    if (!PairIsCurrent || info.m_identityRemote.GetSteamID64() != _pair.PeerId)
                    {
                        Drop();
                        return;
                    }
                    _pending = NetworkEvent.Connect;
                    _connected = true;
                    break;
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer:
                case ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    Drop();
                    break;
            }
        }

        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            clientId = _pair == null ? 0 : RemoteId;
            receiveTime = Time.realtimeSinceStartup;
            payload = default;
            if (_callback == null) return NetworkEvent.Nothing;
            if (!PairIsCurrent && _connection != HSteamNetConnection.Invalid) Drop();
            if (_pending != NetworkEvent.Nothing)
            {
                var next = _pending;
                _pending = NetworkEvent.Nothing;
                return next;
            }
            if (!_connected) return NetworkEvent.Nothing;
            int count = SteamNetworkingSockets.ReceiveMessagesOnConnection(_connection, _messages, 1);
            if (count == 0) return NetworkEvent.Nothing;
            if (count < 0) { Drop(); return NetworkEvent.Nothing; }
            try
            {
                var message = SteamNetworkingMessage_t.FromIntPtr(_messages[0]);
                int length = message.m_cbSize;
                if (length <= 0 || length > Constants.k_cbMaxSteamNetworkingSocketsMessageSizeSend)
                {
                    Drop();
                    return NetworkEvent.Nothing;
                }
                // 전장 위치는 더 최근 패킷을 적용한 뒤 옛 좌표로 되돌아가지 않습니다.
                if ((message.m_nFlags & Constants.k_nSteamNetworkingSend_Reliable) == 0)
                {
                    if (message.m_nMessageNumber <= _latestUnreliable) return NetworkEvent.Nothing;
                    _latestUnreliable = message.m_nMessageNumber;
                }
                // NGO는 다음 Poll 전 이 구간을 소비합니다. Steam의 수신 메모리는 이번 호출에서 반환합니다.
                if (_buffer.Length < length) _buffer = new byte[length];
                Marshal.Copy(message.m_pData, _buffer, 0, length);
                payload = new ArraySegment<byte>(_buffer, 0, length);
                return NetworkEvent.Data;
            }
            finally { SteamNetworkingMessage_t.Release(_messages[0]); }
        }

        public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery)
        {
            if (!_connected || clientId != RemoteId || payload.Count == 0) return;
            // 이동 샘플 재전송으로 명령과 준비 신호가 지연되지 않게 합니다.
            bool reliable = networkDelivery != NetworkDelivery.Unreliable &&
                networkDelivery != NetworkDelivery.UnreliableSequenced;
            int flags = reliable ? Constants.k_nSteamNetworkingSend_Reliable : Constants.k_nSteamNetworkingSend_UnreliableNoNagle;
            var pin = GCHandle.Alloc(payload.Array, GCHandleType.Pinned);
            try
            {
                var data = IntPtr.Add(pin.AddrOfPinnedObject(), payload.Offset);
                var result = SteamNetworkingSockets.SendMessageToConnection(_connection, data, (uint)payload.Count, flags, out _);
                if (result != EResult.k_EResultOK && reliable) Drop();
            }
            finally { pin.Free(); }
        }

        public override ulong GetCurrentRtt(ulong clientId)
        {
            if (!_connected || clientId != RemoteId) return 0;
            return TryReadStatus(out var status) ? (ulong)Math.Max(0, status.m_nPing) : 0;
        }

        /// <summary>연결된 상대의 Steam 실측치다. 품질은 순서대로 전달된 비율이며 음수는 측정 전이다.</summary>
        public readonly struct LinkSample
        {
            public readonly int PingMs;
            public readonly float Quality, InBytesPerSecond, OutBytesPerSecond;

            internal LinkSample(int pingMs, float quality, float received, float sent)
            {
                PingMs = pingMs;
                Quality = quality;
                InBytesPerSecond = received;
                OutBytesPerSecond = sent;
            }
        }

        /// <summary>진단용으로 상대 연결만 읽는다. SDK가 응답하지 않으면 0ms로 기록하지 않는다.</summary>
        public bool TrySamplePartner(out LinkSample sample)
        {
            sample = default;
            if (!IsPartnerConnected || !TryReadStatus(out var status)) return false;
            sample = new LinkSample(status.m_nPing, status.m_flConnectionQualityLocal,
                status.m_flInBytesPerSec, status.m_flOutBytesPerSec);
            return true;
        }

        private bool TryReadStatus(out SteamNetConnectionRealTimeStatus_t status)
        {
            status = new SteamNetConnectionRealTimeStatus_t();
            var lane = new SteamNetConnectionRealTimeLaneStatus_t();
            var result = SteamNetworkingSockets.GetConnectionRealTimeStatus(_connection, ref status, 0, ref lane);
            return result == EResult.k_EResultOK;
        }

        public override void DisconnectLocalClient() => Drop();
        public override void DisconnectRemoteClient(ulong clientId)
        {
            if (_pair != null && _pair.IsHost && clientId == RemoteId) Drop();
        }

        private void Drop()
        {
            if (_connection == HSteamNetConnection.Invalid) return;
            SteamNetworkingSockets.CloseConnection(_connection, 0, "Departure ended", false);
            _connection = HSteamNetConnection.Invalid;
            _pending = NetworkEvent.Disconnect;
            _connected = false;
            _latestUnreliable = 0;
        }

        private void OnDestroy() => Shutdown();

        public override void Shutdown()
        {
            if (_steam != null) _steam.Stopping -= Shutdown;
            _callback?.Dispose();
            _callback = null;
            Drop();
            if (_listener != HSteamListenSocket.Invalid) SteamNetworkingSockets.CloseListenSocket(_listener);
            _listener = HSteamListenSocket.Invalid;
            _pending = NetworkEvent.Nothing;
            if (_manager != null && _manager.NetworkConfig.NetworkTransport == this)
                _manager.NetworkConfig.NetworkTransport = _previous;
            _manager = null;
            _previous = null;
            if (_steam != null) _steam.EndDeparture(_pair);
            _steam = null;
            _pair = null;
        }
    }
}
