using System.Threading;
using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.Serialization;
using UnityEngine.Scripting.APIUpdating;

[ExecuteAlways, DisallowMultipleComponent, RequireComponent(typeof(Tilemap), typeof(TilemapRenderer))]
[AddComponentMenu("The Developer/Water Flow Surface")]
[MovedFrom(true, sourceClassName: "Stage1WaterFlow")]
public sealed class WaterFlowSurface : MonoBehaviour
{
    [SerializeField] private Tilemap land;
    [SerializeField] private TileBase water;
    [FormerlySerializedAs("framesPerSecond")]
    [SerializeField, Min(0.1f)] private float cellsPerSecond = 1.5f;
    [SerializeField] private WaterFlowProfile profile;
    [SerializeField] private bool previewInEditMode;
    [SerializeField] private RectInt[] stillWaterAreas = System.Array.Empty<RectInt>();
    [SerializeField, Min(0)] private float stillWaterFeather = 3f;
    private volatile bool rebuildPending;
    private int profileChangePending;
    private Texture2D field;
    private StageOneWaterReflections reflections;
    private Sprite surface;
    private Material waves;
    private SpriteRenderer overlay;
    private System.Func<Vector2Int, float> flowArea;
    private System.Func<Vector2Int, float, float> shapeDepth;
    private const int MaxPlungeZones = 8;
    private Vector4[] plungeZones;
    private int overlaySortingOrder;

    public void Configure(Tilemap groundMap, TileBase waterTile,
        System.Func<Vector2Int, float> flow, System.Func<Vector2Int, float, float> depth, Vector4[] zones, int sortingOrder)
    {
        land = groundMap;
        water = waterTile;
        flowArea = flow;
        shapeDepth = depth;
        plungeZones = zones;
        overlaySortingOrder = sortingOrder;
        QueueRebuild();
    }


    private void Update()
    {
        var activeProfile = ActiveProfile;
        bool propertiesPending = Interlocked.Exchange(ref profileChangePending, 0) != 0 && activeProfile != null;
        if (propertiesPending && builtMode != activeProfile.Mode) QueueRebuild();
        if (rebuildPending)
        {
            rebuildPending = false;
            ReleaseOverlay();
            if (Application.IsPlaying(gameObject) || (activeProfile && previewInEditMode)) BuildOverlay(activeProfile);
        }
        reflections?.UpdateLighting(waves);
        if (propertiesPending)
        {
            if (waves && activeProfile) activeProfile.Apply(waves);
        }
    }

    private WaterFlowProfile ActiveProfile => gameObject.scene.path switch
    {
        "Assets/Scenes/Gameplay/Stage_1.unity" or "Assets/Scenes/Gameplay/Stage_2.unity" => null,
        _ => profile
    };

    private void BuildOverlay(WaterFlowProfile activeProfile)
    {
        var map = GetComponent<Tilemap>();
        var bounds = map.cellBounds;
        if (bounds.size.z != 1 || bounds.size.x <= 0 || bounds.size.y <= 0 ||
            bounds.size.x > SystemInfo.maxTextureSize || bounds.size.y > SystemInfo.maxTextureSize) return;
        Tilemap groundMap = land ? land : FindLand(map);
        if (!groundMap) return;
        var mode = activeProfile ? activeProfile.Mode : WaterFlowProfile.WaterMode.AutomaticCoastAndPonds;
        builtMode = mode;
        var shader = Resources.Load<Shader>("WaterSurfaceWaves");
        if (!shader) return;
        var tiles = map.GetTilesBlock(bounds);
        TileBase[] ground = groundMap.GetTilesBlock(bounds);
        TileBase waterTile = water ? water : System.Array.Find(tiles, tile => tile && tile.name == "Water_Pool");
        if (!waterTile) return;
        int width = bounds.size.x;
        int height = bounds.size.y;
        var distance = new float[tiles.Length];
        bool river = mode == WaterFlowProfile.WaterMode.River;
        for (int i = 0; i < tiles.Length; i++)
        {
            if (ground[i] || ((river || flowArea != null) && tiles[i] != waterTile))
            {
                distance[i] = 0f;
                continue;
            }

            distance[i] = width + height;
            if (!river) continue;
            int x = i % width;
            int y = i / width;
            var cell = new Vector3Int(bounds.xMin + x, bounds.yMin + y, bounds.zMin);
            if ((x == 0 && groundMap.HasTile(cell + Vector3Int.left)) ||
                (x == width - 1 && groundMap.HasTile(cell + Vector3Int.right)) ||
                (y == 0 && groundMap.HasTile(cell + Vector3Int.down)) ||
                (y == height - 1 && groundMap.HasTile(cell + Vector3Int.up)))
                distance[i] = 1f;
        }

        // 대각선 거리도 반영해 계단형 해안에서 파동이 꺾이는 현상을 줄인다.
        for (int i = 0; i < distance.Length; i++) Relax(i, -1);
        for (int i = distance.Length - 1; i >= 0; i--) Relax(i, 1);

        // 맵 밖에서 육지를 통과하지 않고 닿는 칸만 바다로 분류한다.
        var ocean = new bool[tiles.Length];
        var queue = new System.Collections.Generic.Queue<int>();
        if (mode == WaterFlowProfile.WaterMode.AutomaticCoastAndPonds && flowArea == null)
        {
            for (int i = 0; i < tiles.Length; i++)
                if (i < width || i >= tiles.Length - width || i % width == 0 || i % width == width - 1)
                    Visit(i);
            while (queue.Count > 0)
            {
                int i = queue.Dequeue();
                if (i % width > 0) Visit(i - 1);
                if (i % width < width - 1) Visit(i + 1);
                if (i >= width) Visit(i - width);
                if (i + width < tiles.Length) Visit(i + width);
            }
        }

        void Visit(int index)
        {
            if (ground[index] || ocean[index]) return;
            ocean[index] = true;
            queue.Enqueue(index);
        }

        bool stageOne = gameObject.scene.path == Map.StageOneLighting.ScenePath && flowArea == null;
        var pixels = new Color32[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            var cell = new Vector2Int(bounds.xMin + i % width, bounds.yMin + i / width);
            byte wet = (byte)(!ground[i] && tiles[i] == waterTile ? 255 : 0);
            if (flowArea == null)
            {
                int d = Mathf.Clamp(Mathf.RoundToInt(distance[i] * 64), 0, ushort.MaxValue);
                byte flow = river ? (byte)Mathf.RoundToInt(255f * RiverWeight(new Vector2(cell.x + .5f, cell.y + .5f))) : ocean[i] ? (byte)255 : (byte)128;
                if (stageOne && !ground[i] && tiles[i] && wet == 0) flow = 0; // 물가 장식 칸은 파도 없이 반사만 그린다.
                pixels[i] = new Color32((byte)(d >> 8), (byte)(d & 255), wet, flow);
            }
            else
            {
                float depth = shapeDepth?.Invoke(cell, distance[i]) ?? distance[i];
                pixels[i] = new Color32(Encode(depth / 48f), Encode(distance[i] / 8f), wet, Encode(flowArea(cell)));
            }
        }
        field = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        field.SetPixels32(pixels);
        field.Apply(false, true);
        surface = Sprite.Create(field, new Rect(0, 0, width, height), Vector2.zero, 1, 0, SpriteMeshType.FullRect);
        waves = new Material(shader);
        waves.SetFloat("_Speed", cellsPerSecond);
        if (stageOne)
        {
            reflections = new StageOneWaterReflections(waves, map, bounds, pixels);
            waves.SetFloat("_PondFish", 1f);
            // 좁은 수로가 시작되기 전의 넓은 물웅덩이에만 반짝임을 적용한다.
            waves.SetVector("_ShelteredInlet",
                new Vector4(32 - bounds.xMin, 85 - bounds.yMin, 65 - bounds.xMin, 101 - bounds.yMin));
        }
        if (activeProfile) activeProfile.Apply(waves);
        waves.SetFloat("_Downstream", flowArea != null ? 1f : 0f);
        if (plungeZones is { Length: > 0 })
        {
            int count = Mathf.Min(plungeZones.Length, MaxPlungeZones);
            var zones = new Vector4[MaxPlungeZones];
            System.Array.Copy(plungeZones, zones, count);
            waves.SetVectorArray("_PlungeZones", zones);
            waves.SetInt("_PlungeCount", count);
        }
        var layer = new GameObject("Shore Waves", typeof(SpriteRenderer));
        layer.hideFlags = HideFlags.DontSave;
        waves.hideFlags = surface.hideFlags = field.hideFlags = HideFlags.DontSave;
        layer.layer = gameObject.layer;
        layer.transform.SetParent(transform, false);
        layer.transform.localPosition = map.CellToLocal(bounds.min);
        overlay = layer.GetComponent<SpriteRenderer>();
        overlay.sprite = surface;
        overlay.sharedMaterial = waves;
        var renderer = GetComponent<TilemapRenderer>();
        overlay.sortingLayerID = renderer.sortingLayerID;
        overlay.sortingOrder = flowArea == null ? renderer.sortingOrder + 1 : overlaySortingOrder;
        if (stageOne && groundMap.TryGetComponent<TilemapRenderer>(out var groundRenderer))
        {
            overlay.sortingLayerID = groundRenderer.sortingLayerID;
            overlay.sortingOrder = groundRenderer.sortingOrder + 1; // 같은 거리장으로 지면 위에 구름 그림자도 그린다.
        }

        static byte Encode(float value) => (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);

        void Relax(int i, int step)
        {
            int x = i % width;
            int row = i + step * width;
            if (x + step >= 0 && x + step < width)
                distance[i] = Mathf.Min(distance[i], distance[i + step] + 1);
            if (row < 0 || row >= distance.Length) return;
            distance[i] = Mathf.Min(distance[i], distance[row] + 1);
            if (x > 0) distance[i] = Mathf.Min(distance[i], distance[row - 1] + 1.414214f);
            if (x + 1 < width) distance[i] = Mathf.Min(distance[i], distance[row + 1] + 1.414214f);
        }
    }

    private static Tilemap FindLand(Tilemap map)
    {
        var grid = map.layoutGrid;
        if (!grid) return null;
        foreach (Tilemap candidate in grid.GetComponentsInChildren<Tilemap>())
            if (candidate != map && (candidate.name == "Field_Map_Base" || candidate.name == "Initial_Overworld_Base"))
                return candidate;
        return null;
    }

    private float RiverWeight(Vector2 cell)
    {
        float weight = 1f;
        foreach (RectInt area in stillWaterAreas)
        {
            if (area.width <= 0 || area.height <= 0) continue;
            var outside = new Vector2(Mathf.Max(0f, Mathf.Max(area.xMin - cell.x, cell.x - area.xMax)),
                Mathf.Max(0f, Mathf.Max(area.yMin - cell.y, cell.y - area.yMax)));
            float distance = outside.magnitude;
            float blend = stillWaterFeather > 0f
                ? Mathf.SmoothStep(0f, 1f, distance / stillWaterFeather)
                : (distance > 0f ? 1f : 0f);
            weight = Mathf.Min(weight, blend);
        }
        return weight;
    }

    private void OnEnable()
    {
        if (Application.IsPlaying(gameObject) && gameObject.scene.path == "Assets/Scenes/Gameplay/Stage_1.unity")
        {
            var map = GetComponent<Tilemap>();
            var ground = land ? land : FindLand(map);
            if (ground && water)
            {
                var spray = GetComponent<PlayerShoreSpray>();
                if (!spray) spray = gameObject.AddComponent<PlayerShoreSpray>();
                spray.Configure(map, ground, water);
            }
        }
        Tilemap.tilemapPositionsChanged += OnTilesChanged;
        WaterFlowProfile.Changed += OnProfileChanged;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.update -= UpdateEditPreview;
        UnityEditor.EditorApplication.update += UpdateEditPreview;
#endif
        QueueRebuild();
    }

    private void OnDisable()
    {
        Tilemap.tilemapPositionsChanged -= OnTilesChanged;
        WaterFlowProfile.Changed -= OnProfileChanged;
#if UNITY_EDITOR
        UnityEditor.EditorApplication.update -= UpdateEditPreview;
#endif
        ReleaseOverlay();
    }

    private void OnValidate() => QueueRebuild();

    private void OnTilesChanged(Tilemap map, Unity.Collections.NativeArray<Vector3Int> positions)
    {
        if (map == reflections?.Trees || map == GetComponent<Tilemap>() || map == (land ? land : FindLand(GetComponent<Tilemap>())))
            QueueRebuild();
    }

    private void OnProfileChanged(WaterFlowProfile _) =>
        Interlocked.Exchange(ref profileChangePending, 1); // 로딩 스레드에서는 변경 신호만 남깁니다.

    private WaterFlowProfile.WaterMode builtMode;

    private void QueueRebuild() => rebuildPending = true;

#if UNITY_EDITOR
    private void UpdateEditPreview()
    {
        if (!this || !isActiveAndEnabled) return; // 구독 해제 전 수집된 콜백이 씬 종료 후 실행될 수 있다.
        if (Application.IsPlaying(gameObject) || (!rebuildPending && Volatile.Read(ref profileChangePending) == 0)) return;
        Update();
        UnityEditor.SceneView.RepaintAll();
    }
#endif
    private void ReleaseOverlay()
    {
        if (overlay)
        {
            overlay.enabled = false;
            Release(overlay.gameObject);
        }
        reflections?.RestoreTrees();
        Release(reflections?.Canopy);
        Release(reflections?.ShoreDistance);
        Release(reflections?.ShoreMaterial);
        reflections = null;
        Release(waves);
        Release(surface);
        Release(field);
        overlay = null;
        waves = null;
        surface = null;
        field = null;
    }

    private static void Release(Object item)
    {
        if (!item) return;
        if (Application.isPlaying) Destroy(item);
        else DestroyImmediate(item);
    }
}
