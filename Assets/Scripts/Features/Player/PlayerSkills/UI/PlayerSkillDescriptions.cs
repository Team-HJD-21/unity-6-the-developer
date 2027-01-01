/// <summary>스킬 이름과 설명문을 모아 둔 표시용 카탈로그입니다.</summary>
public static class PlayerSkillDescriptions
{
    // 우주선 단말과 연습장에서 같은 순서로 스킬을 찾을 수 있게 합니다.
    internal static readonly (string Title, PlayerSkillId[] Skills)[] ActiveRows =
    {
        ("기본 전투", new[] { PlayerSkillId.Bomb, PlayerSkillId.PlayerTurret, PlayerSkillId.DualWield, PlayerSkillId.AttackDrone }),
        ("전술 배치", new[] { PlayerSkillId.EnergyBarrier, PlayerSkillId.LureBeacon, PlayerSkillId.Portal, PlayerSkillId.Hologram }),
        ("궁극기", new[] { PlayerSkillId.FocusedBarrage, PlayerSkillId.CryoBurst, PlayerSkillId.PrecisionShot, PlayerSkillId.OrbitalStrike })
    };

    public static string BombPlacementFailure(PlayerBombPlacementResult result) => result switch
    {
        PlayerBombPlacementResult.Allowed => "",
        PlayerBombPlacementResult.OverlapsEnemy => "몬스터와 겹쳐 시한폭탄을 설치할 수 없습니다.",
        PlayerBombPlacementResult.BlockedByObstacle => "장애물과 겹쳐 시한폭탄을 설치할 수 없습니다.",
        _ => "시한폭탄 본체 설정을 확인해 주세요."
    };

    public static string TurretPlacementFailure(PlayerTurretPlacementResult result) => result switch
    {
        PlayerTurretPlacementResult.Allowed => "",
        PlayerTurretPlacementResult.OutsideGround => "지면이 부족합니다. 안쪽으로 이동해 주세요.",
        PlayerTurretPlacementResult.OverlapsTurret => "다른 포탑과 겹쳐 설치할 수 없습니다.",
        PlayerTurretPlacementResult.BlockedByObstacle => "장애물과 겹쳐 설치할 수 없습니다.",
        PlayerTurretPlacementResult.OverlapsPlayer => "플레이어와 겹쳐 설치할 수 없습니다.",
        PlayerTurretPlacementResult.OverlapsEnemy => "몬스터와 겹쳐 설치할 수 없습니다.",
        _ => "이곳에는 스킬을 설치할 수 없습니다."
    };

    public static string Name(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.Bomb => "시한폭탄",
        PlayerSkillId.PlayerTurret => "플레이어 터렛",
        PlayerSkillId.EnergyBarrier => "방벽 투사기",
        PlayerSkillId.LureBeacon => "유도 비콘",
        PlayerSkillId.Portal => "순간이동 포털",
        PlayerSkillId.DualWield => "양손 무기",
        PlayerSkillId.PrecisionShot => "정밀 저격",
        PlayerSkillId.FocusedBarrage => "조준 연사",
        PlayerSkillId.CryoBurst => "냉기 폭발",
        PlayerSkillId.Hologram => "홀로그램",
        PlayerSkillId.AttackDrone => "공격 드론",
        PlayerSkillId.OrbitalStrike => "위성 폭격",
        _ => "미선택"
    };

    /// <summary>스킬 트리의 짧은 표시 설명입니다. 실시간 수량·재사용 시간은 기존 선택 UI에서 표시합니다.</summary>
    public static string Summary(PlayerSkillId skill, PlayerSkillController owner = null) => skill switch
    {
        PlayerSkillId.Bomb => "설치 후 잠시 뒤 폭발하여\n주변 적에게 범위 피해를 줍니다.",
        PlayerSkillId.PlayerTurret => "플레이어 주변 8방향에 설치해\n접근하는 적을 자동 공격합니다.",
        PlayerSkillId.EnergyBarrier => "두 본체 사이에 장벽을 설치합니다.\n적 이동 차단 · 아군 탄환 통과",
        PlayerSkillId.LureBeacon => "주변 적을 끌어들이는\n유도 비콘을 설치합니다.",
        PlayerSkillId.Portal => "한 쌍의 포털을 설치합니다.\nR 이동 · F 회수",
        PlayerSkillId.DualWield => $"{(owner != null ? owner.UpgradeDurationValue(skill) : 8):0.#}초 동안 총을 두 개 듭니다.\n탄약 소비는 그대로입니다.",
        PlayerSkillId.PrecisionShot => "조준점 주변의 적 공격\n마지막 발 피해 강화",
        PlayerSkillId.FocusedBarrage => "발동 순간의 조준 방향으로\n탄환을 연속 발사합니다.",
        PlayerSkillId.Hologram => "분신이 제자리에 서서\n커서를 향해 함께 공격합니다.",
        PlayerSkillId.AttackDrone => "직접 맞힌 적에게\n레이저로 추가 공격",
        PlayerSkillId.OrbitalStrike => "최종 궁극기 · 지정 범위에\n연속 폭격 후 대폭발",
        PlayerSkillId.CryoBurst => $"놓으면 범위 피해와 감속을 줍니다.\n완충 시 일반 적을 먼저 {PlayerCryoBurstSkill.FullFreezeSeconds:0.#}초간 얼립니다.",
        _ => ""
    };

    /// <summary>스킬마다 다른 설치 간격과 충전 규칙을 실제 시전자 설정에서 읽습니다.</summary>
    internal static (string label, string value)[] Timing(PlayerSkillId skill, PlayerSkillController owner)
    {
        var active = owner.FindSkill(skill);
        if (active == null) return System.Array.Empty<(string, string)>();
        var cooldown = ("재사용 대기", $"{active.CooldownDuration:0.##}초");
        return active switch
        {
            PlayerBomb bomb => new[] { ("설치 간격", $"{bomb.CooldownDuration:0.##}초"), ("최대 수량", $"{bomb.MaxBombCount}개"), ("재충전", $"{bomb.RechargeSeconds:0.##}초마다 1개") },
            PlayerBarrierSkill wall => new[] { ("보유 한도", $"{wall.MaxCharges}개"), ("재충전", $"{wall.RechargeSeconds:0.##}초마다 1개") },
            PlayerTurretSkill turret => new[] { ("설치 간격", $"{turret.SkillCooldown:0.##}초"), ("최대 설치", $"{turret.MaxTurretCount}대"), ("파괴 후 복구", $"{turret.MaximumRepairSeconds:0.##}초") },
            PlayerPortalSkill portal => new[] { ("이동 대기", $"{portal.TravelCooldown:0.##}초"), ("보호막 생성 대기", $"{portal.ShieldCooldown:0.##}초") },
            PlayerPrecisionShotSkill => new[] { cooldown, ("조준 시간", $"{PlayerPrecisionShotSkill.AimDuration:0.#}초"), ("최대 발사", $"{PlayerPrecisionShotSkill.ShotLimit}발") },
            PlayerFocusedBarrageSkill => new[] { cooldown, ("연사 간격", $"{PlayerFocusedBarrageSkill.ShotInterval:0.##}초"), ("발사 수", $"{PlayerFocusedBarrageSkill.ShotCount}발") },
            PlayerCryoBurstSkill frost => new[] { cooldown, ("최대 충전", $"{PlayerCryoBurstSkill.MaximumChargeSeconds:0.#}초"), ("감속 시간", $"{frost.SlowDuration:0.#}초") },
            PlayerSupportSkill support => new[] { cooldown, ("지속 시간", $"{support.Duration:0.##}초") },
            _ => new[] { cooldown }
        };
    }

    public static string UpgradeStats(PlayerSkillId skill, PlayerSkillController owner)
    {
        var research = owner.Research;
        int level = research != null ? research.Level(skill) : 0;
        if (level == 0) return "해금 후 강화할 수 있습니다.";
        bool maximum = level >= PlayerSkillResearch.MaximumLevel;
        float ratio = maximum ? 1 : PlayerSkillResearch.MultiplierAtLevel(level + 1) / research.Multiplier(skill);
        string Row(string label, float value, string suffix = "", float? next = null) => maximum
            ? $"{label}<pos=38%>{value:0.#}{suffix}"
            : $"{label}<pos=38%>{value:0.#}{suffix}<pos=64%>→<pos=74%><color=#6FE8B5>{next ?? value * ratio:0.#}{suffix}</color>";
        if (owner.FindSkill(skill) is PlayerBomb bomb)
            return Row(owner.UpgradeStatName(skill), bomb.EffectDamage, next: bomb.EffectDamageAtLevel(level + 1));
        string text = Row(owner.UpgradeStatName(skill), owner.UpgradeStatValue(skill),
            skill is PlayerSkillId.DualWield or PlayerSkillId.PrecisionShot or PlayerSkillId.Hologram ? "%" : "");
        float health = owner.UpgradeHealthValue(skill), duration = owner.UpgradeDurationValue(skill);
        if (health > 0) text += "\n" + Row("체력", health);
        if (skill == PlayerSkillId.Portal) text += "\n" + Row("보호량", owner.PortalShieldCapacity, " HP");
        if (duration > 0) text += "\n" + Row(skill == PlayerSkillId.Portal ? "보호 시간" : "지속시간", duration, "초");
        return text;
    }

    public static string Description(PlayerSkillId skill, PlayerSkillController owner)
    {
        return (skill switch
        {
            PlayerSkillId.Bomb => "플레이어 주변 원 안의 커서 위치에 시한폭탄 설치\n왼쪽 클릭 확정 · 우클릭 / Esc / 같은 키로 취소\n캐릭터·장애물과 겹치면 설치 불가\n잠시 후 주변 적에게 범위 피해\n보유 수량: " + owner.BombCount,
            PlayerSkillId.PlayerTurret => $"스킬 사용 후 1·2·3번 포탑 상태에서 선택\n플레이어 주변 8칸 중 마우스 방향에 설치\n왼쪽 클릭 확정 · 우클릭 / Esc / 같은 키로 취소\n설치 간격 3초 · 근처에서 F키로 회수\n체력 {owner.UpgradeHealthValue(skill):0.#} · 스패너 기본공격 수리 · 전력 사용 없음\n회수·재설치 시 해당 슬롯의 체력 비율 유지\n파괴된 슬롯은 30초 후 최대 체력으로 복구",
            PlayerSkillId.EnergyBarrier => $"플레이어 주변 반경 12 안에 첫 본체 설치\n두 번째는 첫 본체 중심 반경 {owner.UpgradeStatValue(skill):0.#} 안에서 클릭\n두 번째 설치 실패 시 첫 위치 유지 · 재시도 가능\n캐릭터·장애물 겹침 불가 · 아군 탄환 통과\n체력 {owner.UpgradeHealthValue(skill):0.#} · 유지 {owner.UpgradeDurationValue(skill):0.#}초\n완성에만 1개 소모 · 18초마다 1개 충전\n우클릭 / Esc / 같은 키로 전체 취소",
            PlayerSkillId.LureBeacon => $"플레이어 주변 원 안의 커서 위치에 비콘 설치\n왼쪽 클릭 확정 · 우클릭 / Esc / 같은 키로 취소\n유인 반경 {owner.UpgradeStatValue(skill):0.#} · 유지 {owner.UpgradeDurationValue(skill):0.#}초\n체력 {owner.UpgradeHealthValue(skill):0.#} · 재사용 14초",
            PlayerSkillId.DualWield => $"{owner.UpgradeDurationValue(skill):0.#}초 동안 같은 총을 양손에 장착\n기본총 · 냉각총 · 스나이퍼에 적용\n두 총 모두 마우스 커서를 조준\n탄약 소비와 공격 간격 유지 · 재사용 20초\n스패너는 적용하지 않음",
            PlayerSkillId.PrecisionShot => $"Q/E로 스나이퍼를 들어 조준\n4초 동안 전용탄 3발로 조준점 주변의 적 공격\n마지막 발 피해 +{owner.UpgradeStatValue(skill):0.#}%\n대시로 취소 · 재사용 25초",
            PlayerSkillId.FocusedBarrage => $"발동 순간의 조준 방향으로 {PlayerFocusedBarrageSkill.ShotCount}발 연사\n탄환 피해량 {owner.UpgradeStatValue(skill):0.#} · 사거리 {PlayerFocusedBarrageSkill.Range:0.#}\n전용탄 사용 · 대시로 취소 · 재사용 {PlayerFocusedBarrageSkill.RechargeSeconds:0}초",
            PlayerSkillId.Hologram => $"커서 위치에 고정 · 이동과 설치 제외\n공격 피해 {owner.UpgradeStatValue(skill):0.#}% · 드론 연동\n지속 {owner.GetComponent<PlayerHologramSkill>().Duration}초 · 재사용 24초",
            PlayerSkillId.AttackDrone => $"본체와 분신이 각각 맞힌 적만 추적\n추가 피해 {owner.UpgradeStatValue(skill):0.#} · 분신은 복제 배율 적용\n지속 15초 · 재사용 25초",
            PlayerSkillId.OrbitalStrike => $"커서 중심 반경 {owner.GetComponent<PlayerOrbitalStrikeSkill>().Radius:0.#}에 폭격 4회\n최종 폭발 피해 {owner.UpgradeStatValue(skill):0.#} · 재사용 90초",
            PlayerSkillId.CryoBurst => $"Q/E 유지로 충전 · 최대 5초\n완충 시 일반 적 {PlayerCryoBurstSkill.FullFreezeSeconds:0.#}초 빙결 후 3초간 60% 감속\n최대 피해 {owner.UpgradeStatValue(skill):0.#} · 재사용 {PlayerCryoBurstSkill.RechargeSeconds:0}초",
            PlayerSkillId.Portal => $"한 쌍의 포털 A/B 설치\n가까이서 R: 반대편 포털로 이동\nF: 가까운 설치물 회수 · 재설치 가능\n이동 후 보호막: {owner.PortalShieldCapacity:0.#} HP · {owner.UpgradeDurationValue(skill):0.#}초\n보호막 생성 대기 {owner.PortalShieldCooldown:0.#}초 · 중첩 없음",
            _ => ""
        });
    }
}
