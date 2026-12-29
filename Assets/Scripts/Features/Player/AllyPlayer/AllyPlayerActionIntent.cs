using UnityEngine;

/// <summary>한 실행부가 한 번의 갱신에서 만든 의도. Brain이 선택된 의도 하나만 Player 입력에 전달합니다.</summary>
internal readonly struct AllyPlayerActionIntent
{
    internal enum Progress { Running, Completed, Blocked, Failed }
    internal readonly Progress Status;
    internal readonly Vector2 Move, AimPoint;
    internal readonly WeaponType? Weapon;
    internal readonly bool HasAimTarget, Attack, Reload;
    internal readonly Vector2? DashDestination;
    internal readonly int? SkillSlot;

    internal AllyPlayerActionIntent(Progress status, Vector2 move = default, Vector2? aimPoint = null,
        WeaponType? weapon = null, bool attack = false, bool reload = false,
        Vector2? dashDestination = null, int? skillSlot = null)
    {
        Status = status;
        Move = Vector2.ClampMagnitude(move, 1f);
        HasAimTarget = aimPoint.HasValue;
        AimPoint = aimPoint.GetValueOrDefault();
        Weapon = weapon;
        Attack = attack;
        Reload = reload;
        DashDestination = dashDestination;
        SkillSlot = skillSlot;
    }

    internal static AllyPlayerActionIntent Stop(Progress status) => new(status);
    internal static bool IsFinite(Vector2 point) => float.IsFinite(point.x) && float.IsFinite(point.y);
}
