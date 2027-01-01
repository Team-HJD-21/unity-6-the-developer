namespace TeamHJD.Game.Contracts
{
    public enum FieldCombatKind : byte
    {
        Equip = 1, Fire, SkillQ, SkillE, Reload, ReleaseFire, CancelFire,
        EquipQ, EquipE, ReleaseQ, ReleaseE, DeployTurretQ, DeployTurretE, AnchorQ, AnchorE,
        PrecisionFire, RecoverDevice, TravelPortal, TurretFire,
        NextWeapon, PreviousWeapon, PlaceSkillQ, PlaceSkillE
    }

    /// <summary>입력 또는 Host가 실제로 수행한 행동입니다. 정확한 장비와 피해 판정은 Host의 Player가 결정합니다.</summary>
    public readonly struct FieldCombatAction
    {
        public FieldCombatKind Kind { get; }
        public byte Slot { get; }
        public float TargetX { get; }
        public float TargetY { get; }

        public bool IsRequest => IsValid && Kind != FieldCombatKind.TurretFire;

        // 무기는 단축키, 스킬 교체는 스킬 번호(0은 해제), 터렛 배치는 인벤토리 칸을 보냅니다.
        public bool IsValid => float.IsFinite(TargetX) && float.IsFinite(TargetY) && Kind switch
        {
            FieldCombatKind.Equip => Slot >= 1 && Slot <= 4,
            FieldCombatKind.EquipQ or FieldCombatKind.EquipE => Slot <= 12,
            FieldCombatKind.SkillQ or FieldCombatKind.SkillE or FieldCombatKind.PlaceSkillQ or FieldCombatKind.PlaceSkillE =>
                Slot >= 1 && Slot <= 12,
            FieldCombatKind.DeployTurretQ or FieldCombatKind.DeployTurretE or FieldCombatKind.TurretFire =>
                Slot < FieldTurretSlots.Count,
            FieldCombatKind.Fire or FieldCombatKind.Reload or FieldCombatKind.PrecisionFire
                or FieldCombatKind.RecoverDevice or FieldCombatKind.TravelPortal
                or FieldCombatKind.ReleaseFire or FieldCombatKind.CancelFire or FieldCombatKind.ReleaseQ
                or FieldCombatKind.ReleaseE or FieldCombatKind.AnchorQ or FieldCombatKind.AnchorE
                or FieldCombatKind.NextWeapon or FieldCombatKind.PreviousWeapon => Slot == 0,
            _ => false
        };

        public FieldCombatAction(FieldCombatKind kind, float targetX, float targetY, byte slot = 0)
        {
            Kind = kind;
            TargetX = targetX;
            TargetY = targetY;
            Slot = slot;
        }
    }
}
