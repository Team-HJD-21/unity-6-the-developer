using System;
using TeamHJD.Game.Contracts;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Infrastructure
{
    /// <summary>조준과 전투 표시를 최신 값으로 덮어씁니다. 행동 확정은 기존 신뢰 채널에서만 처리합니다.</summary>
    public sealed partial class NgoFieldPlayerTransport
    {
        private const string StatusChannel = "teamhjd.match.field-combat-status.v4";
        private const int AimBytes = 28;
        private const int SkillBytes = 2 * sizeof(byte) + sizeof(int) + 2 * sizeof(float);
        private const int PortalBytes = sizeof(byte) + 4 * sizeof(float);
        private const int TurretSlotBytes = sizeof(byte) + 6 * sizeof(float);
        private const int StatusBytes = AimBytes + 5 * sizeof(byte) + 3 * sizeof(int) + 2 * sizeof(float)
            + 2 * SkillBytes + PortalBytes + FieldTurretSlots.Count * TurretSlotBytes;
        private uint _lastCombatStatus;
        public event Action<ulong, Vector2> AimReceived;
        public event Action<FieldCombatStatus, FieldActorPose> CombatStatusReceived;

        public void SendAim(uint sequence, Vector2 aim)
        {
            if (_disposed || _manager.IsServer || !_manager.IsConnectedClient || _manager.ShutdownInProgress) return;
            using var writer = new FastBufferWriter(AimBytes, Allocator.Temp);
            WriteHeader(writer, sequence, aim);
            _messages.SendNamedMessage(StatusChannel, NetworkManager.ServerClientId, writer, NetworkDelivery.UnreliableSequenced);
        }

        public void SendCombatStatus(ulong connection, uint sequence, FieldCombatStatus status, FieldActorPose pose)
        {
            if (_disposed || !_manager.IsServer || _manager.ShutdownInProgress || !IsRemotePeer(connection) ||
                !status.IsValid || !pose.IsValid) return;
            using var writer = new FastBufferWriter(StatusBytes, Allocator.Temp);
            WriteHeader(writer, sequence, new Vector2(pose.AimX, pose.AimY));
            writer.WriteValueSafe(pose.Weapon);
            writer.WriteValueSafe(pose.Speed);
            writer.WriteValueSafe(pose.Rooted ? (byte)1 : (byte)0);
            writer.WriteValueSafe(status.Weapon);
            writer.WriteValueSafe(status.Rounds);
            writer.WriteValueSafe(status.Capacity);
            writer.WriteValueSafe(status.Reload);
            writer.WriteValueSafe(status.PrecisionRounds);
            writer.WriteValueSafe(status.RecoveryCount);
            writer.WriteValueSafe((byte)status.Pose);
            for (int i = 0; i < FieldTurretSlots.Count; i++) WriteTurretSlot(writer, status.Turrets[i]);
            writer.WriteValueSafe(status.Portals.OccupiedSlots);
            writer.WriteValueSafe(status.Portals.AX);
            writer.WriteValueSafe(status.Portals.AY);
            writer.WriteValueSafe(status.Portals.BX);
            writer.WriteValueSafe(status.Portals.BY);
            WriteSkill(writer, status.Q);
            WriteSkill(writer, status.E);
            _messages.SendNamedMessage(StatusChannel, connection, writer, NetworkDelivery.UnreliableSequenced);
        }

        private static void WriteTurretSlot(FastBufferWriter writer, FieldTurretSlot slot)
        {
            writer.WriteValueSafe((byte)slot.Phase);
            writer.WriteValueSafe(slot.Health);
            writer.WriteValueSafe(slot.MaxHealth);
            writer.WriteValueSafe(slot.Remaining);
            writer.WriteValueSafe(slot.X);
            writer.WriteValueSafe(slot.Y);
            writer.WriteValueSafe(slot.Heading);
        }

        private static FieldTurretSlot ReadTurretSlot(FastBufferReader reader)
        {
            reader.ReadValueSafe(out byte phase);
            reader.ReadValueSafe(out float health);
            reader.ReadValueSafe(out float maxHealth);
            reader.ReadValueSafe(out float remaining);
            reader.ReadValueSafe(out float x);
            reader.ReadValueSafe(out float y);
            reader.ReadValueSafe(out float heading);
            return new FieldTurretSlot((FieldTurretPhase)phase, health, maxHealth, remaining, x, y, heading);
        }

        private static void WriteSkill(FastBufferWriter writer, FieldSkillStatus skill)
        {
            writer.WriteValueSafe(skill.Id);
            writer.WriteValueSafe(skill.Count);
            writer.WriteValueSafe(skill.Cooldown);
            writer.WriteValueSafe(skill.Duration);
            writer.WriteValueSafe(skill.IsReady ? (byte)1 : (byte)0);
        }

        private static bool TryReadSkill(FastBufferReader reader, out FieldSkillStatus skill)
        {
            reader.ReadValueSafe(out byte id);
            reader.ReadValueSafe(out int count);
            reader.ReadValueSafe(out float remaining);
            reader.ReadValueSafe(out float duration);
            reader.ReadValueSafe(out byte ready);
            skill = new FieldSkillStatus(id, count, remaining, duration, ready == 1);
            return ready <= 1;
        }

        private void OnCombatStatus(ulong sender, FastBufferReader reader)
        {
            if (_disposed || !_manager.IsListening || _manager.ShutdownInProgress) return;
            bool fromGuest = _manager.IsServer;
            if (fromGuest ? !IsRemotePeer(sender) : sender != NetworkManager.ServerClientId) return;
            if (reader.Length - reader.Position != (fromGuest ? AimBytes : StatusBytes) ||
                !ReadHeader(reader, out uint sequence, out var aim) || sequence <= _lastCombatStatus ||
                aim.sqrMagnitude > 1.01f) return;
            if (fromGuest)
            {
                _lastCombatStatus = sequence;
                AimReceived?.Invoke(sender, aim);
                return;
            }

            reader.ReadValueSafe(out byte displayed);
            reader.ReadValueSafe(out float speed);
            reader.ReadValueSafe(out byte rooted);
            reader.ReadValueSafe(out byte weapon);
            reader.ReadValueSafe(out int rounds);
            reader.ReadValueSafe(out int capacity);
            reader.ReadValueSafe(out float reload);
            reader.ReadValueSafe(out byte precision);
            reader.ReadValueSafe(out uint recovery);
            reader.ReadValueSafe(out byte stance);
            var turrets = new FieldTurretSlots(ReadTurretSlot(reader), ReadTurretSlot(reader), ReadTurretSlot(reader));
            reader.ReadValueSafe(out byte occupiedSlots);
            reader.ReadValueSafe(out float ax);
            reader.ReadValueSafe(out float ay);
            reader.ReadValueSafe(out float bx);
            reader.ReadValueSafe(out float by);
            if (!TryReadSkill(reader, out var q) || !TryReadSkill(reader, out var e)) return;
            var pose = new FieldActorPose(aim.x, aim.y, displayed, speed, rooted == 1);
            var status = new FieldCombatStatus(weapon, rounds, capacity, reload, q, e,
                precision, recovery, (FieldSkillPose)stance, turrets, new FieldPortalState(occupiedSlots, ax, ay, bx, by));
            if (rooted > 1 || !pose.IsValid || !status.IsValid) return;
            _lastCombatStatus = sequence;
            CombatStatusReceived?.Invoke(status, pose);
        }
    }
}
