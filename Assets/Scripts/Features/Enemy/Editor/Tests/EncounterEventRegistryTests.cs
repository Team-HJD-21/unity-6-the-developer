// 정책 등록 순서가 달라지거나 새 정책이 추가돼도 저장 ID로 상태를 복원하는지 검사합니다.
// 잘못된 저장 데이터는 현재 정책과 검사 시각을 변경하기 전에 거절해야 합니다.
using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using TeamHJD.Game.Infrastructure;

public sealed class EncounterEventRegistryTests
{
    private readonly BinaryCheckpointPayloadCodec _codec = new();

    /// <summary>실제 적을 생성하지 않고 저장값과 예약 취소 횟수로 복원 및 롤백을 확인하는 정책입니다.</summary>
    private sealed class Counter : IEncounterEventPolicy, IEncounterEventState, IEncounterEventLifecycle
    {
        public string StateId { get; }
        public int Value;
        public int Cancellations;
        public Counter(string id, int value) { StateId = id; Value = value; }
        public EncounterEventTrigger Trigger => EncounterEventTrigger.Tick;
        public double IntervalSeconds => 1;
        public EncounterEventData GetRequirements(EncounterEventContext context) => EncounterEventData.None;
        public EncounterEventSpawnPlan Plan(EncounterEventContext context) => null;
        public void CancelPending() => Cancellations++;
        public CheckpointSection Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec)
            => codec.Write(StateId, 2, CheckpointSectionKind.World, w => w.Write(Value));

        public Action<double, IEncounterEventSource> PrepareRestore(CheckpointSection section, ICheckpointPayloadCodec codec)
        {
            int value = section == null ? 0 : codec.Read(section, 2, r => r.ReadInt32());
            return (_, _) => Value = value;
        }
    }

    [Test]
    public void Restore_UsesIdsAcrossRegistrationOrderAndResetsNewPolicy()
    {
        var original = new EncounterEventRegistry();
        original.Register(new Counter("first", 3));
        original.Register(new Counter("second", 7));
        var saved = original.Capture(0, null, _codec);
        var payload = _codec.Write("world/encounter", 6, CheckpointSectionKind.World,
            writer => EncounterEventRegistry.WriteStates(writer, saved, _codec));
        var decoded = _codec.Read(payload, 6, reader => EncounterEventRegistry.ReadStates(reader, 6, _codec));

        var planner = new EncounterPlanner(new MatchId("test"), null, null, new EncounterBudgetSettings());
        var first = new Counter("first", 31);
        var second = new Counter("second", 71);
        var added = new Counter("new", 10);
        // 저장 당시와 반대 순서로 등록하고 이전 저장에 없는 정책을 하나 추가합니다.
        planner.Events.Register(second);
        planner.Events.Register(first);
        planner.Events.Register(added);
        planner.GetRequirements(EncounterEventTrigger.Tick, new EncounterEventContext(100, null, null, null));
        var apply = planner.Events.PrepareRestore(decoded, null, _codec);
        var rollback = planner.Events.PrepareRestore(planner.Events.Capture(100, null, _codec), null, _codec);
        Assert.That(first.Value, Is.EqualTo(31));
        Assert.That(first.Cancellations, Is.Zero);
        Assert.That(planner.Events.IsCheckDue(0), Is.False);
        apply(0);
        Assert.That(planner.Events.IsCheckDue(0), Is.True);
        Assert.That((first.Value, second.Value, added.Value), Is.EqualTo((3, 7, 0)));
        Assert.That((first.Cancellations, second.Cancellations, added.Cancellations), Is.EqualTo((1, 1, 1)));
        rollback(100);
        Assert.That((first.Value, second.Value, added.Value), Is.EqualTo((31, 71, 10)));
    }

    [Test]
    public void CancelPending_CanCancelNewWorkAfterAnotherCheck()
    {
        var planner = new EncounterPlanner(new MatchId("repeat-cancel"), null, null, new EncounterBudgetSettings());
        var counter = new Counter("one", 0);
        planner.Events.Register(counter);
        planner.Events.CancelPending();
        planner.Events.CancelPending();
        Assert.That(counter.Cancellations, Is.EqualTo(1));
        planner.GetRequirements(EncounterEventTrigger.Tick, new EncounterEventContext(1, null, null, null));
        planner.Events.CancelPending();
        Assert.That(counter.Cancellations, Is.EqualTo(2));
    }

    [Test]
    public void Register_UsesCheckpointKeyLimitsBeforeChangingSchedule()
    {
        var registry = new EncounterEventRegistry();
        foreach (string id in new[] { null, "", " ", "bad\nkey", new string('a', 129) })
            Assert.Throws<ArgumentException>(() => registry.Register(new Counter(id, 1)));
        Assert.That(registry.IsCheckDue(0), Is.False);
        Assert.That(registry.Capture(0, null, _codec), Is.Empty);
        string maxId = new string('가', 128);
        registry.Register(new Counter(maxId, 1));
        Assert.That(registry.Capture(0, null, _codec).Single().Key, Is.EqualTo(maxId));
    }

    [TestCase("", 1)]
    [TestCase(" ", 1)]
    [TestCase("bad\tkey", 1)]
    [TestCase("valid", 0)]
    [TestCase("valid", -1)]
    public void ReadStates_InvalidV6HeaderIsInvalidData(string id, int schema)
    {
        var payload = _codec.Write("world/encounter", 6, CheckpointSectionKind.World, writer =>
        {
            writer.Write(1);
            _codec.WriteText(writer, id, 512);
            writer.Write(schema);
            writer.Write(0);
        });
        Assert.Throws<InvalidDataException>(() => _codec.Read(payload, 6,
            reader => EncounterEventRegistry.ReadStates(reader, 6, _codec)));
    }

    [Test]
    public void DuplicateRegistrationAndInvalidStatesAreRejectedBeforeMutation()
    {
        var registry = new EncounterEventRegistry();
        var counter = new Counter("one", 4);
        registry.Register(counter);
        Assert.Throws<InvalidOperationException>(() => registry.Register(new Counter("one", 5)));
        var state = registry.Capture(0, null, _codec).Single();
        Assert.Throws<InvalidDataException>(() => registry.PrepareRestore(new[] { state, state }, null, _codec));
        var unknown = new Counter("unknown", 1).Capture(0, null, _codec);
        Assert.Throws<InvalidDataException>(() => registry.PrepareRestore(new[] { unknown }, null, _codec));
        var unsupported = new CheckpointSection("one", 3, state.Kind, state.CopyPayload());
        Assert.Throws<NotSupportedException>(() => registry.PrepareRestore(new[] { unsupported }, null, _codec));
        var corrupt = new CheckpointSection("one", 2, state.Kind, new byte[2]);
        Assert.Throws<InvalidDataException>(() => registry.PrepareRestore(new[] { corrupt }, null, _codec));
        Assert.That(counter.Cancellations, Is.Zero);
        Assert.That(counter.Value, Is.EqualTo(4));
    }

    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void InvalidLegacyCooldownIsRejected(double remaining)
    {
        var registry = new EncounterEventRegistry();
        registry.Register(new NightAssassinSpawnPolicy(() => (5, 60, 42, 60), () => { }));
        var v5 = _codec.Write("world/encounter", 5, CheckpointSectionKind.World, w => w.Write(remaining));
        // v5의 고정 슬롯은 읽은 뒤 야간 기습 정책의 복원 준비 단계에서 유효성을 검사합니다.
        var states = _codec.Read(v5, 5, r => EncounterEventRegistry.ReadStates(r, 5, _codec));
        Assert.Throws<InvalidDataException>(() => registry.PrepareRestore(states, null, _codec));
    }
}
