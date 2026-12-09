using System;
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets.Contracts;

namespace TeamHJD.Game.FieldTurrets
{
    public enum FieldTurretResearchNode
    {
        CanonDrive = 0,
        MissileTraverse = 1,
        CommonFirepower = 2,
        CommonFrame = 3,
        AuxiliaryCapacitor = 4,
        ControlUnitArmor = 5,
        PowerRectifier = 6,
        LargeCapacitor = 7,
        EfficientPowerGrid = 8,
        ControlUnitArmorII = 9,
        ControlUnitArmorIII = 10,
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
        private const int NodeCount = (int)FieldTurretResearchNode.LaserFocusRetention + 1;
        private readonly int[] _ranks;

        public static FieldTurretResearchProgress Empty { get; } = new(new int[NodeCount]);

        private FieldTurretResearchProgress(int[] ranks) => _ranks = ranks;

        public FieldTurretResearchProgress(IReadOnlyDictionary<FieldTurretResearchNode, int> ranks)
        {
            if (ranks == null) throw new ArgumentNullException(nameof(ranks));
            _ranks = new int[NodeCount];
            foreach (var pair in ranks)
            {
                if (!IsKnown(pair.Key) || pair.Value < 0 || pair.Value > GetDefinition(pair.Key).MaxRank ||
                    (pair.Value > 0 && !CanApplyEffect(pair.Key)))
                    throw new ArgumentException("Invalid turret research node or rank.", nameof(ranks));
                _ranks[(int)pair.Key] = pair.Value;
            }
            for (int index = 0; index < _ranks.Length; index++)
                if (_ranks[index] > 0 && !HasPrerequisite(GetDefinition((FieldTurretResearchNode)index)))
                    throw new ArgumentException("Missing turret research prerequisite.", nameof(ranks));
        }

        public int GetRank(FieldTurretResearchNode node) => IsKnown(node) ? _ranks[(int)node] : 0;

        public static int GetRankLimit(FieldTurretResearchNode node, bool stage1Cleared) =>
            GetRankLimit(node, stage1Cleared ? 2 : 1);

        public static int GetRankLimit(FieldTurretResearchNode node, int stage) =>
            IsKnown(node) ? GetDefinition(node).GetRankLimit(stage) : 0;

        public static int GetTokenCost(FieldTurretResearchNode node, int rank = 1)
        {
            if (!IsKnown(node)) return 0;
            var definition = GetDefinition(node);
            return rank > 0 && rank <= definition.MaxRank ? definition.GetRank(rank).TokenCost : 0;
        }

        public bool IsEligibleForStage(bool stage1Cleared) => IsEligibleForStage(stage1Cleared ? 2 : 1);

        public bool IsEligibleForStage(int stage)
        {
            for (int index = 0; index < _ranks.Length; index++)
                if (_ranks[index] > GetRankLimit((FieldTurretResearchNode)index, stage))
                    return false;
            return true;
        }

        public FieldTurretResearchPurchaseResult GetPurchaseStatus(FieldTurretResearchNode node, bool stage1Cleared, int tokens) =>
            GetPurchaseStatus(node, stage1Cleared ? 2 : 1, tokens);

        public FieldTurretResearchPurchaseResult GetPurchaseStatus(FieldTurretResearchNode node, int stage, int tokens)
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

        public FieldTurretResearchPurchaseResult TryPurchase(FieldTurretResearchNode node, bool stage1Cleared,
            int tokens, out FieldTurretResearchProgress progress, out int remainingTokens) =>
            TryPurchase(node, stage1Cleared ? 2 : 1, tokens, out progress, out remainingTokens);

        public FieldTurretResearchPurchaseResult TryPurchase(FieldTurretResearchNode node, int stage,
            int tokens, out FieldTurretResearchProgress progress, out int remainingTokens)
        {
            progress = this;
            remainingTokens = tokens;
            var status = GetPurchaseStatus(node, stage, tokens);
            if (status != FieldTurretResearchPurchaseResult.Purchased) return status;

            var updated = (int[])_ranks.Clone();
            updated[(int)node]++;
            progress = new FieldTurretResearchProgress(updated);
            remainingTokens = tokens - GetTokenCost(node, updated[(int)node]);
            return FieldTurretResearchPurchaseResult.Purchased;
        }

        internal int AttackDamage(int value) => Scale(value, Effect(FieldTurretResearchNode.CommonFirepower));
        internal int LaserDamage(int value, int damageBonus, float focusBonus) =>
            Scale(Math.Max(0d, value * (1d + (Effect(FieldTurretResearchNode.CommonFirepower) +
                Effect(FieldTurretResearchNode.LaserOutput)) / 100d) + damageBonus), focusBonus);
        internal int TurretHealth(int value) => Scale(value, Effect(FieldTurretResearchNode.CommonFrame));
        internal int ControlUnitHealth(int value) => Scale(value, Effect(FieldTurretResearchNode.ControlUnitArmor) +
            Effect(FieldTurretResearchNode.ControlUnitArmorII) + Effect(FieldTurretResearchNode.ControlUnitArmorIII));
        internal bool HasControlUnitHealthResearch => GetRank(FieldTurretResearchNode.ControlUnitArmor) > 0;
        internal int PowerCapacity(int value) => Scale(value, Effect(FieldTurretResearchNode.AuxiliaryCapacitor) +
            Effect(FieldTurretResearchNode.LargeCapacitor));
        internal int ActivationCost(int value) => value <= 0 ? 0 : Math.Max(1,
            Scale(value, Effect(FieldTurretResearchNode.PowerRectifier) + Effect(FieldTurretResearchNode.EfficientPowerGrid)));

        internal float Range(float value) => ApplyPercent(value, FieldTurretResearchNode.CommonDetection);
        internal float FireRate(float value, FieldTurretKind kind) => kind switch
        {
            FieldTurretKind.Canon => ApplyPercent(value, FieldTurretResearchNode.CanonFeed),
            FieldTurretKind.Missile => ApplyPercent(value, FieldTurretResearchNode.MissileFireControl),
            _ => value
        };

        public float GetCanonRotationSpeed(float value) => ApplyPercent(value, FieldTurretResearchNode.CanonDrive);
        public float GetMissileRotationSpeed(float value) => ApplyPercent(value, FieldTurretResearchNode.MissileTraverse);
        public float CanonOverheatTime(float value) => ApplyPercent(value, FieldTurretResearchNode.CanonHeatSink);
        public float CanonCoolingTime(float value) => ApplyPercent(value, FieldTurretResearchNode.CanonCooling);
        public int MissileOverheatCount(int value) =>
            (int)Math.Clamp((long)value + (long)Effect(FieldTurretResearchNode.MissileLaunchCapacity), 0, int.MaxValue);
        public float MissileCoolingTime(float value) => ApplyPercent(value, FieldTurretResearchNode.MissileCooling);
        public float LaserFocusTime => ApplyPercent(1.5f, FieldTurretResearchNode.LaserFocusSpeed);
        public float LaserMaxFocusBonus => 10f + Effect(FieldTurretResearchNode.LaserFocusAmplification);
        public float LaserFocusGrace => Effect(FieldTurretResearchNode.LaserFocusRetention);
        public bool HasLaserFocusResearch => GetRank(FieldTurretResearchNode.LaserFocusSpeed) > 0 ||
            GetRank(FieldTurretResearchNode.LaserFocusAmplification) > 0 || GetRank(FieldTurretResearchNode.LaserFocusRetention) > 0;

        private float ApplyPercent(float value, FieldTurretResearchNode node) =>
            Math.Max(0f, value * (1f + Effect(node) / 100f));

        internal static bool IsSupportedSavedHealth(int baseHealth, int savedHealth)
        {
            // Old world checkpoints can contain the original research health values.
            if (savedHealth == baseHealth || savedHealth == Scale(baseHealth, 10) || savedHealth == Scale(baseHealth, 20))
                return true;
            var frame = GetDefinition(FieldTurretResearchNode.CommonFrame);
            int limit = frame.MaxRank;
            for (int rank = 1; rank <= limit; rank++)
                if (savedHealth == Scale(baseHealth, frame.GetCumulativeEffect(rank))) return true;
            return false;
        }

        private bool HasPrerequisite(FieldTurretResearchNodeDefinition definition) =>
            definition.Prerequisite == null || GetRank(definition.Prerequisite.Node) >= definition.PrerequisiteRank;

        private float Effect(FieldTurretResearchNode node)
        {
            int rank = GetRank(node);
            return rank == 0 ? 0 : GetDefinition(node).GetCumulativeEffect(rank);
        }

        private static FieldTurretResearchNodeDefinition GetDefinition(FieldTurretResearchNode node) =>
            FieldTurretResearchCatalog.Default.Find(node) ?? throw new InvalidOperationException($"Missing turret research definition: {node}");

        public static bool CanApplyEffect(FieldTurretResearchNode node) => IsKnown(node) &&
            node is not (FieldTurretResearchNode.TeslaDischarge or FieldTurretResearchNode.TeslaChainCount or
                FieldTurretResearchNode.TeslaChainRetention or FieldTurretResearchNode.TeslaChainRange);

        private static bool IsKnown(FieldTurretResearchNode node) => (uint)node < NodeCount;

        private static int Scale(double value, float percent) =>
            (int)Math.Clamp(Math.Ceiling(value * (100d + percent) / 100d), 0, int.MaxValue);
    }
}
