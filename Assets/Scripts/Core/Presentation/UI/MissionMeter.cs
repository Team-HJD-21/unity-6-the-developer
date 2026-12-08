using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>눈금을 고정한 채 실제 비율을 셀 안까지 채우는 HUD 미터입니다.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MissionMeter : MaskableGraphic
    {
        private static readonly Color Recess = new Color32(16, 28, 34, 255);
        private static readonly Color Empty = new Color32(45, 62, 68, 255);
        private float _low, _high, _trail, _shield;
        private int _cells = 8;

        public static MissionMeter Mount(RectTransform parent)
        {
            var go = new GameObject("Meter cells", typeof(RectTransform), typeof(CanvasRenderer), typeof(MissionMeter));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var meter = go.GetComponent<MissionMeter>();
            meter.raycastTarget = false;
            return meter;
        }

        public void Set(float ratio, Color tone, int cells = 8, float trail = 0f, float shield = 0f) =>
            SetRange(0, ratio, tone, cells, trail, shield);

        public void SetRange(float low, float high, Color tone, int cells = 8, float trail = 0f, float shield = 0f)
        {
            low = Mathf.Clamp01(float.IsFinite(low) ? low : 0);
            high = Mathf.Clamp(float.IsFinite(high) ? high : 0, low, 1);
            trail = Mathf.Max(high, Mathf.Clamp01(float.IsFinite(trail) ? trail : high));
            shield = Mathf.Max(high, Mathf.Clamp01(float.IsFinite(shield) ? shield : high));
            cells = Mathf.Max(1, cells);
            if (_low == low && _high == high && _trail == trail && _shield == shield && color == tone && _cells == cells) return;
            _low = low; _high = high; _trail = trail; _shield = shield; _cells = cells;
            color = tone;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rect = GetPixelAdjustedRect();
            if (rect.width <= 3 || rect.height <= 2) return;
            AddQuad(mesh, rect.xMin, rect.yMin, rect.xMax, rect.yMax, Recess);
            float left = rect.xMin + 1, right = rect.xMax - 1;
            float bottom = rect.yMin + 1, top = rect.yMax - 1;
            float span = (right - left) / _cells;
            float gap = Mathf.Min(2, span * .18f);
            float filledStart = Mathf.Lerp(left, right, _low);
            float filledEnd = Mathf.Lerp(left, right, _high);
            float trailEnd = Mathf.Lerp(left, right, _trail);
            float shieldEnd = Mathf.Lerp(left, right, _shield);
            Color rim = Color.Lerp(Empty, Color.white, .14f);
            Color sheen = Color.Lerp(color, Color.white, .25f);
            Color trailTone = Color.Lerp(color, Empty, .55f);

            for (int i = 0; i < _cells; i++)
            {
                float x = left + span * i;
                float end = x + span - gap;
                AddQuad(mesh, x, bottom, end, top, Empty);
                AddQuad(mesh, x, top - 1, end, top, rim);
                AddQuad(mesh, Mathf.Max(x, filledEnd), bottom, Mathf.Min(end, trailEnd), top, trailTone);
                AddQuad(mesh, Mathf.Max(x, filledEnd), bottom, Mathf.Min(end, shieldEnd), top, new Color32(125, 198, 235, 255));
                float fillMin = Mathf.Max(x, filledStart), fillMax = Mathf.Min(end, filledEnd);
                AddQuad(mesh, fillMin, bottom, fillMax, top, color);
                AddQuad(mesh, fillMin, top - 1, fillMax, top, sheen);
            }
        }

        private static void AddQuad(VertexHelper mesh, float left, float bottom, float right, float top, Color tone)
        {
            if (right <= left || top <= bottom) return;
            int index = mesh.currentVertCount;
            mesh.AddVert(new Vector2(left, bottom), tone, Vector2.zero);
            mesh.AddVert(new Vector2(left, top), tone, Vector2.zero);
            mesh.AddVert(new Vector2(right, top), tone, Vector2.zero);
            mesh.AddVert(new Vector2(right, bottom), tone, Vector2.zero);
            mesh.AddTriangle(index, index + 1, index + 2);
            mesh.AddTriangle(index, index + 2, index + 3);
        }
    }
}
