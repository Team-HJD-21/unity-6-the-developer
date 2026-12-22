using UnityEngine;

[CustomGridBrush(true, false, false, "Stage7 Lake")]
public sealed class Stage7LakeBrush : CaveLakeBrush
{
    protected override int Stage => 7;
    protected override string Theme => "Fire";
    protected override string Surface => "Lava_Pool";
}
