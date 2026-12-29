// Player 무기 선택·재사용 시간·진행 중 렌치와 실제 소유 탄환을 체크포인트로 연결합니다.
// 필드 밖 전역 검색이나 Clear-only 복원 대신 발사자가 관리한 살아 있는 탄환을 다시 구성합니다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

public partial class PlayerAttack : ICheckpointParticipant
{
    private const int MaximumSavedProjectiles = 4096;
    private readonly HashSet<PlayerBullet> _projectiles = new();
    private PlayerActorIdentity CheckpointIdentity => GetComponent<PlayerActorIdentity>() ?? throw new InvalidOperationException("Bind the Player actor before weapon checkpoints.");
    string ICheckpointParticipant.Key => CheckpointIdentity.CheckpointKeyPrefix + "/weapon";
    private const int WeaponVersion = 6;
    int ICheckpointParticipant.Version => WeaponVersion;
    CheckpointSectionKind ICheckpointParticipant.Kind => CheckpointSectionKind.World;
    int ICheckpointParticipant.RestoreOrder => 220;

    private void TrackProjectile(PlayerBullet bullet)
    {
        bullet.BindResearch(GetComponent<PlayerSkillResearch>());
        bullet.BindDrone(GetComponent<PlayerAttackDroneSkill>(), false);
        _projectiles.Add(bullet);
        bullet.Retired += OnProjectileRetired;
    }
    private void OnProjectileRetired(PlayerBullet bullet) { _projectiles.Remove(bullet); bullet.Retired -= OnProjectileRetired; }
    private void OnDestroy() => RemoveProjectiles();
    private void RemoveProjectiles()
    {
        var previous = _projectiles.ToArray(); _projectiles.Clear();
        foreach (var bullet in previous)
        {
            if (bullet == null) continue;
            bullet.ForgetVolley();
            bullet.Retired -= OnProjectileRetired;
            bullet.gameObject.SetActive(false);
            if (UnityEngine.Application.isPlaying) Destroy(bullet.gameObject); else DestroyImmediate(bullet.gameObject);
        }
    }

    CheckpointSection ICheckpointParticipant.Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context); SavedWeapon state = CaptureWeapon();
        return codec.Write(((ICheckpointParticipant)this).Key, WeaponVersion, CheckpointSectionKind.World, writer =>
        {
            codec.WriteText(writer, CheckpointIdentity.PlayerId.Value);
            writer.Write((int)state.Weapon); writer.Write(state.ShotRemaining);
            writer.Write(state.Spanner != null); state.Spanner?.Write(writer);
            writer.Write(state.Projectiles.Length);
            foreach (var bullet in state.Projectiles) bullet.Write(writer);
            writer.Write(state.Ammo != null); state.Ammo?.Write(writer);
            writer.Write(state.DefaultGunShots);
            writer.Write(state.FireRateStacks);
            writer.Write(state.FireRateRemaining);
            writer.Write(state.Sequence); writer.Write(state.LastMiss); writer.Write(state.Hits.Length);
            foreach (int hit in state.Hits) writer.Write(hit);
        });
    }

    ICheckpointRestoreStep ICheckpointParticipant.PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context.Current);
        if (section.Version < 1 || section.Version > WeaponVersion)
            throw new NotSupportedException("Unsupported Player weapon checkpoint version: " + section.Version);
        int savedMagazineRank = _ammo == null ? 0 :
            _skills != null ? _skills.GetMagazineTraitRankInCheckpoint(context, codec) : _ammo.MagazineTraitRank;
        // 개인 연구가 유지되면 현재 용량으로, 옛 월드에서 연구를 가져오면 복원할 용량으로 채웁니다.
        int restoredMagazineRank = _ammo != null && _skills?.Research?.HasPersonalResearch == true
            ? _ammo.MagazineTraitRank : savedMagazineRank;
        SavedWeapon target = codec.Read(section, section.Version, reader =>
        {
            if (codec.ReadText(reader) != CheckpointIdentity.PlayerId.Value) throw new InvalidDataException("The weapon belongs to another logical Player.");
            var weapon = (WeaponType)reader.ReadInt32(); double remaining = reader.ReadDouble();
            var spanner = reader.ReadBoolean() ? PlayerSpannerWeapon.CheckpointState.Read(reader) : null;
            int count = codec.ReadCount(reader, MaximumSavedProjectiles);
            var projectiles = new PlayerBullet.CheckpointState[count];
            for (int i = 0; i < count; i++) projectiles[i] = PlayerBullet.CheckpointState.Read(reader, section.Version, codec);
            var ammo = section.Version >= 2 && reader.ReadBoolean()
                ? PlayerWeaponAmmoState.CheckpointState.Read(reader) : null;
            if (!_selection.IsWeaponAuthored(weapon) || !Enum.IsDefined(typeof(WeaponType), weapon) || double.IsNaN(remaining) || double.IsInfinity(remaining) || remaining < 0 ||
                (spanner != null) != (_selection.Spanner != null) || (spanner?.Pending == true && weapon != WeaponType.Spanner) ||
                (weapon == WeaponType.Spanner && spanner == null)) throw new InvalidDataException("The saved weapon state does not match this Player configuration.");
            if (projectiles.Any(saved => !HasCheckpointPrefab(saved.SourceWeapon)))
                throw new InvalidDataException("The saved Player projectiles require the configured bullet prefab.");
            if (ammo != null)
            {
                if (_ammo == null) throw new InvalidDataException("Saved magazines require PlayerWeaponAmmo.");
                _ammo.ValidateCheckpoint(ammo, weapon, savedMagazineRank);
            }
            // 기존 저장은 강화탄 주기와 연사 가속이 없는 상태로 이어갑니다.
            int shots = section.Version >= 5 ? reader.ReadInt32() : 0;
            int stacks = section.Version >= 5 ? reader.ReadInt32() : 0;
            double keep = section.Version >= 5 ? reader.ReadDouble() : 0;
            if (shots < 0 || shots >= PlayerSkillResearch.EnhancedShotPeriod ||
                stacks < 0 || stacks > PlayerSkillResearch.MaxFireRateStacks ||
                double.IsNaN(keep) || double.IsInfinity(keep) || keep < 0 || keep > _defaultGunInterval + .151)
                throw new InvalidDataException("기본총의 강화탄 주기 또는 연사 시간이 올바르지 않습니다.");
            int sequence = section.Version >= 6 ? reader.ReadInt32() : 0;
            int miss = section.Version >= 6 ? reader.ReadInt32() : 0;
            var hits = new int[section.Version >= 6 ? codec.ReadCount(reader, PlayerSkillResearch.MaximumSniperStreak) : 0];
            int previous = miss;
            for (int i = 0; i < hits.Length; i++)
            {
                int hit = reader.ReadInt32();
                if (hit <= previous || hit > sequence) throw new InvalidDataException("저격 명중 순서가 올바르지 않습니다.");
                hits[i] = previous = hit;
            }
            if (miss < 0 || sequence < miss || sequence == int.MaxValue || projectiles.Any(p => p.VolleyId > sequence))
                throw new InvalidDataException("저격 발사 번호가 올바르지 않습니다.");
            // 저장된 탄약은 호환성 검증에만 쓰고, 복원하면 가득 찬 탄창으로 시작합니다.
            return new SavedWeapon(weapon, remaining, spanner, projectiles, null, restoredMagazineRank,
                shots, stacks, keep, sequence, miss, hits);
        });
        SavedWeapon backup = CaptureWeapon();
        return new CheckpointRestoreStep(() => ApplyWeapon(target), () => ApplyWeapon(backup));
    }

    private void RequireCheckpointPlayer(CheckpointCaptureContext context)
    {
        var identity = CheckpointIdentity;
        if (context == null || identity.SlotIndex < 0 || identity.SlotIndex >= context.Config.Players.Count ||
            context.Config.Players[identity.SlotIndex].PlayerId != identity.PlayerId)
            throw new InvalidOperationException("Use the weapon writer only in its current Player roster.");
        if (Presence?.TimeSource != null && (Presence.TimeSource.Snapshot.MatchId != context.Config.MatchId || !Presence.CanReport))
            throw new InvalidOperationException("Only the current Host weapon can provide checkpoint state.");
    }

    private SavedWeapon CaptureWeapon()
    {
        foreach (var retired in _projectiles.Where(bullet => bullet == null || !bullet.IsCheckpointAlive).ToArray())
        {
            _projectiles.Remove(retired);
            if (retired != null)
            {
                // 프레임 끝의 파괴 콜백이 복원한 연속 명중 기록에 적용되지 않게 합니다.
                retired.RetireVolley();
                retired.Retired -= OnProjectileRetired;
            }
        }
        if (_projectiles.Count > MaximumSavedProjectiles) throw new InvalidOperationException("The owned projectile snapshot exceeds its storage limit.");
        return new SavedWeapon(_selection.CurrentWeapon, Math.Max(0, _nextShotTime - GameSeconds), _selection.Spanner != null ? _selection.Spanner.CaptureCheckpoint() : null,
            _projectiles.Select(bullet => bullet.CaptureCheckpoint()).ToArray(), _ammo != null ? _ammo.CaptureCheckpoint() : null,
            _ammo?.MagazineTraitRank ?? 0, _defaultGunShots, _fireRateStacks, Math.Max(0, _keepFireRateUntil - GameSeconds),
            _shotSequence, _lastMiss, _sniperHits.ToArray());
    }

    private void ApplyWeapon(SavedWeapon state)
    {
        if (_cryoSpray != null) _cryoSpray.Stop(true);
        CancelSniperCharge();
        _focus?.Hide();
        _cryoSpray?.ClearColdEffects();
        RemoveProjectiles();
        _shotSequence = state.Sequence;
        _lastMiss = state.LastMiss;
        _sniperHits.Clear();
        _sniperHits.AddRange(state.Hits);
        var volleys = new Dictionary<int, SniperVolley>();
        _selection.RestoreWeapon(state.Weapon);
        // 정상 복원은 가득 채우고, 롤백만 캡처해 둔 잔탄과 재장전을 되돌립니다.
        if (_ammo != null) _ammo.RestoreCheckpoint(state.Ammo, state.MagazineTraitRank);
        _nextShotTime = GameSeconds + state.ShotRemaining;
        _defaultGunShots = state.DefaultGunShots;
        _fireRateStacks = state.FireRateStacks;
        _keepFireRateUntil = state.FireRateRemaining > 0 ? GameSeconds + state.FireRateRemaining : double.NegativeInfinity;
        if (_selection.Spanner != null) _selection.Spanner.RestoreCheckpoint(state.Spanner);
        foreach (var saved in state.Projectiles)
        {
            GameObject actor = Instantiate(_selection.ResolveBulletPrefab(saved.SourceWeapon), saved.Pose.Position, saved.Pose.Rotation);
            try
            {
                FieldSimulationTime.BindSpawned(actor, this);
                var bullet = actor.GetComponent<PlayerBullet>(); bullet.RestoreCheckpoint(saved);
                if (saved.VolleyId > 0)
                {
                    if (!volleys.TryGetValue(saved.VolleyId, out var volley))
                        volleys[saved.VolleyId] = volley = new SniperVolley(this, saved.VolleyId, saved.SniperRank, saved.VolleyHit);
                    bullet.BindSniper(volley, saved.Origin, saved.WeakDamage, null);
                }
                TrackProjectile(bullet);
            }
            catch { actor.SetActive(false); if (UnityEngine.Application.isPlaying) Destroy(actor); else DestroyImmediate(actor); throw; }
        }
    }

    private bool HasCheckpointPrefab(WeaponType weapon)
    {
        var prefab = _selection.ResolveBulletPrefab(weapon);
        return weapon != WeaponType.Spanner && _selection.IsWeaponAuthored(weapon) && prefab != null &&
            prefab.GetComponent<PlayerBullet>() != null && prefab.GetComponent<Rigidbody2D>() != null &&
            prefab.GetComponentsInChildren<Collider2D>(true).Any();
    }

    private sealed class SavedWeapon
    {
        public readonly WeaponType Weapon;
        public readonly double ShotRemaining;
        public readonly PlayerSpannerWeapon.CheckpointState Spanner;
        public readonly PlayerBullet.CheckpointState[] Projectiles;
        public readonly PlayerWeaponAmmoState.CheckpointState Ammo;
        public readonly int MagazineTraitRank;
        public readonly int DefaultGunShots, FireRateStacks;
        public readonly double FireRateRemaining;
        public readonly int Sequence, LastMiss;
        public readonly int[] Hits;
        public SavedWeapon(WeaponType weapon, double remaining, PlayerSpannerWeapon.CheckpointState spanner,
            PlayerBullet.CheckpointState[] projectiles, PlayerWeaponAmmoState.CheckpointState ammo, int magazineTraitRank,
            int shots, int stacks, double keep, int sequence, int lastMiss, int[] hits)
        {
            Weapon = weapon; ShotRemaining = remaining; Spanner = spanner; Projectiles = projectiles;
            Ammo = ammo; MagazineTraitRank = magazineTraitRank;
            Sequence = sequence; LastMiss = lastMiss; Hits = hits;
            DefaultGunShots = shots; FireRateStacks = stacks; FireRateRemaining = keep;
        }
    }
}
