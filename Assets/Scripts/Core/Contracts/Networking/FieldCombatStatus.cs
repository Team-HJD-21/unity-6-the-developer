namespace TeamHJD.Game.Contracts
{
    /// <summary>장착 스킬의 표시용 잔량과 시간입니다. 사용 가능 여부는 호스트가 판정합니다.</summary>
    public readonly struct FieldSkillStatus
    {
        public readonly byte Id;
        public readonly int Count;
        public readonly float Cooldown, Duration;

        public FieldSkillStatus(byte id, int count, float cooldown, float duration)
        {
            Id = id; Count = count; Cooldown = cooldown; Duration = duration;
        }

        public bool IsValid => Id <= 12 && Count >= 0 && float.IsFinite(Cooldown) && Cooldown >= 0 &&
            float.IsFinite(Duration) && Duration >= 0;
    }

    /// <summary>동료의 조준과 무기, 감속·속박 표시입니다. 위치와 생존은 기존 동료 상태를 따릅니다.</summary>
    public readonly struct FieldActorPose
    {
        public readonly float AimX, AimY, Speed;
        public readonly byte Weapon;
        public readonly bool Rooted;

        public FieldActorPose(float x, float y, byte weapon, float speed, bool rooted)
        {
            AimX = x; AimY = y; Weapon = weapon; Speed = speed; Rooted = rooted;
        }

        public bool IsValid => Weapon is >= 1 and <= 4 && AimX * AimX + AimY * AimY <= 1.01f &&
            Speed > 0 && Speed <= 1;
    }

    /// <summary>장착 무기를 유지한 채 일시적으로 바뀌는 원격 전투 자세입니다.</summary>
    public enum FieldSkillPose : byte { Normal, CryoCharge, Barrage }

    /// <summary>소유한 포털 A·B의 표시 위치입니다. 원점에 설치할 수도 있어 존재 여부를 별도로 보냅니다.</summary>
    public readonly struct FieldPortalState
    {
        public readonly byte OccupiedSlots;
        public readonly float AX, AY, BX, BY;

        public FieldPortalState(byte occupiedSlots, float ax, float ay, float bx, float by)
        {
            OccupiedSlots = occupiedSlots;
            AX = ax; AY = ay; BX = bx; BY = by;
        }

        public bool IsValid => OccupiedSlots <= 3 && float.IsFinite(AX) && float.IsFinite(AY)
            && float.IsFinite(BX) && float.IsFinite(BY);
    }

    /// <summary>게스트 자신의 전투 표시 원본입니다. 재장전하지 않을 때 진행률은 -1입니다.</summary>
    public readonly struct FieldCombatStatus
    {
        public readonly byte Weapon, PrecisionRounds;
        public readonly int Rounds, Capacity;
        public readonly float Reload;
        public readonly FieldSkillStatus Q, E;
        public readonly uint RecoveryCount;
        public readonly FieldSkillPose Pose;
        public readonly byte UnavailableTurrets;
        public readonly FieldPortalState Portals;

        public FieldCombatStatus(byte weapon, int rounds, int capacity, float reload,
            FieldSkillStatus q, FieldSkillStatus e, byte precisionRounds, uint recoveryCount,
            FieldSkillPose pose = FieldSkillPose.Normal, byte unavailableTurrets = 0, FieldPortalState portals = default)
        {
            Weapon = weapon; Rounds = rounds; Capacity = capacity; Reload = reload;
            Q = q; E = e; PrecisionRounds = precisionRounds; RecoveryCount = recoveryCount;
            Pose = pose; UnavailableTurrets = unavailableTurrets; Portals = portals;
        }

        public bool IsValid => Weapon is >= 1 and <= 4 && Rounds >= 0 && Capacity >= Rounds &&
            (Reload == -1 || Reload is >= 0 and <= 1) && Q.IsValid && E.IsValid &&
            (Q.Id == 0 || Q.Id != E.Id) && (byte)Pose <= (byte)FieldSkillPose.Barrage &&
            (PrecisionRounds == 0 || Pose == FieldSkillPose.Normal) && Portals.IsValid;
    }
}
