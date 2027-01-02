using UnityEngine;
using UnityEngine.Tilemaps;
using TeamHJD.Game.Contracts;

internal sealed class StageOneWaterReflections
{
    private static readonly int SkyId = Shader.PropertyToID("_FieldSky");
    private readonly Map.WeatherManager weather;
    private IMatchDayNightCycle clock;
    private readonly Color initialTreeColor;
    private Vector4 lastSky = -Vector4.one;

    public Tilemap Trees { get; }
    public RenderTexture Canopy { get; }

    public StageOneWaterReflections(Material waves, Tilemap water, BoundsInt bounds, Color32[] field)
    {
        foreach (var root in water.gameObject.scene.GetRootGameObjects())
        {
            weather = root.GetComponentInChildren<Map.WeatherManager>();
            if (weather) break;
        }
        if (water.layoutGrid)
            foreach (var map in water.layoutGrid.GetComponentsInChildren<Tilemap>())
                if (map.name == "Environment_Obj") Trees = map;

        waves.EnableKeyword("_STAGE_ONE_REFLECTIONS");
        if (Trees)
        {
            initialTreeColor = Trees.color;
            Canopy = ProjectTrees(bounds, field); // 물 표면을 다시 만들 때만 수관을 그린다.
        }
        waves.SetTexture("_Canopy", Canopy ? (Texture)Canopy : Texture2D.blackTexture);
    }

    public void UpdateLighting(Material waves)
    {
        if (!weather) return;
        clock ??= weather.GetComponent<IMatchDayNightCycle>();
        if (clock == null || clock.TimeOfDayId.IsEmpty) return;
        var sky = Map.StageOneLighting.Sky(clock, weather);
        if (sky == lastSky) return;
        lastSky = sky;
        waves.SetVector(SkyId, sky);
        if (!Trees) return;
        float warmth = (sky.x * .38f + sky.y) * (1f - sky.w);
        var tint = new Color(1 - .17f * sky.z, 1 - .18f * warmth - .06f * sky.z, 1 - .31f * warmth);
        Color color = initialTreeColor * tint; // 개별 나무의 가림 투명도는 유지한다.
        float delta = ((Vector4)(Trees.color - color)).sqrMagnitude;
        if (delta > .00024f || (tint == Color.white && delta > 0f)) Trees.color = color;
    }

    public void RestoreTrees()
    {
        if (Trees) Trees.color = initialTreeColor;
    }

    private RenderTexture ProjectTrees(BoundsInt bounds, Color32[] field)
    {
        const int resolution = 4;
        int width = bounds.size.x, height = bounds.size.y;
        if (Mathf.Max(width, height) * resolution > SystemInfo.maxTextureSize || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            return null;

        var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8) ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
        var target = new RenderTexture(width * resolution, height * resolution, 0, format)
        {
            name = "Stage 1 shore reflections", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp
        };
        if (!target.Create())
        {
            Object.Destroy(target);
            return null;
        }
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        GL.PushMatrix();
        try
        {
            GL.LoadPixelMatrix(0, width, 0, height);
            GL.Clear(false, true, Color.clear);
            var area = Trees.cellBounds;
            var tiles = Trees.GetTilesBlock(area);
            for (int i = 0; i < tiles.Length; ++i)
            {
                if (!tiles[i]) continue;
                var cell = area.min + new Vector3Int(i % area.size.x, i / area.size.x);
                var sprite = Trees.GetSprite(cell);
                if (!sprite || !sprite.name.StartsWith("Overworld_Trees_", System.StringComparison.Ordinal)) continue;
                var local = cell - bounds.min;
                var offset = NearestWater(local.x, local.y);
                if (offset == Vector2.zero) continue;

                var direction = offset.normalized;
                var contact = new Vector2(local.x + .5f, local.y + .5f) + offset - direction * .75f;
                float length = sprite.bounds.size.y * Mathf.Lerp(.96f, .42f, offset.magnitude / 8f);
                var uv = UnityEngine.Sprites.DataUtility.GetOuterUV(sprite);
                float angle = Mathf.Atan2(direction.x, -direction.y) * Mathf.Rad2Deg;
                GL.PushMatrix();
                try
                {
                    GL.MultMatrix(Matrix4x4.TRS(contact, Quaternion.Euler(0, 0, angle), Vector3.one));
                    Graphics.DrawTexture(new Rect(-sprite.bounds.extents.x, -length, sprite.bounds.size.x, length),
                        sprite.texture, Rect.MinMaxRect(uv.x, uv.y, uv.z, uv.w), 0, 0, 0, 0);
                }
                finally { GL.PopMatrix(); }
            }
        }
        finally
        {
            GL.PopMatrix();
            RenderTexture.active = previous;
        }
        return target;

        Vector2 NearestWater(int x, int y)
        {
            const int reach = 8;
            int best = reach * reach + 1;
            Vector2 result = default;
            for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                int distance = dx * dx + dy * dy;
                if (distance >= best || (uint)(x + dx) >= width || (uint)(y + dy) >= height) continue;
                var pixel = field[(y + dy) * width + x + dx];
                if (pixel.b == 0 && pixel.a != 0) continue; // 일반 물과 물가 장식 타일에만 반사를 투영한다.
                best = distance;
                result = new Vector2(dx, dy);
            }
            return result;
        }
    }
}
