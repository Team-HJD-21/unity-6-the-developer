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
    internal static Sprite WeaponTrait(PlayerPassiveSkill id, int rank)
    {
        if (id == PlayerPassiveSkill.DefaultGunTrait) return DefaultGunTrait(rank);
        string key = $"{id}-{rank}";
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
        return Cache[key] = (id, rank) switch
        {
            (PlayerPassiveSkill.CryoTrait, 1) => PlayerSupportArt.Draw(key,
                ".........",".....c...","......c..","xx.....#.","##ccccc##","xx.....#.","......c..",".....c...","........."),
            (PlayerPassiveSkill.CryoTrait, 2) => PlayerSupportArt.Draw(key,
                ".......c.",".....c...","...c....#","xx....c..","##x.ccc##","xx....c..","...c....#",".....c...",".......c."),
            (PlayerPassiveSkill.CryoTrait, 3) => PlayerSupportArt.Draw(key,
                "....#....",".c..c..c.","..cc#cc..","....c....","..xc#cx..",".xccxccx.","c##ccc##c",".xxcccxx.","...xxx..."),
            (PlayerPassiveSkill.CryoTrait, 4) => PlayerSupportArt.Draw(key,
                "....#....",".c..#..c.",".cc.#.cc.","...c#c...","##cc#cc##","...c#c...",".cc.#.cc.",".c..#..c.","....#...."),
            (PlayerPassiveSkill.CryoTrait, 5) => PlayerSupportArt.Draw(key,
                "....#....","..c.#c.g.","g.#c#c.#.","..#c#cc#c","c.#c##c#c","cc##g##c.","..c###ccg",".g.c#c...","....c...."),
            (_, 1) => PlayerSupportArt.Draw(key,
                ".......g.","....#..g.","...x##...",".#######g","x#xx#...g","x..x...g.",".......g.","..c...c..","..ccccc.."),
            (_, 2) => PlayerSupportArt.Draw(key,
                "......g..","..####gg.",".......g.","....c....","..####cc.",".........","....c....",".####cc..","........."),
            (_, 3) => PlayerSupportArt.Draw(key,
                "...###...","..#.c.#..",".#..c..#.","#.......#","#cc.g.cc#","#.......#",".#..c..#.","..#.c.#..","...###..."),
            (_, 4) => PlayerSupportArt.Draw(key,
                "....gg...",".....g...","...#####.","..#..c..#","cc...cg.#",".cc..g..#","cc#.....#","...#####.","........."),
            _ => PlayerSupportArt.Draw(key,
                "......g..","..ccc.#g.",".c.....#g",".c..g..#g","cc.g#g.#g",".c..g..#g",".c.....#g","..ccc.#g.","......g..")
        };
    }

    internal static Sprite DefaultGunTrait(int rank)
    {
        string key = $"DefaultGunTrait-{rank}";
        if (Cache.TryGetValue(key, out var cached) && cached != null) return cached;
        return Cache[key] = rank switch
        {
            1 => PlayerSupportArt.Draw(key,
                "...ggggg...", "..#######..", "..#xxxxx#..", "..#xcccx#..",
                "..#xxxxx#..", "..#xcccx#..", "..#xxxxx#..", "..#xcccx#..",
                "..#xxxxx#..", ".#########.", ".xxxxxxxxx."),
            2 => PlayerSupportArt.Draw(key,
                "......g....", "....g.g.g..", ".....ggg...", ".xxx..g....",
                ".g######x..", ".g#cccc###.", ".gxxxxxxx..", "...........",
                "...ccccc...", "....ccc....", ".....c....."),
            3 => PlayerSupportArt.Draw(key,
                "...........", ".cx..#x....", "..cc..##...", "...cc..##..",
                "....cc..##.", ".....cg..#g", "....cc..##.", "...cc..##..",
                "..cc..##...", ".cx..#x....", "..........."),
            4 => PlayerSupportArt.Draw(key,
                ".....g.....", "..g..#..g..", "...g.#.g...", ".g..###..g.",
                "..g#####g..", "g###gcg###g", "..g#####g..", ".g..###..g.",
                "...g.#.g...", "..g..#..g..", ".....g....."),
            5 => PlayerSupportArt.Draw(key,
                "...ccccc...", "..cc...cc..", ".cc...g..c.", "cc...gg...c",
                "c...gg...gg", "c..ggggg..g", "c....gg...g", ".c..gg...g.",
                "..c.g...g..", "...c...g...", "....###...."),
            _ => Passive(PlayerPassiveSkill.DefaultGunTrait)
        };
    }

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
