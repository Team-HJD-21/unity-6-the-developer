// 날씨 원본과 복원 정책이 동일한 저장 항목과 난수 흐름을 식별할 때 사용합니다.
namespace TeamHJD.Game.Domain
{
    /// <summary>기존 저장 파일을 읽을 때도 유지해야 하는 날씨 식별자입니다.</summary>
    public static class WeatherStateKeys
    {
        public const string CheckpointSection = "world/weather";
        public const string RandomStream = "weather";
    }
}
