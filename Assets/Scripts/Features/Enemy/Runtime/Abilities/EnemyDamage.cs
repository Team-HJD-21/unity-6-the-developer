using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

/// <summary>공격자가 확인된 몬스터 피해를 받는 대상의 추가 계약입니다.</summary>
internal interface IEnemyDamageReceiver
{
    bool ApplyEnemyDamage(int damage, EnemyHealth attacker);
}

public static class EnemyDamage
{
#if UNITY_EDITOR
    public static bool ProtectTestTargets { get; set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetTestProtection() => ProtectTestTargets = false;
#endif

    internal static bool IsTestProtectionActive
    {
        get
        {
#if UNITY_EDITOR
            return ProtectTestTargets && Application.isPlaying;
#else
            return false;
#endif
        }
    }

    internal static bool TryApply(IDamageableTarget target, int damage, EnemyHealth attacker = null)
    {
        if (target == null)
            return false;

        if (IsTestProtectionActive)
            return damage > 0 && !target.IsDestroyed;

        return attacker != null && target is IEnemyDamageReceiver receiver
            ? receiver.ApplyEnemyDamage(damage, attacker)
            : target.ApplyDamage(damage);
    }
}
