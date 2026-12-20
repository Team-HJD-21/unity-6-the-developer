using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

[InitializeOnLoad]
public abstract class WoodenBridgeBrush : GridBrushBase
{
    private const string Folder = "Assets/Art/Sprites/World/TilePalettes/";
    private const string Group = "Field_Map_Bridge";
    private const string Deck = "Bridge_Deck", Rails = "Bridge_Railing", Shadow = "Bridge_Shadow";
    private static RuleTile horizontal, vertical;
    private static Dictionary<string, Tile> parts;
    protected abstract bool Vertical { get; }

    static WoodenBridgeBrush() => Tilemap.tilemapTileChanged += TerrainChanged;

    private static void Load()
    {
        if (horizontal && vertical && parts != null && parts["WoodBridge_001"]) return;
        horizontal = AssetDatabase.LoadAssetAtPath<RuleTile>(Folder + "Bridge_Horizontal.asset");
        vertical = AssetDatabase.LoadAssetAtPath<RuleTile>(Folder + "Bridge_Vertical.asset");
        parts = AssetDatabase.LoadAllAssetsAtPath(Folder + "Bridge_Details.asset")
            .Concat(AssetDatabase.LoadAllAssetsAtPath(Folder + "Wooden_Bridges_Tiles.asset"))
            .OfType<Tile>().ToDictionary(t => t.name);
    }

    private BoundsInt Stroke(Vector3Int p) => Vertical
        ? new BoundsInt(p + Vector3Int.left * 2, new Vector3Int(6, 1, 1))
        : new BoundsInt(p + Vector3Int.down * 4, new Vector3Int(1, 8, 1));

    public override void Paint(GridLayout grid, GameObject target, Vector3Int p) => BoxFill(grid, target, Stroke(p));
    public override void Erase(GridLayout grid, GameObject target, Vector3Int p) => BoxErase(grid, target, Stroke(p));
    public override void BoxFill(GridLayout grid, GameObject target, BoundsInt area) =>
        Apply(target, Positions(area), Vertical ? 2 : 1);
    public override void BoxErase(GridLayout grid, GameObject target, BoundsInt area) =>
        Apply(target, Positions(area), 0);

    private static IEnumerable<Vector3Int> Positions(BoundsInt area)
    {
        foreach (var p in area.allPositionsWithin) yield return p;
    }

    private static void TerrainChanged(Tilemap map, Tilemap.SyncTile[] edits)
    {
        if (!map || !FieldMapLayers.IsTerrain(map.name) || !map.transform.parent ||
            Undo.isProcessing) return;
        var group = map.transform.parent.Find(Group);
        if (!group) return;
        foreach (var layer in group.GetComponentsInChildren<Tilemap>(true))
            if (layer.name == Deck)
                Apply(layer.gameObject, edits.Select(e => e.position), -1);
    }

    private static Tilemap Create(Transform parent, string id, Tilemap water, int order)
    {
        var go = new GameObject(id, typeof(Tilemap), typeof(TilemapRenderer));
        go.transform.SetParent(parent, false);
        go.layer = parent.gameObject.layer;
        var renderer = go.GetComponent<TilemapRenderer>();
        var source = water.GetComponent<TilemapRenderer>();
        renderer.sharedMaterial = source.sharedMaterial;
        renderer.sortingLayerID = source.sortingLayerID;
        renderer.sortingOrder = order;
        Undo.RegisterCreatedObjectUndo(go, "Bridge layers");
        return go.GetComponent<Tilemap>();
    }

    private static TileBase HorizontalTrim(Tilemap deck, Vector3Int p)
    {
        bool DeckAt(Vector3Int cell) => deck.GetTile(cell) == horizontal;
        Tile Segment(Vector3Int cell, string left, string middle, string right) =>
            parts[!DeckAt(cell + Vector3Int.left) ? left : !DeckAt(cell + Vector3Int.right) ? right : middle];

        var below = p + Vector3Int.down;
        if (DeckAt(p))
        {
            if (DeckAt(p + Vector3Int.up) && DeckAt(below) && !DeckAt(below + Vector3Int.down))
                return Segment(p, "WoodBridge_004", "WoodBridge_009", "WoodBridge_013");
            return null;
        }
        if (deck.HasTile(p)) return null;
        if (DeckAt(below))
            return Segment(below, "WoodBridge_001", "WoodBridge_006", "WoodBridge_011");

        var west = p + Vector3Int.left;
        var east = p + Vector3Int.right;
        if (DeckAt(west))
        {
            if (!DeckAt(west + Vector3Int.up)) return parts["WoodBridge_015"];
            return parts[DeckAt(west + Vector3Int.down) ? "WoodBridge_016" : "WoodBridge_017"];
        }
        if (DeckAt(east) && (!DeckAt(east + Vector3Int.up) || !DeckAt(east + Vector3Int.down)))
            return parts["WoodBridge_000"];
        return null;
    }

    private static void Apply(GameObject target, IEnumerable<Vector3Int> cells, int mode)
    {
        if (!target || EditorApplication.isPlayingOrWillChangePlaymode || !target.scene.isLoaded ||
            EditorSceneManager.IsPreviewScene(target.scene)) return;
        var grid = target.GetComponentInParent<Grid>();
        if (!grid) return;
        var water = FieldMapLayers.Water(grid.transform);
        var land = FieldMapLayers.Land(grid.transform);
        if (!water || !land) return;
        var parent = grid.transform.Find(Group);
        if (!parent)
        {
            if (mode <= 0) return;
            parent = new GameObject(Group).transform;
            parent.SetParent(grid.transform, false);
            parent.gameObject.layer = grid.gameObject.layer;
            Undo.RegisterCreatedObjectUndo(parent.gameObject, "Bridge group");
            foreach (var id in new[] { Deck, Rails, Shadow })
            {
                var existing = grid.transform.Find(id);
                if (existing && existing.GetComponent<Tilemap>())
                    Undo.SetTransformParent(existing, parent, "Group bridge layers");
            }
        }
        var selected = target.transform.parent;
        if (selected && selected != parent && selected.IsChildOf(parent) && selected.Find(Deck))
            parent = selected;
        Tilemap Find(string id) => parent.Find(id)?.GetComponent<Tilemap>();
        var deck = Find(Deck);
        var rail = Find(Rails);
        var shade = Find(Shadow);
        if (!deck && mode <= 0) return;
        Load();
        bool Wet(Vector3Int p) => water.HasTile(p) && !land.HasTile(p);
        var dirty = new HashSet<Vector3Int>();
        var changes = new Dictionary<Vector3Int, TileBase>();
        foreach (var p in cells)
        {
            var old = deck ? deck.GetTile(p) : null;
            if (old && old != horizontal && old != vertical) continue;
            TileBase next = mode == 0 ? null : mode < 0 ? old : mode == 2 ? vertical : horizontal;
            if (old != next) changes[p] = next;
            else if (mode >= 0 && !old) continue;
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 2; y++)
                dirty.Add(p + new Vector3Int(x, y, 0));
        }
        if (dirty.Count == 0) return;
        if (!deck) deck = Create(parent, Deck, water, 6);
        if (!rail) rail = Create(parent, Rails, water, 7);
        if (!shade) shade = Create(parent, Shadow, water, 0);
        Write(deck, changes);
        var rails = new Dictionary<Vector3Int, TileBase>();
        var shadows = new Dictionary<Vector3Int, TileBase>();
        foreach (var p in dirty)
        {
            TileBase edge = HorizontalTrim(deck, p), shadow = null;
            var tile = deck.GetTile(p);
            bool Open(Vector3Int d) => !deck.HasTile(p + d);
            if (tile == vertical && !(Open(Vector3Int.left) && Open(Vector3Int.right)))
                edge = Open(Vector3Int.left) ? parts["RailWest"] : Open(Vector3Int.right) ? parts["RailEast"] : null;
            else if (!tile)
            {
                var above = deck.GetTile(p + Vector3Int.up);
                bool south = above == horizontal || (above && Wet(p));
                bool east = !Open(Vector3Int.left) && Wet(p);
                shadow = south && east ? parts["ShadeBoth"] : south ? parts["ShadeSouth"] : east ? parts["ShadeEast"] : null;
            }
            if (rail.GetTile(p) != edge) rails[p] = edge;
            if (shade.GetTile(p) != shadow) shadows[p] = shadow;
        }
        Write(rail, rails);
        Write(shade, shadows);
        foreach (var pair in shadows)
        {
            if (!pair.Value || deck.GetTile(pair.Key + Vector3Int.up) != horizontal) continue;
            var matrix = deck.GetTransformMatrix(pair.Key + Vector3Int.up);
            if (matrix == Matrix4x4.identity) continue;
            shade.RemoveTileFlags(pair.Key, TileFlags.LockTransform);
            shade.SetTransformMatrix(pair.Key, matrix);
        }
    }

    private static void Write(Tilemap map, Dictionary<Vector3Int, TileBase> edits)
    {
        if (edits.Count == 0) return;
        Undo.RegisterCompleteObjectUndo(map, "Wooden bridge");
        map.SetTiles(edits.Keys.ToArray(), edits.Values.ToArray());
    }
}

