using System.Linq;
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static PlayerTerminalUi;
using Purchase = TeamHJD.Game.FieldTurrets.FieldTurretResearchPurchaseResult;

public sealed partial class PlayerSkillTreePanel
{
    private static readonly Color GridInk = new Color32(10, 19, 33, 255);
    private static readonly Color Trace = new Color32(174, 197, 220, 230);
    private Button _turretTab, _buyResearch;
    private RectTransform _researchRoot;
    private FieldTurretResearchSession _session;
    private FieldTurretResearchNodeDefinition _node;
    private TMP_Text _nodeTitle, _nodeRank, _nodeInfo, _nodeGate, _nodeCost;
    private Image _nodeIcon;
    private bool _turretPage, _canResearch;
    private int _selectedRank = 1;
    private readonly Dictionary<(string id, int rank), (Image frame, Image icon, Image[] gauge, Image shade)> _views = new();
    private readonly List<((string id, int rank) from, (string id, int rank) to, Vector2 start, Vector2 end)> _requirements = new();
    private readonly Dictionary<(string id, int rank), (float rail, Vector2 point)> _stageFeeds = new();
    private ResearchPathGlow _pathGlow;

    private static string Roman(int rank) => rank switch { 1 => "I", 2 => "II", 3 => "III", _ => rank.ToString() };

    private static readonly Color NodeEdge = new Color32(153, 180, 204, 255);
    private static readonly Color NodeInk = new Color32(6, 12, 27, 255);
    private Sprite _phosphor;

    private void NodeScreen(Image inset, Color tint)
    {
        if (_phosphor == null)
        {
            const int size = 168;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "Research phosphor", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + .5f) / size - .5f, v = (y + .5f) / size - .5f;
                float glow = Mathf.Exp(-10f * (u * u + v * v));
                bool dot = x % 6 < 3 && y % 6 < 3;
                pixels[y * size + x] = new Color(1, 1, 1, glow * .23f + (dot ? .12f + glow * .31f : 0));
            }
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            _phosphor = Sprite.Create(texture, new Rect(0, 0, size, size), Vector2.one * .5f, 100, 0, SpriteMeshType.FullRect);
        }
        inset.color = NodeInk;
        SurfaceAt(inset.transform, "Phosphor", 0, 0, inset.rectTransform.rect.width, inset.rectTransform.rect.height, tint).sprite = _phosphor;
    }

    private void OnDestroy()
    {
        if (_menuFont != null)
        {
            // 폰트 복제본이 빌려 쓰는 원본 아틀라스와 머티리얼은 TMP가 정리하기 전에 분리합니다.
            _menuFont.atlasTextures = System.Array.Empty<Texture2D>();
            _menuFont.material = null;
            Destroy(_menuFont);
        }
        // 런타임에 생성한 보조 폰트의 아틀라스와 머티리얼은 TMP가 함께 정리합니다.
        if (_extraHangul != null) Destroy(_extraHangul);
        if (_phosphor == null) return;
        Destroy(_phosphor.texture);
        Destroy(_phosphor);
    }

    private static Color SkillTint(SkillCard card) => card.Passive switch
    {
        PlayerPassiveSkill.SniperTrait => new Color32(179, 123, 255, 255),
        PlayerPassiveSkill.DefaultGunTrait => Gold,
        PlayerPassiveSkill.CryoTrait => Ready,
        _ => card.Skill switch
        {
            PlayerSkillId.PlayerTurret or PlayerSkillId.AttackDrone => Learned,
            PlayerSkillId.Bomb or PlayerSkillId.PrecisionShot or PlayerSkillId.DualWield => Gold,
            PlayerSkillId.OrbitalStrike or PlayerSkillId.Portal => new Color32(179, 123, 255, 255),
            PlayerSkillId.FocusedBarrage or PlayerSkillId.LureBeacon => new Color32(255, 103, 115, 255),
            _ => Ready
        }
    };

    private static Image[] RankGauge(Transform frame, int count)
    {
        if (count <= 1) return System.Array.Empty<Image>();
        var slots = new Image[count];
        float pitch = 150f / count;
        for (int i = 0; i < count; i++)
        {
            float width = pitch - 5;
            var slot = SurfaceAt(frame, "Rank " + (i + 1), 15.5f + pitch * i, 150, width, 12, new Color32(66, 86, 107, 255));
            var glow = SurfaceAt(slot.transform, "Amber Glow", -1, -4, width + 2, 20, new Color32(255, 138, 16, 38));
            SurfaceAt(glow.transform, "Halo", 1, 2, width, 16, new Color32(255, 156, 20, 84));
            SurfaceAt(glow.transform, "Core", 1, 5, width, 10, new Color32(255, 228, 94, 255));
            SurfaceAt(glow.transform, "Highlight", 2, 6, width - 2, 3, new Color32(255, 249, 184, 255));
            glow.gameObject.SetActive(false);
            slots[i] = slot;
        }
        return slots;
    }

    private static void FillGauge(Image[] slots, int rank)
    {
        for (int i = 0; i < slots.Length; i++)
        {
            slots[i].color = i < rank ? new Color32(255, 157, 27, 255) : new Color32(66, 86, 107, 255);
            slots[i].transform.GetChild(0).gameObject.SetActive(i < rank);
        }
    }

    private SkillMenuArt _art;
    private TMP_FontAsset _menuFont, _extraHangul;
    private SkillMenuArt Art => _art != null ? _art : _art = Resources.Load<SkillMenuArt>("SkillMenuArt/Palette");
    private Sprite Glyph(string id) => Art.Icon(id);

    private TMP_FontAsset MenuFont
    {
        get
        {
            if (_menuFont != null) return _menuFont;
            _menuFont = Instantiate(Art.gravity);
            _extraHangul = TMP_FontAsset.CreateFontAsset(Art.hangul);
            _menuFont.fallbackFontAssetTable = new List<TMP_FontAsset> { Art.mulmaru, _extraHangul };
            return _menuFont;
        }
    }

    private ScrollRect _turretScroll;

    private static ScrollRect TreeViewport(RectTransform graph, float x, float y, float height, ScrollRect scroll = null, float viewportWidth = 0)
    {
        float width = graph.rect.width;
        if (scroll == null)
        {
            float visible = viewportWidth > 0 ? viewportWidth : width;
            var host = SurfaceAt(graph.parent, graph.name + " Pan", x, y, visible, height, GridInk);
            scroll = host.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = SurfaceAt(host.transform, "Viewport", 0, 0, visible, height, GridInk).rectTransform;
            scroll.viewport.gameObject.AddComponent<RectMask2D>();
        }
        Grid(scroll.viewport, scroll.viewport.rect.width, height);
        const float padding = 190;
        var content = SurfaceAt(scroll.viewport, "Canvas", -padding, 0, width + padding * 2, graph.rect.height, Color.clear);
        scroll.content = content.rectTransform;
        scroll.content.pivot = Vector2.one * .5f;
        graph.SetParent(scroll.content, false);
        Box(graph, padding, 0, width, graph.rect.height);
        graph.GetComponent<Image>().color = Color.clear;
        scroll.viewport.gameObject.AddComponent<SkillTreePan>().Bind(scroll);
        return scroll;
    }

    private static void ResetView(ScrollRect scroll)
    {
        if (scroll == null) return;
        scroll.StopMovement();
        if (scroll.viewport.TryGetComponent<SkillTreePan>(out var pan)) pan.ResetZoom();
        else scroll.verticalNormalizedPosition = 1;
    }

    private static void Grid(Transform parent, float width, float height)
    {
        var tint = new Color32(92, 135, 164, 24);
        for (int x = 32; x < width; x += 64) SurfaceAt(parent, "Grid X", x, 0, 1, height, tint);
        for (int y = 32; y < height; y += 64) SurfaceAt(parent, "Grid Y", 0, y, width, 1, tint);
    }

    private readonly Dictionary<PlayerSkillId, int> _menuOrder = new();

    private void PlayerGraph()
    {
        _map.localScale = Vector3.one * MenuScale;
        Grid(_map, _map.rect.width, _map.rect.height);
        for (int i = 0; i < 3; i++)
            EquipmentRow(_map, i * 286 + 22, 1490);
        _menuOrder.Clear();
        foreach (var id in PlayerSkillDescriptions.ActiveRows.SelectMany(group => group.Skills)
                     .OrderBy(id => PlayerSkillResearch.UnlockRequirement(id).Stage)
                     .ThenBy(id => PlayerSkillResearch.UnlockRequirement(id).Level))
            _menuOrder.Add(id, _menuOrder.Count);
    }

    private void OpenTurrets()
    {
        if (!IsOpen || _turretPage || _owner == null || _owner.Research == null) return;
        GameInput.TryConsumePrimaryPointerPress();
        ClearPreview();
        _session = _owner.Research.OpenCampaignResearch();
        if (_researchRoot == null) BuildResearch();
        _turretPage = true;
        _map.gameObject.SetActive(false);
        _scroll.gameObject.SetActive(false);
        _globals.gameObject.SetActive(false);
        _details.gameObject.SetActive(false);
        _candidates.gameObject.SetActive(false);
        _researchRoot.gameObject.SetActive(true);
        SetKeyFace(_activeTab, false);
        SetKeyFace(_passiveTab, false);
        SetKeyFace(_turretTab, true);
        Refresh();
    }

    private static string ResearchName(string id) => id switch
    {
        "CU_C1" => "Capacitor I", "CU_E1" => "Rectifier", "CU_C2" => "Capacitor II", "CU_E2" => "Power Grid",
        "CU_H1" => "CU Armor I", "CU_H2" => "CU Armor II", "CU_H3" => "CU Armor III",
        "ALL_D" => "Firepower", "ALL_H" => "Chassis", "ALL_R" => "Detection",
        "CAN_R" => "Cannon", "CAN_F" => "Loader", "CAN_H" => "Heat Sink", "CAN_C" => "Coolant",
        "MIS_R" => "Missile", "MIS_F" => "Launch", "MIS_H" => "Salvo", "MIS_C" => "Cooling",
        "LAS_D" => "Laser Lens", "LAS_T" => "Focus", "LAS_B" => "Amplifier", "LAS_K" => "Focus Hold",
        "TES_D" => "Tesla Coil", "TES_N" => "Chain Arc", "TES_A" => "Conduction", "TES_R" => "Arc Range",
        _ => id
    };

    private readonly List<TMP_Text> _stages = new();

    private void BuildResearch()
    {
        _researchRoot = SurfaceAt(_panelRoot.transform, "Campaign Research", 26, 118, 1568, 784, GridInk).rectTransform;
        var catalog = FieldTurretResearchCatalog.Default;
        _node = catalog.Find("ALL_D");
        var positions = new Dictionary<(string id, int rank), Vector2>();
        var columns = new Dictionary<(string id, int rank), int>();
        int[] stageColumns = new int[9];
        void Lane(int row, params string[] ids)
        {
            foreach (string id in ids)
            {
                var node = catalog.Find(id);
                for (int rank = 1; rank <= node.MaxRank; rank++)
                {
                    int stage = node.GetRank(rank).UnlockStage;
                    int col = 0;
                    if (rank > 1 && node.GetRank(rank - 1).UnlockStage == stage)
                        col = columns[(id, rank - 1)] + 1;
                    else if (rank == 1 && node.Prerequisite != null &&
                             node.Prerequisite.GetRank(node.PrerequisiteRank).UnlockStage == stage)
                        col = columns[(node.Prerequisite.Id, node.PrerequisiteRank)] + 1;
                    columns.Add((id, rank), col);
                    stageColumns[stage] = Mathf.Max(stageColumns[stage], col + 1); // 같은 스테이지의 가장 긴 선행 경로만큼 다음 스테이지를 밀어냄
                    positions.Add((id, rank), new Vector2(stage, 300 + row * 270));
                }
            }
        }

        Lane(0, "ALL_D", "TES_D");
        Lane(1, "ALL_R", "TES_N");
        Lane(2, "ALL_H", "TES_R");
        Lane(3, "CU_C1", "CU_E1", "CU_C2", "CU_E2", "TES_A");
        Lane(4, "CU_H1", "CU_H2", "CU_H3");
        Lane(6, "CAN_R");
        Lane(5, "CAN_F");
        Lane(7, "CAN_H");
        Lane(8, "CAN_C");
        Lane(10, "MIS_R");
        Lane(9, "MIS_F");
        Lane(11, "MIS_H");
        Lane(12, "MIS_C");
        Lane(14, "LAS_D");
        Lane(13, "LAS_T");
        Lane(15, "LAS_B");
        Lane(16, "LAS_K");

        var stageX = new float[9];
        stageX[1] = 105;
        for (int i = 2; i <= 8; i++) stageX[i] = stageX[i - 1] + 480 + (stageColumns[i - 1] - 1) * 360;
        var graph = SurfaceAt(_researchRoot, "Research Tree", 0, 0, stageX[8] + 140, 4750, GridInk).rectTransform;
        _turretScroll = TreeViewport(graph, 0, 0, 784, viewportWidth: 1060);
        var rail = new Color32(91, 144, 181, 170);
        SurfaceAt(graph, "Campaign", stageX[1], 53, stageX[8] - stageX[1], 2, Trace);
        for (int stage = 1; stage <= 8; stage++)
        {
            float x = stageX[stage];
            var branches = new Dictionary<float, float>();
            foreach (var key in positions.Keys.Where(k => catalog.Find(k.id).GetRank(k.rank).UnlockStage == stage).ToArray())
            {
                var point = new Vector2(x + 196 + columns[key] * 360, positions[key].y);
                positions[key] = point;
                _stageFeeds.Add(key, (x + 1, point));
                float feed = point.y - 113;
                SurfaceAt(graph, "Stage drop", point.x - 1, feed, 2, 25, rail);
                branches[feed] = Mathf.Max(branches.TryGetValue(feed, out float end) ? end : x, point.x + 1);
            }
            foreach (var branch in branches)
                SurfaceAt(graph, "Stage entry", x, branch.Key, branch.Value - x, 2, rail);
            if (branches.Count > 0)
                SurfaceAt(graph, "Stage feed", x, 54, 2, branches.Keys.Max() - 54 + 2, rail);
            var gate = Frame(graph, "Stage " + stage, x - 86, 24, 172, 60);
            _stages.Add(Caption(gate, "Entry", $"STAGE 0{stage}", 0, 0, 172, 60, 19, Ready, TextAlignmentOptions.Center));
            string field = stage switch
            {
                3 => "CANNON / MISSILE   LV.2",
                4 => "LASER   LV.1",
                5 => "CANNON / MISSILE   LV.3     LASER   LV.2",
                7 => "TESLA   LV.1 / LV.2",
                _ => null
            };
            if (field != null)
            {
                float width = stageX[stage + 1] - x - 52;
                SurfaceAt(graph, "Field tier", x + 19, 106, width, 44, NodeInk);
                Caption(graph, "Field tier label", field, x + 30, 106, width - 20, 44, 17, Gold);
            }
        }

        foreach (var pair in positions)
        {
            var node = catalog.Find(pair.Key.id);
            int rank = pair.Key.rank;
            if (rank == 1 && node.Prerequisite == null) continue;
            var parent = rank > 1 ? (node.Id, rank - 1) : (node.Prerequisite.Id, node.PrerequisiteRank);
            var start = positions[parent];
            var end = pair.Value;
            float left = start.x + 88;
            if (start.y != end.y)
            {
                float elbow = left + 42;
                SurfaceAt(graph, "Fork", left, start.y, elbow - left, 2, Trace);
                SurfaceAt(graph, "Fork drop", elbow, Mathf.Min(start.y, end.y), 2, Mathf.Abs(end.y - start.y) + 2, Trace);
                left = elbow;
            }
            float right = end.x - 88;
            SurfaceAt(graph, node.Id + " Link", left, end.y, right - left, 2, Trace);
            _requirements.Add((parent, pair.Key, start, end));
        }
        _pathGlow = new GameObject("Selected paths", typeof(RectTransform), typeof(CanvasRenderer), typeof(ResearchPathGlow)).GetComponent<ResearchPathGlow>();
        _pathGlow.transform.SetParent(graph, false);
        Box(_pathGlow.transform, 0, 0, graph.rect.width, graph.rect.height);
        _pathGlow.raycastTarget = false;
        foreach (var pair in positions)
            AddNode(graph, catalog.Find(pair.Key.id), pair.Key.rank, (int)pair.Value.x, (int)pair.Value.y);

        _turretScroll.viewport.GetComponent<SkillTreePan>().ConfigureResearch(graph);
        var panel = Frame(_researchRoot, "Research Details", 1060, 0, 508, 784);
        DetailSpacing(Caption(panel, "Scope", "캠페인 연구", 28, 22, 200, 36, 20, Ready),
            Caption(panel, "Activation", "다음 출격부터 적용", 230, 22, 250, 36, 18, Quiet, TextAlignmentOptions.Right));
        _nodeIcon = SurfaceAt(panel, "Preview", 28, 66, 100, 100, Paper);
        _nodeIcon.preserveAspect = true;
        _nodeTitle = Caption(panel, "Title", "", 148, 67, 332, 46, 27, Paper);
        _nodeRank = Caption(panel, "Rank", "", 148, 119, 332, 36, 21, Gold);
        SurfaceAt(panel, "Rule", 28, 190, 452, 2, Line);
        var effect = Caption(panel, "Change", "연구 효과", 28, 222, 452, 36, 20, Ready);
        var gateLabel = Caption(panel, "Eligibility", "연구 조건", 28, 405, 452, 36, 20, Ready);
        SurfaceAt(panel, "Action rule", 28, 602, 452, 2, Line);
        _nodeInfo = Caption(panel, "Effect", "", 28, 269, 452, 121, 21, Paper, TextAlignmentOptions.TopLeft);
        _nodeGate = Caption(panel, "Gates", "", 28, 451, 452, 134, 21, Paper, TextAlignmentOptions.TopLeft);
        _nodeCost = Caption(panel, "Cost", "", 28, 608, 452, 64, 21, Gold);
        DetailSpacing(_nodeTitle, _nodeRank, effect, gateLabel, _nodeInfo, _nodeGate, _nodeCost);
        foreach (var text in new[] { _nodeTitle, _nodeInfo, _nodeGate, _nodeCost })
            text.textWrappingMode = TextWrappingModes.Normal;
        _buyResearch = NewKey(panel, "Purchase", "연구", 28, 682, 452, 72, () =>
        {
            GameInput.TryConsumePrimaryPointerPress();
            if (!IsOpen || !_turretPage || _session == null || _session.Progress.GetRank(_node.Id) + 1 != _selectedRank) return;
            bool bought = _session.TryPurchase(_node.Id);
            Refresh();
            if (!bought) _nodeCost.text = "연구를 적용하지 못했습니다.";
        });
    }

    private void AddNode(RectTransform graph, FieldTurretResearchNodeDefinition node, int rank, int x, int y)
    {
        var frame = Frame(graph, node.Id + " " + rank, x - 88, y - 88, 176, 176);
        var edge = frame.GetComponent<Image>();
        edge.raycastTarget = true;
        Color tint = node.Id.Split('_')[0] switch
        {
            "CAN" => new Color32(255, 171, 58, 255),
            "MIS" => new Color32(255, 89, 63, 255),
            "TES" => new Color32(175, 111, 255, 255),
            "ALL" => Learned,
            _ => Ready
        };
        NodeScreen(frame.Find("Inset").GetComponent<Image>(), tint);
        var icon = SurfaceAt(frame, "Glyph", 30, 30, 116, 116, Color.white);
        icon.preserveAspect = true;
        icon.sprite = Glyph(node.Id);
        var gauge = RankGauge(frame, node.MaxRank);
        var shade = SurfaceAt(frame, "Unavailable", 2, 2, 172, 172, new Color32(2, 6, 16, 165));
        string title = ResearchName(node.Id) + (node.MaxRank > 1 ? " " + Roman(rank) : "");
        NodeName(frame, title);
        _views.Add((node.Id, rank), (edge, icon, gauge, shade));
        var button = frame.gameObject.AddComponent<Button>();
        button.targetGraphic = icon;
        EnableNavigation(button);
        button.onClick.AddListener(() =>
        {
            GameInput.TryConsumePrimaryPointerPress();
            _node = node;
            _selectedRank = rank;
            Refresh();
        });
    }

    private void RefreshResearch()
    {
        _canResearch = _session != null && _session.CanPurchase;
        for (int i = 0; i < _stages.Count; i++) _stages[i].color = i < (_session?.UnlockedStage ?? 0) ? Ready : Quiet;
        var selection = (_node.Id, _selectedRank);
        var feed = _stageFeeds[selection];
        _pathGlow.BeginPaths(feed.point);
        var turn = new Vector2(feed.rail, feed.point.y - 112);
        float feedLength = feed.point.x - feed.rail + feed.point.y - 84 - 88;
        _pathGlow.AddPath(new Vector2(feed.rail, 84), turn, feedLength);
        _pathGlow.AddPath(turn, new Vector2(feed.point.x, turn.y), feedLength);
        _pathGlow.AddPath(new Vector2(feed.point.x, turn.y), feed.point - Vector2.up * 88, feedLength);
        foreach (var gate in _requirements)
        {
            if (selection != gate.to && selection != gate.from) continue;
            var start = gate.start + new Vector2(88, 1);
            var end = gate.end + new Vector2(-88, 1);
            float incoming = selection == gate.to ? end.x - start.x + Mathf.Abs(end.y - start.y) : 0;
            if (start.y != end.y)
            {
                var elbow = start + Vector2.right * 43;
                _pathGlow.AddPath(start, elbow, incoming);
                start = new Vector2(elbow.x, end.y);
                _pathGlow.AddPath(elbow, start, incoming);
            }
            _pathGlow.AddPath(start, end, incoming);
        }
        foreach (var pair in _views)
        {
            var view = pair.Value;
            int value = _session?.Progress.GetRank(pair.Key.id) ?? 0;
            bool owned = value >= pair.Key.rank;
            bool ready = _canResearch && value + 1 == pair.Key.rank &&
                _session.Progress.GetPurchaseStatus(pair.Key.id, _session.UnlockedStage, _session.Tokens) == Purchase.Purchased;
            view.frame.color = pair.Key == selection ? Gold : owned ? Learned : ready ? Ready : NodeEdge;
            view.shade.gameObject.SetActive(!owned && !ready);
            FillGauge(view.gauge, value);
        }
        _nodeIcon.sprite = _views[selection].icon.sprite;
        _nodeIcon.color = Color.white;
        int rank = _session?.Progress.GetRank(_node.Id) ?? 0;
        string suffix = _node.MaxRank > 1 ? " " + Roman(_selectedRank) : "";
        _nodeTitle.text = $"{_node.DisplayName}{suffix}";
        _nodeRank.text = $"보유 단계 {rank} / {_node.MaxRank}";
        var next = _node.GetRank(_selectedRank);
        string unit = _node.EffectUnit switch
        {
            FieldTurretResearchEffectUnit.Percent => "%",
            FieldTurretResearchEffectUnit.PercentagePoints => "%p",
            _ => ""
        };
        float total = 0;
        for (int i = 1; i < _selectedRank; i++) total += _node.GetRank(i).EffectValue;
        _nodeInfo.text = $"{_node.EffectDescription}\n누적 효과<pos=36%>{total:+0.##;-0.##;0}{unit}";
        _nodeInfo.text += $" → {total + next.EffectValue:+0.##;-0.##;0}{unit}";
        _nodeGate.text = $"스테이지<pos=36%>{next.UnlockStage}";
        if (_selectedRank > 1) _nodeGate.text += $"\n선행 연구<pos=36%>{_node.DisplayName} {Roman(_selectedRank - 1)}";
        else if (_node.Prerequisite != null) _nodeGate.text += $"\n선행 연구<pos=36%>{_node.Prerequisite.DisplayName} Lv.{_node.PrerequisiteRank}";
        var result = _session?.Progress.GetPurchaseStatus(_node.Id, _session.UnlockedStage, _session.Tokens);
        _nodeCost.text = rank >= _selectedRank ? "연구 완료" :
            rank + 1 < _selectedRank ? "이전 단계를 먼저 연구하세요." :
            !_canResearch ? "호스트 캠페인에서만 연구할 수 있습니다." : result switch
        {
            Purchase.EffectUnavailable => "준비 중",
            Purchase.RankLimit when rank < _node.MaxRank => $"스테이지 {next.UnlockStage} 필요 / {next.TokenCost} 토큰",
            Purchase.RankLimit => "연구 완료",
            Purchase.StageLocked => $"스테이지 미달 / {next.TokenCost} 토큰",
            Purchase.MissingPrerequisite => $"선행 연구 필요 / {next.TokenCost} 토큰",
            Purchase.InsufficientTokens => $"토큰 부족 / {next.TokenCost} 토큰 필요",
            _ => $"연구 비용   {next.TokenCost} 토큰"
        };
        _buyResearch.interactable = _canResearch && rank + 1 == _selectedRank && result == Purchase.Purchased;
    }
}
