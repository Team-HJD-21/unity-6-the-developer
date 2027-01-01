using System;
using System.IO;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

public sealed partial class PlayerBaseStats : IGrowthCheckpointParticipant
{
    string IGrowthCheckpointParticipant.PersistenceKey => "base-stats";
    public event Action<GrowthSaveUrgency> GrowthChanged;

    private PlayerActorIdentity CheckpointIdentity => GetComponent<PlayerActorIdentity>() ??
        throw new InvalidOperationException("Bind the Player identity before base stats checkpoints.");
    string ICheckpointParticipant.Key => CheckpointIdentity.CheckpointKeyPrefix + "/base-stats";
    // 기존 개인 저장 키를 유지해 연구 데이터가 없던 버전도 같은 저장소에서 읽습니다.
    private const int StatsVersion = 3;
    private bool _awaitingWorldResearch;
    int ICheckpointParticipant.Version => StatsVersion;
    CheckpointSectionKind ICheckpointParticipant.Kind => CheckpointSectionKind.Progression;
    int ICheckpointParticipant.RestoreOrder => 240;

    CheckpointSection ICheckpointParticipant.Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context);
        var saved = State.Capture();
        return codec.Write(((ICheckpointParticipant)this).Key, StatsVersion, CheckpointSectionKind.Progression, writer =>
        {
            codec.WriteText(writer, CheckpointIdentity.PlayerId.Value);
            writer.Write(_experience.MaximumLevel); writer.Write(_settings.AttackPerPoint); writer.Write(_settings.MovementPerPoint);
            writer.Write(_settings.CriticalChancePerPoint); writer.Write(_settings.CriticalChanceCap);
            writer.Write(_settings.CriticalDamageMultiplier); writer.Write(_settings.PointsPerLevelReward);
            writer.Write(saved.Attack); writer.Write(saved.Movement); writer.Write(saved.Critical);
            writer.Write(saved.ClaimedLevels.Length);
            foreach (int level in saved.ClaimedLevels) writer.Write(level);
            // 옛 개인 저장을 읽고 월드에 들어가기 전에 XP만 저장해도 빈 연구로 이전을 막지 않습니다.
            bool saveResearch = _research != null && !_research.PracticeEnabled &&
                (!_awaitingWorldResearch || _research.HasPersonalResearch);
            writer.Write(saveResearch);
            if (saveResearch) _research.CapturePersonalResearch().Write(writer, codec);
        });
    }
    ICheckpointRestoreStep ICheckpointParticipant.PrepareRestore(CheckpointRestoreContext context,
        CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context.Current);
        var (target, research) = ReadSavedStats(section, codec, CheckpointIdentity.PlayerId);
        if (research != null && _research == null)
            throw new InvalidDataException("연구 상태를 적용할 컴포넌트가 없습니다.");
        var backup = State.Capture();
        bool wasAwaitingWorldResearch = _awaitingWorldResearch;
        var previousResearch = research != null ? _research.BackUpPersonalResearch() : null;
        var loadout = research != null ? GetComponent<PlayerSkillController>()?.Loadout : null;
        var previousQ = loadout?.Q ?? PlayerSkillId.None;
        var previousE = loadout?.E ?? PlayerSkillId.None;
        return new CheckpointRestoreStep(
            () =>
            {
                _awaitingWorldResearch = research == null;
                RestoreStats(target, research);
            },
            () =>
            {
                _awaitingWorldResearch = wasAwaitingWorldResearch;
                RestoreStats(backup, previousResearch);
                // 복원한 후보에서 제외돼 해제됐던 Q/E까지 원상 복구합니다.
                loadout?.Restore(previousQ, previousE);
            });
    }

    internal PlayerSkillResearch.Snapshot ReadDepartureResearch(CheckpointSection section, ICheckpointPayloadCodec codec, PlayerId player) =>
        ReadSavedStats(section, codec, player).Research?.Player;

    private (PlayerBaseStatsState.Snapshot Stats, PlayerSkillResearch.PersonalResearchState Research)
        ReadSavedStats(CheckpointSection section, ICheckpointPayloadCodec codec, PlayerId player)
    {
        if (section.Version < 1 || section.Version > StatsVersion)
            throw new InvalidDataException("지원하지 않는 개인 스탯 저장 버전입니다.");
        int maxLevel = GetComponent<PlayerExperience>().MaximumLevel;
        return codec.Read(section, section.Version, reader =>
        {
            if (codec.ReadText(reader) != player.Value || reader.ReadInt32() != maxLevel ||
                reader.ReadSingle() != _settings.AttackPerPoint || reader.ReadSingle() != _settings.MovementPerPoint ||
                reader.ReadSingle() != _settings.CriticalChancePerPoint || reader.ReadSingle() != _settings.CriticalChanceCap ||
                reader.ReadSingle() != _settings.CriticalDamageMultiplier || reader.ReadInt32() != _settings.PointsPerLevelReward)
                throw new InvalidDataException("Saved Player base stats configuration does not match.");
            int attack = reader.ReadInt32(), movement = reader.ReadInt32(), critical = reader.ReadInt32();
            var levels = new int[codec.ReadCount(reader, maxLevel - 1)];
            for (int i = 0; i < levels.Length; i++) levels[i] = reader.ReadInt32();
            var saved = new PlayerBaseStatsState.Snapshot(attack, movement, critical, levels);
            var validator = new PlayerBaseStatsState(maxLevel, _settings.CriticalPointLimit, _settings.PointsPerLevelReward);
            validator.Restore(saved); // 원본 변경 전에 중복 수령·초과 투자·잘못된 레벨을 거부합니다.
            var research = section.Version >= 2 && reader.ReadBoolean()
                ? PlayerSkillResearch.PersonalResearchState.Read(reader, codec, hasCampaigns: section.Version >= 3) : null;
            return (saved, research);
        });
    }

    private void RestoreStats(PlayerBaseStatsState.Snapshot saved, PlayerSkillResearch.PersonalResearchState research)
    {
        State.Restore(saved);
        if (research != null) _research.ApplyPersonalResearch(research);
        Changed?.Invoke();
    }
    private void RequireCheckpointPlayer(CheckpointCaptureContext context)
    {
        var identity = CheckpointIdentity;
        if (!IsConfigured || (_matchBound && !_authority) || context == null || identity.SlotIndex < 0 ||
            identity.SlotIndex >= context.Config.Players.Count || context.Config.Players[identity.SlotIndex].PlayerId != identity.PlayerId ||
            (_matchBound && _matchId != context.Config.MatchId))
            throw new InvalidOperationException("Only the current authority Player can save base stats.");
    }
}
