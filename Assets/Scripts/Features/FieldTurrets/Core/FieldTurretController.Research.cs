using System;
using System.Collections.Generic;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    public interface IFieldTurretResearchControlUnit
    {
        int BaseResearchHealth { get; }
        bool ApplyResearchHealth(int maximumHealth);
        void PublishResearchHealth();
    }

    public sealed partial class FieldTurretController
    {
        private int? _baseMaximumPower;
        private IFieldTurretResearchControlUnit _researchControlUnit;
        private FieldTurretResearchProgress _research;

        public int BaseMaximumPower => _baseMaximumPower ?? Math.Max(0, maximumPower);
        public FieldTurretResearchProgress Research => _research;
        private event Action<int> BaseMaximumPowerChanged;

        // The Host supplies the campaign research snapshot and the CU from this Scene.
        public bool TryApplyResearch(FieldTurretResearchProgress research, IFieldTurretResearchControlUnit controlUnit = null)
        {
            if (!HasWriteAuthority) return false;
            var previousUnit = _researchControlUnit is Component previousComponent && previousComponent != null
                ? _researchControlUnit : null;
            if (controlUnit != null && (controlUnit is not Component component || component == null ||
                component.gameObject.scene != gameObject.scene || controlUnit.BaseResearchHealth <= 0 ||
                (previousUnit != null && !ReferenceEquals(controlUnit, previousUnit))))
                return false;

            var unit = controlUnit ?? previousUnit;
            if (research?.HasControlUnitHealthResearch == true && unit == null)
                return false;
            if (ReferenceEquals(_research, research) && ReferenceEquals(unit, _researchControlUnit)) return true;

            var budget = Budget.CaptureState();
            var turrets = new List<FieldTurretBase>();
            long reserved = budget.Reserved;
            foreach (var turret in FieldTurretInstanceRegistry.RegisteredInstances.Values)
            {
                if (!OwnsTurret(turret)) continue;
                turrets.Add(turret);
                if (turret.IsActivated)
                    reserved += (long)turret.GetPowerForResearch(research) - turret.ReservedPower;
            }

            int capacity = research?.PowerCapacity(BaseMaximumPower) ?? BaseMaximumPower;
            if (reserved < 0 || reserved > capacity) return false;

            int pending = Math.Min(budget.PendingRecovery, capacity - (int)reserved);
            var updated = new FieldTurretPowerBudget.State(capacity, capacity - (int)reserved - pending,
                pending, pending > 0 ? budget.RecoveryElapsed : 0);

            _research = research;
            _researchControlUnit = unit;
            foreach (var turret in turrets) turret.ApplyResearch(research);
            bool unitChanged = unit != null && unit.ApplyResearchHealth(
                research?.ControlUnitHealth(unit.BaseResearchHealth) ?? unit.BaseResearchHealth);
            Budget.RestoreState(updated);
            Budget.PublishRestoredState();
            foreach (var turret in turrets) turret.PublishResearch();
            if (unitChanged) unit.PublishResearchHealth();
            return true;
        }

        private int ResearchPowerCapacity(int basePower) => _research?.PowerCapacity(basePower) ?? basePower;

        private int ResearchActivationCost(int baseCost, float legacyRatio) =>
            _research?.ActivationCost(baseCost) ?? FieldTurretRuntimeState.CalculateScaledStat(baseCost, legacyRatio);

        private int ResearchTurretHealth(int baseHealth) => _research?.TurretHealth(baseHealth) ?? baseHealth;
    }
}
