using System;
using TeamHJD.Game.Contracts;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Infrastructure
{
    public sealed partial class NgoFieldPlayerTransport
    {
        private const string CombatChannel = "teamhjd.match.field-action.v1";
        // 세대 16 + 순번 4 + 좌표 8 + 종류 1 + 슬롯 1. Host 결과에만 실제 수행자 연결 번호를 붙입니다.
        private const int RequestBytes = 30;
        private uint _lastRequest;
        private uint _lastResult;
        public event Action<ulong, FieldCombatAction> RequestReceived;
        public event Action<ulong, FieldCombatAction> ConfirmationReceived;

        public bool SendRequest(uint sequence, FieldCombatAction action)
        {
            if (_disposed || _manager.IsServer || !_manager.IsConnectedClient || _manager.ShutdownInProgress ||
                sequence == 0 || !action.IsRequest) return false;
            using var writer = new FastBufferWriter(RequestBytes, Allocator.Temp);
            WriteAction(writer, sequence, action);
            _messages.SendNamedMessage(CombatChannel, NetworkManager.ServerClientId, writer, NetworkDelivery.ReliableSequenced);
            return true;
        }

        public bool SendConfirmation(ulong recipient, ulong actor, uint sequence, FieldCombatAction action)
        {
            if (_disposed || !_manager.IsServer || _manager.ShutdownInProgress || !IsRemotePeer(recipient) ||
                (actor != recipient && actor != _manager.LocalClientId) || sequence == 0 || !action.IsValid) return false;
            using var writer = new FastBufferWriter(RequestBytes + sizeof(ulong), Allocator.Temp);
            WriteAction(writer, sequence, action);
            writer.WriteValueSafe(actor);
            _messages.SendNamedMessage(CombatChannel, recipient, writer, NetworkDelivery.ReliableSequenced);
            return true;
        }

        private void WriteAction(FastBufferWriter writer, uint sequence, FieldCombatAction action)
        {
            WriteHeader(writer, sequence, new Vector2(action.TargetX, action.TargetY));
            writer.WriteValueSafe((byte)action.Kind);
            writer.WriteValueSafe(action.Slot);
        }

        private void OnCombat(ulong sender, FastBufferReader reader)
        {
            if (_disposed || !_manager.IsListening || _manager.ShutdownInProgress) return;
            bool request = _manager.IsServer;
            if (request ? !IsRemotePeer(sender) : sender != NetworkManager.ServerClientId) return;
            if (reader.Length - reader.Position != (request ? RequestBytes : RequestBytes + sizeof(ulong))) return;
            if (!ReadHeader(reader, out uint sequence, out var point)) return;
            reader.ReadValueSafe(out byte kind);
            reader.ReadValueSafe(out byte slot);
            var action = new FieldCombatAction((FieldCombatKind)kind, point.x, point.y, slot);
            if (request ? !action.IsRequest : !action.IsValid) return;

            // 고정된 2인 매치의 단일 상대만 허용합니다. 재출격 시 새 transport가 세대와 순번을 새로 받습니다.
            if (request)
            {
                if (sequence <= _lastRequest) return;
                _lastRequest = sequence;
                RequestReceived?.Invoke(sender, action);
                return;
            }
            reader.ReadValueSafe(out ulong actor);
            if (sequence <= _lastResult || (actor != _manager.LocalClientId && actor != sender)) return;
            _lastResult = sequence;
            ConfirmationReceived?.Invoke(actor, action);
        }
    }
}
