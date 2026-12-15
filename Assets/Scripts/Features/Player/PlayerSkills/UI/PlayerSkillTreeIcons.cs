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

    private static Sprite Symbol(string key)
    {
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
        return Cache[key] = key switch
        {
            nameof(PlayerSkillId.Bomb) => PlayerSupportArt.Draw(key,
                "......gg....c", ".....g..g..gc", ".....g...gg.g", "....xxx.....c",
                "...x###x.....", "..xxxxxxx....", ".x###ccxxx...", "x##xxxxxxgx..",
                "x#xxgggxxgx..", "xcxxgxgxxxg..", "xcxxgggxxxg..", ".xcxxxxxxg...",
                "..xx###xx....", "....xxx......"),
            nameof(PlayerSkillId.DualWield) => PlayerSupportArt.Draw(key,
                ".....xxxxxxxxxx.", "....x##########x", "...x#ccccccxxggx", "...x#xxxxxxx....",
                "..x#xx.x........", "..xgx..x........", ".xxx...xxxxxxxx.", "......x########x",
                ".....x#ccccxxggx", ".....x#xxxxxx...", "....x#xx.x......", "....xgx..x......",
                "...xxx.........."),
            nameof(PlayerSkillId.PlayerTurret) => PlayerSupportArt.Draw(key,
                ".....xxxxx.....", "....x#####x....", "...x#ccxxxgxxx.", ".xxx#ccx######x",
                ".xgx##xxxxgxxx.", ".xgx###xxx.....", "..xxxggxx......", ".....xxx.......",
                "...xxcccxx.....", "..x#######x....", ".x#xggxxxg#x...", ".xcxxxxxxxcx...",
                "xxx.......xxx.."),
            nameof(PlayerSkillId.EnergyBarrier) => PlayerSupportArt.Draw(key,
                ".....cccc.....", "...cc####cc...", "..c##xxxx##c..", "cc#xxxxxxxx#cc",
                "c#xxxxccxxxx#c", "c#xxxxccxxxx#c", "cxxccccccccxxc", "cxxccccccccxxc",
                ".cxxxxccxxxxc.", ".c#xxxccxxx#c.", "..c#xxxxxx#c..", "...cgxxxxgc...",
                "....cgxxgc....", "......cc......"),
            nameof(PlayerSkillId.LureBeacon) => PlayerSupportArt.Draw(key,
                "...c......c...", "..c..c..c..c..", ".c..c....c..c.", ".c.c..gg..c.c.",
                ".c.c.g##g.c.c.", ".c..c.gg.c..c.", "..c...xx...c..", "...c.x##x.c...",
                ".....xccx.....", "....xxccxx....", "...x######x...", "..x#ggxxgg#x..",
                "..xxxxxxxxxx.."),
            nameof(PlayerSkillId.Portal) => PlayerSupportArt.Draw(key,
                "....ccccc....", "...c#####c...", "..c#xxxxx#c..", ".c#xx...xx#c.",
                ".c#x...c.xxg.", "c#xx..c..xx#g", "c#x..ccc..x#g", "c#x...c...x#g",
                "c#xx.....xx#g", ".c#x.....x#g.", ".c#xx...xx#g.", "..c##xxx##g..",
                "...xxcccxx...", "..x#######x..", ".xxxxxxxxxxx."),
            nameof(PlayerSkillId.FocusedBarrage) => PlayerSupportArt.Draw(key,
                ".........gg.....", ".....x....gg..g.", ".xxxx#xxxx.ggg..", "x#########g###gg",
                "xcccxxxxxg.ggg..", ".xxxxx....gg..g.", ".........gg.....", "..cccc..x.......",
                ".......x#xxxx.x.", ".cccc.x######xgg", "..xxxx#ccxxx..g.", "...xxxxx........"),
            nameof(PlayerSkillId.PrecisionShot) => PlayerSupportArt.Draw(key,
                "......cc......", "....cc##cc....", "...c..##..c...", "..c...cc...c..",
                ".c..........c.", ".c....gg....c.", "##cc.g##g.cc##", "##cc.g##g.cc##",
                ".c....gg....c.", ".c..........c.", "..c...cc...c..", "...c..##..c...",
                "....cc##cc....", "......cc......"),
            nameof(PlayerSkillId.CryoBurst) => PlayerSupportArt.Draw(key,
                ".......#.......", "......c#.......", "..c...c#c....c.", ".c#..cx#c...#c.",
                ".c#c.cx#c..c#..", "..c#ccx#ccx#c..", "c.c##cx#cx#c..c", "#c.cx##cc#c.c#c",
                "c#c.cx##cc.c#c.", ".c#ccx##cc##c..", "..cc#######ccc.", ".c##cccccc###c.",
                "....xxxxxxx...."),
            nameof(PlayerPassiveSkill.Attack) => PlayerSupportArt.Draw(key,
                "......gg......", ".....g##g.....", "....g####g....", "...g##gg##g...",
                "..g##g..g##g..", ".gggg....gggg.", "......cc......", ".....c##c.....",
                "....c####c....", "...c##cc##c...", "..c##c..c##c..", ".cccc....cccc."),
            nameof(PlayerPassiveSkill.Movement) => PlayerSupportArt.Draw(key,
                ".......cc....", "......c##c...", "..cc..c##c...", "....ccxxxcc..",
                ".cc..x###xxc.", "....c#xgxxxc.", "cc.c#xggx....", "..ccxx###x...",
                "...xcx..c#x..", ".xx#x...c#x..", "c##x...x#x...", "cc.....ccc..."),
            nameof(PlayerPassiveSkill.CriticalChance) => PlayerSupportArt.Draw(key,
                ".....g......c", ".....gg...cc.", "..c..g#g.cc..", "...ccg##gc...",
                "....c####gg..", "gggg##cc###gg", ".gg##cccggg..", "..g#ccc#g....",
                "..gcc.g#g.c..", ".cc...gg..cc.", "cc....g.....c"),
            nameof(PlayerPassiveSkill.SpannerRepair) => PlayerSupportArt.Draw(key,
                "..........ccc.", ".........c##c.", "........c##c..", ".......c##c..c",
                ".......c##ccc#", ".......cx####c", "......x##cccc.", ".....x##x.....",
                "....x##x......", "...x##x.......", "..xggx........", ".xggx.........",
                "xggx..........", ".xx..........."),
            nameof(PlayerPassiveSkill.ChainDetonation) => PlayerSupportArt.Draw(key,
                ".....gg......", "..g..g#...g..", "..gg.g#g.gg..", "...gg###gg...",
                "...g##c##g...", "ggg##ccc##ggg", ".gg#cc#cc#gg.", "...g##c##g...",
                "..ggg###ggg..", ".gg..g#g..gg.", ".....gg......", ".....g......."),
            nameof(PlayerPassiveSkill.CryoShatter) => PlayerSupportArt.Draw(key,
                "...c..##..c...", ".c.cc.##.cc.c.", ".cc.cc##cc.cc.", "..cc..##..cc..",
                "...cc.##.cc...", "c...cc##cc...c", "##########.###", "######..######",
                "c...cc..cc...c", "...cc.g..cc...", "..cc.ggg..cc..", ".cc...g....cc.",
                ".c...g......c."),
            nameof(PlayerPassiveSkill.EmergencyRepair) => PlayerSupportArt.Draw(key,
                ".....xxxx.....", "..xxx####xxx..", ".x##xxxxxx##x.", ".x#xxxccxxx#x.",
                ".x#xxxccxxx#x.", ".xxxccccccxxx.", ".xxxccccccxxx.", "..xxxxccxxxx..",
                "..x#xxccxx#x..", "...x#xxxx#x...", "....x#gg#x....", ".....xxxx....."),
            nameof(PlayerPassiveSkill.DefaultGunTrait) => PlayerSupportArt.Draw(key,
                ".....xxxxxxx.....", "....xcccccccx....", "....xxxxxxxxxxxx.", ".xxxx###########x",
                "x##xxxccccccxxggx", "x#x#########xxxxx", "xx.xxxxxxxxx.....", "...x#x.xggx......",
                "..x#x...xggx.....", "..xx.....xxx....."),
            nameof(PlayerPassiveSkill.SniperTrait) => PlayerSupportArt.Draw(key,
                "......xxxx.......", ".....x#cc#x......", "......xxxx.......", "....xxxxxx.....xx",
                "..xx#######xxxx##", "xx###cccccc######", "x#xxxxx#xxxxxxxxx", "xx..xgxx..x......",
                "....xx.....x.....", "............x...."),
            nameof(PlayerPassiveSkill.CryoTrait) => PlayerSupportArt.Draw(key,
                "...xxxxxxx.......", "..x#######x......", "..x#ccccc#x...c..", ".xxxxxxxxxxx.c.c.",
                "x####xxxx##xx.c..", "x#ccx####x###x.cc", "x#ccxxxxxx##xx.c.", "xxxx#cccc#xx..c.c",
                "..x#xxxxx.....c..", "..xxx............"),
            _ => null
        };
    }
}
