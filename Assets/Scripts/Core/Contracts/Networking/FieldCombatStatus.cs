namespace TeamHJD.Game.Contracts
{
    /// <summary>장착 스킬의 잔량과 시간, 호스트가 계산한 준비 상태를 전달합니다.</summary>
    public readonly struct FieldSkillStatus
    {
        public readonly byte Id;
        public readonly int Count;
        public readonly float Cooldown, Duration;
        public readonly bool IsReady;

        public FieldSkillStatus(byte id, int count, float cooldown, float duration, bool isReady)
        {
            Id = id; Count = count; Cooldown = cooldown; Duration = duration;
            IsReady = isReady;
        }

        public bool IsValid => Id <= 12 && (Id != 0 || !IsReady) && Count >= 0 && float.IsFinite(Cooldown) && Cooldown >= 0 &&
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

    public enum FieldTurretPhase : byte { Empty, Available, Deployed, Rebuilding }

    /// <summary>소유자 슬롯의 체력과 복구 상태입니다. 설치 중에는 본체 위치와 포신 각도도 전달합니다.</summary>
    public readonly struct FieldTurretSlot
    {
        public readonly FieldTurretPhase Phase;
        public readonly float Health, MaxHealth, Remaining, X, Y, Heading;

        public FieldTurretSlot(FieldTurretPhase phase, float health = 0, float maxHealth = 0,
            float remaining = 0, float x = 0, float y = 0, float heading = 0)
        {
            Phase = phase;
            Health = health; MaxHealth = maxHealth; Remaining = remaining;
            X = x; Y = y; Heading = heading;
        }

        public bool IsValid => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Heading) &&
            (Phase == FieldTurretPhase.Deployed || (X == 0 && Y == 0 && Heading == 0)) &&
            Phase switch
            {
                FieldTurretPhase.Empty => Health == 0 && MaxHealth == 0 && Remaining == 0,
                FieldTurretPhase.Rebuilding => Health == 0 && MaxHealth == 0 && float.IsFinite(Remaining) && Remaining > 0,
                FieldTurretPhase.Available or FieldTurretPhase.Deployed =>
                    Remaining == 0 && float.IsFinite(MaxHealth) && MaxHealth > 0 && Health > 0 && Health <= MaxHealth,
                _ => false
            };
    }

    /// <summary>플레이어 터렛의 고정 3칸을 장착 중인 Q/E와 독립적으로 전송합니다.</summary>
    public readonly struct FieldTurretSlots
    {
        public const int Count = 3;
        private readonly FieldTurretSlot _first, _second, _third;

        public FieldTurretSlots(FieldTurretSlot first, FieldTurretSlot second, FieldTurretSlot third)
        {
            _first = first; _second = second; _third = third;
        }

        public FieldTurretSlot this[int index] => index switch
        {
            0 => _first, 1 => _second, 2 => _third,
            _ => throw new System.ArgumentOutOfRangeException(nameof(index))
        };

        public bool IsValid => _first.IsValid && _second.IsValid && _third.IsValid;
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
        public readonly FieldTurretSlots Turrets;
        public readonly FieldPortalState Portals;

        public FieldCombatStatus(byte weapon, int rounds, int capacity, float reload,
            FieldSkillStatus q, FieldSkillStatus e, byte precisionRounds, uint recoveryCount,
            FieldSkillPose pose = FieldSkillPose.Normal, FieldTurretSlots turrets = default, FieldPortalState portals = default)
        {
            Weapon = weapon; Rounds = rounds; Capacity = capacity; Reload = reload;
            Q = q; E = e; PrecisionRounds = precisionRounds; RecoveryCount = recoveryCount;
            Pose = pose; Turrets = turrets; Portals = portals;
        }

        public bool IsValid => Weapon is >= 1 and <= 4 && Rounds >= 0 && Capacity >= Rounds &&
            (Reload == -1 || Reload is >= 0 and <= 1) && Q.IsValid && E.IsValid &&
            (Q.Id == 0 || Q.Id != E.Id) && (byte)Pose <= (byte)FieldSkillPose.Barrage &&
            (PrecisionRounds == 0 || Pose == FieldSkillPose.Normal) && Turrets.IsValid && Portals.IsValid;
    }
}
