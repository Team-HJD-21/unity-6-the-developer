using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>같은 월드 시야 텍스처를 출력 카메라와 두 지도에 각자 투영합니다.</summary>
internal sealed class FieldMapSurfaces : IDisposable
{
    private readonly TacticalHudView _view;
    private readonly TacticalHudStyle _style;
    private readonly Surface _field, _tactical, _overview, _mini;
    private readonly TacticalGoalArrow _player;
    private readonly Image _controlUnit;
    private readonly TacticalGoalArrow _controlDirection;
    private readonly RectTransform _navigator;
    private readonly float _navigatorHeight;
    private readonly List<Image> _markers = new();
    private readonly Material _regionMaterial, _originalRegionMaterial;
    private bool _insideMini;

    public FieldMapSurfaces(TacticalHudView view, TacticalHudStyle style)
    {
        _view = view;
        _style = style;
        _navigator = (RectTransform)view.Overview.parent;
        _navigatorHeight = _navigator.sizeDelta.y;
        _originalRegionMaterial = view.TerritoryFill.material;
        _regionMaterial = new Material(_originalRegionMaterial);
        view.TerritoryFill.material = view.OverviewFill.material = _regionMaterial;
        var material = Resources.Load<Material>("Core/FieldMapMaterial");
        _field = new Surface("Field fog", (RectTransform)view.transform, material, 0);
        _field.Rect.SetAsFirstSibling();
        _tactical = new Surface("Shared tactical terrain", view.WorldClip, material, 1);
        Stretch(_tactical.Rect);
        _tactical.Rect.SetAsFirstSibling();
        _overview = new Surface("Shared overview terrain", view.Overview, material, 1);
        _overview.Rect.SetSiblingIndex(1);
        _mini = new Surface("Local minimap", (RectTransform)view.transform, material, 2);
        _mini.Rect.anchorMin = _mini.Rect.anchorMax = Vector2.one;

        _player = AddGraphic<TacticalGoalArrow>("Local heading", _mini.Rect, new Vector2(15, 18));
        _player.color = style.Common.Text;
        _controlUnit = AddGraphic<Image>("Known CU", _mini.Rect, Vector2.one * 21);
        _controlUnit.sprite = style.Common.Get("owner_cu");
        _controlUnit.preserveAspect = true;
        _controlUnit.color = style.Common.Power;
        _controlDirection = AddGraphic<TacticalGoalArrow>("CU bearing", _mini.Rect, new Vector2(14, 13));
        _controlDirection.color = style.Common.Power;
        var north = AddGraphic<TextMeshProUGUI>("North", _mini.Rect, new Vector2(22, 20));
        north.font = style.Common.LabelFont;
        north.text = "N";
        north.fontSize = 17;
        north.alignment = TextAlignmentOptions.Center;
        north.color = style.Common.Text;
        north.rectTransform.anchorMin = north.rectTransform.anchorMax = new Vector2(.5f, 1f);
        north.rectTransform.anchoredPosition = new Vector2(0, -13f);
    }

    public void Render(TacticalCommandController owner, FieldVisibility sight, bool showFog, bool showMini,
        bool showOverview, bool debugReveal, float hudScale, bool compact)
    {
        var camera = owner.OutputCamera;
        bool mapCamera = showFog && owner.IsOpen;
        if (showFog)
        {
            Rect field = owner.CurrentCameraRect;
            Vector2 min = owner.CanvasPoint(camera.pixelRect.min), max = owner.CanvasPoint(camera.pixelRect.max);
            _field.Rect.anchoredPosition = (min + max) * .5f;
            _field.Rect.sizeDelta = max - min;
            _field.Paint(sight, _style, field, debugReveal);
            if (mapCamera) _tactical.Paint(sight, _style, field, debugReveal, owner.ShowScenery);
        }
        _field.SetVisible(showFog);
        _tactical.SetVisible(mapCamera);
        var geometry = owner.Regions?.Definition.Geometry;
        if (geometry != null && owner.IsOpen)
        {
            var regionBounds = new Vector4((float)geometry.MinimumX, (float)geometry.MinimumY,
                (float)(geometry.MaximumX - geometry.MinimumX), (float)(geometry.MaximumY - geometry.MinimumY));
            Rect vision = sight.Bounds;
            _regionMaterial.SetVector("_RegionBounds", regionBounds);
            _regionMaterial.SetVector("_VisionBounds", new Vector4(vision.x, vision.y, vision.width, vision.height));
            _regionMaterial.SetTexture("_FieldSight", sight.Mask);
            _regionMaterial.SetFloat("_ApplyFieldSight", debugReveal ? 0 : 1);
        }
        _view.Overview.gameObject.SetActive(showOverview);
        if (owner.IsOpen)
        {
            var nav = _navigator.sizeDelta;
            nav.y = showOverview || (_view.SettingsDrawer != null && _view.SettingsDrawer.gameObject.activeSelf) ? _navigatorHeight : 54;
            _navigator.sizeDelta = nav;
        }
        _view.OverviewTerrain.enabled = false;
        if (showOverview)
        {
            Rect fit = TacticalMapMath.Fit(_view.Overview.rect, owner.WorldBounds);
            _overview.Rect.anchoredPosition = fit.center;
            _overview.Rect.sizeDelta = fit.size;
            _overview.Paint(sight, _style, owner.WorldBounds, debugReveal, owner.ShowScenery);
        }
        _overview.SetVisible(showOverview);
        _mini.SetVisible(showMini);
        if (showMini) RenderMini(owner, sight, debugReveal, hudScale, compact);
    }

    private void RenderMini(TacticalCommandController owner, FieldVisibility sight, bool debugReveal, float hudScale, bool compact)
    {
        float size = compact ? _style.LocalMapSize * .8f : _style.LocalMapSize;
        float radius = _style.LocalMapRadius;
        Vector2 player = owner.PlayerPosition;
        _mini.Rect.sizeDelta = Vector2.one * size;
        _mini.Rect.localScale = Vector3.one * hudScale;
        _mini.Rect.anchoredPosition = new Vector2(-size * .5f - 58, -size * .5f - 42) * hudScale;
        _mini.Paint(sight, _style, new Rect(player - Vector2.one * radius, Vector2.one * radius * 2), debugReveal);

        var aim = GameInput.PointerPosition - (Vector2)owner.OutputCamera.WorldToScreenPoint(player);
        if (aim.sqrMagnitude > 1) Turn(_player, aim);
        bool known = owner.TryControlPosition(out var cu);
        Vector2 delta = cu - player;
        float distance = delta.magnitude;
        _insideMini = distance <= radius + (_insideMini ? .4f : -.4f);
        _controlUnit.enabled = known && _controlUnit.sprite != null;
        _controlDirection.enabled = known && !_insideMini;
        _controlUnit.rectTransform.anchoredPosition =
            _insideMini ? delta * (size * .5f / radius) : delta.normalized * (size * .5f - 3f);
        if (_controlDirection.enabled)
        {
            _controlDirection.rectTransform.anchoredPosition = delta.normalized * (size * .5f + 13);
            Turn(_controlDirection, delta);
        }

        int used = 0;
        foreach (var turret in owner.Turrets)
        {
            Vector2 at = TacticalCommandController.Point(turret);
            if (!owner.CanPresentFieldPoint(at)) continue;
            PutMarker(at, _style.GlyphFor(turret.DefinitionId.Value), turret.IsDestroyed ? _style.Inactive : _style.Common.Text, 15);
        }
        foreach (var enemy in owner.Enemies)
            if (owner.CanPresentFieldPoint(enemy)) PutMarker(enemy, _style.EnemyGlyph, _style.Enemy, 5);
        for (int i = used; i < _markers.Count; i++) _markers[i].gameObject.SetActive(false);
        _player.rectTransform.SetAsLastSibling();
        _controlUnit.rectTransform.SetAsLastSibling();
        _controlDirection.rectTransform.SetAsLastSibling();

        void PutMarker(Vector2 at, Sprite sprite, Color tint, float markerSize)
        {
            var offset = (at - player) * (size * .5f / radius);
            if (sprite == null || offset.sqrMagnitude >= Mathf.Pow(size * .5f - markerSize, 2)) return;
            if (used == _markers.Count)
            {
                var icon = AddGraphic<Image>("Local map marker", _mini.Rect, Vector2.one * markerSize);
                icon.preserveAspect = true;
                _markers.Add(icon);
            }
            var marker = _markers[used++];
            marker.gameObject.SetActive(true);
            marker.sprite = sprite;
            marker.color = tint;
            marker.rectTransform.sizeDelta = Vector2.one * markerSize;
            marker.rectTransform.anchoredPosition = offset;
        }
    }

    private static void Turn(TacticalGoalArrow arrow, Vector2 direction)
    {
        arrow.rectTransform.localEulerAngles = new Vector3(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90);
    }

    private static T AddGraphic<T>(string name, RectTransform parent, Vector2 size) where T : Graphic
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        var component = child.AddComponent<T>();
        component.raycastTarget = false;
        return component;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private sealed class Surface : IDisposable
    {
        private readonly RawImage _image;
        private readonly Material _material;
        public RectTransform Rect => _image.rectTransform;

        public Surface(string name, RectTransform parent, Material template, int surface)
        {
            _image = surface == 2
                ? AddGraphic<LocalMinimapGraphic>(name, parent, Vector2.zero)
                : AddGraphic<RawImage>(name, parent, Vector2.zero);
            _image.raycastTarget = surface == 2;
            if (template != null)
            {
                _material = new Material(template);
                _material.SetFloat("_Surface", surface);
                _image.material = _material;
            }
            SetVisible(false);
        }

        public void Paint(FieldVisibility sight, TacticalHudStyle style, Rect world, bool reveal, bool terrainDetail = true)
        {
            if (_material == null) return;
            _image.texture = sight.Mask;
            bool hasTerrain = style.OverviewTerrain != null && _image.gameObject.scene.path == style.TerrainScene;
            _material.SetTexture("_TerrainTex", hasTerrain ? style.OverviewTerrain : Texture2D.blackTexture);
            _material.SetVector("_TerrainBounds", Vector(hasTerrain ? style.TerrainBounds : sight.Bounds));
            _material.SetVector("_VisionBounds", Vector(sight.Bounds));
            _material.SetVector("_DrawBounds", Vector(world));
            _material.SetFloat("_RevealAll", reveal ? 1 : 0);
            _material.SetFloat("_TerrainDetail", terrainDetail ? 1 : 0);
        }

        public void SetVisible(bool visible) => _image.gameObject.SetActive(visible && _material != null);
        public void Dispose() { if (_material != null) UnityEngine.Object.Destroy(_material); }
        private static Vector4 Vector(Rect rect) => new(rect.xMin, rect.yMin, Mathf.Max(.001f, rect.width), Mathf.Max(.001f, rect.height));
    }

    public void Dispose()
    {
        if (_view != null && _view.TerritoryFill != null && _view.OverviewFill != null)
            _view.TerritoryFill.material = _view.OverviewFill.material = _originalRegionMaterial;
        UnityEngine.Object.Destroy(_regionMaterial);
        _field.Dispose();
        _tactical.Dispose();
        _overview.Dispose();
        _mini.Dispose();
    }
}
