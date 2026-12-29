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
            public CapturedStyle Captured = new();
            public AvailableStyle Available = new();
            public AccessStyle Locked = new();

            [System.Serializable]
            internal class LineStyle
            {
                public bool Visible = true;
                public Color LineColor;
                public Vector2 PositionOffset;
                [Range(.005f, .5f), Tooltip("중심선 굵기 (띠 폭에 대한 비율)")] public float StrokeWidth;
                public Vector2 SweepDirection;
                [Min(0)] public float SweepSpeed;
                [Range(0, 3)] public float SweepStrength;
                [Range(.1f, 8)] public float SweepLength = 1;
                [Range(.1f, 16)] public float GlowFalloff = 2;
            }

            [System.Serializable]
            internal sealed class CapturedStyle : LineStyle
            {
                [Min(.01f)] public float InsideWidth, OutsideWidth;
                public CapturedSweepPath SweepMode;
                [Range(0, 2), Tooltip("선 전체에서 양옆으로 번지는 빛의 밝기입니다.")]
                public float GlowStrength = .38f;
                [Range(0, 1), Tooltip("중심선에 수직으로 빛이 퍼지는 거리입니다. 안쪽과 바깥쪽 폭에 각각 비례합니다.")]
                public float GlowRange = .75f;
                [Range(.1f, 16)] public float FillFalloff = 1.6f;
                public CapturedStyle() { GlowFalloff = 3; }
            }

            [System.Serializable]
            internal sealed class AvailableStyle : AccessStyle
            {
                public bool SeparateOuterPlacement;
                [Range(-1, 1), Tooltip("미해금 쪽 파란선 위치. 음수일수록 잠금 구역 안쪽으로 이동합니다.")]
                public float OuterLinePlacement;
            }

            [System.Serializable]
            internal class AccessStyle : LineStyle
            {
                [Min(.01f), Tooltip("빛과 중심선을 그리는 전체 폭 (월드 단위)")] public float BandWidth;
                [Range(0, 1)] public float LinePlacement;
                [Range(0, 4), Tooltip("0 keeps the full segment. Larger values shorten open ends.")]
                public float CornerGap = 1;
                [Range(0, 1)] public float EndFadeLength;
                [Range(.1f, 16)] public float EndFalloff = 1;
                [Range(0, 1)] public float CoreOpacity = .78f;
                [Range(0, 2)] public float GlowStrength = .23f;

                internal Vector4 Shape => new(StrokeWidth, 0, EndFadeLength, EndFalloff);
                internal Vector4 Light => new(SweepSpeed, SweepStrength, SweepLength, GlowFalloff);
                internal Vector4 Opacity => new(CoreOpacity, GlowStrength, 0, 0);
            }

            // 기존 프로필의 공용 값을 최초 로드 때만 각 선에 복사합니다.
            [SerializeField, HideInInspector] private bool separated;
            [SerializeField, HideInInspector] private bool ShowCaptured = true;
            [SerializeField, HideInInspector] private bool ShowAvailable = true;
            [SerializeField, HideInInspector] private bool ShowLocked = true;
            [SerializeField, HideInInspector] private Vector2 PositionOffset;
            [SerializeField, HideInInspector] private float CapturedInsideWidth = 2.4f;
            [SerializeField, HideInInspector] private float CapturedOutsideWidth = 1.7f;
            [SerializeField, HideInInspector] private float AvailableWidth = 1.23f;
            [SerializeField, HideInInspector] private float LockedWidth = 1.02f;
            [SerializeField, HideInInspector] private Color CapturedLineColor = new Color(.32f, .94f, .69f, 1f);
            [SerializeField, HideInInspector] private Color AvailableLineColor = new Color(.35f, .78f, 1f, 1f);
            [SerializeField, HideInInspector] private Color LockedLineColor = new Color(1f, .68f, .28f, 1f);
            [SerializeField, HideInInspector] private float CapturedStrokeWidth = .039f;
            [SerializeField, HideInInspector] private float AccessStrokeWidth = .065f;
            [SerializeField, HideInInspector] private float AccessLinePlacement = .48f;
            [SerializeField, HideInInspector] private float AccessEndFadeStart = .83f;
            [SerializeField, HideInInspector] private float SweepSpeed = 1.6f;
            [SerializeField, HideInInspector] private float SweepStrength = .44f;
            [SerializeField, HideInInspector] private CapturedSweepPath CapturedSweepMode;
            [SerializeField, HideInInspector] private Vector2 CapturedSweepDirection = new Vector2(.39f, .31f);
            [SerializeField, HideInInspector] private Vector2 AvailableSweepDirection = new Vector2(.39f, .31f);
            [SerializeField, HideInInspector] private Vector2 LockedSweepDirection = new Vector2(.39f, .31f);

            internal void Upgrade()
            {
                if (separated) return;
                Copy(Captured, ShowCaptured, CapturedLineColor, CapturedSweepDirection, CapturedStrokeWidth);
                Captured.InsideWidth = CapturedInsideWidth;
                Captured.OutsideWidth = CapturedOutsideWidth;
                Captured.SweepMode = CapturedSweepMode;
                Copy(Available, ShowAvailable, AvailableLineColor, AvailableSweepDirection, AccessStrokeWidth);
                Copy(Locked, ShowLocked, LockedLineColor, LockedSweepDirection, AccessStrokeWidth);
                Available.BandWidth = AvailableWidth;
                Locked.BandWidth = LockedWidth;
                Available.LinePlacement = Locked.LinePlacement = AccessLinePlacement;
                Available.EndFadeLength = Locked.EndFadeLength = 1 - AccessEndFadeStart;
                separated = true;
            }

            private void Copy(LineStyle line, bool visible, Color color, Vector2 direction, float stroke)
            {
                line.Visible = visible;
                line.LineColor = color;
                line.PositionOffset = PositionOffset;
                line.StrokeWidth = stroke;
                line.SweepDirection = direction;
                line.SweepSpeed = SweepSpeed;
                line.SweepStrength = SweepStrength;
            }

            internal void Apply(Material material)
            {
                material.SetColor("_GroundCapturedColor", Captured.LineColor);
                material.SetColor("_GroundAvailableColor", Available.LineColor);
                material.SetColor("_GroundLockedColor", Locked.LineColor);
                material.SetVector("_CapturedGlow", new Vector4(Captured.GlowStrength, Captured.GlowRange, 0, 0));
                material.SetVector("_GroundStroke", new Vector4(Captured.StrokeWidth, Captured.GlowFalloff, Captured.FillFalloff, 0));
                material.SetVector("_GroundSweep", new Vector4(Captured.SweepSpeed, Captured.SweepStrength, Captured.SweepLength, 0));
                material.SetVector("_GroundCapturedSweep", new Vector4(Captured.SweepDirection.x, Captured.SweepDirection.y, (float)Captured.SweepMode, 0));
                material.SetVector("_GroundAccessSweepDirections", new Vector4(Available.SweepDirection.x, Available.SweepDirection.y, Locked.SweepDirection.x, Locked.SweepDirection.y));
                material.SetVector("_GroundVisibility", new Vector4(Captured.Visible ? 1 : 0, Available.Visible ? 1 : 0, Locked.Visible ? 1 : 0, 0));
                material.SetVector("_AvailableShape", Available.Shape);
                material.SetVector("_LockedShape", Locked.Shape);
                material.SetVector("_AvailableLight", Available.Light);
                material.SetVector("_LockedLight", Locked.Light);
                material.SetVector("_AvailableOpacity", Available.Opacity);
                material.SetVector("_LockedOpacity", Locked.Opacity);
            }
        }

        private void OnEnable() => groundBoundaries?.Upgrade();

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
            groundBoundaries?.Upgrade();
            shorelineOffset += positionOffset;
            positionOffset = Vector2.zero;
            shoreInset = ShoreInset;
            Interlocked.Increment(ref revision);
        }
    }
}
