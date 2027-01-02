using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace Map
{
    internal static class StageOneLighting
    {
        public const string ScenePath = "Assets/Scenes/Gameplay/Stage_1.unity";

        public static bool IsOvercast(WeatherManager weather) =>
            weather && weather.CurrentWeather is WeatherManager.Weather.RAIN or WeatherManager.Weather.THUNDERSTORM;

        public static Vector4 Sky(IMatchDayNightCycle clock, WeatherManager weather)
        {
            bool day = clock.Phase == DayNightPhase.Day;
            double duration = day ? clock.DaySeconds : clock.NightSeconds;
            double remaining = clock.RemainingSeconds;
            if (!double.IsFinite(duration) || duration <= 0 || !double.IsFinite(remaining)) return default;
            float t = Mathf.Clamp01((float)(1 - remaining / duration));
            float dawn = day ? Fade(t, .30f) : Fade(1 - t, .25f);
            float dusk = day ? Fade(1 - t, .33f) : Fade(t, .25f);
            float moon = day ? 0f : 1 - dawn - dusk;
            return new Vector4(dawn, dusk, moon, IsOvercast(weather) ? 1f : 0f); // 구간이 바뀌는 순간 양쪽의 새벽빛과 노을빛을 맞춘다.
        }

        private static float Fade(float elapsed, float span) => Mathf.SmoothStep(1f, 0f, elapsed / span);
    }
}
