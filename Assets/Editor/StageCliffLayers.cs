using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

[InitializeOnLoad]
internal static class StageCliffLayers
{
    private const string Folder = "Assets/Art/Sprites/World/TilePalettes/";
    private static readonly Dictionary<TileBase, Dictionary<string, Tile>> Parts = new();
    private static readonly Dictionary<string, Dictionary<string, AnimatedTile>> Waterlines = new();
    private static bool updating;

    static StageCliffLayers()
    {
        Tilemap.tilemapTileChanged += Changed;
        EditorApplication.projectChanged += Parts.Clear;
        EditorApplication.projectChanged += Waterlines.Clear;
    }

    private static bool IsCliff(TileBase tile)
    {
        if (!tile || !tile.name.EndsWith("_Cliff") || !tile.name.StartsWith("Stage")) return false;
        return AssetDatabase.GetAssetPath(tile) == Folder + tile.name + ".asset";
    }

    private static bool Editable(Tilemap map) =>
        map && !EditorApplication.isPlayingOrWillChangePlaymode && map.gameObject.scene.isLoaded &&
        !EditorSceneManager.IsPreviewScene(map.gameObject.scene) &&
        !map.name.EndsWith("_CliffFace") && !map.name.EndsWith("_CliffShadow") && !map.name.EndsWith("_CliffWaterline");

    private static void Changed(Tilemap map, Tilemap.SyncTile[] changes)
    {
        if (updating || !Editable(map)) return;
        var targets = new List<Tilemap>();
        if (HasLayers(map) || changes.Any(c => IsCliff(c.tile))) targets.Add(map);
        if (map.transform.parent)
            foreach (Transform child in map.transform.parent)
                if (child.TryGetComponent<Tilemap>(out var other) && other != map && HasLayers(other) && Editable(other))
                    targets.Add(other);
        if (targets.Count == 0) return;
        var cells = new HashSet<Vector3Int>();
        foreach (var change in changes)
        {
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 2; y++)
                cells.Add(change.position + new Vector3Int(x, y, 0));
        }
        foreach (var target in targets) Sync(target, cells);
    }

    private static bool HasLayers(Tilemap map)
    {
        foreach (Transform child in map.transform)
            if (child.name.EndsWith("_CliffFace") || (child.name.EndsWith("_CliffShadow") || child.name.EndsWith("_CliffWaterline"))) return true;
        return false;
    }

    [MenuItem("Tools/Map/Rebuild Cliff Layers")]
    internal static void Rebuild()
    {
        foreach (var map in Object.FindObjectsByType<Tilemap>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!Editable(map)) continue;
            var cells = new HashSet<Vector3Int>();
            foreach (var p in map.cellBounds.allPositionsWithin)
                if (IsCliff(map.GetTile(p))) cells.Add(p);
            foreach (Transform child in map.transform)
            {
                if (!child.TryGetComponent<Tilemap>(out var layer)) continue;
                int distance = child.name.EndsWith("_CliffFace") ? 1 : (child.name.EndsWith("_CliffShadow") || child.name.EndsWith("_CliffWaterline")) ? 2 : 0;
                if (distance == 0) continue;
                foreach (var p in layer.cellBounds.allPositionsWithin)
                    if (layer.HasTile(p)) cells.Add(p + Vector3Int.up * distance);
            }
            if (cells.Count > 0) Sync(map, cells);
        }
    }

    private static Dictionary<string, AnimatedTile> LoadWaterline(string stage)
    {
        if (stage != "Stage2" && stage != "Stage7") return null;
        if (Waterlines.TryGetValue(stage, out var tiles)) return tiles;
        var kit = stage == "Stage2" ? "(Earth)" : "(Fire)";
        tiles = AssetDatabase.LoadAllAssetsAtPath(Folder + stage + kit + "_Kit.asset")
            .Concat(AssetDatabase.LoadAllAssetsAtPath(Folder + stage + "_CliffWaterline.asset"))
            .OfType<AnimatedTile>().ToDictionary(t => t.name);
        Waterlines[stage] = tiles;
        return tiles;
    }

    private static bool Liquid(TileBase tile, string kind) =>
        tile && (tile.name.StartsWith("Liquid_") || tile.name == kind + "_Pool" ||
                 tile.name == kind + "_Ripples" || tile.name == kind + "_Stream");

    private static bool MeetsWater(Tilemap map, Tilemap[] siblings, Vector3Int p, string stage, string kind)
    {
        var floor = map.GetTile(p);
        if (!floor || floor.name != stage + "_Cliff") return false;
        var below = map.GetTile(p + Vector3Int.down);
        if (below && !Liquid(below, kind)) return false;
        var foot = p + 2 * Vector3Int.down;
        var own = map.GetTile(foot);
        if (own) return Liquid(own, kind);
        bool water = false;
        foreach (var sibling in siblings)
        {
            var tile = sibling.GetTile(foot);
            if (Liquid(tile, kind)) water = true;
            else if (tile && FieldMapLayers.IsLand(sibling.name)) return false;
        }
        return water;
    }

    private static void Sync(Tilemap map, HashSet<Vector3Int> cells)
    {
        updating = true;
        try
        {
            var siblings = map.transform.parent
                ? map.transform.parent.GetComponentsInChildren<Tilemap>().Where(t => t != map &&
                    t.transform.parent == map.transform.parent && Editable(t)).ToArray()
                : System.Array.Empty<Tilemap>();
            var stages = new HashSet<string>();
            foreach (Transform child in map.transform)
                if (child.name.EndsWith("_CliffFace") || (child.name.EndsWith("_CliffShadow") || child.name.EndsWith("_CliffWaterline")))
                    stages.Add(child.name.Split('_')[0]);
            foreach (var p in cells)
            {
                var tile = map.GetTile(p);
                if (IsCliff(tile)) stages.Add(tile.name.Split('_')[0]);
            }
            foreach (string stage in stages)
            {
                var tiles = LoadWaterline(stage);
                var kind = stage == "Stage2" ? "Water" : "Lava";
                var line = tiles != null ? Layer(map, stage + "_CliffWaterline", -1) : null;
                var face = Layer(map, stage + "_CliffFace", 1);
                var shadow = Layer(map, stage + "_CliffShadow", 2);
                foreach (var p in cells)
                {
                    var tile = map.GetTile(p);
                    AnimatedTile contact = null;
                    Tile front = null, shade = null;
                    var below = p + Vector3Int.down;
                    if (IsCliff(tile) && tile.name == stage + "_Cliff" && (!map.HasTile(below) || (line && Liquid(map.GetTile(below), kind))))
                    {
                        if (!Parts.TryGetValue(tile, out var parts))
                        {
                            parts = AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(tile))
                                .OfType<Tile>().ToDictionary(t => t.name);
                            Parts[tile] = parts;
                        }
                        var sprite = map.GetSprite(p);
                        if (sprite && sprite.name.EndsWith("_Floor"))
                        {
                            string key = sprite.name.Substring(0, sprite.name.Length - "_Floor".Length);
                            parts.TryGetValue(key + "_Face", out front);
                            if (!map.HasTile(below + Vector3Int.down)) parts.TryGetValue(key + "_Shadow", out shade);
                        }
                    }
                    if (line)
                    {
                        if (front && MeetsWater(map, siblings, p, stage, kind))
                        {
                            bool left = MeetsWater(map, siblings, p + Vector3Int.left, stage, kind);
                            bool right = MeetsWater(map, siblings, p + Vector3Int.right, stage, kind);
                            string key = left && right ? stage + "_CliffWaterline" :
                                !left && !right ? stage + "_CliffSingle" : kind + (left ? "_Right" : "_Left");
                            if (tiles.TryGetValue(key, out contact))
                            {
                                shade = null;
                                if (!left || !right) front = null;
                            }
                        }
                        Set(line, below + Vector3Int.down, contact);
                    }
                    Set(face, below, front);
                    Set(shadow, below + Vector3Int.down, shade);
                }
            }
        }
        finally { updating = false; }
    }

    private static void Set(Tilemap layer, Vector3Int cell, TileBase tile)
    {
        if (layer.GetTile(cell) != tile) layer.SetTile(cell, tile);
    }

    private static Tilemap Layer(Tilemap source, string name, int distance)
    {
        var child = source.transform.Find(name);
        if (child && child.TryGetComponent<Tilemap>(out var existing)) return existing;
        var go = new GameObject(name);
        go.transform.SetParent(source.transform, false);
        go.layer = source.gameObject.layer;
        var map = go.AddComponent<Tilemap>();
        map.tileAnchor = source.tileAnchor;
        map.orientation = source.orientation;
        var renderer = go.AddComponent<TilemapRenderer>();
        var original = source.GetComponent<TilemapRenderer>();
        if (original)
        {
            renderer.sharedMaterial = original.sharedMaterial;
            renderer.sortingLayerID = original.sortingLayerID;
            renderer.sortingOrder = original.sortingOrder - distance;
        }
        EditorSceneManager.MarkSceneDirty(source.gameObject.scene);
        return map;
    }
}

