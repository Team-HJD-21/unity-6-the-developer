using System;
using UnityEngine;
using Node = TeamHJD.Game.FieldTurrets.FieldTurretResearchNode;
using Purchase = TeamHJD.Game.FieldTurrets.FieldTurretResearchPurchaseResult;

namespace TeamHJD.Game.FieldTurrets
{
    [DisallowMultipleComponent]
    public sealed class FieldTurretResearchPanel : MonoBehaviour
    {
        private const float ResearchWidth = 904;
        private const float ResearchHeight = 544;
        private static readonly string[] ResearchTabs = { "CU · 공통", "캐논", "미사일", "레이저", "테슬라" };
        private static readonly Color32 ResearchBackground = new(14, 23, 32, 255);
        internal static readonly Color32 ResearchSurface = new(21, 34, 46, 255);
        internal static readonly Color32 ResearchCard = new(29, 46, 60, 255);
        private static readonly Color32 ResearchBorder = new(60, 81, 99, 255);
        private static readonly Color32 ResearchMuted = new(160, 179, 195, 255);
        private static readonly Color32 ResearchCyan = new(116, 215, 226, 255);
        private static readonly Color32 ResearchGold = new(242, 204, 129, 255);

        private FieldTurretResearchSession _session;
        private Vector2 _researchScroll;
        private int _researchTab;
        private Node _selectedResearch = Node.AuxiliaryCapacitor;
        internal string Feedback { get; set; }
        private Font _researchFont;
        private GUIStyle _researchTitle, _researchHeading, _researchLabel, _researchDetail, _researchCentered;

        internal Action DrawTestControls;
        internal Func<Node, int, string> TestStat;
        internal Func<string> TestReadout;
        public bool IsOpen => _session != null;
        public event Action Closed;

        public void Open(FieldTurretResearchSession session)
        {
            _session = session ?? throw new ArgumentNullException(nameof(session));
            _researchTab = 0;
            _researchScroll = Vector2.zero;
            SelectResearch(Node.AuxiliaryCapacitor);
        }

        public void Close()
        {
            if (!IsOpen) return;
            _session = null;
            Closed?.Invoke();
        }

        private void OnDisable()
        {
            Close();
            ReleaseResearchFont();
        }

        private void OnGUI()
        {
            if (!IsOpen) return;
            var matrix = GUI.matrix;
            int depth = GUI.depth;
            try
            {
                GUI.depth = -100;
                DrawResearchWindow();
            }
            finally
            {
                GUI.matrix = matrix;
                GUI.depth = depth;
            }
        }

        private void DrawResearchWindow()
        {
            EnsureResearchStyles();
            GUI.matrix = Matrix4x4.identity;
            FillResearchRect(new Rect(0, 0, Screen.width, Screen.height), new Color(0.02f, 0.04f, 0.07f, 0.76f));
            float scale = Mathf.Max(0.1f, Mathf.Min(1.2f, (Screen.width - 20f) / ResearchWidth, (Screen.height - 20f) / ResearchHeight));
            float x = (Screen.width - ResearchWidth * scale) * 0.5f;
            float y = (Screen.height - ResearchHeight * scale) * 0.5f;
            GUI.matrix = Matrix4x4.TRS(new Vector3(x, y, 0f), Quaternion.identity, new Vector3(scale, scale, 1f));
            FillResearchRect(new Rect(0, 0, ResearchWidth, ResearchHeight), ResearchBorder);
            FillResearchRect(new Rect(1, 1, ResearchWidth - 2, ResearchHeight - 2), ResearchBackground);
            GUI.Label(new Rect(22, 13, 270, 40), "터렛 연구", _researchTitle);
            FillResearchRect(new Rect(695, 20, 124, 28), ResearchSurface);
            ResearchText(new Rect(695, 20, 124, 28), $"연구 토큰  {_session.Tokens}", _researchCentered, ResearchGold);
            if (DrawResearchButton(new Rect(828, 20, 56, 28), "닫기", ResearchSurface)) { Close(); return; }

            DrawResearchToolbar();
            DrawResearchGraph();
            DrawResearchDetails();
            DrawResearchReadout();
        }

        private void DrawResearchToolbar()
        {
            DrawTestControls?.Invoke();
            ResearchText(new Rect(222, 61, 548, 31), $"현재 Stage {_session.UnlockedStage}  ·  이번에 열린 연구 단계 {CountStageUnlocks()}개",
                _researchLabel, ResearchMuted);

            for (int i = 0; i < ResearchTabs.Length; i++)
            {
                var tab = new Rect(22 + i * 108, 106, 100, 31);
                if (DrawResearchButton(tab, ResearchTabs[i], i == _researchTab ? ResearchCard : ResearchSurface) && i != _researchTab)
                {
                    _researchTab = i;
                    _researchScroll = Vector2.zero;
                    foreach (var definition in FieldTurretResearchCatalog.Default.Nodes)
                    {
                        if (!OnResearchTab(definition)) continue;
                        SelectResearch(definition.Node);
                        break;
                    }
                }
                if (i == _researchTab) FillResearchRect(new Rect(tab.x, tab.yMax - 2, tab.width, 2), ResearchCyan);
            }
        }

        private int CountStageUnlocks()
        {
            int count = 0;
            foreach (var node in FieldTurretResearchCatalog.Default.Nodes)
                count += node.GetRankLimit(_session.UnlockedStage) - node.GetRankLimit(_session.UnlockedStage - 1);
            return count;
        }

        private bool OnResearchTab(FieldTurretResearchNodeDefinition definition)
        {
            string id = definition.Id;
            return _researchTab switch
            {
                0 => id.StartsWith("CU_", System.StringComparison.Ordinal) || id.StartsWith("ALL_", System.StringComparison.Ordinal),
                1 => id.StartsWith("CAN_", System.StringComparison.Ordinal),
                2 => id.StartsWith("MIS_", System.StringComparison.Ordinal),
                3 => id.StartsWith("LAS_", System.StringComparison.Ordinal),
                4 => id.StartsWith("TES_", System.StringComparison.Ordinal),
                _ => false
            };
        }

        private void DrawResearchGraph()
        {
            FillResearchRect(new Rect(20, 144, 542, 350), ResearchSurface);
            GUI.Label(new Rect(38, 151, 500, 26), $"{ResearchTabs[_researchTab]} 연구", _researchHeading);
            int count = 0;
            foreach (var definition in FieldTurretResearchCatalog.Default.Nodes)
                if (OnResearchTab(definition)) count++;

            int rows = (count + 1) / 2;
            var frame = new Rect(30, 183, 523, 303);
            var content = new Rect(0, 0, 504, Mathf.Max(frame.height, rows * 79));
            _researchScroll = GUI.BeginScrollView(frame, _researchScroll, content);
            int index = 0;
            foreach (var definition in FieldTurretResearchCatalog.Default.Nodes)
            {
                if (!OnResearchTab(definition)) continue;
                DrawResearchNode(definition.Node, new Rect(6 + index % 2 * 249, index / 2 * 79, 240, 72));
                index++;
            }
            GUI.EndScrollView();
        }

        private void DrawResearchNode(Node node, Rect rect)
        {
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none)) SelectResearch(node);
            bool selected = node == _selectedResearch;
            var progress = _session.Progress;
            int rank = progress.GetRank(node);
            int limit = FieldTurretResearchProgress.GetRankLimit(node, _session.UnlockedStage);
            var status = progress.GetPurchaseStatus(node, _session.UnlockedStage, _session.Tokens);
            Color edge = selected ? ResearchCyan : rank > 0 ? ResearchGold : ResearchBorder;
            FillResearchRect(rect, edge);
            FillResearchRect(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
                rect.Contains(Event.current.mousePosition) ? new Color32(38, 61, 76, 255) : ResearchCard);
            if (selected) FillResearchRect(new Rect(rect.x, rect.y, 3, rect.height), ResearchCyan);
            GUI.Label(new Rect(rect.x + 12, rect.y + 5, rect.width - 24, 24), ResearchName(node), _researchHeading);
            ResearchText(new Rect(rect.x + 12, rect.y + 29, rect.width - 24, 19), ResearchEffect(node),
                _researchLabel, ResearchMuted);
            ResearchText(new Rect(rect.x + 12, rect.y + 49, rect.width - 24, 17), limit == 0 ? $"Stage {ResearchDefinition(node).GetRank(1).UnlockStage}부터" :
                $"단계 {rank}/{limit}  ·  {ResearchStatus(status)}", _researchLabel, rank > 0 ? ResearchGold : ResearchMuted);
        }

        private void DrawResearchDetails()
        {
            FillResearchRect(new Rect(574, 144, 310, 350), ResearchSurface);
            var node = _selectedResearch;
            var progress = _session.Progress;
            var status = progress.GetPurchaseStatus(node, _session.UnlockedStage, _session.Tokens);
            int rank = progress.GetRank(node);
            int cap = FieldTurretResearchProgress.GetRankLimit(node, _session.UnlockedStage);
            ResearchText(new Rect(592, 161, 274, 26), "선택한 연구", _researchLabel, ResearchCyan);
            GUI.Label(new Rect(592, 187, 274, 40), ResearchName(node), _researchTitle);
            GUI.Label(new Rect(592, 229, 274, 24), ResearchEffect(node), _researchHeading);
            ResearchText(new Rect(592, 263, 274, 24), $"현재 {rank}단계  ·  구간 상한 {cap}단계", _researchLabel, ResearchMuted);
            var prerequisite = ResearchDefinition(node);
            if (rank < prerequisite.MaxRank)
                ResearchText(new Rect(592, 281, 274, 21), $"다음 단계 · Stage {prerequisite.GetRank(rank + 1).UnlockStage}", _researchLabel, ResearchMuted);
            if (prerequisite != null && prerequisite.Prerequisite != null)
                ResearchText(new Rect(592, 304, 274, 27),
                    $"{prerequisite.Prerequisite.DisplayName} {prerequisite.PrerequisiteRank}단계 필요", _researchDetail, ResearchMuted);

            FillResearchRect(new Rect(592, 336, 274, 46), ResearchBackground);
            GUI.Label(new Rect(602, 340, 254, 38), TestStat?.Invoke(node, _researchTab) ?? RankPreview(node), _researchDetail);
            var actionLabel = status == Purchase.Purchased
                ? $"{rank + 1}단계 구매  ·  {FieldTurretResearchProgress.GetTokenCost(node, rank + 1)} 토큰"
                : ResearchStatus(status);
            if (DrawResearchButton(new Rect(592, 397, 274, 39), actionLabel, new Color32(36, 85, 98, 255),
                    status == Purchase.Purchased && _session.CanPurchase))
                BuyResearch(node);
            ResearchText(new Rect(592, 442, 274, 42), Feedback ??
                (!_session.CanPurchase ? "우주선에서 호스트만 구매할 수 있습니다." : ""), _researchDetail, ResearchGold);
        }

        private string RankPreview(Node node)
        {
            var definition = ResearchDefinition(node);
            int rank = _session.Progress.GetRank(node);
            string unit = definition.EffectUnit switch
            {
                FieldTurretResearchEffectUnit.Percent => "%",
                FieldTurretResearchEffectUnit.PercentagePoints => "%p",
                _ => ""
            };
            float current = 0;
            for (int i = 1; i <= rank; i++) current += definition.GetRank(i).EffectValue;
            string text = $"누적 효과  {current:+0.##;-0.##;0}{unit}";
            return rank == definition.MaxRank ? text :
                $"{text} → {current + definition.GetRank(rank + 1).EffectValue:+0.##;-0.##;0}{unit}";
        }

        private void DrawResearchReadout()
        {
            FillResearchRect(new Rect(20, 505, 864, 24), ResearchCard);
            GUI.Label(new Rect(30, 505, 844, 24), TestReadout?.Invoke() ??
                "호스트 캠페인 공통 연구  ·  다음 출격부터 모든 팀원에게 적용", _researchLabel);
        }

        private void SelectResearch(Node node)
        {
            _selectedResearch = node;
            Feedback = null;
        }

        private void BuyResearch(Node node)
        {
            var session = _session;
            bool purchased = session.TryPurchase(node);
            if (_session != session) return;
            Feedback = purchased
                ? $"{ResearchName(node)} {session.Progress.GetRank(node)}단계 구매 완료"
                : "연구를 반영하지 못했습니다. 토큰은 차감되지 않았습니다.";
        }

        private void EnsureResearchStyles()
        {
            if (_researchLabel != null) return;
            _researchFont = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 16);
            _researchLabel = new GUIStyle(GUI.skin.label)
            {
                font = _researchFont != null ? _researchFont : GUI.skin.font,
                fontSize = 14,
                alignment = TextAnchor.MiddleLeft,
                normal = { textColor = Color.white }
            };
            _researchHeading = new GUIStyle(_researchLabel) { fontSize = 16, fontStyle = FontStyle.Bold };
            _researchTitle = new GUIStyle(_researchHeading) { fontSize = 25 };
            _researchDetail = new GUIStyle(_researchLabel) { wordWrap = true };
            _researchCentered = new GUIStyle(_researchLabel) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }

        private void ReleaseResearchFont()
        {
            if (_researchFont != null) Destroy(_researchFont);
            _researchFont = null;
            _researchLabel = null;
        }

        internal bool DrawResearchButton(Rect rect, string label, Color color, bool available = true)
        {
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && available;
            bool pressed = GUI.Button(rect, GUIContent.none, GUIStyle.none);
            GUI.enabled = enabled;
            bool hovered = available && rect.Contains(Event.current.mousePosition);
            FillResearchRect(rect, hovered ? ResearchCyan : ResearchBorder);
            FillResearchRect(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
                !available ? ResearchBackground : hovered ? Color.Lerp(color, ResearchCyan, 0.19f) : color);
            ResearchText(rect, label, _researchCentered, available ? Color.white : ResearchMuted);
            return pressed;
        }

        private static void FillResearchRect(Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private static void ResearchText(Rect rect, string text, GUIStyle style, Color color)
        {
            Color previous = GUI.contentColor;
            GUI.contentColor = color;
            GUI.Label(rect, text, style);
            GUI.contentColor = previous;
        }

        private static string ResearchName(Node node) => ResearchDefinition(node)?.DisplayName ?? "";

        private static string ResearchEffect(Node node) => ResearchDefinition(node)?.EffectDescription ?? "";

        private static FieldTurretResearchNodeDefinition ResearchDefinition(Node node) => FieldTurretResearchCatalog.Default.Find(node);

        private static string ResearchStatus(Purchase result) => result switch
        {
            Purchase.Purchased => "구매 가능",
            Purchase.StageLocked => "아직 열리지 않음",
            Purchase.EffectUnavailable => "테슬라 미구현",
            Purchase.MissingPrerequisite => "선행 연구 필요",
            Purchase.RankLimit => "구간 최대 단계",
            Purchase.InsufficientTokens => "토큰 부족",
            _ => "구매 불가"
        };
    }
}
