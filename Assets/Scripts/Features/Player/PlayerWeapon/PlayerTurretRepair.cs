using UnityEngine;

/// <summary>Shared healing rate for spanner impacts. This component does not process input.</summary>
[DisallowMultipleComponent]
public sealed class PlayerTurretRepair : MonoBehaviour
{
    [Tooltip("Fraction of maximum HP / restoration per second, scaled by each spanner attack interval.")]
    [SerializeField, Range(.01f, 1f)] private float _maximumHealthFractionPerSecond = .1f;
    public float RepairFractionPerSecond => _maximumHealthFractionPerSecond;
}
