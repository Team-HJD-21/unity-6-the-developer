using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Infrastructure
{
    /// <summary>Match 세대별로 Client 이동 의도와 Host 확정 필드 상태를 교환합니다.</summary>
    public sealed partial class NgoFieldPlayerTransport : IDisposable
    {
        private const string Channel = "teamhjd.match.field-player.v3";
        // 헤더에는 세대 ID, 순번, 2차원 좌표가 들어갑니다.
        private const int HeaderBytes = 2 * sizeof(ulong) + sizeof(uint) + 2 * sizeof(float);
        private const int InputBytes = HeaderBytes + sizeof(uint);
        private const int PartnerBytes = 2 * sizeof(float) + 2 * sizeof(int);
        private const int StateBytes = HeaderBytes + 2 * sizeof(int) + sizeof(float) + sizeof(byte) + PartnerBytes;
        private readonly NetworkManager _manager;
        private readonly CustomMessagingManager _messages;
        private readonly ulong _generationLow;
        private readonly ulong _generationHigh;
        private bool _disposed;

        public event Action<ulong, uint, Vector2, uint> InputReceived;
        public event Action<uint, Vector2, int, int, float, bool, FieldPartnerState?> StateReceived;
        private readonly PlayerId _hostPlayer;

        public NgoFieldPlayerTransport(NetworkManager manager, Guid descriptorId, PlayerId hostPlayer)
        {
            if (manager == null || !manager.IsListening || manager.CustomMessagingManager == null)
                throw new ArgumentException("Field Player transport requires a live NGO connection.", nameof(manager));
            if (descriptorId == Guid.Empty) throw new ArgumentException("A Match descriptor is required.", nameof(descriptorId));
            _manager = manager;
            if (hostPlayer.IsEmpty) throw new ArgumentException("Host participant required.", nameof(hostPlayer));
            _hostPlayer = hostPlayer;
            _messages = manager.CustomMessagingManager;
            byte[] generation = descriptorId.ToByteArray();
            _generationLow = BitConverter.ToUInt64(generation, 0);
            _generationHigh = BitConverter.ToUInt64(generation, 8);
            _messages.RegisterNamedMessageHandler(Channel, OnMessage);
            _messages.RegisterNamedMessageHandler(CombatChannel, OnCombat);
        }

        public void SendInput(uint sequence, Vector2 direction, uint dashSequence)
        {
            if (_disposed || _manager.IsServer || !_manager.IsConnectedClient || _manager.ShutdownInProgress) return;
            using var writer = new FastBufferWriter(InputBytes, Allocator.Temp);
            WriteHeader(writer, sequence, direction);
            writer.WriteValueSafe(dashSequence);
            _messages.SendNamedMessage(Channel, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
        }

        public void SendState(ulong connection, uint sequence, Vector2 position, int health, int maximumHealth,
            float speedMultiplier, bool rooted, FieldPartnerState? partner)
        {
            if (_disposed || !_manager.IsServer || _manager.ShutdownInProgress || !IsRemotePeer(connection)) return;
            using var writer = new FastBufferWriter(StateBytes, Allocator.Temp);
            WriteHeader(writer, sequence, position);
            writer.WriteValueSafe(health);
            writer.WriteValueSafe(maximumHealth);
            writer.WriteValueSafe(speedMultiplier);
            writer.WriteValueSafe(rooted ? (byte)1 : (byte)0);
            // Host가 Field를 방문하지 않는 동안에는 최대 체력 0으로 이전 위치를 지웁니다.
            writer.WriteValueSafe((float)(partner?.Position.X ?? 0));
            writer.WriteValueSafe((float)(partner?.Position.Y ?? 0));
            writer.WriteValueSafe(partner?.Health ?? 0);
            writer.WriteValueSafe(partner?.MaxHealth ?? 0);
            _messages.SendNamedMessage(Channel, connection, writer, NetworkDelivery.UnreliableSequenced);
        }

        private void WriteHeader(FastBufferWriter writer, uint sequence, Vector2 value)
        {
            writer.WriteValueSafe(_generationLow);
            writer.WriteValueSafe(_generationHigh);
            writer.WriteValueSafe(sequence);
            writer.WriteValueSafe(value.x);
            writer.WriteValueSafe(value.y);
        }

        private bool ReadHeader(FastBufferReader reader, out uint sequence, out Vector2 value)
        {
            reader.ReadValueSafe(out ulong low);
            reader.ReadValueSafe(out ulong high);
            reader.ReadValueSafe(out sequence);
            reader.ReadValueSafe(out float x);
            reader.ReadValueSafe(out float y);
            value = new Vector2(x, y);
            return low == _generationLow && high == _generationHigh && sequence != 0 && float.IsFinite(x) && float.IsFinite(y);
        }

        private void OnMessage(ulong sender, FastBufferReader reader)
        {
            if (_disposed || !_manager.IsListening || _manager.ShutdownInProgress) return;
            bool fromClient = _manager.IsServer;
            if (fromClient ? !IsRemotePeer(sender) : sender != NetworkManager.ServerClientId) return;
            if (reader.Length - reader.Position != (fromClient ? InputBytes : StateBytes)) return;

            if (!ReadHeader(reader, out uint sequence, out var value)) return;

            if (fromClient)
            {
                reader.ReadValueSafe(out uint dashSequence);
                if (value.sqrMagnitude <= 1.01f)
                    InputReceived?.Invoke(sender, sequence, value, dashSequence);
            }
            else
            {
                reader.ReadValueSafe(out int health);
                reader.ReadValueSafe(out int maximumHealth);
                reader.ReadValueSafe(out float speedMultiplier);
                reader.ReadValueSafe(out byte rooted);
                reader.ReadValueSafe(out float x);
                reader.ReadValueSafe(out float y);
                reader.ReadValueSafe(out int partnerHealth);
                reader.ReadValueSafe(out int partnerMaximum);
                if (maximumHealth <= 0 || health < 0 || health > maximumHealth ||
                    !float.IsFinite(speedMultiplier) || speedMultiplier <= 0f || speedMultiplier > 1f || rooted > 1 ||
                    !float.IsFinite(x) || !float.IsFinite(y) || partnerHealth < 0 || partnerHealth > partnerMaximum) return;
                FieldPartnerState? partner = partnerMaximum == 0 ? null :
                    new FieldPartnerState(_hostPlayer, new BattlefieldPoint(x, y), partnerHealth, partnerMaximum);
                StateReceived?.Invoke(sequence, value, health, maximumHealth, speedMultiplier, rooted == 1, partner);
            }
        }

        private bool IsRemotePeer(ulong connection) =>
            connection != _manager.LocalClientId && _manager.ConnectedClients.ContainsKey(connection);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _messages.UnregisterNamedMessageHandler(Channel);
            _messages.UnregisterNamedMessageHandler(CombatChannel);
            RequestReceived = null;
            ConfirmationReceived = null;
            InputReceived = null;
            StateReceived = null;
        }
    }
}
