// 씬에서 받은 33%·66% 분대 참조를 매치 시작 시 Pipeline에 전달합니다. 생성 결과는 Pipeline이 관리합니다.
// Core의 단일 개체 요청은 기존 진입점을 유지하며 분대 중 한 개체만 반환하지 않습니다.
// 편성·예산을 다시 추첨하지 않으며, 콘텐츠가 없으면 오류 이유를 돌려주고 일반 적으로 대체하지 않습니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed partial class EncounterSceneBinding : IFieldBossSpawnService
{
    private EnemySquadPreset _fieldBossSquad33, _fieldBossSquad66;
    private EnemyDefinition _fieldBoss33, _fieldBoss66;
    private Transform[] _fieldBossEntrances = Array.Empty<Transform>();

    /// <summary>매치 연결 전에 씬별 설정을 교체합니다. 씬을 바꿀 때 분대 인수를 생략하면 이전 참조도 지웁니다.</summary>
    /// <param name="first">기존 단일 개체 계약의 33% 적 정의입니다.</param>
    /// <param name="second">기존 단일 개체 계약의 66% 적 정의입니다.</param>
    /// <param name="entrances">단일 개체 계약에서만 사용하는 진입점입니다.</param>
    /// <param name="squad33">33% 이벤트에 지정한 분대입니다.</param>
    /// <param name="squad66">66% 이벤트에 지정한 분대입니다.</param>
    public void ConfigureFieldBosses(EnemyDefinition first, EnemyDefinition second, Transform[] entrances,
        EnemySquadPreset squad33 = null, EnemySquadPreset squad66 = null)
    {
        if (_snapshotProvider != null) throw new InvalidOperationException("Configure Field events before binding a Match.");
        _fieldBossSquad33 = squad33;
        _fieldBossSquad66 = squad66;
        _fieldBoss33 = first;
        _fieldBoss66 = second;
        _fieldBossEntrances = entrances == null ? Array.Empty<Transform>() : (Transform[])entrances.Clone();
    }

    /// <summary>StageCheckpointGate가 실제 저장 완료 뒤 호출합니다. 현재 Host·Grid와 지정 콘텐츠를 확인하고 실제 생성 ID만 반환합니다.</summary>
    public bool TrySpawnFieldBoss(Guid eventId, int thresholdPercent, RegionGridSnapshot regions, out EntityId actor, out string reason)
    {
        actor = default;
        reason = "FieldBossMatchUnavailable";
        if (eventId == Guid.Empty || regions == null || regions.MatchId != _boundMatchId ||
            !IsServer || !FieldCanAdvance ||
            _spawnGameplay.IsCancellationRequested || _sceneExecutor == null || !_sceneExecutor.CanSpawn ||
            !ReferenceEquals(regions, regionBinding?.Source?.Snapshot)) return false;
        if (thresholdPercent != 33 && thresholdPercent != 66) throw new ArgumentOutOfRangeException(nameof(thresholdPercent));
        var definition = thresholdPercent == 33 ? _fieldBoss33 : _fieldBoss66;
        if (definition == null) { reason = "FieldBossDefinitionNotAssigned/" + thresholdPercent; return false; }
        // 정규 첫 생산보다 먼저 도달해도 생명/통계 구독과 소환 연결이 빠지지 않아야 합니다.
        EnsurePipeline();
        if (_pipeline?.Executor != _sceneExecutor) { reason = "FieldBossExecutorNotBound"; return false; }
        if (_sceneExecutor.TryFindStageActor(eventId, out actor)) { reason = null; return true; }
        actor = default;
        var snapshot = _snapshotProvider?.Invoke();
        if (snapshot == null || snapshot.MatchId != _boundMatchId) return false;
        var context = new EncounterExecutionContext(_boundMatchId, checked(++_requestSequence), snapshot.Revision,
            EncounterRequestSource.StageProgression, "Field/" + thresholdPercent, _environmentProvider?.Invoke(),
            Guid.NewGuid(), eventId, matchSeed: _spawnSeed, spawnCancellation: _spawnGameplay);
        var actual = new List<SpawnDecisionSnapshot.Actual>();
        Emit(GameDiagnosticKind.RequestStarted, context, message: "지정된 Field 사건 · " + thresholdPercent + "%");
        bool spawned = false, countsUnknown = false;
        try
        {
            spawned = _sceneExecutor.TrySpawnStageActor(eventId, definition, _fieldBossEntrances, regions,
                context, out actor, out reason, actual.Add);
            return spawned;
        }
        catch (Exception error)
        {
            countsUnknown = true;
            reason = error.GetType().Name + ": " + error.Message;
            return false;
        }
        finally
        {
            var decision = new SpawnDecisionSnapshot(snapshot, Array.Empty<SpawnDecisionSnapshot.Candidate>(),
                new[] { new SpawnDecisionSnapshot.Plan("Field/" + thresholdPercent, definition.EnemyId, 1, "") }, actual,
                spawned ? "Spawned" : "Rejected", "지정된 Stage 사건 · 정규 예산/편성 재추첨 없음", context.Environment);
            Emit(spawned ? GameDiagnosticKind.RequestCompleted : GameDiagnosticKind.RequestFailed, context,
                1, spawned ? 1 : 0, message: reason, spawnDecision: decision, countsUnknown: countsUnknown);
        }
    }
}
