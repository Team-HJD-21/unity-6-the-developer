using System.Collections.Generic;
using UnityEngine;

/// <summary>연구 단말 전용 픽셀 그림입니다. 홀로그램·드론·위성의 색상과 점 단위 표시 방식을 공유합니다.</summary>
internal static class PlayerSkillTreeIcons
{
    private static readonly Dictionary<string, Sprite> Cache = new();

    internal static Sprite Active(PlayerSkillId id) => PlayerSupportArt.Icon(id) ?? Symbol(id.ToString());

    internal static Sprite Passive(PlayerPassiveSkill id) => id switch
    {
        PlayerPassiveSkill.ProjectionTime => Active(PlayerSkillId.Hologram),
        PlayerPassiveSkill.LaserAmplifier => Active(PlayerSkillId.AttackDrone),
        PlayerPassiveSkill.BlastRadius => Active(PlayerSkillId.OrbitalStrike),
        _ => Symbol(id.ToString())
    };

    // 단계별 그림은 단말에서만 사용하며 실제 무기와 저장 데이터에는 연결하지 않습니다.
    internal static Sprite WeaponTrait(PlayerPassiveSkill id, int rank) =>
        rank is >= 1 and <= 5 ? Symbol($"{id}-{rank}") : Passive(id);

    internal static Sprite DefaultGunTrait(int rank) => WeaponTrait(PlayerPassiveSkill.DefaultGunTrait, rank);

    private static Sprite Symbol(string key)
    {
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
        return Cache[key] = Resources.Load<Sprite>("PlayerArt/" + key);
    }
}
