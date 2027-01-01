using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    // 17px 기준 도안. 작은 버튼과 큰 제목에서 같은 픽셀 간격을 유지합니다.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SosGlyph : MaskableGraphic
    {
        public enum Shape { Radio, Mail, Friends, Helmet, Arrow, Close, Link }
        public Shape Symbol;
        public bool Animate;

        private static readonly string[][] Art =
        {
            new[] {
                "     o     o     ","    o       o    ","   o  i   i  o   ","  o  i     i  o  ",
                "  o i   +   i o  "," o  i  +++  i  o "," o  i  +++  i  o "," o  i   +   i  o ",
                "  o i   +   i o  ","  o  i  +  i  o  ","   o  i + i  o   ","    o  +++  o    ",
                "     o + + o     ","      +++++      ","      +   +      ","     +++++++     " },
            new[] {
                "             +   ","             +   ","  ######## +++++ ",
                "  #       #  +   ","  ##     #   +   ","  # #   #     #  ","  #  # #      #  ",
                "  #   #       #  ","  #           #  ","  #############  " },
            new[] {
                "          ++++   ","         ++++++  ","   ##### +    +  ","  #######++++++  ",
                " ##     ##++++   "," ##     ##       "," #########+++++  ","  #######+++++++ ",
                "    ###   ++++++ ","  #######        "," #########       ","###########      " },
            new[] {
                "     xxxxxxx     ","   xx#######xx   ","  x###########x  ","  x##xxxxxxx##x  ",
                " xx#x++xxxxx#xxx "," x#xx+xxxxxxx#xx "," x#xxxxxxxxxxx#x "," x#xxxxxxxxxxx#x ",
                " x#xxxxxxxxxxx#x "," xx#xxxxxxxxx#xx ","  x##xxxxxxx##x  ","   xx#######xx   ",
                "     xx+++xx     ","       xxx       " },
            new[] {" #   # ","  #   #","   #   #","    #   #","   #   #","  #   #"," #   # "},
            new[] {"##    ##"," ##  ## ","  ####  ","   ##   ","  ####  "," ##  ## ","##    ##"},
            new[] {
                "       lll       ","      lllll      ","   lllll lllll   ","   l  lllll  l   ",
                "   l   lll   l   ","   l         l   ","  ###       ###  "," #xxx#     #xxx# ",
                " #xxx#     #xxx# ","  ###       ###  ","                 "," #####     ##### ",
                "#######   #######","##   ##   ##   ##" }
        };

        private int _phase;
        private float _age;
        private void Update()
        {
            if (!Animate || Symbol != Shape.Radio && Symbol != Shape.Link) return;
            // 송신은 안쪽부터 반복하고 합류는 두 대원 사이의 신호가 만난 뒤 멈춥니다.
            if (Symbol == Shape.Link && _phase >= 10) return;
            _age += Time.unscaledDeltaTime;
            int phase = Symbol == Shape.Link ? (int)(_age * 16) : (int)(_age * 8) % 12;
            if (_phase == phase) return;
            _phase = phase;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var rows = Art[(int)Symbol];
            Rect area = rectTransform.rect;
            bool small = Symbol is Shape.Arrow or Shape.Close;
            float step = Mathf.Min(area.width, area.height) / (small ? 10 : 17);
            for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                char pixel = rows[y][x];
                if (pixel == ' ') continue;
                Color ink = pixel == 'x' ? MissionUiArt.Ink : pixel == '#' ? color : new Color32(144, 222, 212, 255);
                if (Animate)
                {
                    if (pixel == 'i' && _phase < 2) ink.a = .32f;
                    if (pixel == 'o' && (_phase < 4 || _phase >= 10)) ink.a = .18f;
                    if (pixel == 'l' && _phase < 9 - Mathf.Abs(x - 8) - Mathf.Max(0, y - 2)) ink.a = .15f;
                }
                float left = area.center.x + (x - (small ? 4.5f : 8.5f)) * step;
                float top = area.center.y + (rows.Length * .5f - y) * step;
                int i = mesh.currentVertCount;
                mesh.AddVert(new Vector2(left, top), ink, Vector2.zero);
                mesh.AddVert(new Vector2(left + step, top), ink, Vector2.zero);
                mesh.AddVert(new Vector2(left + step, top - step), ink, Vector2.zero);
                mesh.AddVert(new Vector2(left, top - step), ink, Vector2.zero);
                mesh.AddTriangle(i, i+1, i+2);
                mesh.AddTriangle(i+2, i+3, i);
            }
        }
    }
}
