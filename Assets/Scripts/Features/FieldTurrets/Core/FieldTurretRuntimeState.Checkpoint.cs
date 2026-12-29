// 개별 터렛의 저장 값과 콘텐츠 검증을 담당합니다. 로컬 InstanceId는 저장하지 않습니다.
// 실제 적용은 전력 예약을 함께 복원하는 Feature 소유자만 호출합니다.
using System;
using TeamHJD.Game.Content;

namespace TeamHJD.Game.FieldTurrets
{
    public sealed partial class FieldTurretRuntimeState
    {
        /// <summary>Host의 터렛 writer가 현재 원본을 복사합니다. 초기화 전/피해 처리 중간 상태는 거부합니다.</summary>
        public State CaptureState(FieldTurretDefinition definition) => CaptureState(definition, definition?.MaxHealth ?? 0);

        internal State CaptureState(FieldTurretDefinition definition, int maximumHealth)
        {
            if (definition == null) throw new ArgumentNullException(nameof(definition));
            if (!_healthInitialized) throw new InvalidOperationException("The turret has not initialized its health.");
            return new State(definition.Id, maximumHealth, _currentHealth, _isDestroyed,
                _isActivated, _isLocked, _isTemporarilySuspended, _damageBonus,
                _pendingRepairHealth, _hasEverActivated);
        }

        // 개별 공개 복원은 전력 예산과 활성 예약을 분리시킬 수 있어 동일 Feature 내부에만 허용합니다.
        internal void RestoreState(State state, FieldTurretDefinition definition) =>
            RestoreState(state, definition, definition?.MaxHealth ?? 0);

        internal void RestoreState(State state, FieldTurretDefinition definition, int maximumHealth)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            state.ValidateFor(definition, maximumHealth);
            _currentHealth = state.CurrentHealth; _healthInitialized = true;
            _isDestroyed = state.IsDestroyed; _isActivated = state.IsActivated;
            _hasEverActivated = state.HasEverActivated;
            _isLocked = state.IsLocked; _isTemporarilySuspended = state.IsTemporarilySuspended;
            _damageBonus = state.DamageBonus;
            _pendingRepairHealth = state.PendingRepairHealth;
        }

        /// <summary>명시 schema로 기록할 불변 값입니다. Unity 개체·전력 공급자·로컬 InstanceId를 포함하지 않습니다.</summary>
        public sealed class State
        {
            public string DefinitionId { get; }
            public int MaximumHealth { get; }
            public int CurrentHealth { get; }
            public bool IsDestroyed { get; }
            public bool IsActivated { get; }
            public bool HasEverActivated { get; }
            public bool IsLocked { get; }
            public bool IsTemporarilySuspended { get; }
            public int DamageBonus { get; }
            public double PendingRepairHealth { get; }

            public State(string definitionId, int maximumHealth, int currentHealth, bool isDestroyed,
                bool isActivated, bool isLocked, bool isTemporarilySuspended, int damageBonus,
                double pendingRepairHealth, bool hasEverActivated = false)
            {
                if (string.IsNullOrWhiteSpace(definitionId) || maximumHealth < 1 || currentHealth < 0 || currentHealth > maximumHealth ||
                    isDestroyed != (currentHealth == 0) || (isActivated && (isDestroyed || isLocked)) ||
                    (isTemporarilySuspended && !isActivated) ||
                    double.IsNaN(pendingRepairHealth) || double.IsInfinity(pendingRepairHealth) || pendingRepairHealth < 0 || pendingRepairHealth >= 1 ||
                    ((isDestroyed || currentHealth == maximumHealth) && pendingRepairHealth != 0))
                    throw new ArgumentException("Invalid saved turret runtime state.");
                DefinitionId = definitionId; MaximumHealth = maximumHealth; CurrentHealth = currentHealth;
                IsDestroyed = isDestroyed; IsActivated = isActivated; IsLocked = isLocked;
                HasEverActivated = hasEverActivated || isActivated;
                IsTemporarilySuspended = isTemporarilySuspended; DamageBonus = damageBonus;
                PendingRepairHealth = pendingRepairHealth;
            }

            /// <summary>복원 준비 시 ID로 해석한 콘텐츠가 저장 정의·최대 체력와 같은지 상태 변경 전에 확인합니다.</summary>
            public void ValidateFor(FieldTurretDefinition definition) =>
                ValidateFor(definition, definition?.MaxHealth ?? 0);

            internal void ValidateFor(FieldTurretDefinition definition, int? expectedMaximum)
            {
                if (definition == null || definition.Id != DefinitionId ||
                    (expectedMaximum.HasValue ? MaximumHealth != expectedMaximum.Value :
                        !MatchesHistoricalHealth(definition)))
                    throw new ArgumentException("The saved turret definition does not match current content.", nameof(definition));
                _ = new FieldTurretInitializationData(definition, Math.Min(CurrentHealth, definition.MaxHealth), IsLocked,
                    false, DamageBonus);
            }

            private bool MatchesHistoricalHealth(FieldTurretDefinition definition) =>
                FieldTurretResearchProgress.IsSupportedSavedHealth(definition.MaxHealth, MaximumHealth) ||
                (definition.LegacyCheckpointBaseHealth > 0 &&
                    FieldTurretResearchProgress.IsSupportedSavedHealth(definition.LegacyCheckpointBaseHealth, MaximumHealth));

            internal static State FromSavedFields(string definitionId, int maximumHealth, int currentHealth,
                bool isDestroyed, bool isActivated, bool isLocked, bool suspended, int damageBonus,
                string branch, int rank, float damage, float power, float range, double repair, bool everActivated = false)
            {
                if (!ValidSavedBranch(branch, rank) || !Finite(damage) || !Finite(power) || !Finite(range) ||
                    (rank == 0 && (damage != 0 || power != 0 || range != 0)))
                    throw new ArgumentException("Invalid saved turret modifiers.");
                return new State(definitionId, maximumHealth, currentHealth, isDestroyed, isActivated, isLocked,
                    suspended, damageBonus, repair, everActivated);
            }

            internal static bool ValidSavedBranch(string id, int rank) =>
                rank == 0 ? string.IsNullOrEmpty(id) : rank is >= 1 and <= 5 && IsRetiredBranch(id);

            private static bool IsRetiredBranch(string id) => id is
                "canon_high_firepower" or "canon_low_power" or "missile_high_firepower" or "missile_low_power";

            private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
