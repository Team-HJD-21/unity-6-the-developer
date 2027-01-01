// 실제 임시 포탑의 논리 ID·체력·피격 표현의 남은 시간을 저장·복원에 제공합니다.
using System;
using System.IO;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using Mathf = UnityEngine.Mathf;

public sealed partial class PlayerTurretHealth
{
    private const float LegacyBaseHealth = 100f;
    private const float IncreasedBaseHealth = 300f;
    public EntityId EntityId => GetComponent<SceneEntityIdentity>()?.EntityId ?? default;
    internal (float maximum, float health, float hit, float scan) CaptureCheckpoint()
    {
        if (!IsAlive || EntityId.IsEmpty) throw new InvalidOperationException("Capture a live identified temporary turret.");
        return (MaxHealth, _health, _hitRemaining, 0);
    }
    internal void RestoreCheckpoint(float maximum, float health, float hit, float scan)
    {
        if (!TryResolveCheckpointMaximum(maximum, out float resolvedMaximum) ||
            !PlayerSkillCheckpointIO.Finite(health) || health <= 0 || health > maximum ||
            !PlayerSkillCheckpointIO.Finite(hit) || hit < 0) throw new InvalidDataException("The saved temporary turret health is invalid.");
        _deploymentMaximum = resolvedMaximum;
        _health = maximum == resolvedMaximum ? health : health / maximum * resolvedMaximum;
        _hitRemaining = hit;
    }

    // 기존 HP 100 기반 저장도 강화 단계와 남은 체력 비율을 유지합니다.
    internal bool TryResolveCheckpointMaximum(float savedMaximum, out float maximum)
    {
        maximum = savedMaximum;
        if (IsValidMaximumHealth(savedMaximum)) return true;
        if (!Mathf.Approximately(BaseMaxHealth, IncreasedBaseHealth)) return false;
        for (int level = 1; level <= PlayerSkillResearch.MaximumLevel; level++)
        {
            float multiplier = PlayerSkillResearch.MultiplierAtLevel(level);
            if (!Mathf.Approximately(savedMaximum, LegacyBaseHealth * multiplier)) continue;
            maximum = BaseMaxHealth * multiplier;
            return true;
        }
        return false;
    }
}
