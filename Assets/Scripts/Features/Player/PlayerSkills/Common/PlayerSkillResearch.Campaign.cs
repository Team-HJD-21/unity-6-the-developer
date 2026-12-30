using System;
using System.Collections.Generic;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;

public sealed partial class PlayerSkillResearch : IFieldTurretCampaignResearchOwner
{
    private const int MaximumCampaigns = 256;
    private Dictionary<string, TurretCampaign> _turretCampaigns = new(StringComparer.Ordinal);
    private int _campaignTokenSpent;
    private Func<FieldTurretResearchSession> _openCampaignResearch;
    private Func<IDisposable> _acquireResearchInput;
    private FieldTurretResearchPanel _campaignPanel;
    private IDisposable _campaignInput;

    void IFieldTurretCampaignResearchOwner.BindCampaignResearchMenu(Func<FieldTurretResearchSession> open, Func<IDisposable> acquireInput)
    {
        _openCampaignResearch = open;
        _acquireResearchInput = acquireInput;
    }

    private void OnGUI()
    {
        if (_openCampaignResearch == null || (_campaignPanel != null && _campaignPanel.IsOpen)) return;
        if (!GUI.Button(new Rect(Screen.width - 160, 16, 144, 32), "터렛 연구")) return;
        var session = _openCampaignResearch();
        if (session == null) return;
        if (_campaignPanel == null)
        {
            _campaignPanel = gameObject.AddComponent<FieldTurretResearchPanel>();
            _campaignPanel.Closed += ReleaseCampaignInput;
        }
        _campaignInput = _acquireResearchInput();
        _campaignPanel.Open(session);
    }

    private void ReleaseCampaignInput()
    {
        _campaignInput?.Dispose();
        _campaignInput = null;
    }
    int IFieldTurretCampaignResearchOwner.ResearchTokens => Tokens;

    FieldTurretResearchSnapshot IFieldTurretCampaignResearchOwner.ReadCampaignResearch(string campaign)
    {
        return _turretCampaigns.TryGetValue(campaign, out var entry)
            ? FieldTurretResearchSnapshot.Create(entry.Stage, Tokens, entry.Progress)
            : FieldTurretResearchSnapshot.Create(1, Tokens, FieldTurretResearchProgress.Empty);
    }

    bool IFieldTurretCampaignResearchOwner.TryCommitCampaignResearch(string campaign, FieldTurretResearchSnapshot research, Action flush)
    {
        if (PracticeEnabled || string.IsNullOrWhiteSpace(campaign) || research == null || flush == null ||
            research.tokens > Tokens || research.tokens < 0) return false;
        var progress = research.RestoreProgress();
        bool hadPrevious = _turretCampaigns.TryGetValue(campaign, out var previous);
        if (!hadPrevious && _turretCampaigns.Count >= MaximumCampaigns) return false;

        int cost = Tokens - research.tokens;
        int previousSpent = _campaignTokenSpent;
        bool previousPersonal = HasPersonalResearch;
        _turretCampaigns[campaign] = new TurretCampaign(research.unlockedStage, progress, (hadPrevious ? previous.Spent : 0) + cost);
        _campaignTokenSpent += cost;
        HasPersonalResearch = true;
        try
        {
            Changed?.Invoke();
            _baseStats?.OnResearchInvestment(baseStat: false);
            flush();
            return true;
        }
        catch (Exception error)
        {
            if (hadPrevious) _turretCampaigns[campaign] = previous;
            else _turretCampaigns.Remove(campaign);
            _campaignTokenSpent = previousSpent;
            HasPersonalResearch = previousPersonal;
            Changed?.Invoke();
            Debug.LogWarning("터렛 연구 저장 실패: " + error.Message, this);
            return false;
        }
    }

    internal PersonalResearchState CapturePersonalResearch() => new(Capture(), _turretCampaigns, true);
    internal PersonalResearchState BackUpPersonalResearch() => new(Capture(), _turretCampaigns, HasPersonalResearch);

    internal void ApplyPersonalResearch(PersonalResearchState state)
    {
        _turretCampaigns = new Dictionary<string, TurretCampaign>(state.Campaigns, StringComparer.Ordinal);
        _campaignTokenSpent = state.TotalSpent;
        RestorePersonalResearch(state.Player, state.IsStored);
    }

    internal readonly struct TurretCampaign
    {
        internal readonly int Stage, Spent;
        internal readonly FieldTurretResearchProgress Progress;
        internal TurretCampaign(int stage, FieldTurretResearchProgress progress, int spent)
        { Stage = stage; Progress = progress; Spent = spent; }
    }

    internal sealed class PersonalResearchState
    {
        internal readonly Snapshot Player;
        internal readonly Dictionary<string, TurretCampaign> Campaigns;
        internal readonly int TotalSpent;
        internal readonly bool IsStored;
        internal PersonalResearchState(Snapshot player, Dictionary<string, TurretCampaign> campaigns, bool isStored)
        {
            Player = player;
            Campaigns = new Dictionary<string, TurretCampaign>(campaigns, StringComparer.Ordinal);
            IsStored = isStored;
            long spent = 0;
            foreach (var entry in Campaigns.Values) spent += entry.Spent;
            if (spent > player.Tokens) throw new InvalidDataException("Turret research exceeds the Player token balance.");
            TotalSpent = (int)spent;
        }

        internal void Write(BinaryWriter writer, ICheckpointPayloadCodec codec)
        {
            Player.Write(writer);
            writer.Write(Campaigns.Count);
            foreach (var pair in Campaigns)
            {
                codec.WriteText(writer, pair.Key);
                writer.Write(pair.Value.Spent);
                var research = FieldTurretResearchSnapshot.Create(pair.Value.Stage, 0, pair.Value.Progress);
                writer.Write(research.unlockedStage);
                writer.Write(research.ranks.Length);
                foreach (var entry in research.ranks)
                {
                    codec.WriteText(writer, entry.nodeId);
                    writer.Write(entry.rank);
                }
            }
        }

        internal static PersonalResearchState Read(BinaryReader reader, ICheckpointPayloadCodec codec, bool hasCampaigns)
        {
            var player = Snapshot.Read(reader, PlayerSkillId.OrbitalStrike, legacy: false,
                hasLegacyUnlocks: true, hasClaimHistory: true, version: SupportSaveVersion);
            var campaigns = new Dictionary<string, TurretCampaign>(StringComparer.Ordinal);
            int count = hasCampaigns ? codec.ReadCount(reader, MaximumCampaigns) : 0;
            for (int i = 0; i < count; i++)
            {
                string key = codec.ReadText(reader);
                int spent = reader.ReadInt32(), stage = reader.ReadInt32();
                var ranks = new FieldTurretResearchSnapshot.Entry[codec.ReadCount(reader, FieldTurretResearchCatalog.Default.Nodes.Count)];
                for (int j = 0; j < ranks.Length; j++)
                    ranks[j] = new FieldTurretResearchSnapshot.Entry { nodeId = codec.ReadText(reader), rank = reader.ReadInt32() };
                var progress = new FieldTurretResearchSnapshot { unlockedStage = stage, ranks = ranks }.RestoreProgress();
                if (string.IsNullOrWhiteSpace(key) || spent < 0 || !campaigns.TryAdd(key, new TurretCampaign(stage, progress, spent)))
                    throw new InvalidDataException("Invalid turret campaign research record.");
            }
            return new PersonalResearchState(player, campaigns, true);
        }
    }
}
