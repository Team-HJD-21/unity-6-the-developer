using System;
using System.Collections.Generic;

namespace TeamHJD.Game.FieldTurrets
{
    [Serializable]
    public sealed class FieldTurretResearchSnapshot
    {
        [Serializable]
        public struct Entry
        {
            public string nodeId;
            public int rank;
        }

        public int unlockedStage;
        public int tokens;
        public Entry[] ranks;

        public static FieldTurretResearchSnapshot Create(int stage, int balance, FieldTurretResearchProgress progress)
        {
            var entries = new List<Entry>();
            foreach (var node in FieldTurretResearchCatalog.Default.Nodes)
            {
                int rank = progress.GetRank(node.Id);
                if (rank > 0) entries.Add(new Entry { nodeId = node.Id, rank = rank });
            }
            return new FieldTurretResearchSnapshot { unlockedStage = stage, tokens = balance, ranks = entries.ToArray() };
        }

        public FieldTurretResearchProgress RestoreProgress()
        {
            if (unlockedStage < 1 || unlockedStage > 8 || tokens < 0 || ranks == null)
                throw new ArgumentException("Invalid campaign research state.");

            var levels = new Dictionary<string, int>();
            foreach (var entry in ranks)
            {
                if (entry.rank < 1 || entry.nodeId == null || FieldTurretResearchCatalog.Default.Find(entry.nodeId) == null ||
                    !levels.TryAdd(entry.nodeId, entry.rank))
                    throw new ArgumentException("Invalid or duplicate turret research entry.");
            }
            var progress = new FieldTurretResearchProgress(levels);
            if (!progress.IsEligibleForStage(unlockedStage))
                throw new ArgumentException("Research rank exceeds campaign stage.");
            return progress;
        }
    }

    public interface IFieldTurretCampaignResearchOwner
    {
        int ResearchTokens { get; }
        void BindCampaignResearchMenu(Func<FieldTurretResearchSession> open, Func<IDisposable> acquireInput);
        FieldTurretResearchSnapshot ReadCampaignResearch(string campaign);
        bool TryCommitCampaignResearch(string campaign, FieldTurretResearchSnapshot research, Action flush);
    }

    public sealed class FieldTurretResearchSession
    {
        private readonly Func<bool> _isHost;
        private readonly Func<bool> _canPurchase;
        private readonly Func<FieldTurretResearchSnapshot, bool> _tryCommit;
        private readonly Func<int> _sharedTokens;
        private bool _committing;
        private int _tokens;

        public int UnlockedStage { get; private set; }
        public int Tokens => _sharedTokens?.Invoke() ?? _tokens;
        public FieldTurretResearchProgress Progress { get; private set; }
        public bool CanPurchase => !_committing && _isHost() && _canPurchase();
        public event Action Changed;

        public FieldTurretResearchSession(FieldTurretResearchSnapshot snapshot, Func<bool> isHost,
            Func<bool> canPurchase, Func<FieldTurretResearchSnapshot, bool> tryCommit, Func<int> sharedTokens = null)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            _isHost = isHost ?? throw new ArgumentNullException(nameof(isHost));
            _canPurchase = canPurchase ?? throw new ArgumentNullException(nameof(canPurchase));
            _tryCommit = tryCommit ?? throw new ArgumentNullException(nameof(tryCommit));
            Progress = snapshot.RestoreProgress();
            UnlockedStage = snapshot.unlockedStage;
            _tokens = snapshot.tokens;
            _sharedTokens = sharedTokens;
        }

        public FieldTurretResearchSnapshot Capture() =>
            FieldTurretResearchSnapshot.Create(UnlockedStage, Tokens, Progress);

        public bool TryPurchase(string node)
        {
            if (!CanPurchase) return false;
            var status = Progress.TryPurchase(node, UnlockedStage, Tokens, out var next, out int remaining);
            return status == FieldTurretResearchPurchaseResult.Purchased && Commit(UnlockedStage, remaining, next);
        }

        public bool TryAdvanceStage(int nextStage, int awardedTokens)
        {
            if (_committing || !_isHost() || nextStage != UnlockedStage + 1 || nextStage > 8 ||
                awardedTokens < 0 || awardedTokens > int.MaxValue - Tokens || (_sharedTokens != null && awardedTokens != 0)) return false;
            return Commit(nextStage, Tokens + awardedTokens, Progress);
        }

        public bool TryApplyToField(FieldTurretController controller, IFieldTurretResearchControlUnit unit) =>
            !_committing && _isHost() && controller != null && controller.TryApplyResearch(Progress, unit);

        private bool Commit(int stage, int balance, FieldTurretResearchProgress next)
        {
            _committing = true;
            try
            {
                if (!_tryCommit(FieldTurretResearchSnapshot.Create(stage, balance, next))) return false;
                Progress = next;
                _tokens = balance;
                UnlockedStage = stage;
            }
            finally { _committing = false; }
            Changed?.Invoke();
            return true;
        }
    }
}
