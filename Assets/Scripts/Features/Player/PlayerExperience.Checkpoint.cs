using System;
using System.IO;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

public sealed partial class PlayerExperience : IGrowthCheckpointParticipant
{
    string IGrowthCheckpointParticipant.PersistenceKey => "experience";
    public event Action<GrowthSaveUrgency> GrowthChanged;

    private PlayerActorIdentity CheckpointIdentity => GetComponent<PlayerActorIdentity>() ??
        throw new InvalidOperationException("Bind the Player identity before saving experience.");
    string ICheckpointParticipant.Key => CheckpointIdentity.CheckpointKeyPrefix + "/experience";
    private const int ExperienceVersion = 3;
    int ICheckpointParticipant.Version => ExperienceVersion;
    CheckpointSectionKind ICheckpointParticipant.Kind => CheckpointSectionKind.Progression;
    int ICheckpointParticipant.RestoreOrder => 230;

    CheckpointSection ICheckpointParticipant.Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context);
        return codec.Write(((ICheckpointParticipant)this).Key, ExperienceVersion, CheckpointSectionKind.Progression, writer =>
        {
            codec.WriteText(writer, CheckpointIdentity.PlayerId.Value);
            writer.Write(State.MaximumLevel);
            writer.Write(TotalExperience);
            writer.Write(HighestStage);
        });
    }

    ICheckpointRestoreStep ICheckpointParticipant.PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointPlayer(context.Current);
        if (section.Version < 1 || section.Version > ExperienceVersion)
            throw new InvalidDataException("Unsupported experience version.");
        var target = codec.Read(section, section.Version, reader =>
        {
            if (codec.ReadText(reader) != CheckpointIdentity.PlayerId.Value)
                throw new InvalidDataException("Saved Player experience identity does not match.");
            if (section.Version == 1 && (reader.ReadInt32() != _firstLevelExperience ||
                reader.ReadInt32() != _experienceIncreasePerLevel))
                throw new InvalidDataException("Saved Player experience configuration does not match.");
            if (reader.ReadInt32() != State.MaximumLevel) throw new InvalidDataException("Saved level cap does not match.");
            long total = reader.ReadInt64();
            int stage = section.Version == 1 ? 1 : reader.ReadInt32();
            if (stage < 1 || stage > 8 || total < 0) throw new InvalidDataException("Invalid saved progression.");
            if (section.Version < ExperienceVersion)
            {
                var old = section.Version == 1
                    ? new PlayerExperienceState(_firstLevelExperience, _experienceIncreasePerLevel, State.MaximumLevel)
                    : PlayerExperienceState.LegacyCampaign(State.MaximumLevel);
                if (total > old.TotalRequiredForLevel(old.MaximumLevel)) throw new InvalidDataException("Invalid legacy experience.");
                old.RestoreTotalExperience(total);
                total = State.TotalRequiredForLevel(old.Level);
                if (!old.IsMaximumLevel)
                    total += (State.TotalRequiredForLevel(old.Level + 1) - total) * old.ExperienceInLevel / old.RequiredExperience;
            }
            if (total > State.TotalRequiredForLevel(State.MaximumLevel)) throw new InvalidDataException("Invalid saved Player experience.");
            return (total, stage);
        });
        long backup = TotalExperience;
        int previousStage = HighestStage;
        return new CheckpointRestoreStep(() => RestoreExperience(target.total, target.stage),
            () => RestoreExperience(backup, previousStage));
    }

    private void RestoreExperience(long total, int stage)
    {
        State.RestoreTotalExperience(total);
        HighestStage = stage;
        _observedScene = -1;
        Changed?.Invoke();
    }
    private void RequireCheckpointPlayer(CheckpointCaptureContext context)
    {
        var identity = CheckpointIdentity;
        if ((_matchBound && !_authority) || context == null || identity.SlotIndex < 0 || identity.SlotIndex >= context.Config.Players.Count ||
            context.Config.Players[identity.SlotIndex].PlayerId != identity.PlayerId ||
            (_matchBound && _matchId != context.Config.MatchId)) throw new InvalidOperationException("Only the current authority Player can save experience.");
    }
}
