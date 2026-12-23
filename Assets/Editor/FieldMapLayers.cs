using UnityEngine;
using UnityEngine.Tilemaps;

internal static class FieldMapLayers
{
    private const string BaseName = "Field_Map_Base";
    private const string WaterName = "Field_Map_Water";
    private const string LegacyBase = "Initial_Overworld_Base";
    private const string LegacyWater = "Initial_Overworld_Water";

    internal static bool IsLand(string name) => name == BaseName || name == LegacyBase;
    internal static bool IsTerrain(string name) => IsLand(name) || name == WaterName || name == LegacyWater;

    internal static Tilemap Land(Transform grid) => Find(grid, BaseName, LegacyBase);
    internal static Tilemap Water(Transform grid) => Find(grid, WaterName, LegacyWater);

    private static Tilemap Find(Transform grid, string name, string legacyName)
    {
        var layer = grid.Find(name) ?? grid.Find(legacyName);
        return layer ? layer.GetComponent<Tilemap>() : null;
    }
}
