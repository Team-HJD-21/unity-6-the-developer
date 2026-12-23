using UnityEditor.Tilemaps;
using UnityEngine;

[CustomGridBrush(true, false, false, "Bridge Vertical")]
public sealed class BridgeVerticalBrush : WoodenBridgeBrush
{
    protected override bool Vertical => true;
}

