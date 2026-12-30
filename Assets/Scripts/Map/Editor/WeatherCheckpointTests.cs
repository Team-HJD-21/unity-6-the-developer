// 실제 WeatherManager와 Core 시계를 연결해 저장 시 추첨 여부, 독립 타이머 재예약, 실패 시 원상복구를 검사합니다.
// Stage1 테스트에서는 실제 저장 슬롯 하나를 안전장치와 일반 이어하기 정책으로 각각 불러옵니다.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using Map;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class WeatherCheckpointTests
{
    private sealed class Timestamp : ITimestampSource
    {
        public double Now;
        public bool TryReadSeconds(out double seconds) { seconds = Now; return true; }
    }

    private readonly MatchConfig _config = new(new MatchId("weather-test"), MatchMode.Story, new StageId("stage-1"),
        new DefinitionId("normal"), "v1", 27, new[] { new PlayerLoadoutSnapshot(new PlayerId("host"), null) });
    private readonly BinaryCheckpointPayloadCodec _codec = new();
    private GameObject _owner;
    private WeatherManager _weather;
    private CountTick _timer;
    private Timestamp _timestamp;
    private MatchClock _clock;
    private MatchScheduler _scheduler;
    private RandomService _random;
    private IDisposable _randomLease;
    private IDisposable _authority;

    [SetUp]
    public void SetUp()
    {
        _timestamp = new Timestamp();
        _clock = new MatchClock(_config.MatchId, _timestamp);
        _scheduler = new MatchScheduler(_clock);
        _random = new RandomService(_config.RandomSeed);
        _owner = new GameObject("Weather checkpoint");
        _timer = _owner.AddComponent<CountTick>();
        _weather = _owner.AddComponent<WeatherManager>();
        _weather.RequireMatchScope();
        _randomLease = _weather.BindRandom(_random);
        _authority = _weather.BindAuthority(_config.MatchId, _clock, _scheduler, _config.RandomSeed, () => true, default);
    }

    [TearDown]
    public void TearDown()
    {
        _authority?.Dispose();
        _randomLease?.Dispose();
        Object.DestroyImmediate(_owner);
        _random?.Dispose();
        _scheduler?.Dispose();
        _clock?.Dispose();
    }

    private CheckpointCaptureContext Current() => new(_config, _clock.ElapsedSeconds, _clock.Snapshot.Epoch);

    private CheckpointRestoreContext RestoreContext(CheckpointSection section, double savedAt = 0)
    {
        var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, _config.MatchId, _config.StageId,
            _config.DifficultyProfileId, _config.Mode, _config.RandomSeed, _config.ContentVersion, savedAt, 1, new[] { section });
        return new CheckpointRestoreContext(Current(), data, CheckpointRestorePolicy.Default);
    }

    private void Advance(double seconds)
    {
        _timestamp.Now += seconds;
        _clock.Pump();
        _scheduler.Pump();
    }

    /// <summary>전환 주기 중간을 저장하면 전체 주기 대신 남은 시간 뒤에 예고 첫 항목이 한 번만 적용되어야 합니다.</summary>
    [Test]
    public void Restore_ResumesIndependentTimerWithoutDrawingWeather()
    {
        double interval = _timer.CaptureTimerState().Interval;
        Advance(interval / 2);
        var savedWeather = _weather.WeatherId;
        var forecast = _weather.Forecast;
        var randomState = _random.Capture().Streams.Single().State;
        var section = _weather.Capture(Current(), _codec);
        Assert.That(_random.Capture().Streams.Single().State, Is.EqualTo(randomState));
        Advance(interval);
        var beforeRestore = _random.Capture().Streams.Single().State;
        using var step = _weather.PrepareRestore(RestoreContext(section, interval / 2), section, _codec);
        int changes = 0;
        _weather.Changed += () => changes++;
        _clock.Restore(interval / 2);
        _scheduler.CancelPending();
        step.Apply();
        Assert.That(_weather.WeatherId, Is.EqualTo(savedWeather));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_random.Capture().Streams.Single().State, Is.EqualTo(beforeRestore));
        Assert.That(_scheduler.PendingCount, Is.EqualTo(1));
        Assert.That(changes, Is.EqualTo(1));
        Advance(interval / 2 - 0.1);
        Assert.That(changes, Is.EqualTo(1));
        Advance(0.2);
        Assert.That(changes, Is.EqualTo(2));
        Assert.That(_weather.WeatherId, Is.EqualTo(forecast[0]));
    }

    /// <summary>다른 항목 적용에 실패하면 복원 직전의 날씨와 예고 순서, 남은 시간을 다시 적용해야 합니다.</summary>
    [Test]
    public void Rollback_ReinstatesLiveWeatherAndRemainingDelay()
    {
        var section = _weather.Capture(Current(), _codec);
        Advance(2);
        _weather.ChangeWeather();
        var previous = _weather.WeatherId;
        var forecast = _weather.Forecast;
        var timer = _timer.CaptureTimerState();
        using var step = _weather.PrepareRestore(RestoreContext(section), section, _codec);
        _clock.Restore(0);
        step.Apply();
        _clock.Restore(2);
        step.Rollback();
        Assert.That(_weather.WeatherId, Is.EqualTo(previous));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_timer.CaptureTimerState().Remaining, Is.EqualTo(timer.Remaining));
        Assert.That(_scheduler.PendingCount, Is.EqualTo(1));
    }

    /// <summary>저장 자료의 예고 개수나 날씨 ID가 유효하지 않으면 실시간 예고와 예약을 건드리지 않고 거부해야 합니다.</summary>
    [TestCase("sunny", MatchEnvironmentSnapshot.MaximumForecast + 1)]
    [TestCase("sunny", 0)]
    [TestCase("unknown", 5)]
    public void InvalidForecast_IsRejectedBeforeApplying(string weatherId, int count)
    {
        var forecast = _weather.Forecast;
        var invalid = _codec.Write(_weather.Key, _weather.Version, _weather.Kind, writer =>
        {
            _codec.WriteText(writer, weatherId);
            writer.Write((byte)DayNightPhase.Day);
            writer.Write(count);
            for (int i = 0; i < count; i++)
                _codec.WriteText(writer, "rain");
            writer.Write(true);
            writer.Write(5f);
            writer.Write(1d);
        });
        Assert.Throws<InvalidDataException>(() => _weather.PrepareRestore(RestoreContext(invalid), invalid, _codec));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_scheduler.PendingCount, Is.EqualTo(1));
    }

    /// <summary>Host 연결이 해제된 날씨 원본은 이전 매치의 예고를 새 저장 자료로 제공할 수 없습니다.</summary>
    [Test]
    public void ReleasedAuthority_CannotCaptureWeather()
    {
        _authority.Dispose();
        Assert.Throws<InvalidOperationException>(() => _weather.Capture(Current(), _codec));
    }
}

public sealed class Stage1WeatherCheckpointTests
{
    [UnityTearDown]
    public IEnumerator StopHost()
    {
        if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
    }

    /// <summary>Stage1의 실제 낮밤과 난수를 저장하고 두 복원 목적에서 날씨와 다음 예고가 올바르게 적용되는지 검사합니다.</summary>
    [UnityTest, Explicit("Stage1 호스트에서 월드 저장과 두 가지 복원 경로를 실행합니다.")]
    public IEnumerator SameSlot_RecoversWithoutWeatherThenResumesForecast()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
        yield return new EnterPlayMode();
        yield return Until(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu, "시작 화면");
        var app = Object.FindAnyObjectByType<AppRoot>();
        yield return Travel(app.GameFlow.EnterSpaceshipAsync(), "우주선 입장");
        yield return Travel(app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene), "Stage1 출격");
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        Assert.That(stage.Checkpoints, Is.Not.Null);
        var weather = Object.FindAnyObjectByType<WeatherManager>();
        var cycle = weather.GetComponent<MatchDayNightCycle>();
        Assert.That(stage.MissingCheckpointParticipants, Is.Empty);
        var initialWeather = weather.WeatherId;
        Assert.That(cycle.TryAdvancePhase(), Is.True);
        AdvanceUntilWeatherDiffers(weather, initialWeather);
        var savedPhase = cycle.Phase;
        var savedWeather = weather.WeatherId;
        var savedForecast = weather.Forecast;
        var slot = new CheckpointSlot("test-stage1-weather");
        var save = stage.Checkpoints.SaveAsync(slot);
        yield return Until(() => save.IsCompleted, "전장 저장");
        var saved = save.GetAwaiter().GetResult();
        Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason + saved.Error);
        Assert.That(saved.Data.Sections.Count(section => section.Key == "world/weather"), Is.EqualTo(1));

        // 일반 복원 후 같은 한 번의 추첨을 반복해 예고 마지막 칸까지 난수 진행이 일치하는지 비교합니다.
        weather.ChangeWeather();
        var expectedNext = weather.Forecast;
        Assert.That(cycle.TryAdvancePhase(), Is.True);
        AdvanceUntilWeatherDiffers(weather, savedWeather);
        var liveWeather = weather.WeatherId;
        var liveForecast = weather.Forecast;
        int changes = 0;
        weather.Changed += () => changes++;

        var recovery = stage.Checkpoints.RestoreAsync(slot, CheckpointRestorePolicy.SafetyRecovery);
        yield return Until(() => recovery.IsCompleted, "안전장치 복귀");
        var recovered = recovery.GetAwaiter().GetResult();
        Assert.That(recovered.Status, Is.EqualTo(CheckpointOperationStatus.Restored), recovered.Reason + recovered.Error);
        Assert.That(cycle.Phase, Is.EqualTo(savedPhase));
        Assert.That(weather.WeatherId, Is.EqualTo(liveWeather));
        Assert.That(weather.Forecast, Is.EqualTo(liveForecast));
        Assert.That(changes, Is.Zero);

        // 우주선에서 새 매치를 구성해야 이전 씬의 예고가 남아 복원 성공으로 오인되는 경우를 막을 수 있습니다.
        yield return Travel(app.GameFlow.ReturnToSpaceshipAsync(), "우주선 복귀");
        var resume = app.ResumeCheckpointAsync(slot, AppRoot.DefaultStage1Scene);
        yield return Until(() => resume.IsCompleted, "일반 이어하기");
        var resumed = resume.GetAwaiter().GetResult();
        Assert.That(resumed.Status, Is.EqualTo(CheckpointOperationStatus.Restored), resumed.Reason + resumed.Error);
        stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        weather = Object.FindAnyObjectByType<WeatherManager>();
        Assert.That(stage.Checkpoints.MatchId, Is.Not.EqualTo(saved.Data.SourceMatchId));
        Assert.That(weather.GetComponent<MatchDayNightCycle>().Phase, Is.EqualTo(savedPhase));
        Assert.That(weather.WeatherId, Is.EqualTo(savedWeather));
        Assert.That(weather.Forecast, Is.EqualTo(savedForecast));
        Assert.That(stage.EnvironmentSource.Snapshot.Forecast, Is.EqualTo(savedForecast));
        weather.ChangeWeather();
        Assert.That(weather.WeatherId, Is.EqualTo(savedForecast[0]));
        Assert.That(weather.Forecast, Is.EqualTo(expectedNext));
    }

    // 시작·저장·복귀 시점의 날씨가 우연히 같아 잘못된 복원이 통과하지 않도록 실제 예고를 순서대로 소비합니다.
    // 다른 날씨를 뽑을 수 없는 설정에서는 예고 최대 길이만큼만 시도하고 검증 조건이 충족되지 않았음을 알립니다.
    private static void AdvanceUntilWeatherDiffers(WeatherManager weather, DefinitionId previous)
    {
        for (int i = 0; i < MatchEnvironmentSnapshot.MaximumForecast && weather.WeatherId.Equals(previous); i++)
            weather.ChangeWeather();
        Assert.That(weather.WeatherId, Is.Not.EqualTo(previous), "복원 결과를 구분할 수 있도록 서로 다른 날씨가 필요합니다.");
    }

    private static IEnumerator Travel(System.Threading.Tasks.Task travel, string operation)
    {
        yield return Until(() => travel.IsCompleted, operation);
        travel.GetAwaiter().GetResult();
    }

    private static IEnumerator Until(Func<bool> ready, string operation)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + 45;
        while (!ready())
        {
            if (Time.realtimeSinceStartupAsDouble >= deadline) Assert.Fail(operation + " 대기 시간이 초과되었습니다.");
            yield return null;
        }
    }
}
