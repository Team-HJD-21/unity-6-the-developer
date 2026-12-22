using UnityEngine;

[CustomGridBrush(true, false, false, "Stage3 Lake")]
public sealed class Stage3LakeBrush : CaveLakeBrush
{
    protected override int Stage => 3;
    protected override string Theme => "Ice";
    protected override string Surface => "Ice_Pond";
}
