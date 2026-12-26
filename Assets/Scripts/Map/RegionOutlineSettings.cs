using System.Threading;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Map
{
    [CreateAssetMenu(menuName = "The Developer/Region Outline Profile")]
    public sealed class RegionOutlineSettings : ScriptableObject
    {
        internal const float DefaultSouthBankInset = .83f;
        private const float MaximumShoreInset = .45f;

        [Header("Shoreline placement")]
        [SerializeField] private bool showShoreline = true;

        [SerializeField, Tooltip("Draw the south-facing shoreline outline on the land above the cliff face.")]
        private bool useUpperCliffSurface = true;

        [SerializeField, Range(0f, .9f), Tooltip("How far to move the south-facing outline into the land, in tile cells.")]
        private float southBankInset = DefaultSouthBankInset;

        [SerializeField, Tooltip("Inset from vertical and horizontal edges, respectively. Each axis ranges from 0 to 0.45 tile cells.")]
        private Vector2 shoreInset = new Vector2(.22f, .22f);

        [SerializeField, Tooltip("Visual offset in world XY for the land perimeter.")]
        private Vector2 shorelineOffset;

        [Header("Facility placement")]
        [SerializeField] private bool showFacilities = true;
        [SerializeField, Tooltip("Visual offset in world XY for facility outlines.")]
        private Vector2 facilityOffset;

        [SerializeField, HideInInspector] private Vector2 positionOffset; // Old profiles used a shared offset.

        [Header("Stroke and state colors")]
        [SerializeField, Min(.01f)] private float lineWidth = .36f;
        [SerializeField, Min(.01f)] private float facilityLineWidth = .36f;
        [SerializeField] private Color capturedColor = new Color(.32f, .94f, .69f, 1f);
        [SerializeField] private Color availableColor = new Color(.35f, .78f, 1f, 1f);
        [SerializeField] private Color lockedColor = new Color(1f, .68f, .28f, 1f);
        [SerializeField, Range(1f, 2f), Tooltip("Controls corner sharpness. 1 softens points; 2 keeps right-angle joins sharp.")]
        private float cornerMiterLimit = 1.5f;

        [Header("Field effects")]
        [SerializeField, Range(.01f, 1f)] private float coreWidth = .34f;
        [SerializeField, Range(0f, 1f)] private float coreOpacity = .78f;
        [SerializeField, Range(0f, 1f)] private float glowStrength = .23f;
        [SerializeField, Range(.1f, 5f)] private float glowFalloff = 2f;
        [SerializeField, Range(0f, 1f)] private float sweepStrength = .44f;
        [SerializeField, Min(0f)] private float sweepSpeed = 1.6f;
        [SerializeField] private Vector2 sweepDirection = new Vector2(.39f, .31f);

        [Header("Tactical map")]
        [SerializeField, Min(0f)] private float mapWidthMultiplier = 1f;
        [SerializeField, Min(0f)] private float mapGlowWidth = 2.5f;
        [SerializeField, Range(0f, 1f)] private float mapGlowOpacity = .19f;

        [Header("Ground boundaries (field)")]
        [SerializeField] private GroundBoundaryAppearance groundBoundaries = new GroundBoundaryAppearance();

        private int revision;

        internal GroundBoundaryAppearance GroundBoundaries =>
            groundBoundaries != null && groundBoundaries.OverrideAppearance ? groundBoundaries : null;

        [System.Serializable]
        internal sealed class GroundBoundaryAppearance
        {
            public enum CapturedSweepPath { AlongBoundary = 0, ReverseAlongBoundary = 1, WorldXY = 2 }

            [Tooltip("Override the material appearance of the region lines drawn across land.")]
            public bool OverrideAppearance;
            public bool ShowCaptured = true;
            public bool ShowAvailable = true;
            public bool ShowLocked = true;
            public Vector2 PositionOffset;
            [Min(.01f)] public float CapturedInsideWidth = 2.4f;
            [Min(.01f)] public float CapturedOutsideWidth = 1.7f;
            [Min(.01f)] public float AvailableWidth = 1.23f;
            [Min(.01f)] public float LockedWidth = 1.02f;
            public Color CapturedLineColor = new Color(.32f, .94f, .69f, 1f);
            public Color AvailableLineColor = new Color(.35f, .78f, 1f, 1f);
            public Color LockedLineColor = new Color(1f, .68f, .28f, 1f);
            [Range(.005f, .3f)] public float CapturedStrokeWidth = .039f;
            [Range(.005f, .3f)] public float AccessStrokeWidth = .065f;
            [Range(0f, 1f)] public float AccessLinePlacement = .48f;

            [Range(0f, .99f)] public float AccessEndFadeStart = .83f;
            [Min(0f)] public float SweepSpeed = 1.6f;
            [Range(0f, 1f), Tooltip("Zero removes the moving highlight while keeping the boundary visible.")]
            public float SweepStrength = .44f;
            [Tooltip("Match the access lines by choosing World XY and entering the same XY direction.")]
            public CapturedSweepPath CapturedSweepMode;
            [Tooltip("World XY direction for captured lines when Captured Sweep Mode is World XY.")]
            public Vector2 CapturedSweepDirection = new Vector2(.39f, .31f);
            [Tooltip("World XY direction for available lines. Positive X moves right and positive Y moves up.")]
            public Vector2 AvailableSweepDirection = new Vector2(.39f, .31f);
            [Tooltip("World XY direction for locked lines. Negate both values to reverse the flow.")]
            public Vector2 LockedSweepDirection = new Vector2(.39f, .31f);

            internal void Apply(Material material)
            {
                material.SetColor("_GroundCapturedColor", CapturedLineColor);
                material.SetColor("_GroundAvailableColor", AvailableLineColor);
                material.SetColor("_GroundLockedColor", LockedLineColor);
                material.SetVector("_GroundStroke",
                    new Vector4(CapturedStrokeWidth, AccessStrokeWidth, AccessLinePlacement, AccessEndFadeStart));
                material.SetVector("_GroundSweep", new Vector4(Mathf.Max(0f, SweepSpeed), Mathf.Clamp01(SweepStrength), 0f, 0f));
                material.SetVector("_GroundCapturedSweep",
                    new Vector4(CapturedSweepDirection.x, CapturedSweepDirection.y, (float)CapturedSweepMode, 0f));
                material.SetVector("_GroundAccessSweepDirections",
                    new Vector4(AvailableSweepDirection.x, AvailableSweepDirection.y, LockedSweepDirection.x, LockedSweepDirection.y));
                material.SetVector("_GroundVisibility",
                    new Vector4(ShowCaptured ? 1f : 0f, ShowAvailable ? 1f : 0f, ShowLocked ? 1f : 0f, 0f));
            }
        }

        internal bool ShowShoreline => showShoreline;
        internal bool ShowFacilities => showFacilities;
        internal Vector2 ShoreInset => new Vector2(Mathf.Clamp(shoreInset.x, 0f, MaximumShoreInset),
            Mathf.Clamp(shoreInset.y, 0f, MaximumShoreInset));
        internal Vector2 Offset(bool shoreline) => shoreline ? shorelineOffset + positionOffset : facilityOffset;
        internal float Width(bool shoreline) => Mathf.Max(.01f, shoreline ? lineWidth : facilityLineWidth);
        internal float MapWidthMultiplier => Mathf.Max(0f, mapWidthMultiplier);
        internal float MapGlowWidth => Mathf.Max(0f, mapGlowWidth);
        internal float MapGlowOpacity => mapGlowOpacity;

        public static string SceneProfileKey(Scene scene)
        {
            const string prefix = "Assets/";
            const string extension = ".unity";
            string path = scene.path;
            if (string.IsNullOrEmpty(path) || !path.StartsWith(prefix, System.StringComparison.Ordinal) ||
                !path.EndsWith(extension, System.StringComparison.Ordinal)) return null;
            return "RegionOutlineProfiles/" + path.Substring(prefix.Length, path.Length - prefix.Length - extension.Length);
        }

        internal void ApplyEffects(Material material)
        {
            material.SetVector("_OutlineStroke", new Vector4(coreWidth, coreOpacity, glowStrength, glowFalloff));
            material.SetVector("_OutlineSweep", new Vector4(sweepDirection.x, sweepDirection.y, sweepSpeed, sweepStrength));
        }

        internal Color CapturedColor => capturedColor;
        internal Color AvailableColor => availableColor;
        internal Color LockedColor => lockedColor;
        internal float CornerMiterLimit => Mathf.Clamp(cornerMiterLimit, 1f, 2f);

        internal bool UseUpperCliffSurface => useUpperCliffSurface;
        internal float SouthBankInset => Mathf.Clamp(southBankInset, 0f, .9f);
        internal int Revision => Volatile.Read(ref revision);

        private void OnValidate()
        {
            shorelineOffset += positionOffset;
            positionOffset = Vector2.zero;
            shoreInset = ShoreInset;
            Interlocked.Increment(ref revision);
        }
    }
}
