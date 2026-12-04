using System;
using UnityEngine;

namespace TeamHJD.Game.Presentation
{
    public enum TerritoryDisplay { Always, Changes, Hidden }

    /// <summary>App이 소유하는 표시 설정입니다. 게임 데이터와 별개이며 Apply 때만 로컬에 저장합니다.</summary>
    public sealed class UiDisplaySettings
    {
        public const float MinimumScale = .75f, MaximumScale = 1.1f, DefaultScale = .85f;
        private const string PreferenceKey = "CBC.UI.HudScale";
        private const string MinimapKey = "CBC.UI.FieldMinimap";
        private const string OverviewKey = "CBC.UI.TacticalOverview";
        private const string CompactMinimapKey = "CBC.UI.CompactMinimap";
        private const string TerritoryKey = "CBC.UI.FieldTerritory";
        private string _fieldDebugMatch;
        public float HudScale { get; private set; }
        public bool ShowFieldMinimap { get; private set; }
        public bool ShowTacticalOverview { get; private set; }
        public bool CompactMinimap { get; set; }
        public TerritoryDisplay FieldTerritory { get; set; }
        public bool RevealFieldForDebug { get; private set; }
        public static bool CanShowFieldDebug => UnityEngine.Application.isEditor || Debug.isDebugBuild;
        public event Action<float> Changed;
        public UiDisplaySettings(bool loadSaved = true)
        {
            HudScale = Sanitize(loadSaved ? PlayerPrefs.GetFloat(PreferenceKey, DefaultScale) : DefaultScale);
            ShowFieldMinimap = !loadSaved || PlayerPrefs.GetInt(MinimapKey, 1) != 0;
            ShowTacticalOverview = loadSaved && PlayerPrefs.GetInt(OverviewKey, 0) != 0;
            CompactMinimap = loadSaved && PlayerPrefs.GetInt(CompactMinimapKey, 0) != 0;
            FieldTerritory = loadSaved
                ? (TerritoryDisplay)Mathf.Clamp(PlayerPrefs.GetInt(TerritoryKey, 0), 0, (int)TerritoryDisplay.Hidden)
                : TerritoryDisplay.Always;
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
        public void Save()
        {
            PlayerPrefs.SetFloat(PreferenceKey, HudScale);
            PlayerPrefs.SetInt(MinimapKey, ShowFieldMinimap ? 1 : 0);
            PlayerPrefs.SetInt(OverviewKey, ShowTacticalOverview ? 1 : 0);
            PlayerPrefs.SetInt(CompactMinimapKey, CompactMinimap ? 1 : 0);
            PlayerPrefs.SetInt(TerritoryKey, (int)FieldTerritory);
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
