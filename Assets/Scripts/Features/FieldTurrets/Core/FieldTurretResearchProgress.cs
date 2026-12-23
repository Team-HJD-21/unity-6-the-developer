using System;
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets.Contracts;

namespace TeamHJD.Game.FieldTurrets
{
    public enum FieldTurretResearchEffect
    {
        CanonDrive = 0,
        MissileTraverse = 1,
        CommonFirepower = 2,
        CommonFrame = 3,
        PowerCapacity = 4,
        ControlUnitHealth = 5,
        ActivationCost = 6,
        CommonDetection = 11,
        CanonFeed = 12,
        CanonHeatSink = 13,
        CanonCooling = 14,
        MissileFireControl = 15,
        MissileLaunchCapacity = 16,
        MissileCooling = 17,
        TeslaDischarge = 18,
        TeslaChainCount = 19,
        TeslaChainRetention = 20,
        TeslaChainRange = 21,
        LaserOutput = 22,
        LaserFocusSpeed = 23,
        LaserFocusAmplification = 24,
        LaserFocusRetention = 25
    }

    public enum FieldTurretResearchPurchaseResult
    {
        Purchased,
        UnknownNode,
        StageLocked,
        RankLimit,
        MissingPrerequisite,
        InsufficientTokens,
        EffectUnavailable
    }

    public sealed class FieldTurretResearchProgress
    {
        private readonly Dictionary<string, int> _ranks = new(StringComparer.Ordinal);
        private readonly Dictionary<FieldTurretResearchEffect, float> _effects = new();

        public static FieldTurretResearchProgress Empty { get; } = new(new Dictionary<string, int>());

        public FieldTurretResearchProgress(IReadOnlyDictionary<string, int> ranks)
        {
            if (ranks == null) throw new ArgumentNullException(nameof(ranks));
            foreach (var pair in ranks)
            {
                var definition = FieldTurretResearchCatalog.Default.Find(pair.Key);
                if (definition == null || pair.Value < 0 || pair.Value > definition.MaxRank ||
                    (pair.Value > 0 && !CanApplyEffect(pair.Key)))
                    throw new ArgumentException("Invalid turret research node or rank.", nameof(ranks));
                if (pair.Value > 0) _ranks.Add(pair.Key, pair.Value);
            }
            if (_ranks.Count == 0) return;
            foreach (var definition in FieldTurretResearchCatalog.Default.Nodes)
            {
                int rank = GetRank(definition.Id);
                if (rank == 0) continue;
                if (!HasPrerequisite(definition))
                    throw new ArgumentException("Missing turret research prerequisite.", nameof(ranks));
                _effects[definition.Effect] = Effect(definition.Effect) + definition.GetCumulativeEffect(rank);
            }
        }

        public int GetRank(string node) => node != null && _ranks.TryGetValue(node, out int rank) ? rank : 0;

        public static int GetRankLimit(string node, int stage) =>
            IsKnown(node) ? GetDefinition(node).GetRankLimit(stage) : 0;

        public static int GetTokenCost(string node, int rank = 1)
        {
            if (!IsKnown(node)) return 0;
            var definition = GetDefinition(node);
            return rank > 0 && rank <= definition.MaxRank ? definition.GetRank(rank).TokenCost : 0;
        }

        public bool IsEligibleForStage(int stage)
        {
            foreach (var pair in _ranks)
                if (pair.Value > GetRankLimit(pair.Key, stage))
                    return false;
            return true;
        }

        public FieldTurretResearchPurchaseResult GetPurchaseStatus(string node, int stage, int tokens)
        {
            if (!IsKnown(node)) return FieldTurretResearchPurchaseResult.UnknownNode;
            if (!IsEligibleForStage(stage)) return FieldTurretResearchPurchaseResult.StageLocked;
            int limit = GetRankLimit(node, stage);
            if (limit == 0) return FieldTurretResearchPurchaseResult.StageLocked;
            if (!CanApplyEffect(node)) return FieldTurretResearchPurchaseResult.EffectUnavailable;
            if (GetRank(node) >= limit) return FieldTurretResearchPurchaseResult.RankLimit;
            if (!HasPrerequisite(GetDefinition(node)))
                return FieldTurretResearchPurchaseResult.MissingPrerequisite;

            return tokens < GetTokenCost(node, GetRank(node) + 1) ? FieldTurretResearchPurchaseResult.InsufficientTokens
                : FieldTurretResearchPurchaseResult.Purchased;
        }

        public FieldTurretResearchPurchaseResult TryPurchase(string node, int stage,
            int tokens, out FieldTurretResearchProgress progress, out int remainingTokens)
        {
            progress = this;
            remainingTokens = tokens;
            var status = GetPurchaseStatus(node, stage, tokens);
            if (status != FieldTurretResearchPurchaseResult.Purchased) return status;

            var updated = new Dictionary<string, int>(_ranks) { [node] = GetRank(node) + 1 };
            progress = new FieldTurretResearchProgress(updated);
            remainingTokens = tokens - GetTokenCost(node, updated[node]);
            return FieldTurretResearchPurchaseResult.Purchased;
        }

        internal int AttackDamage(int value) => Scale(value, Effect(FieldTurretResearchEffect.CommonFirepower));
        internal int LaserDamage(int value, int damageBonus, float focusBonus) =>
            Scale(Math.Max(0d, value * (1d + (Effect(FieldTurretResearchEffect.CommonFirepower) +
                Effect(FieldTurretResearchEffect.LaserOutput)) / 100d) + damageBonus), focusBonus);
        internal int TurretHealth(int value) => Scale(value, Effect(FieldTurretResearchEffect.CommonFrame));
        internal int ControlUnitHealth(int value) => Scale(value, Effect(FieldTurretResearchEffect.ControlUnitHealth));
        internal bool HasControlUnitHealthResearch => _effects.ContainsKey(FieldTurretResearchEffect.ControlUnitHealth);
        internal int PowerCapacity(int value) => Scale(value, Effect(FieldTurretResearchEffect.PowerCapacity));
        internal int ActivationCost(int value) => value <= 0 ? 0 : Math.Max(1,
            Scale(value, Effect(FieldTurretResearchEffect.ActivationCost)));

        internal float Range(float value) => ApplyPercent(value, FieldTurretResearchEffect.CommonDetection);
        internal float FireRate(float value, FieldTurretKind kind) => kind switch
        {
            FieldTurretKind.Canon => ApplyPercent(value, FieldTurretResearchEffect.CanonFeed),
            FieldTurretKind.Missile => ApplyPercent(value, FieldTurretResearchEffect.MissileFireControl),
            _ => value
        };

        public float GetCanonRotationSpeed(float value) => ApplyPercent(value, FieldTurretResearchEffect.CanonDrive);
        public float GetMissileRotationSpeed(float value) => ApplyPercent(value, FieldTurretResearchEffect.MissileTraverse);
        public float CanonOverheatTime(float value) => ApplyPercent(value, FieldTurretResearchEffect.CanonHeatSink);
        public float CanonCoolingTime(float value) => ApplyPercent(value, FieldTurretResearchEffect.CanonCooling);
        public int MissileOverheatCount(int value) =>
            (int)Math.Clamp((long)value + (long)Effect(FieldTurretResearchEffect.MissileLaunchCapacity), 0, int.MaxValue);
        public float MissileCoolingTime(float value) => ApplyPercent(value, FieldTurretResearchEffect.MissileCooling);
        public float LaserFocusTime => ApplyPercent(1.5f, FieldTurretResearchEffect.LaserFocusSpeed);
        public float LaserMaxFocusBonus => 10f + Effect(FieldTurretResearchEffect.LaserFocusAmplification);
        public float LaserFocusGrace => Effect(FieldTurretResearchEffect.LaserFocusRetention);
        public bool HasLaserFocusResearch => _effects.ContainsKey(FieldTurretResearchEffect.LaserFocusSpeed) ||
            _effects.ContainsKey(FieldTurretResearchEffect.LaserFocusAmplification) || _effects.ContainsKey(FieldTurretResearchEffect.LaserFocusRetention);

        private float ApplyPercent(float value, FieldTurretResearchEffect effect) =>
            Math.Max(0f, value * (1f + Effect(effect) / 100f));

        internal static bool IsSupportedSavedHealth(int baseHealth, int savedHealth)
        {
            // Old world checkpoints can contain the original research health values.
            if (savedHealth == baseHealth || savedHealth == Scale(baseHealth, 10) || savedHealth == Scale(baseHealth, 20))
                return true;
            var totals = new HashSet<float> { 0 };
            foreach (var frame in FieldTurretResearchCatalog.Default.Nodes)
            {
                if (frame.Effect != FieldTurretResearchEffect.CommonFrame) continue;
                var previous = new List<float>(totals);
                foreach (float prior in previous)
                    for (int rank = 1; rank <= frame.MaxRank; rank++)
                    {
                        float total = prior + frame.GetCumulativeEffect(rank);
                        if (savedHealth == Scale(baseHealth, total)) return true;
                        totals.Add(total);
                    }
            }
            return false;
        }

        private bool HasPrerequisite(FieldTurretResearchNodeDefinition definition) =>
            definition.Prerequisite == null || GetRank(definition.Prerequisite.Id) >= definition.PrerequisiteRank;

        private float Effect(FieldTurretResearchEffect effect) =>
            _effects.TryGetValue(effect, out float value) ? value : 0;

        private static FieldTurretResearchNodeDefinition GetDefinition(string node) => FieldTurretResearchCatalog.Default.Find(node);
        private static bool IsKnown(string node) => GetDefinition(node) != null;

        public static bool CanApplyEffect(string node) => IsKnown(node) &&
            GetDefinition(node).Effect is not (FieldTurretResearchEffect.TeslaDischarge or FieldTurretResearchEffect.TeslaChainCount or
                FieldTurretResearchEffect.TeslaChainRetention or FieldTurretResearchEffect.TeslaChainRange);

        private static int Scale(double value, float percent) =>
            (int)Math.Clamp(Math.Ceiling(value * (100d + percent) / 100d), 0, int.MaxValue);
    }
}
