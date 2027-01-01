// Player의 Q/E 스킬 선택을 별도 World section으로 보존합니다.
// 현재 UI 잠금/메뉴를 복원하거나 스킬 사용 비용을 다시 실행하지 않습니다.
using System;
using System.IO;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

public sealed partial class PlayerSkillController : ICheckpointParticipant
{
    private const int LoadoutCheckpointVersion = 16;
    private static readonly PlayerSkillId[] SupportOrder =
        { PlayerSkillId.Hologram, PlayerSkillId.AttackDrone, PlayerSkillId.OrbitalStrike };

    private PlayerSupportSkill.State[] CaptureSupport()
    {
        return Array.ConvertAll(SupportOrder, id => (FindSkill(id) as PlayerSupportSkill)?.CaptureState() ?? default);
    }

    private void RestoreSupport(PlayerSupportSkill.State[] states)
    {
        for (int i = 0; i < SupportOrder.Length; i++)
            (FindSkill(SupportOrder[i]) as PlayerSupportSkill)?.Restore(states[i]);
    }

    private PlayerActorIdentity CheckpointIdentity => GetComponent<PlayerActorIdentity>() ?? throw new InvalidOperationException("Bind the Player actor before loadout checkpoints.");
    string ICheckpointParticipant.Key => CheckpointIdentity.CheckpointKeyPrefix + "/loadout";
    int ICheckpointParticipant.Version => LoadoutCheckpointVersion;
    CheckpointSectionKind ICheckpointParticipant.Kind => CheckpointSectionKind.World;
    int ICheckpointParticipant.RestoreOrder => 230;
    CheckpointSection ICheckpointParticipant.Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context); PlayerSkillId q = Loadout.Q, e = Loadout.E;
        var research = Research != null ? Research.Capture() : null;
        var departure = Research?.DepartureSkills;
        float precisionCooldown = _precision?.RemainingCooldown ?? 0;
        float barrageCooldown = _barrage?.RemainingCooldown ?? 0;
        float cryoCooldown = _cryoBurst?.RemainingCooldown ?? 0;
        var repairShield = Research?.CaptureRepairShield() ?? default;
        return codec.Write(((ICheckpointParticipant)this).Key, LoadoutCheckpointVersion, CheckpointSectionKind.World, writer =>
        { codec.WriteText(writer, CheckpointIdentity.PlayerId.Value); writer.Write((int)q); writer.Write((int)e);
            writer.Write(research != null); research?.Write(writer); writer.Write(precisionCooldown); writer.Write(barrageCooldown);
            writer.Write(cryoCooldown);
            writer.Write(repairShield.Amount); writer.Write(repairShield.Remaining); writer.Write(repairShield.Cooldown);
            foreach (var state in CaptureSupport()) state.Write(writer);
            // 개인 연구와 별도로 현재 매치의 액티브 스킬 구성을 복원용으로만 기록합니다.
            writer.Write(departure != null);
            departure?.Write(writer);
        });
    }
    ICheckpointRestoreStep ICheckpointParticipant.PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context.Current);
        var target = ReadCheckpoint(section, codec);
        PlayerSkillId beforeQ = Loadout.Q, beforeE = Loadout.E;
        var beforeDeparture = Research?.DepartureSkills;
        // 개인 연구가 있으면 월드의 연구는 검증에만 쓰고 현재 연구를 다시 적용하지 않습니다.
        var beforeResearch = Research != null && !Research.HasPersonalResearch && beforeDeparture == null &&
            target.departure == null ? Research.Capture() : null;
        bool imported = false;
        var beforeRepairShield = Research?.CaptureRepairShield() ?? default;
        var beforeSupport = CaptureSupport();
        Action rollbackPrecision = _precision?.PrepareRollback();
        Action rollbackBarrage = _barrage?.PrepareRollback();
        Action rollbackCryo = _cryoBurst?.PrepareRollback();
        return new CheckpointRestoreStep(() =>
        {
            if (beforeResearch != null) Research.Restore(target.research);
            if (beforeDeparture == null && target.departure != null) Research.ApplyDepartureLoadout(target.departure);
            Research?.RestoreRepairShield(target.repairShield);
            Loadout.Restore(target.q, target.e);
            if (Research != null && (Research.HasPersonalResearch || Research.DepartureSkills != null)) OnCandidatesChanged();
            _precision?.RestoreCooldown(target.precisionCooldown);
            _barrage?.RestoreCooldown(target.barrageCooldown);
            _cryoBurst?.RestoreCooldown(target.cryoCooldown);
            RestoreSupport(target.support);
            imported = beforeResearch != null;
        }, () =>
        {
            imported = false;
            if (beforeResearch != null) Research.Restore(beforeResearch);
            if (beforeDeparture == null && target.departure != null) Research.ApplyDepartureLoadout(null);
            Research?.RestoreRepairShield(beforeRepairShield);
            Loadout.Restore(beforeQ, beforeE);
            rollbackPrecision?.Invoke();
            rollbackBarrage?.Invoke();
            rollbackCryo?.Invoke();
            RestoreSupport(beforeSupport);
        }, dispose: () =>
        {
            // 다른 복원 단계에서 실패하면 Rollback이 먼저 호출되므로 이전한 연구를 저장하지 않습니다.
            if (imported) Research.CommitImportedResearch();
        });
    }

    /// <summary>무기 복원은 연구 적용보다 먼저 실행되므로 목표 체크포인트의 특성으로 탄창을 검증합니다.</summary>
    internal int GetMagazineTraitRankInCheckpoint(CheckpointRestoreContext context, ICheckpointPayloadCodec codec)
    {
        string key = ((ICheckpointParticipant)this).Key;
        foreach (var section in context.Target.Sections)
        {
            if (section.Key != key) continue;
            var research = ReadCheckpoint(section, codec).research;
            return research?.PassiveLevels[(int)PlayerPassiveSkill.DefaultGunTrait] ?? 0;
        }
        return Research?.PassiveRank(PlayerPassiveSkill.DefaultGunTrait) ?? 0;
    }

    private (PlayerSkillId q, PlayerSkillId e, PlayerSkillResearch.Snapshot research, float precisionCooldown,
        float barrageCooldown, float cryoCooldown, (int Amount, float Remaining, float Cooldown) repairShield,
        PlayerSupportSkill.State[] support, MatchSkillLoadout departure)
        ReadCheckpoint(CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        if (section.Version != 1 && (section.Version < 3 || section.Version > LoadoutCheckpointVersion))
            throw new InvalidDataException("Unsupported skill research version.");
        return codec.Read(section, section.Version, reader =>
        {
            if (codec.ReadText(reader) != CheckpointIdentity.PlayerId.Value) throw new InvalidDataException("The loadout belongs to a different Player.");
            var q = (PlayerSkillId)reader.ReadInt32(); var e = (PlayerSkillId)reader.ReadInt32();
            var lastStoredSkill = section.Version switch
            {
                1 => PlayerSkillId.LureBeacon,
                < 7 => PlayerSkillId.DualWield,
                7 => PlayerSkillId.PrecisionShot,
                8 => PlayerSkillId.FocusedBarrage,
                < PlayerSkillResearch.SupportSaveVersion => PlayerSkillId.CryoBurst,
                _ => PlayerSkillId.OrbitalStrike
            };
            try { new PlayerSkillLoadout().Restore(q, e); }
            catch (ArgumentException error) { throw new InvalidDataException("Invalid saved skill selection.", error); }
            if (q > lastStoredSkill || e > lastStoredSkill)
                throw new InvalidDataException("Invalid legacy skill selection.");
            if ((q != PlayerSkillId.None && !IsConfiguredSkill(q)) || (e != PlayerSkillId.None && !IsConfiguredSkill(e)))
                throw new InvalidDataException("The saved skill is not configured on this Player.");
            var research = section.Version == 1 ? Research?.MigrateLegacyLoadout(q, e) :
                reader.ReadBoolean() ? PlayerSkillResearch.Snapshot.Read(reader, lastStoredSkill, section.Version == 3,
                    section.Version >= 5, section.Version >= 6, section.Version) : null;
            float precisionCooldown = section.Version >= 7 ? reader.ReadSingle() : 0;
            float barrageCooldown = section.Version >= 8 ? reader.ReadSingle() : 0;
            float cryoCooldown = section.Version >= 9 ? reader.ReadSingle() : 0;
            (int Amount, float Remaining, float Cooldown) repairShield = section.Version >= 11 ?
                (reader.ReadInt32(), reader.ReadSingle(), reader.ReadSingle()) : default;
            if (!float.IsFinite(precisionCooldown) || precisionCooldown < 0 || precisionCooldown > PlayerPrecisionShotSkill.RechargeSeconds ||
                (_precision == null && precisionCooldown != 0))
                throw new InvalidDataException("Invalid precision shot state.");
            if (!float.IsFinite(barrageCooldown) || barrageCooldown < 0 || barrageCooldown > PlayerFocusedBarrageSkill.RechargeSeconds ||
                (_barrage == null && barrageCooldown != 0)) throw new InvalidDataException("Invalid focused barrage state.");
            if (!float.IsFinite(cryoCooldown) || cryoCooldown < 0 || cryoCooldown > PlayerCryoBurstSkill.RechargeSeconds ||
                (_cryoBurst == null && cryoCooldown != 0)) throw new InvalidDataException("Invalid cryo burst state.");
            int maximumRepairRank = section.Version switch
            {
                // v14·v15에서 최대 15레벨로 생성된 보호막도 읽은 뒤 현재 상한에 맞춥니다.
                >= PlayerSkillResearch.PassiveNodeSaveVersion => 15,
                13 => 5,
                _ => 3
            };
            if (repairShield.Amount < 0 || repairShield.Amount > PlayerSkillResearch.RepairShieldAmount(maximumRepairRank) ||
                !float.IsFinite(repairShield.Remaining) || repairShield.Remaining < 0 ||
                repairShield.Remaining > PlayerSkillResearch.RepairShieldDuration ||
                !float.IsFinite(repairShield.Cooldown) || repairShield.Cooldown < repairShield.Remaining ||
                repairShield.Cooldown > PlayerSkillResearch.RepairShieldCooldown ||
                (repairShield.Amount > 0) != (repairShield.Remaining > 0) ||
                (research == null && repairShield.Cooldown > 0))
                throw new InvalidDataException("Invalid emergency repair shield state.");
            repairShield.Amount = Math.Min(repairShield.Amount, PlayerSkillResearch.RepairShieldAmount(
                PlayerSkillResearch.MaximumPassiveRank(PlayerPassiveSkill.EmergencyRepair)));
            if ((Research != null) != (research != null)) throw new InvalidDataException("Skill research configuration differs.");
            if (research != null)
            {
                foreach(var id in research.Candidates) if (id != PlayerSkillId.None && !IsConfiguredSkill(id))
                    throw new InvalidDataException("The saved candidate is not configured.");
            }
            var support = new PlayerSupportSkill.State[SupportOrder.Length];
            if (section.Version >= PlayerSkillResearch.SupportSaveVersion)
            {
                for (int i = 0; i < support.Length; i++)
                {
                    var id = SupportOrder[i];
                    support[i] = PlayerSupportSkill.Read(reader, FindSkill(id) as PlayerSupportSkill);
                }
            }
            MatchSkillLoadout departure = null;
            if (section.Version >= 16 && reader.ReadBoolean())
            {
                departure = MatchSkillLoadout.Read(reader);
                if (Research == null || !PlayerSkillResearch.IsValidDeparture(departure))
                    throw new InvalidDataException("Invalid stored match skill loadout.");
            }
            if (research != null)
            {
                bool WasCandidate(PlayerSkillId skill) => skill == PlayerSkillId.None || (departure == null
                    ? Array.IndexOf(research.Candidates, skill) >= 0
                    : System.Linq.Enumerable.Contains(departure.Candidates, (byte)skill));
                if (!WasCandidate(q) || !WasCandidate(e))
                    throw new InvalidDataException("The saved Q/E skill is not a candidate.");
                for (int i = 0; i < SupportOrder.Length; i++)
                {
                    int id = (int)SupportOrder[i];
                    bool unlocked = departure != null ? departure.Level(id) > 0 : (research.Unlocked & (1 << id)) != 0;
                    if (!unlocked && support[i].Cooldown > 0)
                        throw new InvalidDataException("Locked support skill in progress.");
                }
            }
            return (q, e, research, precisionCooldown, barrageCooldown, cryoCooldown, repairShield, support, departure);
        });
    }
    private void RequireCheckpointPlayer(CheckpointCaptureContext context)
    {
        var identity = CheckpointIdentity;
        if (context == null || identity.SlotIndex < 0 || identity.SlotIndex >= context.Config.Players.Count || context.Config.Players[identity.SlotIndex].PlayerId != identity.PlayerId)
            throw new InvalidOperationException("Use the loadout writer only in its current Player roster.");
        var presence = GetComponent<PlayerMatchPresence>();
        if (presence?.TimeSource != null && (presence.TimeSource.Snapshot.MatchId != context.Config.MatchId || !presence.CanReport))
            throw new InvalidOperationException("Only the current Host loadout can provide checkpoint state.");
    }
}
