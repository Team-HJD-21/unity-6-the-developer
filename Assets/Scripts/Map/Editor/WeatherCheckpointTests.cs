// 실제 WeatherManager와 Core 시계를 연결해 저장 시 추첨 여부, 독립 타이머 재예약, 실패 시 원상복구를 검사합니다.
// Stage1에서는 실제 사망 후 안전장치를 사용하고, 우주선에서 같은 저장 슬롯으로 일반 이어하기를 실행합니다.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using Map;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using UnityEditor;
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
    private MatchSession _session;
    private MatchTimeService _time;
    private RandomService _random;
    private IDisposable _randomLease;
    private IDisposable _authority;

    [SetUp]
    public void SetUp()
    {
        _timestamp = new Timestamp();
        _session = new MatchSessionFactory().Create(_config, new MatchState(_config.MatchId, MatchPhase.Preparing), new StoryModeRules());
        _session.Start();
        _time = new MatchTimeService(_session, _timestamp, () => true);
        _random = (RandomService)_session.InitializeRandom(() => true);
        _owner = new GameObject("Weather checkpoint");
        _timer = _owner.AddComponent<CountTick>();
        _weather = _owner.AddComponent<WeatherManager>();
        _weather.RequireMatchScope();
        _randomLease = _weather.BindRandom(_random);
        _authority = _weather.BindAuthority(_config.MatchId, _time.Clock, _time.Scheduler, _config.RandomSeed, () => true, default);
    }

    [TearDown]
    public void TearDown()
    {
        _authority?.Dispose();
        _randomLease?.Dispose();
        Object.DestroyImmediate(_owner);
        _time?.Dispose();
        _session?.Dispose();
    }

    private CheckpointCaptureContext Current() => new(_config, _time.Clock.ElapsedSeconds, _time.Clock.Snapshot.Epoch);

    private CheckpointRestoreContext RestoreContext(CheckpointSection section, double savedAt = 0)
    {
        var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, _config.MatchId, _config.StageId,
            _config.DifficultyProfileId, _config.Mode, _config.RandomSeed, _config.ContentVersion, savedAt, 1, new[] { section });
        return new CheckpointRestoreContext(Current(), data, CheckpointRestorePolicy.Default);
    }

    private void Advance(double seconds)
    {
        _timestamp.Now += seconds;
        _time.Pump(1);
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
        _time.Restore(interval / 2);
        step.Apply();
        Assert.That(_weather.WeatherId, Is.EqualTo(savedWeather));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_random.Capture().Streams.Single().State, Is.EqualTo(beforeRestore));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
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
        _time.Restore(0);
        step.Apply();
        _time.Restore(2);
        step.Rollback();
        Assert.That(_weather.WeatherId, Is.EqualTo(previous));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_timer.CaptureTimerState().Remaining, Is.EqualTo(timer.Remaining));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
    }

    /// <summary>비에서 맑음으로 전환하는 도중 복원과 롤백을 실행해 렌더러에 이전 날씨가 남지 않는지 확인합니다.</summary>
    [Test]
    public void RestoreAndRollback_ClearWeatherBlendWithoutDisablingNormalTransitions()
    {
        var camera = new GameObject("Weather checkpoint camera") { tag = "MainCamera" };
        camera.transform.SetParent(_owner.transform);
        var effects = camera.AddComponent<WeatherShaderApply>();
        // Edit Mode에서는 카메라 초기화가 자동으로 실행되지 않아 날씨 효과의 초기화만 직접 호출합니다.
        const BindingFlags methods = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(WeatherShaderApply).GetMethod("Awake", methods).Invoke(effects, null);

        // 렌더 패스가 선택한 재질만 비교합니다. 씬과 프로젝트의 실제 재질은 수정하지 않습니다.
        var shader = Shader.Find("Weather/TransitionBlend");
        var rain = new Material(shader);
        var transition = new Material(shader);
        try
        {
            using var effectFields = new SerializedObject(effects);
            effectFields.FindProperty("_rainMaterial").objectReferenceValue = rain;
            effectFields.FindProperty("_transitionMaterial").objectReferenceValue = transition;
            effectFields.ApplyModifiedPropertiesWithoutUndo();
            using var managerFields = new SerializedObject(_weather);
            managerFields.FindProperty("_weatherShaderApply").objectReferenceValue = effects;
            var weatherProperty = managerFields.FindProperty("currentWeather");
            weatherProperty.intValue = (int)WeatherManager.Weather.RAIN;
            managerFields.ApplyModifiedPropertiesWithoutUndo();
            effects.ApplyWeather(_weather.CurrentWeather);
            var saved = _weather.Capture(Current(), _codec);

            weatherProperty.intValue = (int)WeatherManager.Weather.SUNNY;
            managerFields.ApplyModifiedPropertiesWithoutUndo();
            effects.ApplyWeather(_weather.CurrentWeather);
            Assert.That(effects.TryGetRenderMaterials(out var previous, out _, out var activeTransition, out _), Is.True);
            Assert.That(previous, Is.SameAs(rain));
            Assert.That(activeTransition, Is.SameAs(transition));

            using var step = _weather.PrepareRestore(RestoreContext(saved), saved, _codec);
            step.Apply();
            Assert.That(effects.TryGetRenderMaterials(out previous, out var restored, out activeTransition, out _), Is.True);
            Assert.That(restored, Is.SameAs(rain));
            Assert.That(previous, Is.Null);
            Assert.That(activeTransition, Is.Null);

            // 맑음은 원본 화면을 그대로 쓰므로 실패한 복원의 비가 한 프레임이라도 남으면 안 됩니다.
            step.Rollback();
            Assert.That(effects.TryGetRenderMaterials(out previous, out _, out activeTransition, out _), Is.False);
            Assert.That(previous, Is.Null);
            Assert.That(activeTransition, Is.Null);
            effects.ApplyWeather(WeatherManager.Weather.RAIN);
            Assert.That(effects.TryGetRenderMaterials(out _, out _, out activeTransition, out _), Is.True);
            Assert.That(activeTransition, Is.SameAs(transition));
        }
        finally
        {
            Object.DestroyImmediate(transition);
            Object.DestroyImmediate(rain);
        }
    }

    /// <summary>안전장치가 과거 날씨를 읽지 않아도 복귀 성공과 롤백 모두 현재 전환 예약을 한 번만 이어가야 합니다.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void SafetyRecovery_ReschedulesLiveTimerWithoutRestoringWeather(bool failAtCompletion)
    {
        // 완료 단계에서 한 번만 실패시켜 시계와 예약이 두 번 초기화되는 롤백 경로도 검사합니다.
        int completions = 0;
        void FinishRestore()
        {
            completions++;
            if (failAtCompletion && completions == 1) throw new InvalidOperationException("Simulated restore failure.");
        }
        var runtime = new MatchCheckpointRuntime(_session, _time, () => true, () => true, default,
            () => { }, FinishRestore, error => Assert.Fail(error.ToString()));
        using var store = new BinaryCheckpointStore(UnityEngine.Application.temporaryCachePath);
        using var service = new CheckpointService(runtime, store, _codec);
        var random = _session.CreateRandomCheckpointParticipant();
        using var randomRegistration = service.Register(random);
        using var weatherRegistration = service.Register(_weather);
        // 난수만 들어 있는 과거 자료를 직접 전달합니다. 독립 타이머의 남은 시간은 현재 전장에서만 얻을 수 있습니다.
        var data = RestoreContext(random.Capture(Current(), _codec)).Target;
        double interval = _timer.CaptureTimerState().Interval;
        Advance(interval * 1.5);
        var previous = _weather.WeatherId;
        var forecast = _weather.Forecast;
        var remaining = _timer.CaptureTimerState().Remaining;
        var liveRandom = _random.Capture().Streams;
        int changes = 0;
        _weather.Changed += () => changes++;

        var result = service.Restore(data, CheckpointRestorePolicy.SafetyRecovery);
        Assert.That(result.Status, Is.EqualTo(failAtCompletion ? CheckpointOperationStatus.Failed : CheckpointOperationStatus.Restored), result.Reason);
        Assert.That(completions, Is.EqualTo(failAtCompletion ? 2 : 1));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
        Assert.That(_timer.CaptureTimerState().Remaining, Is.EqualTo(remaining).Within(0.001));
        Assert.That(_weather.WeatherId, Is.EqualTo(previous));
        Assert.That(_weather.Forecast, Is.EqualTo(forecast));
        Assert.That(_random.Capture().Streams, Is.EqualTo(liveRandom));
        Advance(remaining - 0.1);
        Assert.That(changes, Is.Zero);
        Advance(0.2);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(_weather.WeatherId, Is.EqualTo(forecast[0]));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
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
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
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

    /// <summary>Stage1에서 사망 후 날씨 진행을 유지하고, 같은 슬롯으로 일반 이어하기를 하면 저장한 예고와 추첨 순서가 복원되는지 검사합니다.</summary>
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
        ulong savedRandom = ReadWeatherRandomState(stage);
        var slot = new CheckpointSlot("test-stage1-weather");
        var save = stage.Checkpoints.SaveAsync(slot);
        yield return Until(() => save.IsCompleted, "전장 저장");
        var saved = save.GetAwaiter().GetResult();
        Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason + saved.Error);
        Assert.That(saved.Data.Sections.Count(section => section.Key == "world/weather"), Is.EqualTo(1));
        yield return Until(() => stage.Recovery.Ledger.LastCheckpointId == saved.Data.CheckpointId, "안전장치 저장 지점 등록");

        // 서로 다른 난수에서도 같은 날씨가 나올 수 있어 첫 추첨 전후의 상태와 예고를 함께 비교합니다.
        Assert.That(ReadWeatherRandomState(stage), Is.EqualTo(savedRandom));
        weather.ChangeWeather();
        var expectedNext = weather.Forecast;
        ulong expectedNextRandom = ReadWeatherRandomState(stage);
        Assert.That(cycle.TryAdvancePhase(), Is.True);
        AdvanceUntilWeatherDiffers(weather, savedWeather);
        var liveWeather = weather.WeatherId;
        var liveForecast = weather.Forecast;
        ulong liveRandom = ReadWeatherRandomState(stage);
        Assert.That(liveRandom, Is.Not.EqualTo(savedRandom));
        int changes = 0;
        weather.Changed += () => changes++;

        // 실제 플레이어 사망부터 안전장치 선택까지 거쳐야 호출부에서 복원 정책 전달을 빠뜨린 경우도 검출됩니다.
        int previousUses = stage.Recovery.Ledger.SafetyUses;
        stage.LocalPlayerActors.Values.Single().SendMessage("TakeDamage", 100000);
        yield return Until(() => stage.Recovery.IsAwaitingSafetyChoice, "사망 후 안전장치 선택");
        yield return Travel(stage.UseSafetyAsync(), "안전장치 복귀");
        Assert.That(stage.RecoveryError, Is.Null);
        Assert.That(stage.Recovery.IsRecoveryPending, Is.False);
        Assert.That(stage.Recovery.Ledger.SafetyUses, Is.EqualTo(previousUses + 1));
        Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.EqualTo(saved.Data.CheckpointId));
        Assert.That(cycle.Phase, Is.EqualTo(savedPhase));
        Assert.That(weather.WeatherId, Is.EqualTo(liveWeather));
        Assert.That(weather.Forecast, Is.EqualTo(liveForecast));
        Assert.That(ReadWeatherRandomState(stage), Is.EqualTo(liveRandom));
        Assert.That(changes, Is.Zero);

        // 복원된 밤에서 다시 낮으로 넘어가면 사망 직전 낮에 만든 예고가 한 칸만 소비되어야 합니다.
        Assert.That(cycle.TryAdvancePhase(), Is.True);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(weather.WeatherId, Is.EqualTo(liveForecast[0]));
        Assert.That(weather.Forecast.Take(liveForecast.Count - 1), Is.EqualTo(liveForecast.Skip(1)));
        Assert.That(ReadWeatherRandomState(stage), Is.Not.EqualTo(liveRandom));

        // 우주선에서 새 매치를 구성해야 이전 씬의 예고가 남아 복원 성공으로 오인되는 경우를 막을 수 있습니다.
        yield return Travel(app.GameFlow.ReturnToSpaceshipAsync(), "우주선 복귀");
        var resume = app.ResumeCheckpointAsync(slot, AppRoot.DefaultStage1Scene);
        yield return Until(() => resume.IsCompleted, "일반 이어하기");
        var resumed = resume.GetAwaiter().GetResult();
        Assert.That(resumed.Status, Is.EqualTo(CheckpointOperationStatus.Restored), resumed.Reason + resumed.Error);
        stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        weather = Object.FindAnyObjectByType<WeatherManager>();
        Assert.That(stage.Checkpoints.MatchId, Is.Not.EqualTo(saved.Data.SourceMatchId));
        Assert.That(ReadWeatherRandomState(stage), Is.EqualTo(savedRandom));
        Assert.That(weather.GetComponent<MatchDayNightCycle>().Phase, Is.EqualTo(savedPhase));
        Assert.That(weather.WeatherId, Is.EqualTo(savedWeather));
        Assert.That(weather.Forecast, Is.EqualTo(savedForecast));
        Assert.That(stage.EnvironmentSource.Snapshot.Forecast, Is.EqualTo(savedForecast));
        weather.ChangeWeather();
        Assert.That(ReadWeatherRandomState(stage), Is.EqualTo(expectedNextRandom));
        Assert.That(weather.WeatherId, Is.EqualTo(savedForecast[0]));
        Assert.That(weather.Forecast, Is.EqualTo(expectedNext));
    }

    // 이어하기가 이전 매치를 폐기하므로 검사 시점의 매치에서 추첨 없이 날씨 난수 상태를 읽습니다.
    private static ulong ReadWeatherRandomState(InitialStageCompositionRoot stage) =>
        ((RandomService)stage.Random).Capture().Streams.Single(stream => stream.StreamId == WeatherStateKeys.RandomStream).State;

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
