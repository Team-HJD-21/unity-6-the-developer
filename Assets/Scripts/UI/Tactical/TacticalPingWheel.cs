using TeamHJD.Game.Bootstrap.SceneComposition;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>커서를 가로채지 않는 핑 선택기. 눌렀던 전장 좌표는 컨트롤러에서 유지합니다.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TacticalPingWheel : MaskableGraphic
{
    private static readonly Vector2 Attack = new(0, 64);
    private static readonly Vector2 Defend = new(-56, -32);
    private static readonly Vector2 Retreat = new(56, -32);
    private TextMeshProUGUI _caption;
    private float _appear;
    internal TeamPingKind Selected { get; private set; }

    internal static TacticalPingWheel Create(TacticalHudView view, TacticalHudStyle style)
    {
        var root = new GameObject("Ping wheel", typeof(RectTransform), typeof(Canvas), typeof(TacticalPingWheel));
        var wheel = root.GetComponent<TacticalPingWheel>();
        wheel.rectTransform.SetParent(view.transform, false);
        wheel.rectTransform.sizeDelta = new Vector2(200, 200);
        wheel.raycastTarget = false;
        var layer = root.GetComponent<Canvas>();
        layer.overrideSorting = true;
        layer.sortingOrder = 35;

        var label = new GameObject("Selected intent", typeof(RectTransform), typeof(TextMeshProUGUI))
            .GetComponent<TextMeshProUGUI>();
        label.rectTransform.SetParent(wheel.rectTransform, false);
        label.rectTransform.anchoredPosition = new Vector2(0, -76);
        label.rectTransform.sizeDelta = new Vector2(82, 29);
        label.raycastTarget = false;
        label.font = style.Common.LabelFont;
        label.color = style.Common.Text;
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 19;
        wheel._caption = label;
        return wheel;
    }

    // 가장자리에서 메뉴를 안으로 밀더라도 가만히 누른 경우에는 위치 핑을 유지합니다.
    internal static TeamPingKind Pick(Vector2 fromPress, Vector2 fromWheel)
    {
        if (fromPress.sqrMagnitude < 10 * 10 || fromWheel.sqrMagnitude < 26 * 26)
            return TeamPingKind.Location;
        float left = Vector2.Dot(fromWheel, Defend);
        float right = Vector2.Dot(fromWheel, Retreat);
        if (Vector2.Dot(fromWheel, Attack) >= Mathf.Max(left, right)) return TeamPingKind.Attack;
        return left > right ? TeamPingKind.Defend : TeamPingKind.Retreat;
    }

    internal void Show(Vector2 press, Vector2 pointer, float scale, float progress)
    {
        var parent = (RectTransform)rectTransform.parent;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, press, null, out var start);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, pointer, null, out var point);
        Rect bounds = parent.rect;
        float margin = 100 * scale;
        Vector2 center = new(Mathf.Clamp(start.x, bounds.xMin + margin, bounds.xMax - margin),
            Mathf.Clamp(start.y, bounds.yMin + margin, bounds.yMax - margin));
        rectTransform.localPosition = center;
        rectTransform.localScale = Vector3.one * scale;
        Selected = Pick((point - start) / scale, (point - center) / scale);
        _caption.text = Selected switch
        {
            TeamPingKind.Attack => "공격",
            TeamPingKind.Defend => "방어",
            TeamPingKind.Retreat => "후퇴",
            _ => "위치"
        };
        _appear = 1 - (1 - progress) * (1 - progress);
        gameObject.SetActive(true);
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        Color shadow = new Color32(11, 20, 23, 247);
        Color gold = new Color32(214, 191, 124, 255);
        DrawPad(Vector2.zero, TeamPingKind.Location);
        DrawPad(Attack, TeamPingKind.Attack);
        DrawPad(Defend, TeamPingKind.Defend);
        DrawPad(Retreat, TeamPingKind.Retreat);
        Plate(new Vector2(0, -76), 31, 14, shadow);

        void DrawPad(Vector2 offset, TeamPingKind kind)
        {
            bool focus = Selected == kind;
            Vector2 center = offset * Mathf.Lerp(.8f, 1, _appear);
            float r = focus ? 29 : 25;
            Plate(center + Vector2.down * 2, r + 2, r + 2, shadow);
            Plate(center, r, r, focus ? gold : new Color32(81, 104, 107, 255));
            Plate(center, r - (focus ? 2.5f : 1), r - (focus ? 2.5f : 1),
                focus ? new Color32(54, 79, 82, 255) : new Color32(30, 46, 51, 255));
            TacticalPingArt.Draw(mesh, kind, center, focus ? 38 : 32, 1);
        }

        void Plate(Vector2 pos, float width, float height, Color color)
        {
            float x = pos.x, y = pos.y, cut = Mathf.Min(7, height * .32f);
            TacticalPingArt.Quad(mesh, new(x-width+cut,y-height), new(x-width,y-height+cut),
                new(x+width,y-height+cut), new(x+width-cut,y-height), color);
            TacticalPingArt.Quad(mesh, new(x-width,y-height+cut), new(x-width,y+height-cut),
                new(x+width,y+height-cut), new(x+width,y-height+cut), color);
            TacticalPingArt.Quad(mesh, new(x-width,y+height-cut), new(x-width+cut,y+height),
                new(x+width-cut,y+height), new(x+width,y+height-cut), color);
        }
    }
}
