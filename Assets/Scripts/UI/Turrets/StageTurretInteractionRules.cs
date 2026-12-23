using TeamHJD.Game.Content;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Contracts;

/// <summary>버튼 표시와 요청 직전 검증에서 공유하는 조작 조건입니다.</summary>
internal static class StageTurretInteractionRules
{
    public static bool CanToggle(TurretPresentationSnapshot turret) => turret != null && turret.IsInitialized &&
        !turret.IsManualOperationBlocked && (turret.IsActivated || (!turret.IsLocked && !turret.IsDestroyed && !turret.IsCoolingDown));
    public static bool CanToggle(FieldTurretBase turret) => turret != null &&
        turret.isActiveAndEnabled && turret.IsInitialized && !turret.IsManualOperationBlocked &&
        (turret.IsActivated || (!turret.IsLocked && !turret.IsDestroyed && !turret.IsCoolingDown));

}
