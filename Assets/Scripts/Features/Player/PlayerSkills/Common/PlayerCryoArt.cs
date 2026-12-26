using System;
using UnityEngine;

/// <summary>냉기 폭발과 냉각총이 같은 지면 결빙과 얼음 결정 연출을 사용합니다.</summary>
internal static class PlayerCryoArt
{
    // 192픽셀 프레임에서 얼음이 가장 멀리 뻗는 지점은 중심에서 88픽셀입니다.
    private const float GroundRadiusRatio = 88f / 96f;
    private static Sprite[] _groundFrames;

    internal static Sprite[] ReadFrames(string path)
    {
        var frames = Resources.LoadAll<Sprite>(path);
        Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
        return frames;
    }

    internal static SpriteRenderer CreateGround(GameObject ground, ref Material material)
    {
        var ice = ground.AddComponent<SpriteRenderer>();
        ice.sortingLayerName = "Territory";
        ice.sortingOrder = 20;
        // 지면 조명과 관계없이 얼음색을 유지하고, 같은 소유자의 지대끼리 머티리얼을 공유합니다.
        if (material == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (shader != null) material = new Material(shader);
        }
        if (material != null) ice.sharedMaterial = material;
        return ice;
    }

    internal static void DrawGround(SpriteRenderer ice, float radius, float maxRadius, float opacity)
    {
        var frames = _groundFrames ??= ReadFrames("CryoGroundSpread");
        if (frames.Length < 2) return;
        // 최대 반경에 맞춘 판을 고정하고, 안쪽에서 바깥으로 얼음이 갈라져 나가는 프레임을 선택합니다.
        int index = Mathf.Clamp(Mathf.CeilToInt(radius / maxRadius * (frames.Length - 1)), 1, frames.Length - 1);
        ice.sprite = frames[index];
        float diameter = 2f * maxRadius / GroundRadiusRatio;
        Vector3 size = ice.sprite.bounds.size;
        ice.transform.localScale = new Vector3(diameter / size.x, diameter / size.y, 1f);
        ice.color = new Color(1f, 1f, 1f, opacity);
        ice.enabled = opacity > .01f;
    }

    internal static float BurstOpacity(float t) => 1f - Mathf.SmoothStep(0f, 1f, (t - .32f) / .68f);

    // 반경에 대한 발밑 좌표와 높이 비율입니다. 시전마다 같은 지점에서 안쪽부터 솟습니다.
    private static readonly Vector3[] Spires =
    {
        new(0, .16f, 1.12f), new(-.29f, .28f, .78f), new(.32f, .23f, .88f),
        new(-.32f, -.24f, .66f), new(.36f, -.32f, .75f), new(.02f, -.48f, .53f),
        new(-.12f, .57f, .75f), new(.52f, .52f, .6f), new(-.59f, .46f, .61f),
        new(-.64f, .12f, .82f), new(.62f, .07f, .92f), new(-.59f, -.39f, .64f),
        new(.56f, -.43f, .68f), new(-.24f, -.67f, .54f), new(.24f, -.69f, .48f),
        new(.19f, .70f, .5f), new(-.41f, .63f, .48f), new(-.78f, -.13f, .52f),
        new(.77f, -.14f, .46f)
    };
    private static Sprite _spire;

    // 작은 지대가 여럿 터질 때는 중앙과 양쪽, 앞쪽의 결정만 남겨 적의 윤곽을 가리지 않습니다.
    private static readonly int[] FieldSpires = { 0, 9, 10, 13, 14 };

    internal sealed class SpireCluster
    {
        private readonly string _prefix;
        private readonly SpriteRenderer[] _crystals;
        private readonly bool _field;

        internal SpireCluster(string prefix, bool field = false)
        {
            _prefix = prefix;
            _field = field;
            _crystals = new SpriteRenderer[field ? FieldSpires.Length : Spires.Length];
        }

        internal void Raise(Transform parent, ref Material material, Vector3 center, float radius, float t)
        {
            if (_spire == null) _spire = Resources.Load<Sprite>("CryoSpire");
            if (_spire == null) return;
            if (material == null && Resources.Load<Shader>("CryoSpirePalette") is Shader palette && palette.isSupported)
                material = new Material(palette);
            float height = radius * (_field ? .82f : .57f);
            for (int i = 0; i < _crystals.Length; i++)
            {
                Vector3 item = Spires[_field ? FieldSpires[i] : i];
                Vector2 offset = item;
                float age = i == 0 ? t : t - offset.magnitude * .26f;
                if (age < 0) continue;
                var crystal = _crystals[i];
                if (crystal == null)
                {
                    var part = new GameObject(i == 0 ? $"{_prefix} Burst Shards" : $"{_prefix} Ice Crystal {i}");
                    part.transform.SetParent(parent, false);
                    crystal = _crystals[i] = part.AddComponent<SpriteRenderer>();
                    crystal.sortingLayerName = "Entities";
                    crystal.sortingOrder = item.y > 0 ? -1 : 7;
                    if (material != null) crystal.sharedMaterial = material;
                    crystal.sprite = _spire;
                    crystal.flipX = item.x < 0;
                }
                // 밑동은 고정하고 높이만 빠르게 뻗었다가 살짝 가라앉습니다.
                float rise = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / .17f), 3f);
                float settle = Mathf.SmoothStep(0f, .09f, (age - .17f) / .15f);
                float fade = 1f - Mathf.SmoothStep(0f, 1f, (age - .42f) / .34f);
                float size = height * item.z / _spire.bounds.size.y;
                crystal.transform.position = center + (Vector3)offset * radius;
                crystal.transform.localScale = new Vector3(size * (.72f + .28f * rise),
                    size * Mathf.Max(.01f, rise - settle) * (.78f + .22f * fade), 1);
                crystal.color = new Color(1, 1, 1, fade);
                crystal.enabled = fade > .01f;
            }
        }

        internal void Hide()
        {
            foreach (var crystal in _crystals)
                if (crystal != null) crystal.enabled = false;
        }
    }
}
