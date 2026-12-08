using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>시설 픽토그램 주위에 실제 남은 체력을 그립니다.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MissionHealthRing : MaskableGraphic
    {
        private const int Segments = 32;
        private static readonly Color Empty = new Color32(56, 79, 85, 255);
        private float _fraction;
        private bool _showTrack = true;

        public static MissionHealthRing Mount(RectTransform parent, float size)
        {
            var go = new GameObject("Facility HP", typeof(RectTransform), typeof(CanvasRenderer), typeof(MissionHealthRing));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = Vector2.one * size;
            var view = go.GetComponent<MissionHealthRing>();
            view.raycastTarget = false;
            return view;
        }

        public void Set(float fraction, Color tone, bool showTrack = true)
        {
            fraction = Mathf.Clamp01(fraction);
            if (Mathf.Approximately(_fraction, fraction) && color == tone && _showTrack == showTrack) return;
            _fraction = fraction;
            _showTrack = showTrack;
            color = tone;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = GetPixelAdjustedRect();
            float radius = Mathf.Min(rect.width, rect.height) * .5f;
            if (radius <= 1) return;
            float inner = radius * .79f;
            for (int i = 0; i < Segments; i++)
            {
                float start = (float)i / Segments;
                float end = (float)(i + 1) / Segments;
                if (_showTrack) AddSegment(start, end, Empty);
                AddSegment(start, Mathf.Min(end, _fraction), color);
            }

            void AddSegment(float start, float end, Color tone)
            {
                if (end <= start) return;
                float a = start * Mathf.PI * 2, b = end * Mathf.PI * 2;
                var from = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                var to = new Vector2(Mathf.Sin(b), Mathf.Cos(b));
                int index = mesh.currentVertCount;
                mesh.AddVert(rect.center + from * inner, tone, Vector2.zero);
                mesh.AddVert(rect.center + from * radius, tone, Vector2.zero);
                mesh.AddVert(rect.center + to * radius, tone, Vector2.zero);
                mesh.AddVert(rect.center + to * inner, tone, Vector2.zero);
                mesh.AddTriangle(index, index + 1, index + 2);
                mesh.AddTriangle(index, index + 2, index + 3);
            }
        }
    }
}
