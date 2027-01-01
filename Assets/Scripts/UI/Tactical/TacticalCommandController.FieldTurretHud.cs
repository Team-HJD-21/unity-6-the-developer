using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed partial class TacticalCommandController
{
    private const float FieldHoverPaddingPixels = 8f;
    private const float FieldHoverCenterPixels = 42f;
    private readonly List<Collider2D> _fieldHoverHits = new();
    private readonly List<(RectTransform Card, MissionMeter Health, TMP_Text Power, Image Glyph)> _compactTurrets = new();
    private readonly List<Rect> _fieldCardRects = new();
    private readonly Dictionary<FieldTurretBase, (SpriteRenderer Base, SpriteRenderer Weapon)> _fieldTurretArt = new();
    private readonly Dictionary<Sprite, Vector2[]> _weaponOutline = new();
    private RectTransform _fieldAction, _fieldActionKeycap;
    private TMP_Text _fieldActionKey, _fieldActionLabel, _fieldHealthValue;
    private Image _fieldActionBacking;
    private MissionMeter _fieldHealth;
    private PlayerInstallationHealthHud _fieldRepairHud;
    internal EntityId FieldDetailTurret { get; private set; }
    private Image _fieldSelection;
    private readonly List<(RectTransform Root, EntityId Turret, Vector2 Position, float Started)> _powerPopups = new();
    private ContactFilter2D _fieldHoverFilter;

    private TurretPresentationSnapshot PickFieldHover(Vector2 pointer, TurretPresentationSnapshot centerTarget)
    {
        var camera = OutputCamera;
        if (camera == null || !camera.pixelRect.Contains(pointer)) return null;

        Vector2 position = ScreenToWorld(pointer);
        float padding = Vector2.Distance(position, ScreenToWorld(pointer + Vector2.right * FieldHoverPaddingPixels));
        if (padding <= 0f) return centerTarget;
        if (!_fieldHoverFilter.useLayerMask)
        {
            _fieldHoverFilter.useTriggers = true;
            _fieldHoverFilter.SetLayerMask(LayerMask.GetMask("Turret", "TurretBase"));
        }

        gameObject.scene.GetPhysicsScene2D().OverlapCircle(position, padding, _fieldHoverFilter, _fieldHoverHits);
        TurretPresentationSnapshot best = null;
        float bestEdgeDistance = float.PositiveInfinity;
        float bestCenterDistance = float.PositiveInfinity;
        foreach (var hit in _fieldHoverHits)
        {
            var turret = hit.GetComponentInParent<FieldTurretBase>();
            if (turret == null || !_localIds.TryGetValue(turret, out var id) || !_byId.TryGetValue(id, out var row) ||
                !CanPresentFieldPoint(Point(row))) continue;

            float edgeDistance = (hit.ClosestPoint(position) - position).sqrMagnitude;
            float centerDistance = (Point(row) - position).sqrMagnitude;
            if (edgeDistance > bestEdgeDistance ||
                (edgeDistance == bestEdgeDistance && centerDistance >= bestCenterDistance)) continue;

            best = row;
            bestEdgeDistance = edgeDistance;
            bestCenterDistance = centerDistance;
        }
        if (best != null) return best;
        if (centerTarget != null && TryGetTurretCanvasBounds(camera, centerTarget.EntityId, Point(centerTarget), out _, out var silhouette) &&
            silhouette.Contains(CanvasPoint(pointer))) return centerTarget;
        return null;
    }

    private void ConfigureFieldTooltip()
    {
        var card = View.Tooltip;
        card.sizeDelta = new Vector2(276, 114);
        MissionUiArt.UseSprite(card.GetComponent<Image>(), MissionUiArt.Shell, Color.white);
        if (card.Find("Frame") != null) card.Find("Frame").gameObject.SetActive(false);
        foreach (var graphic in card.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        View.TooltipIcon.enabled = false;
        View.TooltipHealth.enabled = false;
        View.Prompt.gameObject.SetActive(false);
        SetFieldRect(View.TooltipLabel.rectTransform, new Vector2(121, -22), new Vector2(206, 30));
        View.TooltipLabel.alignment = TextAlignmentOptions.MidlineLeft;
        View.TooltipLabel.fontSize = 24;
        View.TooltipLabel.color = MissionUiArt.Paper;
        SetFieldRect(View.TooltipState.rectTransform, new Vector2(246, -22), new Vector2(24, 24));

        _fieldHealth = FieldGraphic<MissionMeter>(card, "Turret health", new Vector2(138, -62), new Vector2(240, 11));
        _fieldHealthValue = FieldText(card, "Turret health value", new Vector2(191, -43), new Vector2(134, 22), 17);
        _fieldHealthValue.alignment = TextAlignmentOptions.MidlineRight;
        if (card.Find("Power") is RectTransform powerIcon)
            SetFieldRect(powerIcon, new Vector2(26, -89), new Vector2(19, 19));
        SetFieldRect(View.TooltipPower.rectTransform, new Vector2(89, -89), new Vector2(100, 29));
        View.TooltipPower.font = Style.Common.LabelFont;
        View.TooltipPower.fontSize = 24;
        View.TooltipPower.color = MissionUiArt.Power;
        View.TooltipPower.alignment = TextAlignmentOptions.MidlineLeft;

        _fieldActionBacking = FieldGraphic<Image>(card, "Turret action", new Vector2(203, -89), new Vector2(110, 34));
        MissionUiArt.UseSprite(_fieldActionBacking, MissionUiArt.Well, Color.white);
        _fieldAction = _fieldActionBacking.rectTransform;
        var key = FieldGraphic<Image>(_fieldAction, "Activation keycap", new Vector2(18, -17), new Vector2(29, 27));
        MissionUiArt.SkinKey(key);
        _fieldActionKeycap = key.rectTransform;
        _fieldActionKey = FieldText(_fieldAction, "Activation key", new Vector2(18, -16), new Vector2(26, 25), 22);
        _fieldActionKey.fontStyle = FontStyles.Bold;
        _fieldActionLabel = FieldText(_fieldAction, "Activation action", new Vector2(69, -17), new Vector2(74, 28), 20);

        var corners = new GameObject("Field turret selection", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        corners.transform.SetParent(View.transform, false);
        corners.transform.SetSiblingIndex(card.GetSiblingIndex());
        _fieldSelection = corners.GetComponent<Image>();
        _fieldSelection.raycastTarget = false;
        MissionUiArt.UseSprite(_fieldSelection, MissionUiArt.TurretSelection, MissionUiArt.Paper);
        corners.SetActive(false);
    }

    private void RefreshHover()
    {
        var camera = OutputCamera;
        if (camera == null) { HideFieldHover(); return; }
        if (_fieldRepairHud != null) _fieldRepairHud.UsesUnifiedFieldCard = true;
        var mode = _app?.DisplaySettings.TurretInfo ?? FieldTurretInfoMode.Hover;
        Vector2 pointer = GameInput.PointerPosition;
        var target = mode == FieldTurretInfoMode.Hidden || GameInput.IsPointerOverUi()
            ? null : PickFieldHover(pointer, Pick(pointer, FieldHoverCenterPixels));
        var id = target?.EntityId ?? default;
        if (_hovered != id) { _hovered = id; _hoverSince = Time.unscaledTime; }

        var nearby = FindFieldActivationTarget(target);
        if (nearby != null && !Pending(nearby) && GameInput.WasPressedThisFrame(GameKey.F))
        {
            _selected = nearby.EntityId;
            ToggleSelected();
        }

        bool quiet = Time.unscaledTime - _lastShot >= Style.ShotQuietSeconds && !GameInput.PrimaryPointerIsPressed;
        var detail = quiet && Time.unscaledTime - _hoverSince >= Style.HoverDelay ? target : null;
        if (quiet && mode == FieldTurretInfoMode.OnScreen) detail ??= nearby;
        bool repairing = TryGetFieldRepairCard(_fieldRepairHud, out var repairRow, out var restoration) ||
            (mode != FieldTurretInfoMode.Hidden && TryGetAllyRestorationCard(camera, out repairRow, out restoration));
        if (repairing) detail = repairRow;
        _fieldCardRects.Clear();
        FieldDetailTurret = default;
        bool showCorners = false;
        if (detail != null && (quiet || repairing) &&
            TryGetTurretCanvasBounds(camera, detail.EntityId, Point(detail), out var body, out var silhouette) &&
            TryPlaceTurretOverlay(View.Tooltip, silhouette, side: false, out var cardBounds))
        {
            _fieldCardRects.Add(cardBounds);
            FieldDetailTurret = detail.EntityId;
            RenderTurretDetails(detail, nearby?.EntityId == detail.EntityId && !repairing, repairing, restoration);
            if (target?.EntityId == detail.EntityId && !repairing)
            {
                var corners = _fieldSelection.rectTransform;
                corners.anchoredPosition = body.center;
                corners.sizeDelta = body.size + new Vector2(4, 4);
                _fieldSelection.color = WasHit(detail.EntityId) ? MissionUiArt.Health : MissionUiArt.Paper;
                showCorners = true;
            }
        }
        else View.Tooltip.gameObject.SetActive(false);
        _fieldSelection.gameObject.SetActive(showCorners);
        RenderCompactTurretCards(camera, mode == FieldTurretInfoMode.OnScreen && quiet, detail?.EntityId ?? default);
    }

    private bool TryGetFieldRepairCard(PlayerInstallationHealthHud hud, out TurretPresentationSnapshot row, out float? restoration)
    {
        row = null;
        restoration = null;
        if (hud == null || !hud.TryGetFieldRepair(out var turret, out var progress) ||
            !_localIds.TryGetValue(turret, out var id) || !_byId.TryGetValue(id, out row)) return false;

        restoration = progress;
        return true;
    }

    private bool TryGetAllyRestorationCard(Camera camera, out TurretPresentationSnapshot row, out float? restoration)
    {
        var companions = AllyPlayerActor.StageCompanions;
        for (int i = 0; i < companions.Count; i++)
        {
            var ally = companions[i];
            if (!ally.isActiveAndEnabled || ally.StagePlayer != _player.gameObject ||
                !TryGetFieldRepairCard(ally.InstallationHealthHud, out var candidate, out var progress) ||
                !progress.HasValue || !CanPresentFieldPoint(Point(candidate))) continue;

            var screen = camera.WorldToScreenPoint(Point(candidate));
            if (screen.z < 0 || !camera.pixelRect.Contains(screen)) continue;

            row = candidate;
            restoration = progress;
            return true;
        }

        row = null;
        restoration = null;
        return false;
    }

    private TurretPresentationSnapshot FindFieldActivationTarget(TurretPresentationSnapshot hovered)
    {
        var skills = _player.GetComponent<PlayerSkillController>();
        // 구조와 플레이어가 배치한 터렛 회수는 같은 F 입력에서 먼저 처리합니다.
        if (!Source.CanOperateTurrets || _player.HasRescueTarget ||
            (skills != null && skills.CanRecover && skills.RecoverableTurret != null)) return null;
        float distance = Source.InteractionDistance;
        if (hovered != null && StageTurretInteractionRules.CanToggle(hovered) &&
            Vector2.Distance(PlayerPosition, Point(hovered)) <= distance) return hovered;
        TurretPresentationSnapshot best = null;
        foreach (var row in _rows)
        {
            float next = Vector2.Distance(PlayerPosition, Point(row));
            if (next > distance || !CanPresentFieldPoint(Point(row)) || !StageTurretInteractionRules.CanToggle(row)) continue;
            distance = next;
            best = row;
        }
        return best;
    }

    private void RenderTurretDetails(TurretPresentationSnapshot row, bool showAction, bool repairing, float? restoration)
    {
        View.TooltipLabel.text = TurretName(row);
        View.TooltipPower.text = row.Power.ToString();
        var state = StateOf(row);
        if (!row.IsDestroyed && WasHit(row.EntityId)) View.TooltipState.Set(TacticalSymbolGraphic.Symbol.Impact, MissionUiArt.Health);
        else View.TooltipState.Set(TacticalSymbolGraphic.ForState(state), StateColor(state));
        PlayerInstallationHealthView.PresentMeter(_fieldHealth, _fieldHealthValue, row.CurrentHealth, row.MaxHealth, restoration);
        _fieldAction.gameObject.SetActive(showAction || repairing);
        _fieldActionBacking.enabled = showAction && !repairing;
        bool pending = Pending(row);
        _fieldActionKeycap.gameObject.SetActive(showAction);
        _fieldActionKey.gameObject.SetActive(showAction);
        _fieldActionKey.text = pending ? "…" : "F";
        _fieldActionLabel.text = repairing ? (restoration.HasValue ? "복구" : "수리 중") : pending ? "처리 중" : row.IsActivated ? "정지" : "가동";
        _fieldActionLabel.color = pending ? MissionUiArt.Power : MissionUiArt.Paper;
        View.Tooltip.gameObject.SetActive(true);
    }

    private void RenderCompactTurretCards(Camera camera, bool visible, EntityId detail)
    {
        int used = 0;
        if (visible)
        {
            foreach (var row in _rows)
            {
                if (row.EntityId == detail || !CanPresentFieldPoint(Point(row)) ||
                    !TryGetTurretCanvasBounds(camera, row.EntityId, Point(row), out _, out var bounds)) continue;
                if (used == _compactTurrets.Count) CreateCompactTurretCard();
                var item = _compactTurrets[used];
                if (!TryPlaceTurretOverlay(item.Card, bounds, side: false, out var cardBounds)) continue;
                _fieldCardRects.Add(cardBounds);
                item.Card.gameObject.SetActive(true);
                item.Power.text = row.Power.ToString();
                item.Glyph.color = StateColor(StateOf(row));
                PlayerInstallationHealthView.PresentMeter(item.Health, null, row.CurrentHealth, row.MaxHealth);
                used++;
            }
        }
        for (int i = used; i < _compactTurrets.Count; i++) _compactTurrets[i].Card.gameObject.SetActive(false);
    }

    private void CreateCompactTurretCard()
    {
        var card = FieldGraphic<Image>((RectTransform)View.transform, "Visible turret status", Vector2.zero, new Vector2(128, 32));
        card.rectTransform.anchorMin = card.rectTransform.anchorMax = Vector2.one * .5f;
        MissionUiArt.UseSprite(card, MissionUiArt.Shell, new Color(1, 1, 1, .92f));
        var glyph = FieldGraphic<Image>(card.rectTransform, "Power glyph", new Vector2(16, -16), new Vector2(15, 16));
        glyph.sprite = Style.PowerGlyph;
        var health = FieldGraphic<MissionMeter>(card.rectTransform, "Health", new Vector2(51, -16), new Vector2(47, 8));
        var power = FieldText(card.rectTransform, "Power", new Vector2(102, -16), new Vector2(42, 25), 16);
        power.font = Style.Common.LabelFont;
        power.color = MissionUiArt.Power;
        _compactTurrets.Add((card.rectTransform, health, power, glyph));
    }

    private void HideFieldHover()
    {
        FieldDetailTurret = default;
        View.Tooltip.gameObject.SetActive(false);
        if (_fieldSelection != null) _fieldSelection.gameObject.SetActive(false);
        foreach (var item in _compactTurrets) item.Card.gameObject.SetActive(false);
        _fieldCardRects.Clear();
    }

    private bool TryGetTurretCanvasBounds(Camera camera, EntityId id, Vector2 position, out Rect body, out Rect silhouette)
    {
        body = silhouette = default;
        _locals.TryGetValue(id, out var turret);
        var screen = camera.WorldToScreenPoint(position);
        if (screen.z < 0 || !camera.pixelRect.Contains(screen)) return false;
        var art = turret != null ? GetFieldTurretArt(turret) : default;
        var worldBody = art.Base != null && art.Base.sprite != null ? art.Base.bounds : new Bounds(position, Vector3.one * 1.5f);
        body = Project(worldBody);
        if (art.Weapon == null || !art.Weapon.enabled || art.Weapon.sprite == null) { silhouette = body; return true; }
        // 포신은 임포트한 윤곽을 이용해 투명 여백을 건너뜁니다. 카드와 팝업은 보이는 포신까지 피합니다.
        var worldSilhouette = worldBody;
        var outline = GetWeaponOutline(art.Weapon.sprite);
        if (outline.Length == 0) worldSilhouette.Encapsulate(art.Weapon.bounds);
        else foreach (var point in outline)
            worldSilhouette.Encapsulate(art.Weapon.transform.TransformPoint(new Vector2(
                art.Weapon.flipX ? -point.x : point.x, art.Weapon.flipY ? -point.y : point.y)));
        silhouette = Project(worldSilhouette);
        return true;

        Rect Project(Bounds worldBounds)
        {
            var min = CanvasPoint(camera.WorldToScreenPoint(worldBounds.min));
            var max = CanvasPoint(camera.WorldToScreenPoint(worldBounds.max));
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }

    private (SpriteRenderer Base, SpriteRenderer Weapon) GetFieldTurretArt(FieldTurretBase turret)
    {
        if (_fieldTurretArt.TryGetValue(turret, out var art)) return art;
        art.Base = turret.transform.Find("Base")?.GetComponent<SpriteRenderer>();
        foreach (Transform child in turret.transform)
        {
            if (!child.name.StartsWith("RotationPoint", System.StringComparison.Ordinal) && child.name != "LaserTurretBody") continue;
            art.Weapon = child.GetComponentInChildren<SpriteRenderer>(true);
            break;
        }
        _fieldTurretArt.Add(turret, art);
        return art;
    }

    private Vector2[] GetWeaponOutline(Sprite sprite)
    {
        if (_weaponOutline.TryGetValue(sprite, out var outline)) return outline;
        var shape = new List<Vector2>();
        var points = new List<Vector2>();
        for (int i = 0; i < sprite.GetPhysicsShapeCount(); i++)
        {
            sprite.GetPhysicsShape(i, shape);
            points.AddRange(shape);
        }
        outline = points.ToArray();
        _weaponOutline.Add(sprite, outline);
        return outline;
    }

    private bool TryPlaceTurretOverlay(RectTransform item, Rect target, bool side, out Rect placed)
    {
        var screen = ((RectTransform)View.transform).rect;
        Vector2 half = Vector2.Scale(item.rect.size, item.localScale) * .5f;
        float gap = side ? 24 : 12;
        Vector2 above = new(target.center.x, target.yMax + half.y + gap);
        Vector2 below = new(target.center.x, target.yMin - half.y - gap);
        Vector2 right = new(target.xMax + half.x + gap, target.yMax - half.y);
        Vector2 left = new(target.xMin - half.x - gap, right.y);
        placed = default;
        return side ? TryPlace(right, out placed) || TryPlace(left, out placed) ||
            TryPlace(above, out placed) || TryPlace(below, out placed) :
            TryPlace(above, out placed) || TryPlace(below, out placed);

        bool TryPlace(Vector2 center, out Rect rect)
        {
            center.x = Mathf.Clamp(center.x, screen.xMin + half.x + 16, screen.xMax - half.x - 16);
            center.y = Mathf.Clamp(center.y, screen.yMin + half.y + 52, screen.yMax - half.y - 52);
            rect = new Rect(center - half, half * 2);
            if (rect.Overlaps(target) || !IsFieldOverlayFree(rect)) return false;
            item.anchoredPosition = center;
            return true;
        }
    }

    private bool IsFieldOverlayFree(Rect rect)
    {
        foreach (var card in _fieldCardRects)
            if (card.Overlaps(rect)) return false;
        return true;
    }

    // 보이는 카드의 최종 배치를 Canvas 좌표에서 재사용하고, XP만 가장 가까운 빈 위치로 옮깁니다.
    internal bool TryPlaceFieldExperience(Rect preferred, Rect viewport, out Vector2 screenCenter)
    {
        screenCenter = preferred.center;
        if (View == null || _fieldCardRects.Count == 0) return true;
        Vector2 min = CanvasPoint(preferred.min), max = CanvasPoint(preferred.max);
        Vector2 half = (max - min) * .5f;
        Vector2 origin = (min + max) * .5f;
        const float gap = 6;
        Vector2 paddedHalf = half + Vector2.one * gap;
        if (IsFieldOverlayFree(new Rect(origin - paddedHalf, paddedHalf * 2))) return true;

        Vector2 lower = CanvasPoint(viewport.min) + paddedHalf;
        Vector2 upper = CanvasPoint(viewport.max) - paddedHalf;
        if (lower.x > upper.x || lower.y > upper.y) return false;

        float bestDistance = float.PositiveInfinity;
        Vector2 best = default;
        foreach (var card in _fieldCardRects)
        {
            Consider(new Vector2(origin.x, card.yMax + paddedHalf.y));
            Consider(new Vector2(card.xMin - paddedHalf.x, origin.y));
            Consider(new Vector2(card.xMax + paddedHalf.x, origin.y));
            Consider(new Vector2(origin.x, card.yMin - paddedHalf.y));
        }
        if (float.IsPositiveInfinity(bestDistance)) return false;
        screenCenter = RectTransformUtility.WorldToScreenPoint(null, View.transform.TransformPoint(best));
        return true;

        void Consider(Vector2 point)
        {
            point.x = Mathf.Clamp(point.x, lower.x, upper.x);
            point.y = Mathf.Clamp(point.y, lower.y, upper.y);
            float distance = (point - origin).sqrMagnitude;
            if (distance >= bestDistance || !IsFieldOverlayFree(new Rect(point - half, half * 2))) return;
            bestDistance = distance;
            best = point;
        }
    }

    private static void SetFieldRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = Vector2.up;
        rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static T FieldGraphic<T>(RectTransform parent, string name, Vector2 position, Vector2 size) where T : Graphic
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        SetFieldRect(rect, position, size);
        var graphic = go.AddComponent<T>();
        graphic.raycastTarget = false;
        return graphic;
    }

    private TMP_Text FieldText(RectTransform parent, string name, Vector2 position, Vector2 size, int fontSize)
    {
        var text = FieldGraphic<TextMeshProUGUI>(parent, name, position, size);
        text.font = Style.Common.BodyFont;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.Midline;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = MissionUiArt.Paper;
        return text;
    }

    private void ShowPowerPopup(TurretPresentationSnapshot row, bool returning = false)
    {
        if (row.Power <= 0 || View == null) return;
        // 같은 터렛을 연달아 조작하면 이전 수치와 최신 수치가 동시에 떠 있지 않게 합니다.
        int previous = _powerPopups.FindIndex(item => item.Turret == row.EntityId);
        if (previous < 0 && _powerPopups.Count >= 6) previous = 0;
        if (previous >= 0)
        {
            var obsolete = _powerPopups[previous].Root.gameObject;
            obsolete.SetActive(false);
            Destroy(obsolete);
            _powerPopups.RemoveAt(previous);
        }
        var rect = (RectTransform)new GameObject("Turret power popup", typeof(RectTransform), typeof(CanvasGroup)).transform;
        rect.SetParent(View.transform, false);
        SetFieldRect(rect, Vector2.zero, new Vector2(146, 48));
        rect.anchorMin = rect.anchorMax = Vector2.one * .5f;
        var text = FieldText(rect, "Turret power spent", new Vector2(88, -23), new Vector2(108, 40), 35);
        text.font = Style.Common.LabelFont; // 전투 XP 팝업과 같은 픽셀 서체를 씁니다.
        text.color = returning ? FieldVitalsFace.PowerReturn : new Color32(255, 221, 149, 255);
        text.text = returning ? $"+{row.Power}" : $"-{row.Power}";
        var outline = text.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color32(19, 23, 23, 235);
        outline.effectDistance = new Vector2(2, -2);
        var bolt = FieldGraphic<Image>(rect, "Power", new Vector2(25, -24), new Vector2(22, 24));
        bolt.sprite = Style.Common.Get("stat_power");
        bolt.color = text.color;
        bolt.preserveAspect = true;
        rect.GetComponent<CanvasGroup>().blocksRaycasts = false;
        _powerPopups.Add((rect, row.EntityId, Point(row), Time.unscaledTime));
    }

    private void RenderPowerPopups(bool reduceMotion)
    {
        if (_powerPopups.Count == 0) return;
        var camera = OutputCamera;
        for (int i = _powerPopups.Count - 1; i >= 0; i--)
        {
            var popup = _powerPopups[i];
            float progress = (Time.unscaledTime - popup.Started) / 1.25f;
            if (progress >= 1 || HudPresentationVisibility.IsSuppressed || !Source.HasFieldActor)
            {
                Destroy(popup.Root.gameObject);
                _powerPopups.RemoveAt(i);
                continue;
            }
            Rect area = default;
            bool visible = camera != null && !IsTransitioning &&
                TryGetTurretCanvasBounds(camera, popup.Turret, popup.Position, out _, out var bounds) &&
                TryPlaceTurretOverlay(popup.Root, bounds, side: true, out area);
            popup.Root.gameObject.SetActive(visible);
            if (!visible) continue;
            _fieldCardRects.Add(area);
            popup.Root.GetComponent<CanvasGroup>().alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(reduceMotion ? .65f : .5f, 1, progress));
        }
    }

    private void ClearPowerPopups()
    {
        foreach (var popup in _powerPopups) Destroy(popup.Root.gameObject);
        _powerPopups.Clear();
    }

}
