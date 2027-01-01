using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>타이틀은 별을 남긴 채 글자 뒤만 어둡게 합니다. 우주선에서는 투명한 입력 차단 면입니다.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SosBackdrop : MaskableGraphic
    {
        private bool _hub;

        internal void Configure(bool hub)
        {
            _hub = hub;
            canvasRenderer.cullTransparentMesh = false;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var screen = rectTransform.rect;
            for (int i = 0; i <= 16; i++)
            {
                float u = i / 16f;
                float x = Mathf.Lerp(screen.xMin, screen.xMax, u);
                float opacity = _hub ? 0 : Mathf.SmoothStep(.77f, .02f, Mathf.InverseLerp(.34f, .74f, u));
                Color shade = new Color(.012f, .035f, .058f, opacity);
                mesh.AddVert(new Vector3(x, screen.yMin), shade, Vector2.zero);
                mesh.AddVert(new Vector3(x, screen.yMax), shade, Vector2.zero);
                int v = i * 2;
                if (v == 0) continue;
                mesh.AddTriangle(v - 2, v - 1, v);
                mesh.AddTriangle(v - 1, v + 1, v);
            }
        }
    }
}
