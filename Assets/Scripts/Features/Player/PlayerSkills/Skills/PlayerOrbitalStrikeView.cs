using UnityEngine;

/// <summary>조준선, 낙하 섬광, 폭발 구름과 충격파가 하나의 필드 시계를 공유합니다.</summary>
internal sealed class PlayerOrbitalStrikeView
{
    private readonly Transform _root;
    private readonly float _radius;
    private readonly float[] _arrival;
    private readonly SpriteRenderer _reticle;
    private readonly Salvo[] _salvos;
    private static Sprite _ring;
    private static readonly Color Gold = new(1, .66f, .15f);
    private static readonly Color Cyan = new(.32f, .92f, 1);

    internal PlayerOrbitalStrikeView(Transform root, float radius, float[] arrival)
    {
        _root = root;
        _radius = radius;
        _arrival = arrival;
        if (_ring == null) _ring = MakeRing();
        _reticle = PlayerSupportArt.Part(root, "Orbital lock", _ring, 2);
        _reticle.transform.localScale = Vector3.one * (radius * 2);
        _salvos = new Salvo[arrival.Length];
        for (int i = 0; i < arrival.Length; i++)
            _salvos[i] = new Salvo(root, Position(i), Radius(i), i == arrival.Length - 1);
    }

    internal Vector3 Position(int i)
    {
        if (i == _arrival.Length - 1) return _root.position;
        float angle = (.25f + i * .5f) * Mathf.PI;
        return _root.position + new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0) * (_radius * .47f);
    }

    internal float Radius(int i) => _radius * (i == _arrival.Length - 1 ? 1 : .53f);
    internal void Show(float elapsed)
    {
        _reticle.enabled = elapsed < _arrival[^1];
        _reticle.color = Color.Lerp(Cyan, Gold, elapsed / _arrival[^1]);
        _reticle.transform.localRotation = Quaternion.Euler(0, 0, elapsed * 52);
        for (int i = 0; i < _arrival.Length; i++) _salvos[i].Show(elapsed - _arrival[i]);
    }

    private sealed class Salvo
    {
        private readonly Vector3 _center;
        private readonly float _radius;
        private readonly bool _final;
        private readonly SpriteRenderer _guide, _shell, _core, _fire, _wave;
        private readonly SpriteRenderer[] _sparks;
        public Salvo(Transform root, Vector3 center, float radius, bool final)
        {
            _center = center; _radius = radius; _final = final;
            _guide = PlayerSupportArt.Part(root, "Target", _ring, 3);
            _shell = PlayerSupportArt.Part(root, "Ion sheath", PlayerSupportArt.Pixel, 9);
            _core = PlayerSupportArt.Part(root, "Main lance", PlayerSupportArt.Pixel, 10);
            _fire = PlayerSupportArt.Part(root, "Plume", Fire(0), 11);
            _wave = PlayerSupportArt.Part(root, "Blast front", _ring, 12);
            _fire.transform.position = _guide.transform.position = _wave.transform.position = center;
            _sparks = new SpriteRenderer[final ? 22 : 7];
            for (int i = 0; i < _sparks.Length; i++)
                _sparks[i] = PlayerSupportArt.Part(root, "Ember", PlayerSupportArt.Pixel, 13);
        }

        public void Show(float time)
        {
            float lead = _final ? .64f : .36f;
            float life = _final ? 1.1f : .74f;
            _guide.enabled = time >= -lead && time < 0;
            if (_guide.enabled)
            {
                _guide.transform.localScale = Vector3.one * (_radius * Mathf.Lerp(.16f, 2, -time / lead));
                _guide.color = _final ? Color.white : Gold;
            }
            _shell.enabled = _core.enabled = time >= -lead && time < .27f;
            if (_core.enabled)
            {
                Vector3 top = _center + new Vector3(_final ? 0 : -5, 36, 0);
                float power = Mathf.SmoothStep(0, 1, (time + .16f) / .16f) * Mathf.Clamp01(1 - time / .27f);
                float width = .05f + power * (_final ? 3.4f : .74f);
                PlayerSupportArt.Beam(_shell, top, _center, width * 1.8f, _final ? Cyan : Gold);
                PlayerSupportArt.Beam(_core, top, _center, width, Color.white);
            }
            float t = Mathf.Clamp01(time / life);
            _fire.enabled = _wave.enabled = time >= 0 && t < 1;
            if (_fire.enabled)
            {
                _fire.sprite = Fire(Mathf.Min(11, (int)(t * 12)));
                _fire.transform.localScale = Vector3.one * (_radius * 2.25f * Mathf.Lerp(.45f, 1, Mathf.Sqrt(t * 3)));
                _fire.color = new Color(1, 1, 1, Mathf.Clamp01((1 - t) * 2));
                _wave.transform.localScale = Vector3.one * (2 * _radius * Mathf.Clamp01(Mathf.Sqrt(t * 2)));
                _wave.color = new Color(1, .85f, .42f, Mathf.Clamp01(1 - t * 2));
            }
            for (int i = 0; i < _sparks.Length; i++)
            {
                var spark = _sparks[i];
                spark.enabled = _fire.enabled && t < .76f;
                if (!spark.enabled) continue;
                float angle = i * 2.4f;
                var ray = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                var head = _center + ray * (_radius * (.4f + Mathf.Sqrt(t) * (.7f + i % 4 * .1f)));
                PlayerSupportArt.Beam(spark, head - ray * (_radius * .27f * (1 - t)), head,
                    .13f * (1 - t), i % 3 == 0 ? Color.white : Gold);
            }
        }
    }

    private static readonly Sprite[] Frames = new Sprite[12];
    // 사용한 프레임만 만들고 여러 폭격에서 재사용합니다. 전투 난수는 소비하지 않습니다.
    private static Sprite Fire(int index)
    {
        if (Frames[index] != null) return Frames[index];
        var texture = Texture(80);
        float t = index / 12f;
        for (int y = 0; y < 80; y++)
        for (int x = 0; x < 80; x++)
        {
            float dx = (x - 39.5f) / 40, dy = (y - 39.5f) / 40;
            float cloud = Mathf.PerlinNoise(6 + dx * 4, 8 + dy * 4 - t * 2);
            float flame = 1 - Mathf.Sqrt(dx * dx + dy * dy) + (cloud - .7f) * .68f;
            if (flame <= .05f + t * .13f) continue;
            float heat = flame + .5f - t * 1.03f + .26f * Mathf.PerlinNoise(x * .3f, y * .3f - t);
            texture.SetPixel(x, y, heat switch
            {
                > 1.05f => new Color32(255, 255, 231, 255), > .84f => new Color32(255, 222, 98, 255),
                > .61f => new Color32(255, 132, 35, 255), > .42f => new Color32(199, 67, 21, 252),
                > .22f => new Color32(94, 54, 55, 218), _ => new Color32(50, 47, 61, 166)
            });
        }
        return Frames[index] = Finish(texture);
    }

    private static Sprite MakeRing()
    {
        var texture = Texture(192);
        for (int y = 0; y < 192; y++)
        for (int x = 0; x < 192; x++)
        {
            float dx = Mathf.Abs(x - 95.5f), dy = Mathf.Abs(y - 95.5f);
            float r = Mathf.Sqrt(dx * dx + dy * dy);
            if (r is > 93 and < 95 || r is > 82 and < 96 && Mathf.Min(dx, dy) < 1.6f)
                texture.SetPixel(x, y, Color.white);
        }
        return Finish(texture);
    }

    private static Texture2D Texture(int size)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(new Color32[size * size]);
        return texture;
    }

    private static Sprite Finish(Texture2D texture)
    {
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), Vector2.one * .5f,
            texture.width, 0, SpriteMeshType.FullRect);
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
