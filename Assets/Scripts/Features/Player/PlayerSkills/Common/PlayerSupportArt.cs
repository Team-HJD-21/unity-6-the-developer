using UnityEngine;

/// <summary>스킬 트리와 전투 HUD에서 같은 픽셀 실루엣을 사용합니다.</summary>
internal static class PlayerSupportArt
{
    private static Sprite _echo, _drone, _satellite, _pixel;
    internal static Sprite Pixel => _pixel != null ? _pixel : _pixel = Resources.Load<Sprite>("PlayerArt/Light");
    internal static Sprite Icon(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.Hologram => _echo != null ? _echo : _echo = Resources.Load<Sprite>("PlayerArt/Hologram"),
        PlayerSkillId.AttackDrone => _drone != null ? _drone : _drone = Resources.Load<Sprite>("PlayerArt/AttackDrone"),
        PlayerSkillId.OrbitalStrike => _satellite != null ? _satellite : _satellite = Resources.Load<Sprite>("PlayerArt/OrbitalStrike"),
        _ => null
    };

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
