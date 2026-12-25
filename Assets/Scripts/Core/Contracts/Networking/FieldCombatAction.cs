namespace TeamHJD.Game.Contracts
{
    public enum FieldCombatKind : byte { Equip = 1, Fire, SkillQ, SkillE }

    /// <summary>입력 또는 Host가 실제로 수행한 행동입니다. 정확한 장비와 피해 판정은 Host의 Player가 결정합니다.</summary>
    public readonly struct FieldCombatAction
    {
        public FieldCombatKind Kind { get; }
        public byte Slot { get; }
        public float TargetX { get; }
        public float TargetY { get; }

        // 슬롯 번호는 PlayerWeaponSlotMapping의 단축키 순서입니다. 발사와 스킬은 현재 장비만 사용합니다.
        public bool IsValid => float.IsFinite(TargetX) && float.IsFinite(TargetY) && Kind switch
        {
            FieldCombatKind.Equip => Slot >= 1 && Slot <= 4,
            FieldCombatKind.Fire or FieldCombatKind.SkillQ or FieldCombatKind.SkillE => Slot == 0,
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
