// 개별 터렛의 활성·체력·공격력 보너스·수리 상태 원본입니다. 전력 예약은 ActivationController가 소유합니다.
using System;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    [Serializable]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "TeamHJD.Game.Turrets", sourceAssembly: "TeamHJD.Game.Turrets", sourceClassName: "TurretRuntimeState")]
    public sealed partial class FieldTurretRuntimeState
    {
        [NonSerialized] private int _instanceId; // 로컬 등록 번호는 씬과 복제본에 저장하지 않고 승급 시에만 직접 넘깁니다.
        [SerializeField] private bool _isActivated;
        [SerializeField] private int _damageBonus;
        [SerializeField] private bool _isLocked;

        [NonSerialized] private int _currentHealth;
        [NonSerialized] private bool _isDestroyed;
        [NonSerialized] private bool _hasEverActivated;
        [NonSerialized] private bool _healthInitialized;
        [NonSerialized] private double _pendingRepairHealth;
        private bool _isTemporarilySuspended;

        public int InstanceId => _instanceId;
        public bool HasInstanceId => _instanceId > 0;
        public bool IsActivated => _isActivated;
        public bool HasEverActivated => _hasEverActivated;
        public bool IsOperational => _isActivated && !_isTemporarilySuspended && !_isDestroyed && !_isLocked;
        public bool IsLocked => _isLocked;
        public bool IsTemporarilySuspended => _isTemporarilySuspended;
        public int CurrentHealth => _currentHealth;
        public bool IsDestroyed => _isDestroyed;
        public int DamageBonus => _damageBonus;

        public int GetEffectiveDamage(int definitionDamage) =>
            (int)Math.Clamp((long)definitionDamage + DamageBonus, 0, int.MaxValue);

        public void AssignInstanceId(int instanceId)
        {
            if (instanceId <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(instanceId));
            }

            _instanceId = instanceId;
        }

        public void SetDamageBonus(int damageBonus)
        {
            _damageBonus = damageBonus;
        }

        public void AddDamageBonus(int damageBonus)
        {
            _damageBonus += damageBonus;
        }


        internal void CopyForLevelChange(FieldTurretRuntimeState target, int sourceMaxHealth, int targetMaxHealth)
        {
            target._instanceId = _instanceId;
            target._isActivated = false;
            target._hasEverActivated = _hasEverActivated;
            target._damageBonus = _damageBonus;
            target._isLocked = _isLocked;
            target._currentHealth = Mathf.Clamp(
                Mathf.CeilToInt(_currentHealth / (float)Mathf.Max(1, sourceMaxHealth) *
                                Mathf.Max(1, targetMaxHealth)),
                1,
                Mathf.Max(1, targetMaxHealth));
            target._healthInitialized = true;
            target._pendingRepairHealth = 0d;
            target._isDestroyed = false;
            target._isTemporarilySuspended = false;
        }

        // Creation/load input is intentionally separate from level-change transfer and repair.
        internal void Initialize(FieldTurretInitializationData data)
        {
            data.Validate();
            _instanceId = 0; // A fresh runtime identity; not a persistent save ID.
            _isActivated = false; // Activation always needs a real power reservation.
            _hasEverActivated = false;
            _damageBonus = data.DamageBonus;
            _isLocked = data.IsLocked;
            _currentHealth = data.CurrentHealth;
            _isDestroyed = data.IsDestroyed;
            _healthInitialized = true;
            _pendingRepairHealth = 0d;
            _isTemporarilySuspended = false;
        }

        internal void SetActivated(bool isActivated)
        {
            _isActivated = isActivated;
            _hasEverActivated |= isActivated;
        }

        internal void SetLocked(bool isLocked)
        {
            _isLocked = isLocked;
        }

        internal void SetTemporarilySuspended(bool isTemporarilySuspended)
        {
            _isTemporarilySuspended = isTemporarilySuspended;
        }

        internal void RescaleHealth(int previousMaximum, int maximum)
        {
            if (!_healthInitialized || previousMaximum == maximum) return;
            _currentHealth = FieldTurretController.RestoreHealthRatio(_currentHealth, previousMaximum, maximum, _isDestroyed);
            if (_currentHealth == maximum) _pendingRepairHealth = 0d;
        }

        internal void InitializeHealth(int maxHealth)
        {
            if (_healthInitialized)
            {
                return;
            }

            _currentHealth = Mathf.Max(1, maxHealth);
            _isDestroyed = false;
            _healthInitialized = true;
        }

        internal bool ApplyDamage(int damage)
        {
            if (!_healthInitialized || _isDestroyed || damage <= 0)
            {
                return false;
            }

            int previousHealth = _currentHealth;
            _currentHealth = Mathf.Max(0, _currentHealth - damage);
            return previousHealth != _currentHealth;
        }

        internal bool TryRepair(int amount, int maxHealth)
        {
            return Repair((double)amount, maxHealth) > 0; // 같은 회복 처리로 위임하고 실제 체력 증가 여부를 반환한다.
        }

        internal void MarkDestroyed()
        {
            _currentHealth = 0;
            _pendingRepairHealth = 0d;
            _isDestroyed = true;
            _isTemporarilySuspended = false;
        }

        internal bool Restore(int maxHealth)
        {
            if (!_healthInitialized || !_isDestroyed)
            {
                return false;
            }

            _currentHealth = Mathf.Max(1, maxHealth);
            _pendingRepairHealth = 0d;
            _isDestroyed = false;
            _isActivated = false;
            _isTemporarilySuspended = false;
            return true;
        }

        internal int Repair(double amount, int maxHealth)
        {
            if (!_healthInitialized || _isDestroyed || _currentHealth <= 0 || _currentHealth >= maxHealth ||
                amount <= 0d || double.IsNaN(amount) || double.IsInfinity(amount))
                return 0;

            double missingHealth = (double)maxHealth - _currentHealth;
            double accumulated = Math.Min(missingHealth, _pendingRepairHealth + amount);
            // Float frame durations can put a whole HP just below its boundary.
            int healed = (int)Math.Min(missingHealth, Math.Floor(accumulated + 0.000001d));
            _currentHealth += healed;
            _pendingRepairHealth = _currentHealth >= maxHealth ? 0d : Math.Max(0d, accumulated - healed);
            return healed;
        }
    }
}
