using System;
using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

public sealed partial class PlayerSkillResearch
{
    internal const int ChainDetonationTargets = 3;
    internal const float RepairShieldDuration = 5f;
    internal const float RepairShieldCooldown = 20f;
    internal const int ExtendedMagazineRounds = 15;
    internal const int EnhancedShotPeriod = 5, OverclockShotPeriod = 3;
    internal const float EnhancedShotDamage = 2f, SplashDamageRatio = .5f, SplashRadius = 2f;
    internal const int MaxFireRateStacks = 3;
    internal const float FireRatePerStack = .1f;
    internal static int DefaultGunExtraRounds(int rank) => rank > 0 ? ExtendedMagazineRounds : 0;
    internal const float SniperFullDistance = 24f;
    internal const int MaximumSniperStreak = 5;
    internal const float SniperChargeSeconds = 1.5f;
    internal const float SniperFullChargeMultiplier = 3.5f;

    // 짧은 클릭은 기본 피해를 유지하고, 충전 후반에 추가 피해가 더 크게 오릅니다.
    internal static float SniperChargeMultiplier(float charge) =>
        1f + charge + (SniperFullChargeMultiplier - 2f) * charge * charge;
    internal const float IceFieldSeconds = 3f, FreezeSeconds = 1f, FreezeImmunity = 3f;
    internal static float CryoRangeMultiplier(int rank) => rank > 0 ? 1.35f : 1f;
    internal static int ChainDetonationSeconds(int rank) => rank > 0 ? 2 + rank : 0;
    internal static float CryoShatterBonus(int rank) => rank > 0 ? (15 + 5 * rank) / 100f : 0;
    internal static int RepairShieldAmount(int rank) => rank > 0 ? 15 + 5 * rank : 0;

    private readonly Dictionary<EnemyHealth, (double Until, bool Consumed)> _cryoShatterMarks = new();
    private readonly List<EnemyHealth> _expiredCryoShatterMarks = new();
    private double _nextMarkCleanup;
    private int _repairShield;
    private double _repairShieldUntil, _repairShieldReadyAt;

    /// <summary>이 플레이어의 냉각 스프레이가 갱신되는 동안 첫 탄환만 추가 피해를 받습니다.</summary>
    internal void MarkCryoShatter(EnemyHealth target, float duration)
    {
        if (PassiveRank(PlayerPassiveSkill.CryoShatter) == 0) return;
        double now = FieldSimulationTime.Seconds(target);
        double until = now + duration;
        bool active = _cryoShatterMarks.TryGetValue(target, out var mark) && mark.Until > now;
        _cryoShatterMarks[target] = (active ? Math.Max(until, mark.Until) : until, active && mark.Consumed);
    }

    internal float CryoShatterMultiplier(EnemyHealth target)
    {
        if (!_cryoShatterMarks.TryGetValue(target, out var mark) || mark.Consumed ||
            mark.Until <= FieldSimulationTime.Seconds(target)) return 1f;
        if (target.TryGetComponent<EnemyMovement>(out var movement) && movement.SlowSpeedMultiplier >= 1f) return 1f;
        return 1f + CryoShatterBonus(PassiveRank(PlayerPassiveSkill.CryoShatter));
    }

    internal void ConsumeCryoShatter(EnemyHealth target)
    {
        if (_cryoShatterMarks.TryGetValue(target, out var mark))
            _cryoShatterMarks[target] = (mark.Until, true);
    }

    private void PruneCryoShatterMarks()
    {
        if (_cryoShatterMarks.Count == 0) return;
        double now = Time.unscaledTimeAsDouble;
        if (now < _nextMarkCleanup) return;
        _nextMarkCleanup = now + 1;
        foreach (var pair in _cryoShatterMarks)
        {
            EnemyHealth target = pair.Key;
            if (target == null || !target.isActiveAndEnabled || target.IsDead ||
                pair.Value.Until <= FieldSimulationTime.Seconds(target)) _expiredCryoShatterMarks.Add(target);
        }
        foreach (var target in _expiredCryoShatterMarks) _cryoShatterMarks.Remove(target);
        _expiredCryoShatterMarks.Clear();
    }

    internal int RepairShield => _repairShieldUntil > FieldSimulationTime.Seconds(this) ? _repairShield : 0;

    /// <summary>실제 스패너 수리가 진행되면 별도의 재사용 시간으로 보호막을 얻습니다.</summary>
    internal void GrantRepairShield()
    {
        int amount = RepairShieldAmount(PassiveRank(PlayerPassiveSkill.EmergencyRepair));
        if (amount == 0) return;
        double now = FieldSimulationTime.Seconds(this);
        if (now < _repairShieldReadyAt) return;
        _repairShield = amount;
        _repairShieldUntil = now + RepairShieldDuration;
        _repairShieldReadyAt = now + RepairShieldCooldown;
    }

    internal int AbsorbRepairDamage(int damage)
    {
        int absorbed = Mathf.Min(damage, RepairShield);
        _repairShield -= absorbed;
        return damage - absorbed;
    }

    internal (int Amount, float Remaining, float Cooldown) CaptureRepairShield()
    {
        int amount = RepairShield;
        double now = FieldSimulationTime.Seconds(this);
        return (amount, amount > 0 ? (float)Math.Max(0, _repairShieldUntil - now) : 0f,
            (float)Math.Max(0, _repairShieldReadyAt - now));
    }

    internal void RestoreRepairShield((int Amount, float Remaining, float Cooldown) shield)
    {
        double now = FieldSimulationTime.Seconds(this);
        _repairShield = shield.Amount;
        _repairShieldUntil = now + shield.Remaining;
        _repairShieldReadyAt = now + shield.Cooldown;
    }

    internal void ClearCombatPassiveEffects()
    {
        _cryoShatterMarks.Clear();
        _nextMarkCleanup = 0;
        _repairShield = 0;
        _repairShieldUntil = 0;
    }

    // 진행 중인 보호막과 냉기 파쇄 표식은 남기고 긴급 정비의 재사용 대기시간만 해제합니다.
    internal void ResetPracticeShieldCooldown()
    {
        if (PracticeEnabled) _repairShieldReadyAt = 0;
    }

    internal void ResetCombatPassives()
    {
        ClearCombatPassiveEffects();
        _repairShieldReadyAt = 0;
    }
}
