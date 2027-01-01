// 실제 WeatherManager와 Core 시계를 연결해 저장 시 추첨 여부, 독립 타이머 재예약, 실패 시 원상복구를 검사합니다.
// Stage1에서는 실제 사망 후 안전장치를 사용하고, 우주선에서 같은 저장 슬롯으로 일반 이어하기를 실행합니다.
// 첫 복귀가 실패해 씬까지 해제되면 앱의 재시도 경로가 이전 날씨와 다음 추첨 순서를 이어가는지도 확인합니다.
// 일반 이어하기가 취소되거나 재진입용 날씨 캡처만 실패해도 가능한 복귀 경로를 유지하는지 검사합니다.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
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
        => VerifySafetyTimer(failAtCompletion, reenterScene: false);

    /// <summary>씬 재진입이 성공하면 이전 씬의 남은 시간부터 이어가고, 실패하면 새 씬의 현재 예약과 난수를 복구해야 합니다.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void SafetyReentry_RestoresPreviousTimerOrRollsBackToArrival(bool failAtCompletion)
        => VerifySafetyTimer(failAtCompletion, reenterScene: true);

    private void VerifySafetyTimer(bool failAtCompletion, bool reenterScene)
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
        // 저장 자료에 날씨를 넣지 않아 복귀 직전의 날씨와 예약만으로 이어갈 수 있는지 확인합니다.
        var data = RestoreContext(random.Capture(Current(), _codec)).Target;
        double interval = _timer.CaptureTimerState().Interval;
        Advance(interval * 1.5);
        var live = ReadState();
        RecoveryWeatherSnapshot handoff = null;
        if (reenterScene)
        {
            // 타이머 모드에서는 이전 씬과 새 씬의 예고와 남은 시간이 확실히 다르도록 다음 주기의 1/4 지점까지 진행합니다.
            handoff = _session.CaptureRecoveryWeather(_weather.Capture(Current(), _codec));
            Advance(interval / 2);
            Advance(interval / 4);
            Assert.That(_timer.CaptureTimerState().Remaining, Is.Not.EqualTo(live.Remaining));
            Assert.That(_random.Capture().Streams, Is.Not.EqualTo(live.Random));
        }
        var expected = failAtCompletion ? ReadState() : live;
        int changes = 0;
        _weather.Changed += () => changes++;

        var result = service.Restore(data, CheckpointRestorePolicy.SafetyRecovery, default, handoff);
        Assert.That(result.Status, Is.EqualTo(failAtCompletion ? CheckpointOperationStatus.Failed : CheckpointOperationStatus.Restored), result.Reason);
        Assert.That(completions, Is.EqualTo(failAtCompletion ? 2 : 1));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));
        Assert.That(_timer.CaptureTimerState().Remaining, Is.EqualTo(expected.Remaining).Within(0.001));
        Assert.That(_weather.WeatherId, Is.EqualTo(expected.Weather));
        Assert.That(_weather.Forecast, Is.EqualTo(expected.Forecast));
        Assert.That(_random.Capture().Streams, Is.EqualTo(expected.Random));
        // 재진입에서는 날씨를 실제 적용할 때와 롤백할 때 각각 한 번 통지합니다. 이후 예약에 의한 전환만 따로 셉니다.
        Assert.That(changes, Is.EqualTo(reenterScene ? completions : 0));
        changes = 0;
        Advance(expected.Remaining - 0.1);
        Assert.That(changes, Is.Zero);
        Advance(0.2);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(_weather.WeatherId, Is.EqualTo(expected.Forecast[0]));
        Assert.That(_time.PendingTimers, Is.EqualTo(1));

        (DefinitionId Weather, DefinitionId[] Forecast, double Remaining, RandomStreamState[] Random) ReadState() =>
            (_weather.WeatherId, _weather.Forecast.ToArray(), _timer.CaptureTimerState().Remaining, _random.Capture().Streams.ToArray());
    }

    /// <summary>안전장치 재진입 자료가 일반 이어하기나 다른 시드의 매치에 전달되면 적용 전에 거부해야 합니다.</summary>
    [Test]
    public void SafetyReentry_RejectsResumeAndMismatchedSeed()
    {
        var section = _weather.Capture(Current(), _codec);
        var saved = RestoreContext(section).Target;
        var handoff = _session.CaptureRecoveryWeather(section);
        Assert.Throws<ArgumentException>(() =>
            new CheckpointRestoreContext(Current(), saved, CheckpointRestorePolicy.Default, handoff));
        var other = new RandomStateSnapshot(RandomStateSnapshot.CurrentAlgorithmVersion, _config.RandomSeed + 1, handoff.Random.Streams);
        Assert.Throws<ArgumentException>(() =>
            new CheckpointRestoreContext(Current(), saved, CheckpointRestorePolicy.SafetyRecovery, new RecoveryWeatherSnapshot(section, other)));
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

    /// <summary>앱이 소유하는 저장소와 복귀 기록을 실제 씬 교체 후에도 사용할 수 있도록 시작 화면에서 출격합니다.</summary>
    [UnitySetUp]
    public IEnumerator LaunchStage1()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
        yield return new EnterPlayMode();
        yield return Until(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu, "시작 화면");
        var app = Object.FindAnyObjectByType<AppRoot>();
        yield return Travel(app.GameFlow.EnterSpaceshipAsync(), "우주선 입장");
        yield return Travel(app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene), "Stage1 출격");
    }

    /// <summary>Stage1에서 사망 후 날씨 진행을 유지하고, 같은 슬롯으로 일반 이어하기를 하면 저장한 예고와 추첨 순서가 복원되는지 검사합니다.</summary>
    [UnityTest, Explicit("Stage1 호스트에서 월드 저장과 두 가지 복원 경로를 실행합니다.")]
    public IEnumerator SameSlot_RecoversWithoutWeatherThenResumesForecast()
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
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

    /// <summary>저장 후에만 등록해 첫 복귀의 필수 항목 검증을 실패시킵니다. 저장 파일과 새 씬의 등록 목록은 그대로 유지합니다.</summary>
    private sealed class MissingWorldSection : ICheckpointParticipant
    {
        public string Key => "test/missing-weather-retry";
        public int Version => 1;
        public CheckpointSectionKind Kind => CheckpointSectionKind.World;
        public int RestoreOrder => 0;
        public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec) =>
            throw new InvalidOperationException("실패를 유도하는 항목은 저장하지 않습니다.");
        public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section,
            ICheckpointPayloadCodec codec) => throw new InvalidOperationException("저장 항목 누락을 적용 전에 거부해야 합니다.");
    }

    /// <summary>안전장치 복귀에 실패한 뒤 기존 씬이 해제되어도 새 매치에서 이전 날씨와 예고를 이어가며 추가 차감하지 않아야 합니다.</summary>
    [UnityTest, Explicit("Stage1에서 사망 후 첫 복귀 실패와 씬 교체를 거쳐 같은 사건을 재시도합니다.")]
    public IEnumerator RetryAfterSceneUnload_PreservesWeatherAndRandomStream()
        => RetryAfterSceneUnload(cancelResume: false);

    /// <summary>기존 전장을 해제하고 일반 이어하기를 취소해도 보류된 안전장치의 날씨와 사용 횟수는 유지되어야 합니다.</summary>
    [UnityTest, Explicit("Stage1 일반 이어하기 도중 취소한 뒤 원래 안전장치로 재진입합니다.")]
    public IEnumerator CancelledResume_PreservesPendingSafetyWeather()
        => RetryAfterSceneUnload(cancelResume: true);

    /// <summary>안전장치 복귀가 중단된 뒤 일반 이어하기를 선택하면, 전장 진입 완료 알림이 나가기 전에 차감 기록이 확정되어야 합니다.</summary>
    [UnityTest, Explicit("Stage1 일반 이어하기 완료 알림에서 이전 안전장치의 미완료 기록을 검사합니다.")]
    public IEnumerator ResumeAfterFailedRecovery_CompletesLedgerBeforeMissionNotification()
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var slot = new CheckpointSlot("test-stage1-weather-resume");
        yield return SaveSafetyCheckpoint(stage, slot);
        yield return DieAndAwaitChoice(stage);
        yield return FailFirstRecovery(stage);
        var run = stage.Recovery.Ledger.RunId;
        int uses = stage.Recovery.Ledger.SafetyUses;
        Assert.That(stage.Recovery.Ledger.PendingFailure, Is.Not.EqualTo(Guid.Empty));
        yield return Travel(app.ReplaceGameplaySceneAsync(AppRoot.DefaultHubScene), "이전 전장 해제");

        // 관찰자 예외는 GameFlow가 별도로 처리하므로 알림 시점의 값을 복사한 후 테스트에서 검증합니다.
        Guid? pendingAtArrival = null;
        void ObserveArrival()
        {
            if (app.GameFlow.IsTransitioning || app.GameFlow.Phase != GameFlowPhase.Mission) return;
            var arrived = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            if (arrived != null && arrived.Recovery.Ledger.RunId == run)
                pendingAtArrival = arrived.Recovery.Ledger.PendingFailure;
        }
        app.GameFlow.Changed += ObserveArrival;
        try
        {
            var resume = app.ResumeCheckpointAsync(slot, AppRoot.DefaultStage1Scene);
            yield return Travel(resume, "안전장치 복귀 실패 후 일반 이어하기");
            Assert.That(resume.GetAwaiter().GetResult().Status, Is.EqualTo(CheckpointOperationStatus.Restored));
        }
        finally { app.GameFlow.Changed -= ObserveArrival; }

        Assert.That(pendingAtArrival, Is.EqualTo(Guid.Empty), "전장 진입 알림 전에 복귀 기록을 확정해야 합니다.");
        var resumed = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        Assert.That(resumed.Recovery.Ledger.SafetyUses, Is.EqualTo(uses));
        Assert.That(app.LastMissionRecoveryError, Is.Null);
        Assert.That(app.CanRetryMissionRecovery, Is.False);
    }

    /// <summary>차감 기록을 저장한 직후 전장 진입이 취소되면 이미 완료한 실패를 다시 요청할 수 없어야 합니다.</summary>
    [UnityTest, Explicit("Stage1의 복귀 기록 확정 후 호스트 환경이 연결될 때 일반 이어하기를 취소합니다.")]
    public IEnumerator ResumeCancelledAfterRecoveryCommit_DoesNotOfferCompletedRetry()
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var slot = new CheckpointSlot("test-stage1-weather-after-commit");
        yield return SaveSafetyCheckpoint(stage, slot);
        yield return DieAndAwaitChoice(stage);
        yield return FailFirstRecovery(stage);
        var run = stage.Recovery.Ledger.RunId;
        int uses = stage.Recovery.Ledger.SafetyUses;
        Assert.That(stage.Recovery.Ledger.PendingFailure, Is.Not.EqualTo(Guid.Empty));
        yield return Travel(app.ReplaceGameplaySceneAsync(AppRoot.DefaultHubScene), "이전 전장 해제");
        Assert.That(app.CanRetryMissionRecovery, Is.True);

        // 호스트 환경은 씬에서 차감 기록을 저장한 뒤, GameFlow가 진입 성공을 알리기 전에 연결됩니다.
        // 실제 전장이 해제된 뒤에도 취소 시점과 사용 횟수를 검증할 수 있도록 두 값만 복사합니다.
        using var cancellation = new CancellationTokenSource();
        Guid? pendingAtCancel = null;
        int usesAtCancel = 0;
        void CancelOnEnvironmentBound(IMatchEnvironmentSource source)
        {
            if (source == null || !app.GameFlow.IsTransitioning) return;
            var arrived = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            if (arrived == null || arrived.Recovery.Ledger.RunId != run) return;
            pendingAtCancel = arrived.Recovery.Ledger.PendingFailure;
            usesAtCancel = arrived.Recovery.Ledger.SafetyUses;
            cancellation.Cancel();
        }
        var environments = app.NetworkEnvironments;
        environments.SourceChanged += CancelOnEnvironmentBound;
        try
        {
            var resume = app.ResumeCheckpointAsync(slot, AppRoot.DefaultStage1Scene, cancellation: cancellation.Token);
            yield return Travel(resume, "복귀 기록 확정 직후 일반 이어하기 취소");
            Assert.That(pendingAtCancel, Is.EqualTo(Guid.Empty), "차감을 확정한 전장에서 취소해야 합니다.");
            Assert.That(usesAtCancel, Is.EqualTo(uses));
            Assert.That(resume.GetAwaiter().GetResult().Status, Is.EqualTo(CheckpointOperationStatus.Cancelled));
        }
        finally { environments.SourceChanged -= CancelOnEnvironmentBound; }

        Assert.That(app.CurrentMatchId.IsEmpty, Is.True);
        Assert.That(app.CanRetryMissionRecovery, Is.False, "이미 저장한 복귀를 앱이 재시도 대상으로 남겨서는 안 됩니다.");
        Assert.That(app.LastMissionRecoveryError, Is.Null);
    }

    private static IEnumerator RetryAfterSceneUnload(bool cancelResume)
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var weather = Object.FindAnyObjectByType<WeatherManager>();
        var cycle = weather.GetComponent<MatchDayNightCycle>();
        var originalMatch = stage.Checkpoints.MatchId;
        var run = stage.Recovery.Ledger.RunId;
        int uses = stage.Recovery.Ledger.SafetyUses;
        var savedWeather = weather.WeatherId;
        var savedPhase = cycle.Phase;
        var slot = new CheckpointSlot("test-stage1-weather-retry");
        yield return SaveSafetyCheckpoint(stage, slot);

        // 씬 초기값과 저장 시점 모두에서 구별할 수 있도록 낮밤과 예고를 실제로 진행한 뒤 사망시킵니다.
        ulong savedRandom = ReadWeatherRandomState(stage);
        Assert.That(cycle.TryAdvancePhase(), Is.True);
        AdvanceUntilWeatherDiffers(weather, savedWeather);
        var liveWeather = weather.WeatherId;
        var liveForecast = weather.Forecast.ToArray();
        ulong liveRandom = ReadWeatherRandomState(stage);
        Assert.That(liveRandom, Is.Not.EqualTo(savedRandom));
        yield return DieAndAwaitChoice(stage);
        yield return FailFirstRecovery(stage);

        // 포기나 새 출격을 선택하면 복귀 기록이 닫힙니다. 여기서는 앱을 유지하고 실패한 전장 씬만 교체합니다.
        yield return Travel(app.ReplaceGameplaySceneAsync(AppRoot.DefaultHubScene), "기존 전장 해제");
        Assert.That(stage == null && weather == null, Is.True);
        Assert.That(app.CanRetryMissionRecovery, Is.True);
        if (cancelResume)
        {
            // 슬롯 읽기가 끝나고 씬 이동이 시작되는 순간에만 취소해 입장 준비와 이동 실패 사이의 상태를 검사합니다.
            using var cancellation = new CancellationTokenSource();
            void CancelOnTravel()
            {
                if (app.GameFlow.IsTransitioning) cancellation.Cancel();
            }
            app.GameFlow.Changed += CancelOnTravel;
            try
            {
                var resume = app.ResumeCheckpointAsync(slot, AppRoot.DefaultStage1Scene, cancellation: cancellation.Token);
                yield return Travel(resume, "일반 이어하기 취소");
                Assert.That(resume.GetAwaiter().GetResult().Status, Is.EqualTo(CheckpointOperationStatus.Cancelled));
                Assert.That(app.CanRetryMissionRecovery, Is.True);
            }
            finally { app.GameFlow.Changed -= CancelOnTravel; }
        }
        yield return Travel(app.RetryPendingMissionRecoveryAsync(), "체크포인트로 씬 재진입");

        var resumed = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var current = Object.FindAnyObjectByType<WeatherManager>();
        Assert.That(resumed.Checkpoints.MatchId, Is.Not.EqualTo(originalMatch));
        Assert.That(resumed.Recovery.Ledger.RunId, Is.EqualTo(run));
        Assert.That(resumed.Recovery.Ledger.SafetyUses, Is.EqualTo(uses + 1));
        Assert.That(resumed.Recovery.IsRecoveryPending || app.CanRetryMissionRecovery, Is.False);
        Assert.That(app.LastMissionRecoveryError, Is.Null);
        Assert.That(current.WeatherId, Is.EqualTo(liveWeather));
        Assert.That(current.Forecast, Is.EqualTo(liveForecast));
        Assert.That(ReadWeatherRandomState(resumed), Is.EqualTo(liveRandom));
        var resumedCycle = current.GetComponent<MatchDayNightCycle>();
        Assert.That(resumedCycle.Phase, Is.EqualTo(savedPhase));
        Assert.That(resumedCycle.TryAdvancePhase(), Is.True);
        Assert.That(current.WeatherId, Is.EqualTo(liveForecast[0]));
        Assert.That(current.Forecast.Take(liveForecast.Length - 1), Is.EqualTo(liveForecast.Skip(1)));
        Assert.That(ReadWeatherRandomState(resumed), Is.Not.EqualTo(liveRandom));
    }

    /// <summary>날씨 캡처에 실패해도 기존 씬은 실제 예고와 난수를 그대로 사용할 수 있으므로 안전장치 복귀에 성공해야 합니다.</summary>
    [UnityTest, Explicit("Stage1에서 재진입용 날씨 캡처만 실패시킨 뒤 같은 씬에서 복귀합니다.")]
    public IEnumerator WeatherCaptureFailure_AllowsSameSceneRecovery()
        => VerifyCaptureFailure(unloadScene: false);

    /// <summary>날씨를 캡처하지 못한 상태에서 기존 전장까지 사라지면 새 날씨로 대체하지 않고 재진입 실패 원인을 알려야 합니다.</summary>
    [UnityTest, Explicit("Stage1에서 날씨 캡처와 첫 복귀가 모두 실패한 뒤 씬을 해제하고 재시도합니다.")]
    public IEnumerator WeatherCaptureFailure_RejectsSceneReentry()
        => VerifyCaptureFailure(unloadScene: true);

    private static IEnumerator VerifyCaptureFailure(bool unloadScene)
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var weather = Object.FindAnyObjectByType<WeatherManager>();
        int uses = stage.Recovery.Ledger.SafetyUses;
        yield return SaveSafetyCheckpoint(stage, new CheckpointSlot("test-stage1-weather-capture"));
        yield return DieAndAwaitChoice(stage);
        var forecast = weather.Forecast.ToArray();
        var random = ReadWeatherRandomState(stage);
        // 정지된 씬에서 설정 길이만 바꿔 실제 캡처 검증을 실패시킵니다. 예고 큐와 디스크 자료는 변경하지 않습니다.
        var size = typeof(WeatherManager).GetField("weatherQueueSize", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(size, Is.Not.Null);
        int original = (int)size.GetValue(weather);
        try
        {
            size.SetValue(weather, original + 1);
            if (unloadScene) yield return FailFirstRecovery(stage);
            else yield return Travel(stage.UseSafetyAsync(), "날씨 캡처 실패 후 동일 씬 복귀");
        }
        finally { size.SetValue(weather, original); }

        Assert.That(stage.Recovery.Ledger.SafetyUses, Is.EqualTo(uses + 1));
        if (!unloadScene)
        {
            Assert.That(stage.RecoveryError, Is.Null);
            Assert.That(stage.Recovery.IsRecoveryPending, Is.False);
            Assert.That(app.LastMissionRecoveryError, Is.Null);
            Assert.That(weather.Forecast, Is.EqualTo(forecast));
            Assert.That(ReadWeatherRandomState(stage), Is.EqualTo(random));
            yield break;
        }

        Assert.That(app.CanRetryMissionRecovery, Is.True, "기존 씬의 날씨를 사용할 수 있을 때는 다시 복귀할 수 있어야 합니다.");
        yield return Travel(app.ReplaceGameplaySceneAsync(AppRoot.DefaultHubScene), "캡처에 실패한 전장 해제");
        Assert.That(stage == null, Is.True);
        Assert.That(app.CanRetryMissionRecovery, Is.False, "원본 날씨가 사라진 직후부터 재진입을 허용하지 않아야 합니다.");
        string reason = app.LastMissionRecoveryError;
        Assert.That(reason, Does.Contain("날씨").And.Contain("weather forecast"));
        var retry = app.RetryPendingMissionRecoveryAsync();
        yield return Until(() => retry.IsCompleted, "날씨가 없는 재진입 거부");
        Assert.That(retry.IsFaulted, Is.True);
        var error = retry.Exception.GetBaseException();
        Assert.That(error, Is.TypeOf<InvalidOperationException>());
        Assert.That(app.LastMissionRecoveryError, Is.EqualTo(reason));
        Assert.That(app.CanRetryMissionRecovery, Is.False);
        Assert.That(Object.FindAnyObjectByType<InitialStageCompositionRoot>(), Is.Null);
    }

    /// <summary>디스크 쓰기와 안전장치 등록이 모두 끝난 후에만 사망을 유도합니다.</summary>
    private static IEnumerator SaveSafetyCheckpoint(InitialStageCompositionRoot stage, CheckpointSlot slot)
    {
        var save = stage.Checkpoints.SaveAsync(slot);
        yield return Travel(save, "재시도용 체크포인트 저장");
        var saved = save.GetAwaiter().GetResult();
        Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);
        yield return Until(() => stage.Recovery.Ledger.LastCheckpointId == saved.Data.CheckpointId, "안전장치 저장 등록");
    }

    private static IEnumerator DieAndAwaitChoice(InitialStageCompositionRoot stage)
    {
        stage.LocalPlayerActors.Values.Single().SendMessage("TakeDamage", 100000);
        yield return Until(() => stage.Recovery.IsAwaitingSafetyChoice, "사망 후 안전장치 선택");
    }

    /// <summary>실제 복원 검증에서만 오류를 유도해 재시도할 실패와 안전장치 차감 기록을 남깁니다.</summary>
    private static IEnumerator FailFirstRecovery(InitialStageCompositionRoot stage)
    {
        int uses = stage.Recovery.Ledger.SafetyUses;
        var missing = new MissingWorldSection();
        using (stage.RegisterCheckpointParticipant(missing))
        {
            string reason = "Recovery restore failed: Required saved Feature is missing: " + missing.Key;
            bool runningBatch = UnityEngine.Application.isBatchMode && !EditorApplication.isPaused;
            LogAssert.Expect(LogType.Error, "안전장치 복귀 중단: " + reason);
            yield return Travel(stage.UseSafetyAsync(), "첫 안전장치 복귀 실패");
            Assert.That(stage.RecoveryError, Is.EqualTo(reason));
            Assert.That(stage.Recovery.Ledger.SafetyUses, Is.EqualTo(uses + 1));

            // Error Pause는 LogAssert가 기대한 오류에도 재생을 멈춘다. 자동 검사에서만 원래 재생 상태로 돌린다.
            if (runningBatch && EditorApplication.isPaused)
                EditorApplication.isPaused = false;
        }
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
