using UnityEngine;
using UnityEngine.Tilemaps;
using UnityEngine.Serialization;

[DisallowMultipleComponent, RequireComponent(typeof(Tilemap))]
public sealed class Stage1WaterFlow : MonoBehaviour
{
    [SerializeField] private Tilemap land;
    [SerializeField] private TileBase water;
    [FormerlySerializedAs("framesPerSecond")]
    [SerializeField, Min(0.1f)] private float cellsPerSecond = 1.5f;
    private Texture2D field;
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
    }


    private void Start()
    {
        var map = GetComponent<Tilemap>();
        var bounds = map.cellBounds;
        if (!land || !water || bounds.size.z != 1) return;
        var shader = Resources.Load<Shader>("Stage1ShoreWaves");
        if (!shader) return;
        var tiles = map.GetTilesBlock(bounds);
        var ground = land.GetTilesBlock(bounds);
        int width = bounds.size.x;
        int height = bounds.size.y;
        var distance = new float[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
            distance[i] = ground[i] || (flowArea != null && tiles[i] != water) ? 0 : width + height;

        // 대각선 거리도 반영해 계단형 해안에서 파동이 꺾이는 현상을 줄인다.
        for (int i = 0; i < distance.Length; i++) Relax(i, -1);
        for (int i = distance.Length - 1; i >= 0; i--) Relax(i, 1);

        // 맵 밖에서 육지를 통과하지 않고 닿는 칸만 바다로 분류한다.
        var ocean = new bool[tiles.Length];
        var queue = new System.Collections.Generic.Queue<int>();
        if (flowArea == null)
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

        var pixels = new Color32[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            var cell = new Vector2Int(bounds.xMin + i % width, bounds.yMin + i / width);
            byte wet = (byte)(!ground[i] && tiles[i] == water ? 255 : 0);
            if (flowArea == null)
            {
                int d = Mathf.RoundToInt(distance[i] * 64);
                pixels[i] = new Color32((byte)(d >> 8), (byte)(d & 255), wet, (byte)(ocean[i] ? 255 : 128));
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
        layer.layer = gameObject.layer;
        layer.transform.SetParent(transform, false);
        layer.transform.localPosition = map.CellToLocal(bounds.min);
        overlay = layer.GetComponent<SpriteRenderer>();
        overlay.sprite = surface;
        overlay.sharedMaterial = waves;
        var renderer = GetComponent<TilemapRenderer>();
        overlay.sortingLayerID = renderer.sortingLayerID;
        overlay.sortingOrder = flowArea == null ? renderer.sortingOrder + 1 : overlaySortingOrder;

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

    private void OnEnable() { if (overlay) overlay.enabled = true; }
    private void OnDisable() { if (overlay) overlay.enabled = false; }

    private void OnDestroy()
    {
        if (overlay) Destroy(overlay.gameObject);
        if (waves) Destroy(waves);
        if (surface) Destroy(surface);
        if (field) Destroy(field);
    }
}
