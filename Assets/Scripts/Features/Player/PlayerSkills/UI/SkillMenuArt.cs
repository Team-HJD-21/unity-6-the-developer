using TMPro;
using UnityEngine;

public sealed class SkillMenuArt : ScriptableObject
{
    public TMP_FontAsset gravity, mulmaru;
    public Font hangul;
    public Sprite rifle, cryo, sniper, bomb, dual, turret, barrier, beacon, portal, groundIce, projection;

    public Sprite Icon(string id) => id switch
    {
        nameof(PlayerPassiveSkill.DefaultGunTrait) => rifle,
        nameof(PlayerPassiveSkill.CryoTrait) => cryo,
        nameof(PlayerPassiveSkill.SniperTrait) => sniper,
        nameof(PlayerSkillId.Bomb) => bomb,
        nameof(PlayerSkillId.DualWield) => dual,
        nameof(PlayerSkillId.PlayerTurret) => turret,
        nameof(PlayerSkillId.EnergyBarrier) => barrier,
        nameof(PlayerSkillId.LureBeacon) => beacon,
        nameof(PlayerSkillId.Portal) => portal,
        nameof(PlayerSkillId.AttackDrone) => Resources.Load<Sprite>("PlayerAttackDrone"),
        nameof(PlayerSkillId.Hologram) => projection,
        nameof(PlayerSkillId.OrbitalStrike) => PlayerSupportArt.Icon(PlayerSkillId.OrbitalStrike),
        nameof(PlayerSkillId.FocusedBarrage) => PlayerFocusedBarrageSkill.Icon,
        nameof(PlayerSkillId.CryoBurst) => groundIce,
        nameof(PlayerSkillId.PrecisionShot) => sniper,
        _ => Resources.Load<Sprite>("ResearchGlyphs/" + id)
    };
}
