// 발사자 writer가 소유 탄환의 실제 비행·피해·남은 수명을 보존하도록 연결합니다.
// 종료 예정 탄환은 재발사하지 않으며 복원 시 FieldSimulationActor의 정지 보관 값도 함께 갱신합니다.
using System;
using System.IO;
using System.Linq;
using TeamHJD.Game.Contracts;
using System.Text;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

public sealed partial class PlayerBullet
{
    private Color _launchColor = Color.white;
    private bool _cryogenic;
    internal event Action<PlayerBullet> Retired;
    internal bool IsCheckpointAlive => this != null && isActiveAndEnabled && !_hasHit && GameSeconds < _expiresAt;
    internal void RetireVolley()
    {
        _sniper?.Retire();
        _sniper = null;
    }

    private void OnDestroy() { RetireVolley(); Retired?.Invoke(this); Retired = null; }

    internal CheckpointState CaptureCheckpoint()
    {
        if (!IsCheckpointAlive) throw new InvalidOperationException("Capture only a live owned projectile.");
        var field = GetComponent<FieldSimulationActor>();
        return new CheckpointState(_damage, _launchColor, _cryogenic, Math.Max(0, _expiresAt - GameSeconds),
            CheckpointTransformState.Capture(transform), field != null ? field.CaptureBody(_body) : CheckpointRigidbody2DState.Capture(_body), SourceWeapon,
            _piercedTargets.OrderBy(id => id, StringComparer.Ordinal).ToArray(), _maximumEnemyTargets, Round,
            _sniper?.Id ?? 0, _sniper?.Rank ?? 0, _sniper?.Hit ?? false, _sniperOrigin, _weakDamage, WeakIdentities());
    }

    private string[] WeakIdentities()
    {
        if (_weakTargets == null) return _restoredWeakTargets?.ToArray() ?? Array.Empty<string>();
        return _weakTargets.Where(enemy => enemy != null && !enemy.IsDead)
            .Select(enemy => enemy.GetComponent<SceneEntityIdentity>()?.EntityId.Value)
            .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().OrderBy(id => id, StringComparer.Ordinal).ToArray();
    }
    internal void RestoreCheckpoint(CheckpointState state)
    {
        if (_body == null || _hitboxes.Count == 0) throw new InvalidOperationException("The authored Player projectile has no valid physics shape.");
        SourceWeapon = state.SourceWeapon;
        _maximumEnemyTargets = state.MaximumEnemyTargets;
        _flightDirection = state.Body.Velocity.normalized;
        _damage = state.Damage; _launchColor = state.Color; _cryogenic = state.Cryogenic; _hasHit = false;
        _piercedTargets.Clear(); foreach (string id in state.PiercedTargets) _piercedTargets.Add(id);
        state.Pose.Apply(transform);
        var body = state.Body;
        double remaining = state.Remaining;
        var field = GetComponent<FieldSimulationActor>();
        if (field != null) field.RestoreBody(_body, body); else body.Apply(_body);
        _expiresAt = GameSeconds + remaining;
        if (_spriteRenderer != null) _spriteRenderer.color = state.Color;
        if (_view != null) _view.Configure(state.Cryogenic, state.Color, SourceWeapon == WeaponType.Sniper);
        SetRound(state.Round);
        _restoredWeakTargets = state.WeakIds.Length > 0 ? new System.Collections.Generic.HashSet<string>(state.WeakIds) : null;
    }

    internal sealed class CheckpointState
    {
        public readonly WeaponType SourceWeapon;
        public readonly float Damage;
        public readonly Color Color;
        public readonly bool Cryogenic;
        public readonly double Remaining;
        public readonly CheckpointTransformState Pose;
        public readonly CheckpointRigidbody2DState Body;
        public readonly string[] PiercedTargets;
        public readonly int MaximumEnemyTargets;
        public readonly RoundType Round;
        public readonly int VolleyId, SniperRank;
        public readonly bool VolleyHit;
        public readonly Vector2 Origin;
        public readonly float WeakDamage;
        public readonly string[] WeakIds;
        public CheckpointState(float damage, Color color, bool cryogenic, double remaining, CheckpointTransformState pose, CheckpointRigidbody2DState body,
            WeaponType sourceWeapon = WeaponType.DefaultGun, string[] piercedTargets = null, int maximumEnemyTargets = 0,
            RoundType round = RoundType.Normal, int volley = 0, int rank = 0, bool hit = false, Vector2 origin = default,
            float critical = 0, string[] weakIds = null)
        {
            if (float.IsNaN(damage) || float.IsInfinity(damage) || damage < 0 ||
                !Finite(color.r) || !Finite(color.g) || !Finite(color.b) || !Finite(color.a) ||
                double.IsNaN(remaining) || double.IsInfinity(remaining) || remaining < 0)
                throw new InvalidDataException("Invalid saved Player projectile.");
            if (!Enum.IsDefined(typeof(WeaponType), sourceWeapon) || sourceWeapon == WeaponType.Spanner)
                throw new InvalidDataException("Invalid saved projectile source weapon.");
            SourceWeapon = sourceWeapon;
            if ((byte)round > (byte)RoundType.Explosive || (round != RoundType.Normal && sourceWeapon != WeaponType.DefaultGun))
                throw new InvalidDataException("저장된 기본총 탄종이 올바르지 않습니다.");
            Round = round;
            if (volley < 0 || rank < 0 || rank > 5 || (volley == 0) != (rank == 0) ||
                (volley != 0 && sourceWeapon != WeaponType.Sniper) || !Finite(origin.x) || !Finite(origin.y) ||
                !Finite(critical) || critical < 0 || (rank < 5 && (critical != 0 || weakIds?.Length > 0)))
                throw new InvalidDataException("저장된 스나이퍼 탄환 정보가 올바르지 않습니다.");
            VolleyId = volley; SniperRank = rank; VolleyHit = hit;
            Origin = origin; WeakDamage = critical; WeakIds = weakIds ?? Array.Empty<string>();
            if (maximumEnemyTargets < 0 || maximumEnemyTargets > 4096) throw new InvalidDataException("Invalid sniper penetration limit.");
            MaximumEnemyTargets = maximumEnemyTargets;
            PiercedTargets = piercedTargets == null ? Array.Empty<string>() : (string[])piercedTargets.Clone();
            if (PiercedTargets.Length > 4096 || PiercedTargets.Any(id => string.IsNullOrWhiteSpace(id) || Encoding.UTF8.GetByteCount(id) > 128) ||
                PiercedTargets.Distinct(StringComparer.Ordinal).Count() != PiercedTargets.Length ||
                (maximumEnemyTargets > 0 && (sourceWeapon != WeaponType.Sniper || PiercedTargets.Length >= maximumEnemyTargets)))
                throw new InvalidDataException("Invalid saved sniper hit history.");
            Damage = damage; Color = color; Cryogenic = cryogenic; Remaining = remaining; Pose = pose; Body = body;
        }
        public void Write(BinaryWriter writer)
        {
            writer.Write(Damage); writer.Write(Color.r); writer.Write(Color.g); writer.Write(Color.b); writer.Write(Color.a);
            writer.Write(Cryogenic); writer.Write(Remaining); Pose.Write(writer); Body.Write(writer); writer.Write((int)SourceWeapon);
            writer.Write(PiercedTargets.Length);
            foreach (string id in PiercedTargets) { byte[] bytes = Encoding.UTF8.GetBytes(id); writer.Write(bytes.Length); writer.Write(bytes); }
            writer.Write(MaximumEnemyTargets);
            writer.Write((byte)Round);
            writer.Write(VolleyId);
            if (VolleyId == 0) return;
            writer.Write(SniperRank); writer.Write(VolleyHit);
            writer.Write(Origin.x); writer.Write(Origin.y); writer.Write(WeakDamage);
            writer.Write(WeakIds.Length);
            foreach (string id in WeakIds) { byte[] bytes = Encoding.UTF8.GetBytes(id); writer.Write(bytes.Length); writer.Write(bytes); }
        }
        public static CheckpointState Read(BinaryReader reader, int version, ICheckpointPayloadCodec codec)
        {
            float damage = reader.ReadSingle(); var color = new Color(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            bool cryogenic = reader.ReadBoolean(); double remaining = reader.ReadDouble();
            var pose = CheckpointTransformState.Read(reader); var body = CheckpointRigidbody2DState.Read(reader); var weapon = (WeaponType)reader.ReadInt32();
            int count = version >= 3 ? reader.ReadInt32() : 0;
            if (count < 0 || count > 4096) throw new InvalidDataException("Invalid saved sniper hit count.");
            var hits = new string[count]; for (int i = 0; i < count; i++) hits[i] = codec.ReadText(reader, 128);
            int limit = version >= 4 ? reader.ReadInt32() : 0;
            var round = version >= 5 ? (RoundType)reader.ReadByte() : RoundType.Normal;
            int volley = version >= 6 ? reader.ReadInt32() : 0;
            if (volley == 0) return new(damage, color, cryogenic, remaining, pose, body, weapon, hits, limit, round);
            int rank = reader.ReadInt32();
            bool hit = reader.ReadBoolean();
            var origin = new Vector2(reader.ReadSingle(), reader.ReadSingle());
            float critical = reader.ReadSingle();
            var ids = new string[codec.ReadCount(reader, 4096)];
            for (int i = 0; i < ids.Length; i++) ids[i] = codec.ReadText(reader, 128);
            return new(damage, color, cryogenic, remaining, pose, body, weapon, hits, limit, round, volley, rank, hit, origin, critical, ids);
        }
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
