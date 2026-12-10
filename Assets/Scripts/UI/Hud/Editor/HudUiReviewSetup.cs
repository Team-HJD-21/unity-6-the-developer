using System;
using System.Linq;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>기존 제작 계층 중 리뷰 대상만 수정합니다. 다른 패널의 Inspector 조정은 보존합니다.</summary>
public static class HudUiReviewSetup
{
    [MenuItem("Tools/TeamHJD/The Developer/HUD v6/Apply review refinements")]
    public static void Configure()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode.");
        var style = AssetDatabase.LoadAssetAtPath<CombatHudStyle>(HudV6AssetImport.StylePath);
        Patch("Assets/Prefabs/UI/PlayerSkillHUD.prefab", root => ApplySkill(root, style));
        Patch("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab", root => ApplyVitals(root, style));
        Patch("Assets/Prefabs/UI/Common/SettingsScreen.prefab", root => ApplySettingsPreview(root, style));
        CommonUiPrefabSetup.ConfigureMainControls(); AssetDatabase.SaveAssets();
    }
    private static void Patch(string path, Action<GameObject> apply)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            apply(root);
            PrefabUtility.SaveAsPrefabAsset(root, path, out bool saved);
            if (!saved) throw new InvalidOperationException("Could not save prefab: " + path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }
    public static void ApplySkill(GameObject root, CombatHudStyle style)
    {
        var dash = root.GetComponentInChildren<PlayerDashHud>(true).transform.Find("Dash").GetComponent<Image>();
        dash.sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Art/UI/PlayerDashAfterimageIcon.png");
        dash.preserveAspect = true; dash.rectTransform.sizeDelta = new Vector2(90, 68); dash.enabled = true;
        var ammo = root.GetComponentInChildren<CombatPlayerIndicators>(true);
        Symbol(ammo.ReloadArrows, CombatHudSymbol.Shape.Reload, style.Text, 1.8f);
        var header = root.GetComponentInChildren<CombatHudHeader>(true);
        ((RectTransform)header.transform).sizeDelta = new Vector2(430, 56);
        Text(header.ClockLabel, new Vector2(220, 40), new Vector2(-88, -28), 24);
        Text(header.OccupancyLabel, new Vector2(90, 40), new Vector2(156, -28), 24);
        Place((RectTransform)header.transform.Find("Territory Lettering"), 48, 28, 77, -28);
        var territory = header.transform.Find("Territory Lettering");
        territory.GetComponent<Image>().enabled = false;
        var lettering = Get<TextMeshProUGUI>(Rect("Text", territory, 48, 28));
        lettering.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>("Assets/Art/Fonts/Mulmaru SDF.asset");
        if (lettering.font == null) throw new InvalidOperationException("Pull the Mulmaru font assets first.");
        if ((!lettering.font.HasCharacter(0xC810) || !lettering.font.HasCharacter(0xC720)) &&
            !lettering.font.TryAddCharacters("점유", out string missing))
            throw new InvalidOperationException("Mulmaru glyphs unavailable: " + missing);
        lettering.text = "점유"; lettering.fontSize = 22; lettering.color = style.Text;
        lettering.alignment = TextAlignmentOptions.Center; lettering.textWrappingMode = TextWrappingModes.NoWrap;
        lettering.raycastTarget = false;
        Place((RectTransform)header.transform.Find("Separator"), 1, 22, 32, -28);
        Place((RectTransform)header.transform.Find("Rule"), 392, 1, 5, -51);
        header.SlowCount.fontSize = 16; header.SlowDescription.fontSize = 15;
        root.GetComponentInChildren<CombatBossView>(true).Name.fontSize = 21;
        var stack = root.GetComponentInChildren<CombatWeaponStack>(true);
        stack.NumberButtons = new Button[4]; stack.NumberLabels = new TMP_Text[4];
        var strip = Rect("Weapon Numbers", stack.transform, 34, 104);
        strip.anchorMin = strip.anchorMax = strip.pivot = Vector2.zero; strip.anchoredPosition = new Vector2(361, 58);
        for (int i = 0; i < 4; i++)
        {
            var slot = stack.Slots[i];
            slot.transform.Find("V6 Key").GetComponent<TMP_Text>().enabled = false;
            slot.transform.Find("V6 Selection").GetComponent<Image>().enabled = false;
            stack.Groups[i].alpha = i == 1 ? 1 : 0;
            stack.Groups[i].interactable = stack.Groups[i].blocksRaycasts = i == 1;
            ((RectTransform)slot.transform).anchoredPosition = new Vector2(57, 68);
            var rect = Rect("Slot " + (i + 1), strip, 34, 26);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1); rect.anchoredPosition = new Vector2(0, -13 - 26 * i);
            var hit = Get<Image>(rect); hit.sprite = null; hit.color = new Color(1, 1, 1, .001f); hit.raycastTarget = true;
            var button = Get<Button>(rect); button.targetGraphic = hit; button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var labelRect = Rect("Number", rect, 34, 26);
            var label = Get<TextMeshProUGUI>(labelRect); label.text = (i + 1).ToString(); label.font = style.LabelFont;
            label.fontSize = i == 1 ? 25 : 17; label.color = i == 1 ? style.Accent : new Color(.46f, .49f, .46f, 1);
            label.alignment = TextAlignmentOptions.Center; label.raycastTarget = false;
            stack.NumberButtons[i] = button; stack.NumberLabels[i] = label;
        }
        strip.SetAsLastSibling();
        ApplyIntro(root, style, root.GetComponent<PlayerSkillHud>(), null);
        HudPointerReviewSetup.Apply(root, style);
        HudFeedbackReviewSetup.ApplySkill(root, style);
        HudAmmoDockSetup.Apply(root, style);
    }
    public static void ApplyVitals(GameObject root, CombatHudStyle style)
    {
        foreach (var group in root.GetComponentsInChildren<CombatVitalsGroup>(true))
        {
            group.StartPinned = true;
            Symbol((RectTransform)group.Pin.transform, CombatHudSymbol.Shape.Lock, style.Text, 1.6f);
        }
        ApplyIntro(root, style, null, root.GetComponent<InitialStagePlayerHUD>());
        HudFeedbackReviewSetup.ApplyVitals(root, style);
        ApplyFieldVitalsLayout(root);
        var turret = root.GetComponentInChildren<StageTurretControlView>(true);
        if(turret==null)return;
        var serialized = new SerializedObject(turret);
        var activation = (Button)serialized.FindProperty("activationButton").objectReferenceValue;
        activation.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().PreserveLabelColor = true;
        var close = (Button)serialized.FindProperty("closeButton").objectReferenceValue;
        ((RectTransform)close.transform).sizeDelta = new Vector2(70, 40);
        foreach (string branch in new[] { "LowPower", "HighFirepower" })
        {
            var label = turret.transform.Find(branch + "Text").GetComponent<TMP_Text>();
            Text(label, new Vector2(132, 28), new Vector2(200, branch == "LowPower" ? 24 : -24), 15);
            foreach (string action in new[] { "Minus", "Plus" })
                Place((RectTransform)turret.transform.Find(branch + action), 40, 40, action == "Minus" ? 293 : 341, branch == "LowPower" ? 24 : -24);
        }
    }
    private static void ApplyFieldVitalsLayout(GameObject root)
    {
        var scale = root.GetComponent<CombatHudScaleBinding>();
        foreach (var group in root.GetComponentsInChildren<CombatVitalsGroup>(true))
        {
            bool cu = group.RightEdge;
            var layout = (RectTransform)group.transform;
            Vector2 corner = cu ? Vector2.one : Vector2.zero;
            Vector2 home = cu ? new Vector2(-58, -286) : new Vector2(48, 137);
            layout.anchorMin = layout.anchorMax = layout.pivot = corner;
            layout.anchoredPosition = home;
            layout.sizeDelta = new Vector2(280, cu ? 66 : 52);

            group.Slide.anchorMin = group.Slide.anchorMax = group.Slide.pivot = Vector2.up;
            group.Slide.anchoredPosition = Vector2.zero;
            group.Slide.sizeDelta = layout.sizeDelta;
            PlaceVitalPart((RectTransform)group.Slide.Find("Owner"), new Vector2(20, -25), new Vector2(39, 39));
            PlaceVitalPart(group.Details.rectTransform, new Vector2(145, cu ? -75 : 12), new Vector2(198, 29));
            PlaceVitalPart((RectTransform)group.Pin.transform, new Vector2(34, -43), new Vector2(15, 15));
            PlaceVitalBar(group.Primary, cu ? -18 : -26);
            if (cu) PlaceVitalBar(group.Secondary, -44);

            if (scale == null) continue;
            for (int i = 0; i < scale.Elements.Length; i++)
                if (scale.Elements[i].Target == layout) scale.Elements[i].BaseOffset = home;
        }
    }

    private static void PlaceVitalBar(CombatVitalsBar bar, float y)
    {
        var meter = (RectTransform)bar.transform;
        // 세로 스프라이트와 충전 방향을 함께 회전해 기존 HP·실드·피격 잔상을 재사용합니다.
        PlaceVitalPart(meter, new Vector2(53, y), new Vector2(20, 212));
        meter.pivot = new Vector2(.5f, 0);
        meter.localRotation = Quaternion.Euler(0, 0, -90);
        foreach (var image in new[] { bar.Fill, bar.DamageTrail, bar.ShieldFill })
        {
            if (image == null) continue;
            var rect = image.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(10, 202);
        }
    }

    private static void PlaceVitalPart(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = Vector2.up;
        rect.pivot = Vector2.one * .5f;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    private static void ApplyIntro(GameObject root, CombatHudStyle style, PlayerSkillHud skill, InitialStagePlayerHUD stage)
    {
        const string path = "Assets/Art/UI/HudV6/HudBootReveal.mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null)
        {
            var shader = Shader.Find("The Developer/UI/HudBootReveal");
            if (shader == null) throw new InvalidOperationException("Import HudBootReveal.shader first.");
            material = new Material(shader) { name = "HudBootReveal" }; AssetDatabase.CreateAsset(material, path);
        }
        var graphic = Get<Image>(root.transform); graphic.sprite = null; graphic.color = Color.white;
        graphic.raycastTarget = false; graphic.material = material;
        var mask = Get<Mask>(root.transform); mask.showMaskGraphic = false; mask.enabled = false;
        var scanRect = Rect("HUD Boot Scan", root.transform, 0, 0);
        scanRect.anchorMin = Vector2.zero; scanRect.anchorMax = Vector2.one; scanRect.offsetMin = scanRect.offsetMax = Vector2.zero;
        var scan = Get<Image>(scanRect); scan.sprite = null; scan.material = material;
        scan.color = new Color(style.Text.r, style.Text.g, style.Text.b, .22f); scan.raycastTarget = false; scan.enabled = false;
        scanRect.SetAsLastSibling();
        var intro = Get<CombatHudIntro>(root.transform); intro.Group = Get<CanvasGroup>(root.transform);
        intro.RevealMask = mask; intro.MaskGraphic = graphic; intro.ScanGraphic = scan; intro.MaterialTemplate = material;
        intro.SkillHud = skill; intro.Stage = stage; graphic.enabled = false;
    }
    public static void ApplySettingsPreview(GameObject root, CombatHudStyle style)
    {
        var view = root.GetComponent<AppSettingsView>();
        view.HudScale.minValue = UiDisplaySettings.MinimumScale * 100;
        view.HudScale.maxValue = UiDisplaySettings.MaximumScale * 100;
        var preview = view.Preview;
        var skills = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab");
        var vitals = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab");
        var mapStyle = AssetDatabase.LoadAssetAtPath<TacticalHudStyle>("Assets/Resources/Core/TacticalHudStyle.asset");
        if (skills == null || vitals == null || mapStyle == null)
            throw new InvalidOperationException("Build the field HUD and tactical view before authoring the settings preview.");

        // 미리보기 영역만 교체합니다. 메뉴 버튼, 설정 직렬화와 프리팹 GUID는 그대로 유지합니다.
        foreach (Transform child in preview.Cast<Transform>().ToArray())
            UnityEngine.Object.DestroyImmediate(child.gameObject);

        var terrain = Get<RawImage>(Rect("Stage terrain", preview, 1920, 1080));
        terrain.texture = mapStyle.OverviewTerrain;
        terrain.uvRect = new Rect(.24f, .32f, .44f, .25f);
        terrain.color = new Color(.56f, .62f, .60f);
        terrain.raycastTarget = false;
        terrain.transform.SetAsFirstSibling();

        var skillHud = skills.GetComponent<PlayerSkillHud>();
        for (int i = 0; i < 2; i++)
        {
            var slot = CopyPart(skillHud.SlotRect(i), preview, "Skill " + i);
            var face = (RectTransform)slot.Find("Skill Card Face");
            face.GetComponentInChildren<CombatHudArt>(true).Show(i == 0 ? PlayerSkillId.Bomb : PlayerSkillId.LureBeacon);
            face.Find("V6 Empty").gameObject.SetActive(false);
            var slotData = new SerializedObject(slot.GetComponent<PlayerSkillSlotView>());
            if (slotData.FindProperty("_cooldown").objectReferenceValue is Image cooldown) cooldown.enabled = false;
            face.Find("V6 Count").GetComponent<TMP_Text>().text = i == 0 ? "1" : "2";
            var available = slot.Find("Available Skill");
            if (available != null) available.gameObject.SetActive(false);
            StripControls(slot);
        }

        var weapon = Rect("Weapon", preview, 490, 100);
        var stack = skills.GetComponentInChildren<CombatWeaponStack>(true);
        var backing = CopyPart(stack.PanelRect, weapon, "Magazine");
        backing.anchoredPosition = new Vector2(40, 0);
        var equipped = stack.Slots.Single(slot => slot.Weapon == WeaponType.DefaultGun);
        var gun = CopyPart(equipped.transform, weapon, "Equipped weapon");
        gun.anchoredPosition = backing.anchoredPosition;
        gun.GetComponent<CanvasGroup>().alpha = 1;
        var numbers = CopyPart(stack.NumberButtons[0].transform.parent, weapon, "Weapon numbers");
        numbers.anchoredPosition = new Vector2(0, 6);
        var ammo = backing.Find("Magazine Dock/Magazine Content/Round Count")?.GetComponent<TMP_Text>() ??
            backing.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(label => label.name == "Round Count");
        if (ammo != null) ammo.text = "12<size=65%><color=#9AA39B> / 15</color></size>";
        StripControls(weapon);

        foreach (var sourceGroup in vitals.GetComponentsInChildren<CombatVitalsGroup>(true))
        {
            bool control = sourceGroup.RightEdge;
            var part = CopyPart(sourceGroup.transform, preview, control ? "Control Unit" : "Player Health");
            part.GetComponent<CombatVitalsGroup>().RenderPreview(control ? 1236 : 312,
                control ? 1500 : 400, 360, 500);
            StripControls(part);
        }

        var clock = CopyPart(skills.GetComponentInChildren<CombatHudHeader>(true).transform, preview, "Clock");
        var header = clock.GetComponent<CombatHudHeader>();
        header.ClockLabel.text = "DAY 04:25";
        header.SetConfirmedOccupancy(28, 100);
        StripControls(clock);

        view.PreviewMinimapSize = mapStyle.LocalMapSize;
        var map = Rect("Minimap", preview, view.PreviewMinimapSize, view.PreviewMinimapSize);
        PreviewMinimap(map, mapStyle.OverviewTerrain);
        var shortcut = CopyPart(mapStyle.ViewPrefab.ToggleMap.transform, preview, "Map shortcut");
        shortcut.sizeDelta = Vector2.one * FieldHudLayout.MapButtonSize;
        StripControls(shortcut);
        view.ShowHudPreview(new UiDisplaySettings(false));
    }

    private static RectTransform CopyPart(Transform source, Transform parent, string name)
    {
        var clone = (RectTransform)UnityEngine.Object.Instantiate(source.gameObject, parent, false).transform;
        clone.name = name;
        clone.gameObject.SetActive(true);
        clone.localScale = Vector3.one;
        clone.localRotation = Quaternion.identity;
        return clone;
    }

    private static void StripControls(RectTransform part)
    {
        foreach (var behaviour in part.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != null && behaviour is not Graphic && behaviour is not Mask && behaviour is not RectMask2D &&
                behaviour is not Selectable)
                UnityEngine.Object.DestroyImmediate(behaviour);
        foreach (var control in part.GetComponentsInChildren<Selectable>(true))
            UnityEngine.Object.DestroyImmediate(control);
        foreach (var graphic in part.GetComponentsInChildren<Graphic>(true))
            graphic.raycastTarget = false;
        foreach (var group in part.GetComponentsInChildren<CanvasGroup>(true))
            group.interactable = group.blocksRaycasts = false;
        foreach (var child in part.GetComponentsInChildren<RectTransform>(true).Reverse())
        {
            if (child == part) continue;
            if (!child.gameObject.activeSelf || (child.childCount == 0 && !child.GetComponents<Graphic>().Any(g => g.enabled)))
                UnityEngine.Object.DestroyImmediate(child.gameObject);
        }
    }

    public static void UpdateSettingsPreview()
    {
        var style = AssetDatabase.LoadAssetAtPath<CombatHudStyle>(HudV6AssetImport.StylePath);
        Patch("Assets/Prefabs/UI/Common/SettingsScreen.prefab", root => ApplySettingsPreview(root, style));
        AssetDatabase.SaveAssets();
    }

    [MenuItem("Tools/TeamHJD/The Developer/HUD v6/Update skill controls and settings preview")]
    public static void UpdateFieldInteraction()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Use Edit Mode.");
        HudV6PrefabSetup.UpdateSkillControls();
        UpdateSettingsPreview();
        CommonUiPrefabSetup.UpdateEntryBackdrop();
    }

    [MenuItem("Tools/TeamHJD/The Developer/HUD v6/Add hub status shortcut")]
    public static void UpdateHubStatusShortcut()
    {
        const string path = "Assets/Prefabs/UI/PlayerHubStatusHUD.prefab";
        var style = AssetDatabase.LoadAssetAtPath<CombatHudStyle>(HudV6AssetImport.StylePath);
        var common = AssetDatabase.LoadAssetAtPath<TeamHJD.Game.Presentation.AppScreenStyle>("Assets/Resources/Core/AppScreenStyle.asset");
        Patch(path, root =>
        {
            var existing = root.transform.Find("Hub status shortcut");
            var button = existing != null ? existing.GetComponent<Button>() :
                UnityEngine.Object.Instantiate(common.SettingsPrefab.Back, root.transform, false);
            button.name = "Hub status shortcut";
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.zero;
            rect.sizeDelta = new Vector2(168, 49);
            rect.anchoredPosition = new Vector2(42, 36);
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            var feedback = button.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>();
            feedback.Label.text = "<space=39>상태";
            feedback.Label.fontSize = 23;
            var key = Get<TextMeshProUGUI>(Rect("Status key", button.transform, 34, 37));
            key.rectTransform.anchorMin = key.rectTransform.anchorMax = new Vector2(0, .5f);
            key.rectTransform.anchoredPosition = new Vector2(38, 0);
            key.font = style.LabelFont;
            key.text = "I";
            key.fontSize = 25;
            key.color = style.Accent;
            key.alignment = TextAlignmentOptions.Center;
            key.raycastTarget = false;
            var group = Get<CanvasGroup>(button);
            group.alpha = 0;
            group.blocksRaycasts = group.interactable = false;
            Get<PlayerHubStatusShortcut>(button).Panel = root.GetComponent<PlayerStatusPanel>();
        });
        AssetDatabase.SaveAssets();
    }

    private static void PreviewMinimap(RectTransform map, Texture2D terrain)
    {
        if (map.TryGetComponent<Mask>(out var oldMask)) UnityEngine.Object.DestroyImmediate(oldMask);
        if (map.TryGetComponent<Image>(out var oldFace)) UnityEngine.Object.DestroyImmediate(oldFace);
        var outer = Get<CombatHudShape>(map);
        outer.Shape = CombatHudShape.Form.KeyBadge;
        outer.Face = Color.black;
        outer.color = new Color(.35f, .43f, .40f);
        outer.raycastTarget = false;
        float diameter = map.sizeDelta.x;
        var clip = Rect("Circle clip", map, diameter - 10, diameter - 10);
        var previousTerrain = map.Find("Terrain");
        if (previousTerrain != null) previousTerrain.SetParent(clip, false);
        var fill = Get<CombatHudShape>(clip);
        fill.Shape = CombatHudShape.Form.KeyBadge;
        fill.Face = Color.white;
        fill.raycastTarget = false;
        Get<Mask>(clip).showMaskGraphic = false;
        var circle = Get<RawImage>(Rect("Terrain", clip, diameter - 6, diameter - 6));
        circle.texture = terrain;
        circle.raycastTarget = false;
        circle.uvRect = new Rect(.38f, .38f, .24f, .24f);
    }

    private static void Symbol(RectTransform root, CombatHudSymbol.Shape shape, Color color, float stroke)
    {
        var old = root.GetComponent<Image>(); if (old != null) old.enabled = false;
        var rect = Rect("Clean Symbol", root, root.rect.width, root.rect.height);
        Get<CanvasRenderer>(rect);
        var symbol = Get<CombatHudSymbol>(rect); symbol.Symbol = shape; symbol.color = color; symbol.Stroke = stroke; symbol.raycastTarget = false;
    }
    private static void Text(TMP_Text text, Vector2 size, Vector2 position, float font)
    { text.rectTransform.sizeDelta = size; text.rectTransform.anchoredPosition = position; text.fontSize = font; }
    private static void Place(RectTransform rect, float w, float h, float x, float y)
    { rect.sizeDelta = new Vector2(w, h); rect.anchoredPosition = new Vector2(x, y); }
    private static RectTransform Rect(string name, Transform parent, float w, float h)
    {
        var rect = parent.Cast<Transform>().FirstOrDefault(t => t.name == name) as RectTransform;
        if (rect == null) { rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>(); rect.SetParent(parent, false); }
        rect.gameObject.layer = 5; rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
        rect.sizeDelta = new Vector2(w, h); rect.anchoredPosition = Vector2.zero; return rect;
    }
    private static T Get<T>(Component parent) where T : Component
    { var existing = parent.GetComponent<T>(); return existing != null ? existing : parent.gameObject.AddComponent<T>(); }
}
