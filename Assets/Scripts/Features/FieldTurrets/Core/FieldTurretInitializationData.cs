using System;
using TeamHJD.Game.Content;

namespace TeamHJD.Game.FieldTurrets
{
    /// <summary>
    /// Resolved creation input, not a query snapshot or a serialized save format.
    /// Definition IDs must be resolved by the caller before creating this input.
    /// Heat, projectiles, reservations and runtime InstanceId are not restored here.
    /// </summary>
    public sealed class FieldTurretInitializationData
    {
        public FieldTurretDefinition Definition { get; }
        public int CurrentHealth { get; }
        public bool IsDestroyed => CurrentHealth == 0;
        public bool IsLocked { get; }
        public bool ShouldActivate { get; }
        public int DamageBonus { get; }

        public FieldTurretInitializationData(
            FieldTurretDefinition definition, int currentHealth, bool isLocked = false,
            bool shouldActivate = false, int damageBonus = 0)
        {
            Definition = definition;
            CurrentHealth = currentHealth;
            IsLocked = isLocked;
            ShouldActivate = shouldActivate;
            DamageBonus = damageBonus;
            Validate();
        }

        public static FieldTurretInitializationData CreateDefault(
            FieldTurretDefinition definition, bool isLocked = false, bool shouldActivate = false,
            int damageBonus = 0)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            return new FieldTurretInitializationData(
                definition, definition.MaxHealth, isLocked, shouldActivate, damageBonus);
        }

        // Revalidate immediately before use: ScriptableObject references are not immutable.
        internal void Validate()
        {
            if (Definition == null) throw new ArgumentNullException(nameof(Definition));
            if (string.IsNullOrWhiteSpace(Definition.Id) || Definition.MaxHealth < 1 || Definition.Power < 0)
                throw new ArgumentException("Invalid turret definition.", nameof(Definition));
            if (CurrentHealth < 0 || CurrentHealth > Definition.MaxHealth)
                throw new ArgumentOutOfRangeException(nameof(CurrentHealth));
        }

    }
}
