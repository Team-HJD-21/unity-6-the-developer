using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Tilemaps;
using UnityEngine;
using UnityEngine.Tilemaps;

public abstract class CaveLakeBrush : GridBrushBase
{
    private const string Folder = "Assets/Art/Sprites/World/TilePalettes/";
    private const string Water = "Initial_Overworld_Water";
    private const string Land = "Initial_Overworld_Base";
    protected abstract int Stage { get; }
    protected abstract string Theme { get; }
    protected abstract string Surface { get; }

    private TileBase terrain, cliff, pool, backing, junction, leftTop, leftBottom, rightTop, rightBottom;
    private bool HasWaves => Stage == 2 || Stage == 7;

    private void LoadTiles()
    {
        if (pool && terrain && cliff && backing && junction &&
            (!HasWaves || (leftTop && leftBottom && rightTop && rightBottom))) return;

        string prefix = $"Stage{Stage}_{Theme}";
        string rulePath = Folder + prefix + "_Rule.asset";
        var kit = AssetDatabase.LoadAllAssetsAtPath($"{Folder}Stage{Stage}({Theme})_Kit.asset")
            .OfType<TileBase>().ToDictionary(t => t.name);
        terrain = AssetDatabase.LoadAssetAtPath<TileBase>(rulePath);
        cliff = AssetDatabase.LoadAssetAtPath<TileBase>($"{Folder}Stage{Stage}_Cliff.asset");
        string junctionName = Stage == 2 ? "Earth_Junction_0" : prefix + "_Junction_0";
        junction = AssetDatabase.LoadAssetAtPath<TileBase>(Folder + junctionName + ".asset");
        pool = Surface == null
            ? AssetDatabase.LoadAllAssetsAtPath(rulePath).OfType<Tile>().Single(t => t.name == prefix + "_Background")
            : kit[Surface];
        backing = Stage == 6 ? pool : kit["Ground_14_12"];
        if (!HasWaves) return;
        leftTop = kit["Liquid_8_6"];
        leftBottom = kit["Liquid_8_7"];
        rightTop = kit["Liquid_8_9"];
        rightBottom = kit["Liquid_8_10"];
    }

    public override void Paint(GridLayout grid, GameObject target, Vector3Int p) =>
        BoxFill(grid, target, new BoundsInt(p, Vector3Int.one));

    public override void Erase(GridLayout grid, GameObject target, Vector3Int p) =>
        BoxErase(grid, target, new BoundsInt(p, Vector3Int.one));

    public override void BoxFill(GridLayout grid, GameObject target, BoundsInt bounds) =>
        Apply(target, bounds, false);

    public override void BoxErase(GridLayout grid, GameObject target, BoundsInt bounds) =>
        Apply(target, bounds, true);

    private void Apply(GameObject target, BoundsInt bounds, bool erase)
    {
        if (!target || EditorApplication.isPlayingOrWillChangePlaymode ||
            target.scene.name != $"Stage_{Stage}" || (target.name != Water && target.name != Land)) return;
        var parent = target.transform.parent;
        if (!parent) return;
        Tilemap Map(string id) => parent.Find(id)?.GetComponent<Tilemap>();
        var water = Map(Water);
        var land = Map(Land);
        var middle = Map("Between_Base_and_Water");
        var upper = Map("Upper_Base");
        if (!water || !land || !middle || !upper) return;
        LoadTiles();

        var floor = !land.ContainsTile(terrain) && land.ContainsTile(cliff) ? cliff : terrain;
        var edits = new HashSet<Vector3Int>();
        var area = new HashSet<Vector3Int>();
        bool Wet(Vector3Int p) => !land.HasTile(p) && water.GetTile(p) == pool;
        foreach (var p in bounds.allPositionsWithin)
        {
            var under = water.GetTile(p);
            if (erase ? !Wet(p) : land.GetTile(p) != floor || (under && under != pool && under != backing)) continue;
            edits.Add(p);
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                area.Add(p + new Vector3Int(x, y, 0));
        }
        if (edits.Count == 0) return;

        var up = Vector3Int.up;
        var side = Vector3Int.right;
        bool Lake(Vector3Int p) => edits.Contains(p) ? !erase : Wet(p);
        bool Bank(Vector3Int p) => edits.Contains(p) ? erase : land.GetTile(p) == floor;
        bool Turn(Vector3Int p, Vector3Int toward) =>
            Bank(p) && Lake(p - up) && Lake(p + toward) && Lake(p + toward - up);
        bool TouchesWater(Vector3Int p, bool before)
        {
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                var q = p + new Vector3Int(x, y, 0);
                if (before ? Wet(q) : Lake(q)) return true;
            }
            return false;
        }
        TileBase Foam(Vector3Int p)
        {
            // Upper_Base의 원점은 오른쪽 위로 반 칸 이동해 있다.
            if (Turn(p + side, -side)) return leftTop;
            if (Turn(p, side)) return rightTop;
            if (Turn(p + side + up, -side)) return leftBottom;
            if (Turn(p + up, side)) return rightBottom;
            return null;
        }

        var layers = new[] { water, middle, land, upper };
        Undo.RegisterCompleteObjectUndo(layers, erase ? $"Erase Stage{Stage} lake" : $"Paint Stage{Stage} lake");
        var changes = layers.ToDictionary(t => t, _ => new Dictionary<Vector3Int, TileBase>());
        foreach (var p in area)
        {
            if (edits.Contains(p)) changes[land][p] = erase ? floor : null;
            var under = water.GetTile(p);
            if (Lake(p)) changes[water][p] = pool;
            else if (Bank(p) && (!under || under == pool || under == backing))
            {
                if (Lake(p - up) || Lake(p + up)) changes[water][p] = pool;
                else if (TouchesWater(p, false)) changes[water][p] = backing;
                else if (erase && TouchesWater(p, true)) changes[water][p] = null;
            }
            var old = middle.GetTile(p);
            if (!old || old == backing || old == junction)
            {
                TileBase fill = null;
                if (Bank(p) && Lake(p - up)) fill = backing;
                else if (Bank(p) && !Lake(p + up) && (Lake(p - up - side) || Lake(p - up + side))) fill = junction;
                changes[middle][p] = fill;
            }
            if (!HasWaves || floor == cliff) continue;
            old = upper.GetTile(p);
            if (!old || old == leftTop || old == leftBottom || old == rightTop || old == rightBottom)
                changes[upper][p] = Foam(p);
        }
        foreach (var t in layers)
        {
            var cells = changes[t].Where(pair => t.GetTile(pair.Key) != pair.Value).ToArray();
            if (cells.Length == 0) continue;
            t.SetTiles(cells.Select(pair => pair.Key).ToArray(), cells.Select(pair => pair.Value).ToArray());
        }
    }
}
