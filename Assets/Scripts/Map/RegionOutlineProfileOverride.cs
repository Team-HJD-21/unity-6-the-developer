using UnityEngine;
using UnityEngine.Tilemaps;

namespace Map
{
    [AddComponentMenu("The Developer/Region Outline Profile Override")]
    [DisallowMultipleComponent, RequireComponent(typeof(Tilemap))]
    public sealed class RegionOutlineProfileOverride : MonoBehaviour
    {
        [SerializeField] private RegionOutlineSettings profile;

        internal RegionOutlineSettings Profile => profile;
    }
}
