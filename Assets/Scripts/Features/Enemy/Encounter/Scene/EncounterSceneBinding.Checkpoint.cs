// world/encounter에 지연 요청, 생성 이력, 예산과 정책별 상태를 저장합니다. 정규 생산 예약은 Core가 따로 저장합니다.
// 복원에 실패하면 적용 전에 준비한 백업으로 되돌립니다. 이벤트는 양쪽 모두 필드 시계와 적 개체가 준비된 뒤 복원합니다.
// 진단 기록과 이미 처리한 요청 장부는 실행 세대의 관측/중복 방지 자료로 유지합니다.
// 동적 source의 개체 복원은 해당 Feature writer가 제공되어야 합니다.
using System;
using TeamHJD.Game.Enemies.Encounter;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

/// <summary>
/// 매치의 스폰 기록과 이벤트 상태를 하나의 체크포인트 섹션으로 묶어 저장하고 복원합니다.
/// </summary>
public sealed partial class EncounterSceneBinding : ICheckpointParticipant, ICheckpointParticipantProvider
{
    string ICheckpointParticipant.Key => "world/encounter";
    /// <summary>v6부터 야간 기습의 고정 대기 시간 슬롯을 정책별 저장 상태 목록으로 교체합니다.</summary>
    private const int EncounterVersion = 6;
    int ICheckpointParticipant.Version => EncounterVersion;
    CheckpointSectionKind ICheckpointParticipant.Kind => CheckpointSectionKind.World;
    int ICheckpointParticipant.RestoreOrder => 300;

    IEnumerable<ICheckpointParticipant> ICheckpointParticipantProvider.GetCheckpointParticipants()
    {
        yield return this;
        if (ExecutionTarget != null) yield return ExecutionTarget.CheckpointWriter;
    }

    CheckpointSection ICheckpointParticipant.Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointMatch(context.Config.MatchId);
        var saved = CaptureEncounter(codec);
        return codec.Write("world/encounter", EncounterVersion, CheckpointSectionKind.World, w => WriteEncounter(w, saved, codec));
    }

    /// <summary>적용할 저장 데이터와 현재 매치의 백업을 함께 준비합니다. 검증 중에는 실행 중인 정책을 변경하지 않습니다.</summary>
    /// <param name="context">저장 데이터를 적용할 현재 매치 정보입니다.</param>
    /// <param name="section">복원할 world/encounter 섹션입니다. v1부터 v6까지 읽을 수 있습니다.</param>
    /// <param name="codec">섹션을 읽고 현재 상태의 백업을 작성하는 코덱입니다.</param>
    /// <returns>예약과 이력을 적용한 뒤 적 개체와 연결하고, 실패하면 백업으로 복구할 복원 단계입니다.</returns>
    ICheckpointRestoreStep ICheckpointParticipant.PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
    {
        RequireCheckpointMatch(context.Current.Config.MatchId);
        if (section.Version < 1 || section.Version > EncounterVersion) throw new InvalidDataException("Unsupported Encounter checkpoint version.");
        var target = codec.Read(section, section.Version, r => ReadEncounter(r, codec, section.Version));
        var restoreEvents = _pipeline.PrepareEventRestore(target.Events, codec);
        var backup = CaptureEncounter(codec);
        var rollbackEvents = _pipeline.PrepareEventRestore(backup.Events, codec, rollback: true);
        // 역순 롤백에서는 적이 Encounter보다 늦게 복원됩니다.
        // 복원과 롤백 모두 적이 다시 생성된 뒤 정책이 생존 여부를 읽도록 참조 연결 단계에서 적용합니다.
        return new CheckpointRestoreStep(() => ApplyEncounter(target), () => ApplyEncounter(backup),
            resolveReferences: () => restoreEvents(GameSeconds),
            resolveRollbackReferences: () => rollbackEvents(GameSeconds));
    }

    private void RequireCheckpointMatch(MatchId match)
    {
        if (_boundMatchId != match || !IsServer || _spawnClock == null || _pipeline == null)
            throw new InvalidOperationException("Bind the authority Encounter before checkpoint operations.");
    }

    /// <summary>
    /// 지연 요청과 재발동 대기는 저장 시점부터 남은 초로 기록합니다.
    /// 이벤트별로 이어갈 상태는 등록된 각 정책이 결정합니다.
    /// </summary>
    private SavedEncounter CaptureEncounter(ICheckpointPayloadCodec codec)
    {
        var requests = _pendingSpawns.Values.Where(p => p.Reservation.IsPending).Select(p =>
        {
            if (p.Request.Origin.Kind == SpawnOriginKind.DynamicSource)
                throw new NotSupportedException("A pending dynamic source requires its Feature checkpoint writer and generation rebinding.");
            return new SavedPending(p.Request.PresetId.Value, p.Request.MaximumEnemyCount, p.Request.Source, p.Request.Origin,
                p.Request.CauseEventId, Math.Max(0, p.Reservation.DueGameSeconds - GameSeconds), p.Request.UsesAutomaticComposition, p.Prepared);
        }).ToArray();
        // v1~v3 payload의 옛 테스트 첫 요청 슬롯은 형식 호환을 위해 false/0으로 유지합니다.
        return new SavedEncounter(requests,
            _pipeline.CaptureCheckpoint(), _pipeline.CapturedBudget, _pipeline.AdditionalCooldownRemaining(GameSeconds),
            _pipeline.CaptureEvents(GameSeconds, codec));
    }

    /// <summary>
    /// 예약 요청과 분산 이력, 일반 편성의 추가 출현 대기를 복원합니다. 이벤트 상태는 참조 연결 단계에서 적용합니다.
    /// </summary>
    private void ApplyEncounter(SavedEncounter saved)
    {
        CancelScheduledEncounters();
        _pipeline.RestoreCheckpoint(saved.History, _boundMatchId);
        _pipeline.RestoreBudget(saved.Budget);
        _pipeline.RestoreAdditionalCooldown(GameSeconds, saved.AdditionalCooldown,
            (_spawnClock as IMatchTime)?.Snapshot.Epoch ?? Guid.Empty, regionBinding.Source.Snapshot.GridId);
        // 과거 테스트 첫 요청은 재시작하지 않습니다. 정규 예약은 world/encounter-production이 복원합니다.
        foreach (var pending in saved.Pending)
        {
            // 복원 뒤에는 새 실행 의도입니다. 과거에 이미 소비된 요청 ID를 재사용하지 않습니다.
            var request = pending.Automatic
                ? EncounterRequest.Automatic(new MatchRequestContext(_boundMatchId, Guid.NewGuid(), _authorityIssuer),
                    pending.Maximum, pending.Source, pending.Origin, pending.Cause)
                : new EncounterRequest(new MatchRequestContext(_boundMatchId, Guid.NewGuid(), _authorityIssuer),
                    new DefinitionId(pending.Preset), pending.Maximum, pending.Source, pending.Origin, pending.Cause);
            if (!TryScheduleEncounterCore(request, pending.Remaining, out _, pending.Prepared))
                throw new InvalidOperationException("Could not restore a scheduled Encounter request.");
        }
    }

    /// <summary>
    /// 분산 이력과 예산, 추가 출현 대기 시간, 이벤트 상태, 예약 요청 순서로 기록합니다.
    /// </summary>
    private static void WriteEncounter(BinaryWriter w, SavedEncounter saved, ICheckpointPayloadCodec codec)
    {
        // 옛 테스트 첫 요청 bool/double 슬롯은 유지하지만 실행 상태로 복원하지 않습니다.
        w.Write(false); w.Write(0d); saved.History.Write(w, codec); w.Write(saved.Budget); w.Write(saved.AdditionalCooldown);
        EncounterEventRegistry.WriteStates(w, saved.Events, codec);
        w.Write(saved.Pending.Length);
        foreach (var p in saved.Pending)
        {
            w.Write(p.Automatic); codec.WriteText(w, p.Preset); w.Write(p.Maximum); w.Write((int)p.Source); w.Write(p.Cause.ToByteArray()); w.Write(p.Remaining);
            w.Write((int)p.Origin.Kind); w.Write((int)p.Origin.Delivery);
            if (p.Origin.Kind == SpawnOriginKind.AuthoredPoint) codec.WriteText(w, p.Origin.PointId.Value);
            else if (p.Origin.Area != null)
            {
                var area = p.Origin.Area;
                w.Write(area.Center.X); w.Write(area.Center.Y); w.Write(area.Width); w.Write(area.Height); w.Write(area.VisualZ);
            }
            w.Write(p.Prepared != null);
            if (p.Prepared != null)
            {
                w.Write(p.Prepared.Cost); w.Write(p.Prepared.WarningSeconds); codec.WriteText(w, p.Prepared.Reason);
                w.Write(p.Prepared.Instruction.Enemies.Count);
                foreach (var entry in p.Prepared.Instruction.Enemies) { codec.WriteText(w, entry.EnemyId, 128); w.Write(entry.Count); }
                w.Write((int)p.Prepared.Instruction.TargetRule);
            }
        }
    }

    /// <summary>
    /// 저장 버전에 맞춰 분산 이력, 예산과 대기 시간, 이벤트 상태 및 예약 요청을 읽습니다.
    /// </summary>
    private SavedEncounter ReadEncounter(BinaryReader r, ICheckpointPayloadCodec codec, int version)
    {
        r.ReadBoolean(); double remaining = r.ReadDouble(); // v1~v3의 옛 테스트 첫 요청 슬롯을 소비합니다.
        if (!double.IsFinite(remaining) || remaining < 0) throw new InvalidDataException("Invalid initial Encounter delay.");
        var history = SpawnDistributionHistory.State.Read(r, codec);
        int budget = version >= 2 ? r.ReadInt32() : 0;
        if (budget < 0) throw new InvalidDataException("Invalid Encounter budget state.");
        double additionalCooldown = version >= 3 ? r.ReadDouble() : 0;
        if (!double.IsFinite(additionalCooldown) || additionalCooldown < 0) throw new InvalidDataException("Invalid additional spawn cooldown.");
        var events = EncounterEventRegistry.ReadStates(r, version, codec);
        var pending = new SavedPending[codec.ReadCount(r, 64)];
        for (int i = 0; i < pending.Length; i++)
        {
            bool automatic = version >= 2 && r.ReadBoolean();
            string preset = codec.ReadText(r); int maximum = r.ReadInt32(); var source = (EncounterRequestSource)r.ReadInt32();
            byte[] cause = r.ReadBytes(16); if (cause.Length != 16) throw new EndOfStreamException();
            double delay = r.ReadDouble(); var kind = (SpawnOriginKind)r.ReadInt32(); var delivery = (SpawnDeliveryMode)r.ReadInt32();
            EncounterSpawnOrigin origin = kind switch
            {
                SpawnOriginKind.Automatic when delivery == SpawnDeliveryMode.Immediate => EncounterSpawnOrigin.Automatic,
                SpawnOriginKind.AuthoredPoint when delivery == SpawnDeliveryMode.Immediate => EncounterSpawnOrigin.AtPoint(new DefinitionId(codec.ReadText(r))),
                SpawnOriginKind.WorldPoint or SpawnOriginKind.WorldArea => EncounterSpawnOrigin.AtWorld(new SpawnArea(new BattlefieldPoint(r.ReadDouble(), r.ReadDouble()),
                    r.ReadDouble(), r.ReadDouble(), r.ReadDouble()), delivery),
                _ => throw new InvalidDataException("Unsupported saved Encounter origin.")
            };
            if (origin.Kind != kind || (!automatic && string.IsNullOrWhiteSpace(preset)) || preset.Length > 128 || maximum < 1 ||
                !Enum.IsDefined(typeof(EncounterRequestSource), source) || !double.IsFinite(delay) || delay < 0)
                throw new InvalidDataException("Invalid scheduled Encounter request.");
            EncounterDeferredSpawn prepared = null;
            if (version >= 3 && r.ReadBoolean())
            {
                int cost = r.ReadInt32(); double warning = r.ReadDouble(); string reason = codec.ReadText(r);
                int count = codec.ReadCount(r, 128); var entries = new EnemySpawnEntry[count]; long enemies = 0;
                for (int j = 0; j < count; j++)
                {
                    string id = codec.ReadText(r, 128); int amount = r.ReadInt32();
                    if (string.IsNullOrWhiteSpace(id) || amount < 1) throw new InvalidDataException("Invalid prepared enemy entry.");
                    entries[j] = new EnemySpawnEntry(id, amount); enemies += amount;
                }
                EnemyTargetRule targetRule;
                if (version >= 4)
                {
                    targetRule = (EnemyTargetRule)r.ReadInt32();
                }
                else
                {
                    // 이전 지연 명령에는 규칙이 없으므로 현재 편성의 명시 설정을 사용한다.
                    if (_squadCatalog == null || !_squadCatalog.TryGetPreset(preset, out var legacyPreset))
                        throw new InvalidDataException("Missing squad preset for a legacy prepared spawn.");
                    targetRule = legacyPreset.TargetRule;
                }
                if (!Enum.IsDefined(typeof(EnemyTargetRule), targetRule))
                    throw new InvalidDataException("Invalid prepared squad target rule.");
                if (automatic || origin.Area == null || origin.Delivery != SpawnDeliveryMode.Immediate ||
                    source != EncounterRequestSource.SituationEvent || count == 0 || enemies != maximum)
                    throw new InvalidDataException("Invalid prepared additional spawn.");
                prepared = new EncounterDeferredSpawn(new SpawnInstruction(preset, "", entries,
                    new EncounterSpawnPlacement(origin, origin.Area), targetRule), cost, warning, reason);
            }
            pending[i] = new SavedPending(preset, maximum, source, origin, new Guid(cause), delay, automatic, prepared);
        }
        return new SavedEncounter(pending, history, budget, additionalCooldown, events);
    }

    private sealed class SavedEncounter
    {
        public readonly int Budget; public readonly double AdditionalCooldown;
        public readonly CheckpointSection[] Events;
        public readonly SavedPending[] Pending; public readonly SpawnDistributionHistory.State History;
        public SavedEncounter(SavedPending[] pending, SpawnDistributionHistory.State history, int budget,
            double additionalCooldown, CheckpointSection[] events)
        {
            Pending = pending; History = history; Budget = budget; AdditionalCooldown = additionalCooldown;
            Events = events;
        }
    }
    private sealed class SavedPending
    {
        public readonly EncounterDeferredSpawn Prepared;
        public readonly bool Automatic; public readonly string Preset; public readonly int Maximum; public readonly EncounterRequestSource Source;
        public readonly EncounterSpawnOrigin Origin; public readonly Guid Cause; public readonly double Remaining;
        public SavedPending(string preset, int maximum, EncounterRequestSource source, EncounterSpawnOrigin origin, Guid cause, double remaining, bool automatic, EncounterDeferredSpawn prepared)
        { Preset = preset; Maximum = maximum; Source = source; Origin = origin; Cause = cause; Remaining = remaining; Automatic = automatic; Prepared = prepared; }
    }
}
