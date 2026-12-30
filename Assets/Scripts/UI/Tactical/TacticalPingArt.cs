using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEngine;
using UnityEngine.UI;

/// <summary>필드·두 지도·선택 휠이 함께 그리는 17칸 픽셀 심볼. # 흑연, + 의도색, @ 미색.</summary>
internal static class TacticalPingArt
{
    private static readonly string[] Location =
    {
        ".......###.......",
        "......##+##......",
        ".....##+++##.....",
        "....##++#++##....",
        "...##++###++##...",
        "..##++#####++##..",
        ".##++###@###++##.",
        "##++###@@@###++##",
        "#++###@@@@@###++#",
        "##++###@@@###++##",
        ".##++###@###++##.",
        "..##++#####++##..",
        "...##++###++##...",
        "....##++#++##....",
        ".....##+++##.....",
        "......##+##......",
        ".......###......."
    };

    private static readonly string[] Attack =
    {
        "......#####......",
        "..#####+++#####..",
        ".##+++++++++++##.",
        ".#+++##+++##+++#.",
        ".#++#########++#.",
        ".#+#####@#####+#.",
        "#######@@@#######",
        "#+++##@@@@@##+++#",
        "#+++#@@@@@@@#+++#",
        "#+++##@@@@@##+++#",
        "#######@@@#######",
        ".#+#####@#####+#.",
        ".#++#########++#.",
        ".#+++##+++##+++#.",
        ".##+++++++++++##.",
        "..#####+++#####..",
        "......#####......"
    };

    private static readonly string[] Defend =
    {
        "......#####......",
        "...####+++####...",
        ".###+++++++++###.",
        ".#+++++@@@+++++#.",
        ".#++###@@@###++#.",
        ".#++###@@@###++#.",
        ".#++###@@@###++#.",
        ".#++###@@@###++#.",
        ".#++###@@@###++#.",
        ".##++##@@@##++##.",
        "..#+++##@##+++#..",
        "..##+++###+++##..",
        "...##+++@+++##...",
        "....##+++++##....",
        ".....##+++##.....",
        "......##+##......",
        ".......###......."
    };

    private static readonly string[] Retreat =
    {
        ".................",
        ".......########..",
        "......##@@#+++#..",
        ".....##@@@#+++#..",
        "....##@@@##++##..",
        "...##@@@##++##...",
        "..##@@@##++##....",
        ".##@@@##++##.....",
        ".#@@@##+++#......",
        ".##@@@##++##.....",
        "..##@@@##++##....",
        "...##@@@##++##...",
        "....##@@@##++##..",
        ".....##@@@#+++#..",
        "......##@@#+++#..",
        ".......########..",
        "................."
    };

    public static Color Tone(TeamPingKind kind) => kind switch
    {
        TeamPingKind.Attack => new Color32(255, 110, 82, 255),
        TeamPingKind.Defend => new Color32(141, 224, 131, 255),
        TeamPingKind.Retreat => new Color32(255, 197, 88, 255),
        _ => TacticalCommandController.TeamPingColor
    };

    public static void Draw(VertexHelper mesh, TeamPingKind kind, Vector2 center, float size, float opacity)
    {
        var pixels = kind switch
        {
            TeamPingKind.Attack => Attack,
            TeamPingKind.Defend => Defend,
            TeamPingKind.Retreat => Retreat,
            _ => Location
        };
        Color ink = new Color32(12, 22, 23, 255);
        Color light = new Color32(238, 234, 219, 255);
        Color accent = Tone(kind);
        float unit = size / pixels.Length;
        Vector2 origin = center - Vector2.one * (size * .5f);
        // 인접한 같은 색은 사각형 하나로 묶어 작은 지도에서도 틈이 보이지 않게 합니다.
        for (int row = 0; row < pixels.Length; row++)
        {
            string line = pixels[row];
            for (int x = 0; x < line.Length;)
            {
                int start = x;
                char pixel = line[x++];
                while (x < line.Length && line[x] == pixel) x++;
                if (pixel == '.') continue;
                Color color = pixel == '#' ? ink : pixel == '@' ? light : accent;
                color.a = opacity;
                var a = origin + new Vector2(start, pixels.Length - row - 1) * unit;
                var b = origin + new Vector2(x, pixels.Length - row) * unit;
                Quad(mesh, a, new Vector2(a.x, b.y), b, new Vector2(b.x, a.y), color);
            }
        }
    }

    internal static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
    {
        int first = mesh.currentVertCount;
        mesh.AddVert(a, color, Vector2.zero);
        mesh.AddVert(b, color, Vector2.zero);
        mesh.AddVert(c, color, Vector2.zero);
        mesh.AddVert(d, color, Vector2.zero);
        mesh.AddTriangle(first, first + 1, first + 2);
        mesh.AddTriangle(first, first + 2, first + 3);
    }
}
