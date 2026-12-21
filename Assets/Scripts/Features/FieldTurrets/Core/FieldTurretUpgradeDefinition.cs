using System.Collections.Generic;
using UnityEngine;

namespace TeamHJD.Game.Content
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "TeamHJD.Game.Content", sourceAssembly: "TeamHJD.Game.Turrets", sourceClassName: "TurretUpgradeDefinition")]
    public sealed class FieldTurretUpgradeDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string _id;
        [SerializeField] private string _displayName;

        [Header("Compatibility")]
        [Tooltip("An empty list allows this upgrade on every turret definition.")]
        [SerializeField] private List<string> _compatibleDefinitionIds = new();

        [Header("Legacy Save Modifiers")]
        [Tooltip("Fraction of definition damage per step. 0.1 means 10% more per step.")]
        [SerializeField, Range(-0.1f, 0.1f)] private float _damageModifierRatio;
        [Tooltip("Fraction of definition power per step. -0.1 means 10% less per step.")]
        [SerializeField, Range(-0.1f, 0.1f)] private float _powerModifierRatio;
        [Tooltip("Fraction of the definition range per step. -0.1 means 10% shorter per step.")]
        [SerializeField, Range(-1f, 1f)] private float _rangeModifierRatio;

        public string Id => _id;
        public string DisplayName => _displayName;
        public float DamageModifierRatio => _damageModifierRatio;
        public float PowerModifierRatio => _powerModifierRatio;
        public float RangeModifierRatio => _rangeModifierRatio;

        public bool IsCompatibleWith(string definitionId) => false; // 기존 HUD의 개별 강화 선택 차단

        internal static bool IsRetiredId(string id) => id is
            "canon_high_firepower" or "canon_low_power" or "missile_high_firepower" or "missile_low_power";

        internal bool MatchesLegacyDefinition(string definitionId)
        {
            if (_compatibleDefinitionIds.Count == 0)
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(definitionId) &&
                   _compatibleDefinitionIds.Contains(definitionId);
        }

        private void OnValidate()
        {
            _id = _id?.Trim();
            _displayName = _displayName?.Trim();
            _compatibleDefinitionIds ??= new List<string>();

            for (int index = _compatibleDefinitionIds.Count - 1; index >= 0; index--)
            {
                string definitionId = _compatibleDefinitionIds[index]?.Trim();
                if (string.IsNullOrEmpty(definitionId))
                {
                    _compatibleDefinitionIds.RemoveAt(index);
                    continue;
                }

                _compatibleDefinitionIds[index] = definitionId;
            }
        }
    }
}
