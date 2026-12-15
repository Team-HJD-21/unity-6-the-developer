using UnityEngine;

/// <summary>스킬 트리와 전투 HUD에서 같은 픽셀 실루엣을 사용합니다.</summary>
internal static class PlayerSupportArt
{
    private static Sprite _echo, _drone, _satellite, _pixel;
    internal static Sprite Pixel => _pixel != null ? _pixel : _pixel = Draw("Light", "#");
    internal static Sprite Icon(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.Hologram => _echo != null ? _echo : _echo = Draw("Hologram",
            "....cccc....","...c####c...","..c#xxxx#c..","..cxxccxxc..","..cxxxxx#c..","...cccccc...",
            "..c##cc##c..",".ccxc##cxcc.",".c.cxxxxc.c.","...cccccc...","............","..c......c..",".x##cccc##x.","..xxxxxxxx.."),
        PlayerSkillId.AttackDrone => _drone != null ? _drone : _drone = Draw("AttackDrone",
            "..g........g..",".x#x......x#x.","x##x.xxxx.x##x","x#xx######xx#x","x#x##xxxx##x#x",
            "xgx#xxccxx#xgx","xxxgx####xgxxx",".c.xgxxxxgx.c.","....xxggxx....",".....x##x.....","......cc......"),
        PlayerSkillId.OrbitalStrike => _satellite != null ? _satellite : _satellite = Draw("OrbitalStrike",
            "..........gxx.",".........g#ccx","....x...g#ccx.","...x##xx#ccx..","....x#ggxxx...",".....g##ggx...",
            "....xg##x#x...","...xxggxxx#g..","..xcc#x.g..g..",".xcc#x..g..g..","xcc#x..g..g...","xxgx..g..g..g.",
            ".....g..g..g..",".......g..g..."),
        _ => null
    };

    internal static Sprite Draw(string name, params string[] rows)
    {
        int w = rows[0].Length, h = rows.Length;
        var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
            { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < h; y++)
        for (int x = 0; x < w; x++)
            texture.SetPixel(x, h - 1 - y, rows[y][x] switch
            {
                '#' => Color.white, 'x' => new Color32(55, 78, 99, 255),
                'g' => new Color32(255, 187, 74, 255), 'c' => new Color32(72, 236, 255, 255), _ => Color.clear
            });
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, w, h), Vector2.one * .5f, w, 0, SpriteMeshType.FullRect);
        sprite.name = name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }

    internal static SpriteRenderer Part(Transform parent, string name, Sprite sprite, int order)
    {
        var child = new GameObject(name);
        child.transform.SetParent(parent, false);
        var renderer = child.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingLayerName = "Entities";
        renderer.sortingOrder = order;
        return renderer;
    }

    internal static void Beam(SpriteRenderer sprite, Vector3 from, Vector3 to, float width, Color tint)
    {
        Vector3 delta = to - from;
        sprite.transform.position = (from + to) * .5f;
        sprite.transform.rotation = Quaternion.Euler(0, 0, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        sprite.transform.localScale = new Vector3(delta.magnitude, width, 1);
        sprite.color = tint;
    }
}
