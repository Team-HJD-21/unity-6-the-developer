// 같은 매치와 저장 자료를 두 복원 경로에 전달해 안전장치에서만 날씨를 건너뛰는지 검사합니다.
// 실제 체크포인트 서비스와 필드 시계를 사용하고, 파일 입출력과 날씨 데이터만 테스트에서 제어합니다.
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class CheckpointServiceRestoreTests
    {
        private static readonly CheckpointSlot Slot = new("restore-test");
        private MatchSession _session;
        private MatchTimeService _time;
        private CheckpointService _service;
        private WeatherParticipant _weather;
        private IDisposable _weatherRegistration;
        private IDisposable _fieldRegistration;

        [SetUp]
        public void SetUp()
        {
            var config = new MatchConfig(new MatchId("restore-test"), MatchMode.Story, new StageId("stage-1"),
                new DefinitionId("normal"), "v1", 1, new[] { new PlayerLoadoutSnapshot(new PlayerId("host"), null) });
            _session = new MatchSessionFactory().Create(config, new MatchState(config.MatchId, MatchPhase.Preparing), new StoryModeRules());
            _session.Start();
            _time = new MatchTimeService(_session, new Timestamp(), () => true);
            var runtime = new MatchCheckpointRuntime(_session, _time, () => true, () => true,
                CancellationToken.None, () => { }, () => { }, error => Assert.Fail(error.ToString()));

            _weather = new WeatherParticipant();
            var field = new FieldTimeCheckpointParticipant(_time.FieldClock);
            _service = new CheckpointService(runtime, new MemoryStore(), new BinaryCheckpointPayloadCodec(),
                requiredParticipantKeys: new[] { _weather.Key, field.Key });
            _weatherRegistration = _service.Register(_weather);
            _fieldRegistration = _service.Register(field);
        }

        [TearDown]
        public void TearDown()
        {
            _service?.Dispose();
            _time?.Dispose();
            _session?.Dispose();
        }

        /// <summary>하나의 슬롯을 안전장치로 복원한 뒤에도 일반 이어하기에서는 저장된 날씨를 읽을 수 있어야 합니다.</summary>
        [Test]
        public async Task SameSlot_SafetySkipsWeatherAndResumeStillRestoresIt()
        {
            _weather.Value = 1;
            _time.SetFieldHeld(true);
            var saved = await _service.SaveAsync(Slot);
            Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);
            Assert.That(saved.Data.Sections.Select(section => section.Key), Does.Contain(_weather.Key));

            _weather.Value = 2;
            _time.SetFieldHeld(false);
            var recovery = await _service.RestoreAsync(Slot, CheckpointRestorePolicy.SafetyRecovery);
            Assert.That(recovery.Status, Is.EqualTo(CheckpointOperationStatus.Restored), recovery.Reason);
            Assert.That(_time.FieldClock.IsHeld, Is.True);
            Assert.That(_weather.PrepareCount, Is.Zero);
            Assert.That(_weather.Value, Is.EqualTo(2));

            var resume = _service.Restore(saved.Data);
            Assert.That(resume.Status, Is.EqualTo(CheckpointOperationStatus.Restored), resume.Reason);
            Assert.That(_weather.PrepareCount, Is.EqualTo(1));
            Assert.That(_weather.Value, Is.EqualTo(1));
        }

        /// <summary>안전장치는 날씨 추첨 순서만 이어가고 일반 이어하기는 같은 슬롯의 모든 난수 흐름을 복원해야 합니다.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public async Task SafetyPreservesOnlyLiveWeatherRandomStream(bool weatherWasBoundAtSave)
        {
            var random = (RandomService)_session.InitializeRandom(() => true);
            using var registration = _service.Register(_session.CreateRandomCheckpointParticipant());
            var encounter = random.GetStream("encounter");
            encounter.NextInt(0, 10);
            // 날씨가 저장 후 처음 연결된 경우에도 안전장치 복귀 시 현재 흐름이 사라지면 안 됩니다.
            if (weatherWasBoundAtSave) random.GetStream("weather").NextInt(0, 10);
            var original = random.Capture().Streams;
            var saved = await _service.SaveAsync(Slot);
            Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);

            random.GetStream("weather").NextInt(0, 10);
            encounter.NextInt(0, 10);
            var live = random.Capture().Streams;
            var recovered = _service.Restore(saved.Data, CheckpointRestorePolicy.SafetyRecovery);
            Assert.That(recovered.Status, Is.EqualTo(CheckpointOperationStatus.Restored), recovered.Reason);
            var afterRecovery = random.Capture().Streams;
            Assert.That(afterRecovery.Single(s => s.StreamId == "weather"), Is.EqualTo(live.Single(s => s.StreamId == "weather")));
            Assert.That(afterRecovery.Single(s => s.StreamId == "encounter"), Is.EqualTo(original.Single(s => s.StreamId == "encounter")));

            var resumed = _service.Restore(saved.Data);
            Assert.That(resumed.Status, Is.EqualTo(CheckpointOperationStatus.Restored), resumed.Reason);
            Assert.That(random.Capture().Streams, Is.EqualTo(original));
        }

        /// <summary>씬을 다시 열어 날씨 담당자가 없을 때도 안전장치만 복원하고 일반 저장·이어하기는 계속 차단합니다.</summary>
        [Test]
        public async Task MissingWeatherParticipant_OnlySafetyCanRestore()
        {
            var saved = await _service.SaveAsync(Slot);
            Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);
            _weatherRegistration.Dispose();

            var recovery = await _service.RestoreAsync(Slot, CheckpointRestorePolicy.SafetyRecovery);
            Assert.That(recovery.Status, Is.EqualTo(CheckpointOperationStatus.Restored), recovery.Reason);
            Assert.That(_service.Restore(saved.Data).Reason, Is.EqualTo("RequiredFeatureWritersUnavailable"));
            Assert.That((await _service.SaveAsync(Slot)).Reason, Is.EqualTo("RequiredFeatureWritersUnavailable"));
        }

        /// <summary>날씨가 없는 과거 저장 자료는 날씨 담당자가 등록된 현재 씬에서 안전장치로만 복원할 수 있습니다.</summary>
        [Test]
        public async Task MissingWeatherSection_OnlySafetyCanRestore()
        {
            var saved = await _service.SaveAsync(Slot);
            Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);
            var data = saved.Data;
            var withoutWeather = new CheckpointData(data.CheckpointId, data.CapturedAtUtc, data.SourceMatchId,
                data.StageId, data.DifficultyProfileId, data.Mode, data.RandomSeed, data.ContentVersion,
                data.GameSeconds, data.ParticipantCount, data.Sections.Where(section => section.Key != _weather.Key));

            var recovery = _service.Restore(withoutWeather, CheckpointRestorePolicy.SafetyRecovery);
            Assert.That(recovery.Status, Is.EqualTo(CheckpointOperationStatus.Restored), recovery.Reason);
            Assert.That(_service.Restore(withoutWeather).Status, Is.EqualTo(CheckpointOperationStatus.Rejected));
        }

        /// <summary>날씨와 달리 필드 시각은 필수이므로 담당자가 없으면 안전장치 복귀도 중단해야 합니다.</summary>
        [Test]
        public async Task MissingFieldTime_BlocksSafetyRecovery()
        {
            var saved = await _service.SaveAsync(Slot);
            Assert.That(saved.Status, Is.EqualTo(CheckpointOperationStatus.Saved), saved.Reason);
            _fieldRegistration.Dispose();
            var recovery = _service.Restore(saved.Data, CheckpointRestorePolicy.SafetyRecovery);
            Assert.That(recovery.Status, Is.EqualTo(CheckpointOperationStatus.Rejected));
            Assert.That(recovery.Reason, Is.EqualTo("RequiredFeatureWritersUnavailable"));
        }

        /// <summary>빈 슬롯을 읽어 실행 시점이 유지되는 동안 같은 요청의 복원 목적만 바꾸면 이전 결과를 재사용할 수 없습니다.</summary>
        [Test]
        public void SameSequenceWithDifferentRestoreMode_IsAConflict()
        {
            var channel = new CheckpointRequestChannel();
            using var trigger = new CheckpointTrigger(channel, _service);
            CheckpointOperationResult result = null;
            trigger.Completed += (_, response) => result = response;
            var id = Guid.NewGuid();
            CheckpointRequest Request(CheckpointRestorePolicy policy) => new(_service.MatchId, _service.Epoch,
                id, 1, CheckpointRequestKind.Restore, Slot, policy);

            channel.Publish(Request(CheckpointRestorePolicy.Default));
            Assert.That(result.Status, Is.EqualTo(CheckpointOperationStatus.NotFound));
            channel.Publish(Request(CheckpointRestorePolicy.SafetyRecovery));
            Assert.That(result.Reason, Is.EqualTo("RequestConflict"));
        }

        private sealed class Timestamp : ITimestampSource
        {
            public bool TryReadSeconds(out double seconds) { seconds = 0; return true; }
        }

        private sealed class MemoryStore : ICheckpointStore
        {
            private CheckpointData _data;
            public Task SaveAsync(CheckpointSlot slot, CheckpointData data, CancellationToken cancellationToken)
            {
                _data = data;
                return Task.CompletedTask;
            }

            public Task<CheckpointData> LoadAsync(CheckpointSlot slot, CancellationToken cancellationToken) =>
                Task.FromResult(_data);
        }

        // 복원 준비 자체가 생략되었는지와 실제 값이 바뀌었는지를 따로 관찰합니다.
        private sealed class WeatherParticipant : ICheckpointParticipant
        {
            public string Key => "world/weather";
            public int Version => 1;
            public CheckpointSectionKind Kind => CheckpointSectionKind.World;
            public int RestoreOrder => 10;
            public int Value;
            public int PrepareCount { get; private set; }

            public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec) =>
                codec.Write(Key, Version, Kind, writer => writer.Write(Value));

            public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section,
                ICheckpointPayloadCodec codec)
            {
                PrepareCount++;
                int target = codec.Read(section, Version, reader => reader.ReadInt32());
                int previous = Value;
                return new CheckpointRestoreStep(() => Value = target, () => Value = previous);
            }
        }
    }
}
