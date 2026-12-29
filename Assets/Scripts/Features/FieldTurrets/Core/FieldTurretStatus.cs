using System;
using UnityEngine;

namespace TeamHJD.Game.Content
{
    [CreateAssetMenu(fileName = "Turret_Status", menuName = "The Developer/Field Turret Status")]
    public sealed class FieldTurretStatus : ScriptableObject
    {
        [Header("Base Stats")]
        [SerializeField, Min(0)] private int _damage;
        [SerializeField, Min(0f)] private float _range;
        [SerializeField, Min(0f)] private float _rotationSpeed;
        [SerializeField, Range(0f, 360f)] private float _targetingAngle = 10f;
        [SerializeField, Min(0.01f)] private float _fireRate = 1f;
        [SerializeField, Min(1)] private int _maxHealth = 100;
        [SerializeField, Min(0)] private int _power;
        [SerializeField, Min(0f)] private float _overHeatTime;
        [SerializeField, Min(0)] private int _overHeatMissileCount;
        [SerializeField, Min(0f)] private float _coolTime;

        [Header("Per Promotion")]
        [SerializeField, Min(0)] private int _damagePerPromotion = 1;
        [SerializeField, Min(0f)] private float _rangePerPromotion = 1f;
        [SerializeField, Min(0f)] private float _healthPercentPerPromotion = 5f;
        [SerializeField, Min(0)] private int _powerPerPromotion = 5;

        internal float RotationSpeed => _rotationSpeed;
        internal float TargetingAngle => _targetingAngle;
        internal float FireRate => _fireRate;
        internal float OverHeatTime => _overHeatTime;
        internal int OverHeatMissileCount => _overHeatMissileCount;
        internal float CoolTime => _coolTime;

        internal int DamageAt(int promotions) => (int)Math.Min(int.MaxValue, _damage + (long)_damagePerPromotion * promotions);
        internal float RangeAt(int promotions) => _range + _rangePerPromotion * promotions;
        internal int MaxHealthAt(int promotions) => (int)Math.Min(int.MaxValue,
            _maxHealth + Math.Ceiling(_maxHealth * (double)_healthPercentPerPromotion * promotions / 100d));
        internal int PowerAt(int promotions) => (int)Math.Min(int.MaxValue, _power + (long)_powerPerPromotion * promotions);
    }
}
