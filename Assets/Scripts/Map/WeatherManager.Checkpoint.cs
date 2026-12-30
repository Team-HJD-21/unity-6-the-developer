// Host가 전장을 저장할 때 현재 날씨와 예고 순서, 예고를 뽑은 시간대를 world/weather에 기록합니다.
// 일반 이어하기에서는 Core가 난수와 낮밤을 복원한 뒤 저장된 예고를 다시 추첨하지 않고 적용합니다.
// 안전장치 복귀에서는 CheckpointService가 이 항목을 건너뛰므로 현재 날씨와 예고를 유지합니다.
using System;
using System.Collections.Generic;
using System.IO;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace Map
{
    /// <summary>씬의 날씨 원본을 Core 체크포인트 서비스에 제공하고 복원 실패 시 이전 상태로 되돌립니다.</summary>
    public partial class WeatherManager : ICheckpointParticipant
    {
        public string Key => "world/weather";
        public int Version => 1;
        public CheckpointSectionKind Kind => CheckpointSectionKind.World;

        // 낮밤 기준을 복원하는 world/time-of-day(390) 다음에 날씨와 예고를 적용합니다.
        public int RestoreOrder => 400;

        private readonly struct WeatherState
        {
            public readonly Weather Current;
            public readonly Weather[] Forecast;
            // 안전장치 복귀로 낮밤만 바뀔 수 있으므로 현재 시각에서 예고의 생성 시간대를 추측하지 않습니다.
            public readonly DayNightPhase ForecastPhase;
            public readonly CountTick.TimerState? Timer;

            public WeatherState(Weather current, Weather[] forecast, DayNightPhase forecastPhase, CountTick.TimerState? timer)
            {
                Current = current;
                Forecast = forecast;
                ForecastPhase = forecastPhase;
                Timer = timer;
            }
        }

        /// <summary>날씨를 바꾸거나 난수를 소비하지 않고 정지된 프레임의 날씨와 예고를 순서대로 저장합니다.</summary>
        /// <param name="context">저장을 요청한 매치의 실행 정보입니다.</param>
        /// <param name="codec">체크포인트의 항목별 형식과 크기를 관리하는 코덱입니다.</param>
        /// <returns>날씨 식별자와 예고 목록, 독립 타이머가 있을 때만 전환 간격과 남은 초를 담은 항목입니다.</returns>
        public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
        {
            var state = CaptureWeatherState(context);
            return codec.Write(Key, Version, Kind, writer =>
            {
                // 열거형 선언 순서가 바뀌어도 기존 환경 전송에 쓰는 식별자로 같은 날씨를 찾습니다.
                codec.WriteText(writer, ToCoreId(state.Current).Value, MatchEnvironmentSnapshot.MaximumIdBytes);
                writer.Write((byte)state.ForecastPhase);
                writer.Write(state.Forecast.Length);
                foreach (var weather in state.Forecast)
                    codec.WriteText(writer, ToCoreId(weather).Value, MatchEnvironmentSnapshot.MaximumIdBytes);

                writer.Write(state.Timer.HasValue);
                if (state.Timer is CountTick.TimerState timer)
                {
                    writer.Write(timer.Interval);
                    writer.Write(timer.Remaining);
                }
            });
        }

        /// <summary>저장 자료와 현재 씬의 호환성을 먼저 검사하고, 실제 변경은 Core가 복원을 시작할 때 적용합니다.</summary>
        /// <param name="context">저장 자료를 적용할 현재 매치와 복원 정책입니다.</param>
        /// <param name="section">저장 파일에서 읽은 날씨 항목입니다.</param>
        /// <param name="codec">버전과 데이터 경계를 검증하는 코덱입니다.</param>
        /// <returns>저장된 상태를 적용하고 다른 항목에서 실패하면 복원 직전 상태로 되돌릴 수 있는 작업입니다.</returns>
        /// <exception cref="InvalidDataException">날씨 식별자, 예고 목록 또는 전환 방식이 유효하지 않으면 발생합니다.</exception>
        public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section,
            ICheckpointPayloadCodec codec)
        {
            if (section.Key != Key || section.Kind != Kind)
                throw new InvalidDataException("Unexpected weather checkpoint section.");

            var backup = CaptureWeatherState(context.Current);
            var target = codec.Read(section, Version, reader =>
            {
                Weather ReadWeather() => FromCoreId(new DefinitionId(codec.ReadText(reader, MatchEnvironmentSnapshot.MaximumIdBytes)));

                try
                {
                    var current = ReadWeather();
                    var phase = (DayNightPhase)reader.ReadByte();
                    if (phase != DayNightPhase.Day && phase != DayNightPhase.Night)
                        throw new InvalidDataException("Unknown weather forecast phase.");

                    int count = codec.ReadCount(reader, MatchEnvironmentSnapshot.MaximumForecast);
                    if (count != backup.Forecast.Length)
                        throw new InvalidDataException("Weather forecast length differs from the current scene.");
                    var forecast = new Weather[count];
                    for (int i = 0; i < count; i++)
                        forecast[i] = ReadWeather();

                    if (reader.ReadByte() != (backup.Timer.HasValue ? 1 : 0))
                        throw new InvalidDataException("Weather timer mode differs from the current scene.");
                    CountTick.TimerState? timer = backup.Timer.HasValue
                        ? new CountTick.TimerState(reader.ReadSingle(), reader.ReadDouble())
                        : null;
                    return new WeatherState(current, forecast, phase, timer);
                }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException("Invalid weather or timer value.", error);
                }
            });
            return new CheckpointRestoreStep(() => ApplyWeatherState(target), () => ApplyWeatherState(backup));
        }

        private WeatherState CaptureWeatherState(CheckpointCaptureContext context)
        {
            if (_coreScope == null || !_coreScope.Authority || _coreScope.Match != context.Config.MatchId ||
                _coreScope.Gameplay.IsCancellationRequested)
                throw new InvalidOperationException("Weather requires the active authority match.");
            if (!_queuedPhase.HasValue || weatherQueue == null || weatherQueue.Count != Math.Max(1, weatherQueueSize) ||
                weatherQueue.Count > MatchEnvironmentSnapshot.MaximumForecast)
                throw new InvalidOperationException("The weather forecast is not ready for a checkpoint.");

            return new WeatherState(currentWeather, weatherQueue.ToArray(), _queuedPhase.Value,
                _coreScope.IntervalTimer?.CaptureTimerState());
        }

        private void ApplyWeatherState(WeatherState state)
        {
            // 공용 시각 복원으로 기존 예약이 취소됩니다. 낮밤 모드에서는 낮밤 담당자가 전환을 다시 예약합니다.
            if (state.Timer is CountTick.TimerState timer)
                _coreScope.IntervalTimer.RestoreTimerState(timer);
            currentWeather = state.Current;
            weatherQueue = new Queue<Weather>(state.Forecast);
            _queuedPhase = state.ForecastPhase;
            ApplyWeatherShader();
            PublishCoreWeather();
        }
    }
}
