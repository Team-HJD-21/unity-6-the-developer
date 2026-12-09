using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;
using Node = TeamHJD.Game.FieldTurrets.FieldTurretResearchNode;
using Purchase = TeamHJD.Game.FieldTurrets.FieldTurretResearchPurchaseResult;

namespace TeamHJD.Game.Debugging
{
    public sealed partial class FieldTurretTestController
    {
        private const int StartingResearchTokens = 108;
        private const int LastResearchStage = 8;
        private const float ResearchWidth = 904;
        private const float ResearchHeight = 544;
        private static readonly string[] ResearchTabs = { "CU · 공통", "캐논", "미사일", "레이저", "테슬라" };
        private static readonly Color32 ResearchBackground = new(14, 23, 32, 255);
        private static readonly Color32 ResearchSurface = new(21, 34, 46, 255);
        private static readonly Color32 ResearchCard = new(29, 46, 60, 255);
        private static readonly Color32 ResearchBorder = new(60, 81, 99, 255);
        private static readonly Color32 ResearchMuted = new(160, 179, 195, 255);
        private static readonly Color32 ResearchCyan = new(116, 215, 226, 255);
        private static readonly Color32 ResearchGold = new(242, 204, 129, 255);

        private bool _researchVisible;
        private int _testStage = 1;
        private bool _testCampaignCompleted;
        private Vector2 _researchScroll;
        private int _researchTokens = StartingResearchTokens;
        private int _researchTab;
        private Node _selectedResearch = Node.AuxiliaryCapacitor;
        private string _researchFeedback;
        private ControlUnitHealth _researchUnit;
        private Font _researchFont;
        private GUIStyle _researchTitle, _researchHeading, _researchLabel, _researchDetail, _researchCentered;

        private FieldTurretResearchProgress CurrentResearch => _turretController?.Research ?? FieldTurretResearchProgress.Empty;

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
            FillResearchRect(new Rect(1, 1, ResearchWidth - 2, 4), ResearchCyan);
            GUI.Label(new Rect(22, 13, 270, 40), "터렛 연구", _researchTitle);
            FillResearchRect(new Rect(695, 20, 124, 28), ResearchSurface);
            ResearchText(new Rect(695, 20, 124, 28), $"테스트 토큰  {_researchTokens}", _researchCentered, ResearchGold);
            if (DrawResearchButton(new Rect(828, 20, 56, 28), "닫기", ResearchSurface)) _researchVisible = false;

            DrawResearchToolbar();
            DrawResearchGraph();
            DrawResearchDetails();
            DrawResearchReadout();
        }

        private void DrawResearchToolbar()
        {
            string stageButton = _testCampaignCompleted ? "Stage 8 완료됨" : $"Stage {_testStage} 완료";
            if (DrawResearchButton(new Rect(22, 61, 186, 31), stageButton, ResearchCard, !_testCampaignCompleted))
                CompleteResearchStage();
            ResearchText(new Rect(222, 61, 548, 31), $"현재 Stage {_testStage}  ·  이번에 열린 연구 단계 {CountStageUnlocks()}개",
                _researchLabel, ResearchMuted);
            if (DrawResearchButton(new Rect(794, 61, 90, 31), "초기화", ResearchSurface)) ResetResearch();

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

        private void CompleteResearchStage()
        {
            if (_testStage >= LastResearchStage)
            {
                _testCampaignCompleted = true;
                _researchFeedback = "Stage 8 완료. 연구는 계속 확인할 수 있어.";
                return;
            }
            _testStage++;
            _researchFeedback = _testStage == LastResearchStage
                ? "Stage 8에 진입했어. 이전에 열린 연구를 계속 구매할 수 있어."
                : $"Stage {_testStage} 진입 · 연구 {CountStageUnlocks()}단계 개방";
        }

        private int CountStageUnlocks()
        {
            int count = 0;
            foreach (var node in FieldTurretResearchCatalog.Default.Nodes)
                count += node.GetRankLimit(_testStage) - node.GetRankLimit(_testStage - 1);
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
            var progress = CurrentResearch;
            int rank = progress.GetRank(node);
            int limit = FieldTurretResearchProgress.GetRankLimit(node, _testStage);
            var status = progress.GetPurchaseStatus(node, _testStage, _researchTokens);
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
            var progress = CurrentResearch;
            var status = progress.GetPurchaseStatus(node, _testStage, _researchTokens);
            int rank = progress.GetRank(node);
            int cap = FieldTurretResearchProgress.GetRankLimit(node, _testStage);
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
            GUI.Label(new Rect(602, 340, 254, 38), CurrentResearchStat(node), _researchDetail);
            var actionLabel = status == Purchase.Purchased
                ? $"{rank + 1}단계 구매  ·  {FieldTurretResearchProgress.GetTokenCost(node, rank + 1)} 토큰"
                : ResearchStatus(status);
            if (DrawResearchButton(new Rect(592, 397, 274, 39), actionLabel, new Color32(36, 85, 98, 255),
                    status == Purchase.Purchased && _turretController != null))
                BuyResearch(node);
            ResearchText(new Rect(592, 442, 274, 42), _researchFeedback ??
                (_turretController == null ? "씬의 터렛 컨트롤러를 찾을 수 없어." : ""), _researchDetail, ResearchGold);
        }

        private void DrawResearchReadout()
        {
            ControlUnitHealth unit = FindResearchUnit();
            string power = _turretController == null ? "전력 —" :
                $"전력  {_turretController.CurrentPower} / {_turretController.MaximumPower}   ·   기본 {_turretController.BaseMaximumPower}";
            string health = unit == null ? "CU HP —" : $"CU HP  {unit.CurrentHealth} / {unit.MaxHealth}";
            FillResearchRect(new Rect(20, 505, 864, 24), ResearchCard);
            GUI.Label(new Rect(30, 505, 492, 24), power, _researchLabel);
            GUI.Label(new Rect(540, 505, 330, 24), health, _researchLabel);
        }

        private void SelectResearch(Node node)
        {
            _selectedResearch = node;
            _researchFeedback = null;
        }

        private void BuyResearch(Node node)
        {
            var status = CurrentResearch.TryPurchase(node, _testStage, _researchTokens, out var updated, out int balance);
            if (status != Purchase.Purchased)
            {
                _researchFeedback = ResearchStatus(status);
                return;
            }
            if (_turretController == null || !_turretController.TryApplyResearch(updated, FindResearchUnit()))
            {
                _researchFeedback = "적용 실패. CU 연결과 전력 예약을 확인해줘.";
                return;
            }

            _researchTokens = balance;
            _researchFeedback = $"{ResearchName(node)} {updated.GetRank(node)}단계 적용 완료";
        }

        private void ResetResearch()
        {
            if (_turretController != null && !_turretController.TryApplyResearch(null, FindResearchUnit()))
            {
                _researchFeedback = "초기화하려면 먼저 활성 터렛을 꺼줘.";
                return;
            }
            _testStage = 1;
            _testCampaignCompleted = false;
            _researchTab = 0;
            _researchScroll = Vector2.zero;
            _selectedResearch = Node.AuxiliaryCapacitor;
            _researchTokens = StartingResearchTokens;
            _researchFeedback = "연구와 테스트 토큰을 초기화했어.";
        }

        private ControlUnitHealth FindResearchUnit()
        {
            if (_researchUnit != null) return _researchUnit;
            foreach (var unit in FindObjectsByType<ControlUnitHealth>(FindObjectsSortMode.None))
                if (unit.gameObject.scene == gameObject.scene && unit.Definition != null)
                    return _researchUnit = unit;

            return null;
        }

        private string CurrentResearchStat(Node node)
        {
            if (node is Node.AuxiliaryCapacitor or Node.LargeCapacitor)
                return _turretController == null ? "최대 전력 —" : $"최대 전력  {_turretController.BaseMaximumPower} → {_turretController.MaximumPower}";
            if (node is Node.ControlUnitArmor or Node.ControlUnitArmorII or Node.ControlUnitArmorIII)
            {
                ControlUnitHealth unit = FindResearchUnit();
                return unit == null ? "CU 최대 체력 —" : $"CU 최대 체력  {unit.Definition.MaxHealth} → {unit.MaxHealth}";
            }
            if (!FieldTurretResearchProgress.CanApplyEffect(node)) return "테슬라 전투 구현이 연결되면 테스트할 수 있어.";

            var kind = _researchTab switch
            {
                2 => FieldTurretKind.Missile,
                3 => FieldTurretKind.Laser,
                _ => FieldTurretKind.Canon
            };
            FieldTurretBase sample = null;
            foreach (var turret in _turrets)
                if (turret.Kind == kind && turret.Definition != null && (sample == null || turret.Definition.Level < sample.Definition.Level))
                    sample = turret;

            if (sample == null) return "비교할 터렛이 없어.";
            var definition = sample.Definition;
            var research = CurrentResearch;
            return node switch
            {
                Node.CanonDrive => $"회전 속도  {definition.RotationSpeed:0.#} → {research.GetCanonRotationSpeed(definition.RotationSpeed):0.#}",
                Node.MissileTraverse => $"회전 속도  {definition.RotationSpeed:0.#} → {research.GetMissileRotationSpeed(definition.RotationSpeed):0.#}",
                Node.CommonFirepower or Node.LaserOutput => $"공격력  {definition.Damage} → {sample.EffectiveDamage}",
                Node.CommonFrame => $"최대 체력  {definition.MaxHealth} → {sample.MaxHealth}",
                Node.CommonDetection => $"최대 사거리  {definition.Range:0.##} → {sample.EffectiveRange:0.##}",
                Node.PowerRectifier or Node.EfficientPowerGrid => $"가동 비용  {definition.Power} → {sample.EffectivePower}",
                Node.CanonFeed or Node.MissileFireControl => $"발사 빈도  {definition.FireRate:0.##} → {sample.EffectiveFireRate:0.##}",
                Node.CanonHeatSink => $"과열 도달  {definition.OverHeatTime:0.##} → {research.CanonOverheatTime(definition.OverHeatTime):0.##}초",
                Node.CanonCooling => $"냉각 시간  {definition.CoolTime:0.##} → {research.CanonCoolingTime(definition.CoolTime):0.##}초",
                Node.MissileCooling => $"냉각 시간  {definition.CoolTime:0.##} → {research.MissileCoolingTime(definition.CoolTime):0.##}초",
                Node.MissileLaunchCapacity => $"과열 기준  {definition.OverHeatMissileCount} → {research.MissileOverheatCount(definition.OverHeatMissileCount)}발",
                Node.LaserFocusSpeed => $"집중 완료  1.5 → {research.LaserFocusTime:0.##}초",
                Node.LaserFocusAmplification => $"최대 집중 피해  +10% → +{research.LaserMaxFocusBonus:0.##}%",
                Node.LaserFocusRetention => $"차폐 중 집중 유지  {research.LaserFocusGrace:0.##}초",
                _ => ""
            };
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

        private bool DrawResearchButton(Rect rect, string label, Color color, bool available = true)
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
