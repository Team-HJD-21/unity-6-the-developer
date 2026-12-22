using UnityEditor.Tilemaps;
using UnityEngine;

[CustomGridBrush(true, false, false, "Bridge Horizontal")]
public sealed class BridgeHorizontalBrush : WoodenBridgeBrush
{
    protected override bool Vertical => false;
}

