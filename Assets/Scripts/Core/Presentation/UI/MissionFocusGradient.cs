using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>출격과 결과 화면의 장면 중앙을 얇게 밝혀 주는 입력 없는 면입니다.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MissionFocusGradient : MaskableGraphic
    {
        public static void Mount(RectTransform parent, Color tint)
        {
            if (parent.Find("Mission focus gradient") != null) return;
            var go = new GameObject("Mission focus gradient", typeof(RectTransform), typeof(CanvasRenderer), typeof(MissionFocusGradient));
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var gradient = go.GetComponent<MissionFocusGradient>();
            gradient.color = tint;
            gradient.raycastTarget = false;
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Rect rect = GetPixelAdjustedRect();
            Vector2 center = rect.center + Vector2.right * (rect.width * .12f);
            Vector2 radius = Vector2.Scale(rect.size, new Vector2(.36f, .48f));
            const int sides = 32, rings = 6;
            mesh.AddVert(center, color, Vector2.zero);
            for (int ring = 1; ring <= rings; ring++)
            {
                float progress = ring / (float)rings;
                Color tone = color;
                tone.a *= 1 - Mathf.SmoothStep(0, 1, progress);
                for (int step = 0; step < sides; step++)
                {
                    float angle = step * Mathf.PI * 2 / sides;
                    Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
                    mesh.AddVert(center + Vector2.Scale(direction, radius) * progress, tone, Vector2.zero);
                    int first = 1 + (ring - 1) * sides;
                    int a = first + step, b = first + (step + 1) % sides;
                    if (ring == 1) mesh.AddTriangle(0, a, b);
                    else { mesh.AddTriangle(a - sides, a, b); mesh.AddTriangle(a - sides, b, b - sides); }
                }
            }
        }
    }
}
