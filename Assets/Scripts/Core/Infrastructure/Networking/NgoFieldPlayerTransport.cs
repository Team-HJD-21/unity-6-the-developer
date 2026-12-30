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
        private const string Channel = "teamhjd.match.field-player.v4";
        private const int InputBytes = 33;
        private const int StateBytes = 60;
        private readonly NetworkManager _manager;
        private readonly CustomMessagingManager _messages;
        // 카메라 정보는 이동·전투 입력의 전송 형식을 변경하지 않습니다.
        private const string ViewChannel = "teamhjd.match.field-view.v1";
        private const int ViewBytes = 32;
        public event Action<ulong, uint, Vector2, float> ViewReceived;
        private readonly ulong _generationLow;
        private readonly ulong _generationHigh;
        private bool _disposed;

        public event Action<ulong, uint, Vector2, uint, bool> InputReceived;
        public event Action<uint, Vector2, int, int, float, bool, FieldPartnerState?, byte, ushort> StateReceived;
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
            _messages.RegisterNamedMessageHandler(ViewChannel, OnView);
            _messages.RegisterNamedMessageHandler(Channel, OnMessage);
            _messages.RegisterNamedMessageHandler(CombatChannel, OnCombat);
            _messages.RegisterNamedMessageHandler(StatusChannel, OnCombatStatus);
        }

        public void SendInput(uint sequence, Vector2 direction, uint dashSequence, bool rescueHeld = false)
        {
            if (_disposed || _manager.IsServer || !_manager.IsConnectedClient || _manager.ShutdownInProgress) return;
            using var writer = new FastBufferWriter(InputBytes, Allocator.Temp);
            WriteHeader(writer, sequence, direction);
            writer.WriteValueSafe(dashSequence);
            writer.WriteValueSafe(rescueHeld ? (byte)1 : (byte)0);
            _messages.SendNamedMessage(Channel, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
        }

        public void SendState(ulong connection, uint sequence, Vector2 position, int health, int maximumHealth,
            float speedMultiplier, bool rooted, FieldPartnerState? partner, byte rescue = 0, ushort rescueTenths = 0)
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
            writer.WriteValueSafe(rescue);
            writer.WriteValueSafe(rescueTenths);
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
                reader.ReadValueSafe(out byte held);
                if (held <= 1 && value.sqrMagnitude <= 1.01f)
                    InputReceived?.Invoke(sender, sequence, value, dashSequence, held == 1);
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
                reader.ReadValueSafe(out byte rescue);
                reader.ReadValueSafe(out ushort rescueTenths);
                if (rescueTenths > MissionRecoveryLedger.InitialRescueSeconds * 10) return;
                if (maximumHealth <= 0 || health < 0 || health > maximumHealth ||
                    !float.IsFinite(speedMultiplier) || speedMultiplier <= 0f || speedMultiplier > 1f || rooted > 1 ||
                    !float.IsFinite(x) || !float.IsFinite(y) || partnerHealth < 0 || partnerHealth > partnerMaximum) return;
                FieldPartnerState? partner = partnerMaximum == 0 ? null :
                    new FieldPartnerState(_hostPlayer, new BattlefieldPoint(x, y), partnerHealth, partnerMaximum);
                StateReceived?.Invoke(sequence, value, health, maximumHealth, speedMultiplier, rooted == 1, partner, rescue, rescueTenths);
            }
        }

        // 절대 좌표와 줌은 전송하지 않습니다. Host가 자기 전장의 카메라 크기와 캐릭터 위치를 사용합니다.
        public void SendView(uint sequence, Vector2 offset, float aspect)
        {
            if (_disposed || _manager.IsServer || !_manager.IsConnectedClient || _manager.ShutdownInProgress) return;
            using var writer = new FastBufferWriter(ViewBytes, Allocator.Temp);
            WriteHeader(writer, sequence, offset);
            writer.WriteValueSafe(aspect);
            _messages.SendNamedMessage(ViewChannel, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
        }

        private void OnView(ulong sender, FastBufferReader reader)
        {
            if (_disposed || !_manager.IsListening || !_manager.IsServer || _manager.ShutdownInProgress ||
                !IsRemotePeer(sender) || reader.Length - reader.Position != ViewBytes ||
                !ReadHeader(reader, out uint sequence, out var offset)) return;
            reader.ReadValueSafe(out float aspect);
            if (float.IsFinite(aspect) && aspect > 0 && aspect <= 4)
                ViewReceived?.Invoke(sender, sequence, offset, aspect);
        }

        private bool IsRemotePeer(ulong connection) =>
            connection != _manager.LocalClientId && _manager.ConnectedClients.ContainsKey(connection);

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _messages.UnregisterNamedMessageHandler(ViewChannel);
            ViewReceived = null;
            _messages.UnregisterNamedMessageHandler(Channel);
            _messages.UnregisterNamedMessageHandler(CombatChannel);
            _messages.UnregisterNamedMessageHandler(StatusChannel);
            RequestReceived = null;
            ConfirmationReceived = null;
            AimReceived = null;
            CombatStatusReceived = null;
            InputReceived = null;
            StateReceived = null;
        }
    }
}
