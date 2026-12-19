using UnityEngine;

[CustomGridBrush(true, false, false, "Stage6 Lake")]
public sealed class Stage6LakeBrush : CaveLakeBrush
{
    protected override int Stage => 6;
    protected override string Theme => "Air";
    protected override string Surface => null;
}
