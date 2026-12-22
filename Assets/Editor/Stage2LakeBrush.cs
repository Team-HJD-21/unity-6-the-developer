using UnityEngine;

[CustomGridBrush(true, false, false, "Stage2 Lake")]
public sealed class Stage2LakeBrush : CaveLakeBrush
{
    protected override int Stage => 2;
    protected override string Theme => "Earth";
    protected override string Surface => "Water_Pool";
}
