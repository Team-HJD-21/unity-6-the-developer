using UnityEngine;
using UnityEngine.UI;

/// <summary>체력과 실제 피해 잔상을 같은 눈금 위에 표시합니다. 수치/권한은 소유 Controller가 전달합니다.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TacticalHealthGraphic : MaskableGraphic
{
    [Range(0,1)] public float Fraction=1, Trail=1;
    public void Set(float fraction,float trail,Color tone)
    { Fraction=Mathf.Clamp01(fraction);Trail=Mathf.Max(Fraction,Mathf.Clamp01(trail));color=tone;SetVerticesDirty(); }
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();var r=rectTransform.rect;
        void Quad(float x,float y,float xx,float yy,Color c)
        {
            int i=vh.currentVertCount;vh.AddVert(new Vector2(x,y),c,Vector2.zero);vh.AddVert(new Vector2(x,yy),c,Vector2.zero);
            vh.AddVert(new Vector2(xx,yy),c,Vector2.zero);vh.AddVert(new Vector2(xx,y),c,Vector2.zero);vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
        }
        if (r.width <= 2 || r.height <= 0) return;
        Quad(r.xMin - 1, r.yMin - 1, r.xMax + 1, r.yMax + 1, new Color32(16, 28, 34, 255));
        Color track = new Color32(48, 65, 69, 255);
        Color sheen = Color.Lerp(color, Color.white, .26f);
        int steps = r.width >= 100 ? 8 : 5;
        for (int i = 0; i < steps; i++)
        {
            float start = r.xMin + r.width * i / steps;
            float end = r.xMin + r.width * (i + 1) / steps - Mathf.Min(1.5f, r.width / steps * .2f);
            float fill = Mathf.Clamp(r.xMin + r.width * Fraction, start, end);
            float trail = Mathf.Clamp(r.xMin + r.width * Trail, fill, end);
            Quad(start, r.yMin, end, r.yMax, track);
            if (trail > fill) Quad(fill, r.yMin, trail, r.yMax, Color.Lerp(color, track, .48f));
            if (fill <= start) continue;
            Quad(start, r.yMin, fill, r.yMax, color);
            Quad(start, r.yMax - Mathf.Min(1, r.height * .3f), fill, r.yMax, sheen);
        }
    }
}
