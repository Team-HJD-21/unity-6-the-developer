using System;
using TMPro;
using UnityEngine;

namespace TeamHJD.Game.Presentation
{
    public enum TerritoryDisplay { Always, Changes, Hidden }
    public enum SkillDockPosition { Left, Center, Right }
    public enum SkillPickerInput { Scroll, ClickThenScroll }
    public enum FacilityAlertPlacement { ScreenEdge, AroundPlayer }
    public enum FieldTurretInfoMode { Hidden, Hover, OnScreen }

    public static class SkillDockLayout
    {
        public static readonly Vector2 SlotSize = new(98, 101);
        private const float SlotSpacing = 108, ColumnSpacing = 109, LowerSlot = 300;

        public static Vector2 Anchor(SkillDockPosition dock) => new(dock switch
        {
            SkillDockPosition.Left => 0,
            SkillDockPosition.Right => 1,
            _ => .5f
        }, 0);

        public static float Offset(SkillDockPosition dock, float scale, bool battle = false)
        {
            if (battle) return -(FieldHudLayout.Edge + (SlotSpacing + SlotSize.x) * .5f) * scale;
            return scale * (dock switch
            {
                SkillDockPosition.Left => FieldHudLayout.Edge + SlotSize.x * .5f,
                SkillDockPosition.Right => -FieldHudLayout.Edge - SlotSize.x * .5f,
                _ => 0f
            });
        }

        public static Vector2 SlotOffset(SkillDockPosition dock, int slot, bool battle = false)
        {
            if (!battle && dock != SkillDockPosition.Center) return new Vector2(0, LowerSlot + (1 - slot) * ColumnSpacing);
            float y = battle ? FieldHudLayout.WeaponBottom + SlotSize.y * .5f : 113;
            return new Vector2((slot == 0 ? -.5f : .5f) * SlotSpacing, y);
        }

        /// <summary>실제 슬롯과 설정의 같은 카드에서 스킬 그림·수량·키의 읽는 순서를 맞춥니다.</summary>
        public static void PlaceCardContents(RectTransform face, SkillDockPosition dock)
        {
            if (face == null) return;
            float inward = dock == SkillDockPosition.Left ? 1 : dock == SkillDockPosition.Right ? -1 : 0;
            bool vertical = inward != 0;
            var artCenter = new Vector2(10 * inward, vertical ? 3 : 9);
            Place("V6 Key", new Vector2(-33 * inward, vertical ? 3 : -34), new Vector2(vertical ? 26 : 35, 26));
            if (face.Find("V6 Key") is Transform key && key.TryGetComponent<TMP_Text>(out var label))
            {
                label.alignment = TextAlignmentOptions.MidlineGeoAligned;
                label.margin = Vector4.zero;
            }
            Place("V6 Art", artCenter, Vector2.one * (vertical ? 57 : 63));
            Place("V6 Empty", artCenter, new Vector2(39, 39));
            var countCenter = new Vector2(vertical ? 30 * inward : 31, -34);
            Place("V6 Count Well", countCenter, new Vector2(31, 20));
            Place("V6 Count", countCenter, new Vector2(27, 19));

            void Place(string name, Vector2 point, Vector2 size)
            {
                if (face.Find(name) is not RectTransform child) return;
                child.anchorMin = child.anchorMax = child.pivot = Vector2.one * .5f;
                child.anchoredPosition = point;
                child.sizeDelta = size;
            }
        }
    }

    /// <summary>필드와 설정 미리보기에서 사용하는 1920×1080 기준 HUD 배치입니다.</summary>
    public static class FieldHudLayout
    {
        public const float Edge = 50, PlayerVitalsWidth = 314, PlayerVitalsTop = 234;
        public const float VitalsHeight = 54, ControlWidth = 512, ControlHeight = 78;
        public const float WeaponBottom = 64;
        public const float MinimapTop = 36, MapButtonSize = 44;
        public static readonly Vector2 PlayerVitals = new(Edge, PlayerVitalsTop);
        public static readonly Vector2 ControlUnit = new(-Edge, WeaponBottom + ControlHeight);

        public static Vector2 MinimapCenter(float size) => new(-Edge - size * .5f, -MinimapTop - size * .5f);

        public static Vector2 MapButtonCenter(float minimapSize) => new(
            -Edge - (minimapSize > 0 ? minimapSize : MapButtonSize) * .5f,
            -MinimapTop - MapButtonSize * .5f - (minimapSize > 0 ? minimapSize + 31 : 0));
    }

    /// <summary>App이 소유하는 HUD와 조작 환경 설정입니다. 설정에서 적용할 때 로컬에 저장합니다.</summary>
    public sealed class UiDisplaySettings
    {
        public const float MinimumScale = .70f, MaximumScale = 1.25f, DefaultScale = .85f;
        private const string PreferenceKey = "CBC.UI.HudScale";
        private const string MinimapKey = "CBC.UI.FieldMinimap";
        private const string OverviewKey = "CBC.UI.TacticalOverview";
        // 전술지도에서 먼저 쓰던 설정을 화면 설정과 공유한다.
        private const string TerrainDetailKey = "TheDeveloper.Tactical.Scenery.v1";
        private const string CompactMinimapKey = "CBC.UI.CompactMinimap";
        private const string TerritoryKey = "CBC.UI.FieldTerritory";
        private const string FieldTurretInfoKey = "CBC.UI.FieldTurretInfo";
        private const string SkillDockKey = "CBC.UI.SkillDock";
        private const string SkillPickerInputKey = "CBC.UI.SkillPickerInput";
        private const string FacilityAlertKey = "CBC.UI.FacilityAlertPlacement";
        private const string ReduceHudMotionKey = "CBC.UI.ReduceHudMotion";
        private const string LowFacilityHealthKey = "CBC.UI.LowFacilityHealthPercent";
        private const string FacilityHitHoldKey = "CBC.UI.FacilityHitHoldSeconds";
        private const string TeammateBearingKey = "CBC.UI.TeammateBearing";
        private string _fieldDebugMatch;
        public float HudScale { get; private set; }
        public bool ShowFieldMinimap { get; private set; }
        public bool ShowTacticalOverview { get; private set; }
        public bool ShowTerrainDetail { get; set; }
        public bool CompactMinimap { get; set; }
        public FieldTurretInfoMode TurretInfo { get; set; }
        public TerritoryDisplay FieldTerritory { get; set; }
        public SkillDockPosition SkillDock { get; set; }
        public SkillPickerInput SkillInput { get; set; }
        public FacilityAlertPlacement FacilityAlerts { get; set; }
        public bool ReduceHudMotion { get; set; }
        public int LowFacilityHealthPercent { get; set; } = 10;
        public int FacilityHitHoldSeconds { get; set; }
        public bool ShowTeammateBearing { get; set; } = true;
        public bool RevealFieldForDebug { get; private set; }
        public static bool CanShowFieldDebug => UnityEngine.Application.isEditor || Debug.isDebugBuild;
        public event Action<float> Changed;
        public UiDisplaySettings(bool loadSaved = true)
        {
            HudScale = Sanitize(loadSaved ? PlayerPrefs.GetFloat(PreferenceKey, DefaultScale) : DefaultScale);
            ShowFieldMinimap = !loadSaved || PlayerPrefs.GetInt(MinimapKey, 1) != 0;
            ShowTacticalOverview = loadSaved && PlayerPrefs.GetInt(OverviewKey, 0) != 0;
            ShowTerrainDetail = !loadSaved || PlayerPrefs.GetInt(TerrainDetailKey, 1) != 0;
            CompactMinimap = loadSaved && PlayerPrefs.GetInt(CompactMinimapKey, 0) != 0;
            // 기존 저장의 0(숨김)과 1(호버)을 그대로 읽습니다.
            TurretInfo = loadSaved ? (FieldTurretInfoMode)Mathf.Clamp(PlayerPrefs.GetInt(FieldTurretInfoKey, 1), 0, 2) : FieldTurretInfoMode.Hover;
            FieldTerritory = loadSaved
                ? (TerritoryDisplay)Mathf.Clamp(PlayerPrefs.GetInt(TerritoryKey, 0), 0, (int)TerritoryDisplay.Hidden)
                : TerritoryDisplay.Always;
            SkillDock = loadSaved
                ? (SkillDockPosition)Mathf.Clamp(PlayerPrefs.GetInt(SkillDockKey), 0, (int)SkillDockPosition.Right)
                : SkillDockPosition.Left;
            SkillInput = loadSaved && PlayerPrefs.GetInt(SkillPickerInputKey) == (int)SkillPickerInput.ClickThenScroll
                ? SkillPickerInput.ClickThenScroll : SkillPickerInput.Scroll;
            FacilityAlerts = loadSaved && PlayerPrefs.GetInt(FacilityAlertKey) == (int)FacilityAlertPlacement.AroundPlayer
                ? FacilityAlertPlacement.AroundPlayer : FacilityAlertPlacement.ScreenEdge;
            ReduceHudMotion = loadSaved && PlayerPrefs.GetInt(ReduceHudMotionKey) != 0;
            if (loadSaved)
            {
                int threshold = PlayerPrefs.GetInt(LowFacilityHealthKey, 10);
                LowFacilityHealthPercent = threshold is 0 or 10 or 25 or 40 ? threshold : 10;
                int duration = PlayerPrefs.GetInt(FacilityHitHoldKey);
                FacilityHitHoldSeconds = duration is 2 or 8 ? duration : 0;
                ShowTeammateBearing = PlayerPrefs.GetInt(TeammateBearingKey, 1) != 0;
            }
        }
        public static float Sanitize(float value) => float.IsFinite(value)
            ? Mathf.Round(Mathf.Clamp(value, MinimumScale, MaximumScale) * 100) / 100f : DefaultScale;
        public void SetHudScale(float value)
        {
            value = Sanitize(value);
            if (Mathf.Approximately(value, HudScale)) return;
            HudScale = value; Changed?.Invoke(value);
        }
        public void SetMapViews(bool minimap, bool overview)
        {
            ShowFieldMinimap = minimap;
            ShowTacticalOverview = overview;
        }
        public void BindFieldDebugMatch(string matchId)
        {
            if (string.Equals(matchId, _fieldDebugMatch, StringComparison.Ordinal)) return;
            _fieldDebugMatch = matchId;
            RevealFieldForDebug = false;
        }
        public void SetFieldDebugReveal(bool show) => RevealFieldForDebug = show && CanShowFieldDebug && !string.IsNullOrEmpty(_fieldDebugMatch);
        public void SaveTerrainDetail() => PlayerPrefs.SetInt(TerrainDetailKey, ShowTerrainDetail ? 1 : 0);
        public void Save()
        {
            PlayerPrefs.SetFloat(PreferenceKey, HudScale);
            PlayerPrefs.SetInt(MinimapKey, ShowFieldMinimap ? 1 : 0);
            PlayerPrefs.SetInt(OverviewKey, ShowTacticalOverview ? 1 : 0);
            SaveTerrainDetail();
            PlayerPrefs.SetInt(CompactMinimapKey, CompactMinimap ? 1 : 0);
            PlayerPrefs.SetInt(TerritoryKey, (int)FieldTerritory);
            PlayerPrefs.SetInt(FieldTurretInfoKey, (int)TurretInfo);
            PlayerPrefs.SetInt(SkillDockKey, (int)SkillDock);
            PlayerPrefs.SetInt(SkillPickerInputKey, (int)SkillInput);
            PlayerPrefs.SetInt(FacilityAlertKey, (int)FacilityAlerts);
            PlayerPrefs.SetInt(ReduceHudMotionKey, ReduceHudMotion ? 1 : 0);
            PlayerPrefs.SetInt(LowFacilityHealthKey, LowFacilityHealthPercent);
            PlayerPrefs.SetInt(FacilityHitHoldKey, FacilityHitHoldSeconds);
            PlayerPrefs.SetInt(TeammateBearingKey, ShowTeammateBearing ? 1 : 0);
            PlayerPrefs.Save();
        }
    }

    public static class UiMotion
    {
        public static float Sigmoid(float time, float slope = 10f)
        {
            time = Mathf.Clamp01(time); slope = Mathf.Max(.01f, slope);
            float start = 1f / (1f + Mathf.Exp(slope * .5f));
            float end = 1f / (1f + Mathf.Exp(-slope * .5f));
            return (1f / (1f + Mathf.Exp(-slope * (time - .5f))) - start) / (end - start);
        }
    }
}

namespace TeamHJD.Game.Presentation.Scene
{
    public interface IUiDisplaySettingsConsumer
    {
        void BindUiDisplaySettings(UiDisplaySettings settings);
    }
}
