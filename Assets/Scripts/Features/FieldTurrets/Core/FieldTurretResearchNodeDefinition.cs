using System;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    public enum FieldTurretResearchEffectUnit
    {
        Percent,
        PercentagePoints,
        Flat
    }

    [CreateAssetMenu(menuName = "The Developer/Field Turrets/Research Node")]
    public sealed class FieldTurretResearchNodeDefinition : ScriptableObject
    {
        [Serializable]
        public struct Rank
        {
            [SerializeField, Min(1)] private int _unlockStage;
            [SerializeField, Min(1)] private int _tokenCost;
            [SerializeField] private float _effectValue;

            public int UnlockStage => _unlockStage;
            public int TokenCost => _tokenCost;
            public float EffectValue => _effectValue;
        }

        [SerializeField] private FieldTurretResearchEffect _effect;
        [SerializeField] private string _id;
        [SerializeField] private string _displayName;
        [SerializeField, TextArea] private string _effectDescription;
        [SerializeField] private FieldTurretResearchEffectUnit _effectUnit;
        [SerializeField] private FieldTurretResearchNodeDefinition _prerequisite;
        [SerializeField, Min(1)] private int _prerequisiteRank = 1;
        [SerializeField] private Rank[] _ranks = Array.Empty<Rank>();

        public FieldTurretResearchEffect Effect => _effect;
        public string Id => _id;
        public string DisplayName => _displayName;
        public string EffectDescription => _effectDescription;
        public FieldTurretResearchEffectUnit EffectUnit => _effectUnit;
        public FieldTurretResearchNodeDefinition Prerequisite => _prerequisite;
        public int PrerequisiteRank => _prerequisite == null ? 0 : _prerequisiteRank;
        public int MaxRank => _ranks.Length;

        public Rank GetRank(int rank) => _ranks[rank - 1];

        public int GetRankLimit(int stage)
        {
            int count = 0;
            while (count < _ranks.Length && _ranks[count].UnlockStage <= stage) count++;
            return count;
        }

        internal float GetCumulativeEffect(int rank)
        {
            float effect = 0;
            for (int index = 0; index < rank; index++) effect += _ranks[index].EffectValue;
            return effect;
        }
    }
}
