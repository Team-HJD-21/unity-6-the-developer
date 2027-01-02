// 최종 Scene의 지정 보스를 기존 Enemy 생성·분대·NGO·HP 사망 경계로 만듭니다.
// Core가 전투를 준비할 때 보스방 실행기에 공용 MatchTime과 스킬 소환 요청을 함께 연결합니다.
// 재도전 중에는 연결을 유지하고, 준비 실패나 퇴장 시에는 소환 요청부터 분리합니다.
using System;
using System.Threading;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

/// <summary>필드가 정지한 동안에도 보스와 소환수가 같은 보스방 실행기에서 전투를 이어 가도록 관리합니다.</summary>
[DisallowMultipleComponent]
public sealed class FinalBattleBossSource : MonoBehaviour, IFinalBattleBossSource, ICheckpointParticipantProvider, IEnemySummonRequests
{
    [SerializeField] private EnemySpawnExecutor executor;
    [SerializeField] private EnemyDefinition definition;
    [SerializeField] private Transform spawn;
    private IDisposable _simulation;
    private MatchId _match;
    private EntityId _identity;

    // 보스 최초 생성 요청이 1번입니다. 같은 방에서 재도전할 때도 다음 소환 번호를 이어서 사용합니다.
    private long _requestSequence;

    /// <summary>보스전 시작 안전장치만 이 Scene의 실제 Enemy writer를 사용합니다. Field 저장과 섞지 않습니다.</summary>
    public IEnumerable<ICheckpointParticipant> GetCheckpointParticipants()
    {
        if (executor == null) throw new InvalidOperationException("Boss Executor가 필요합니다.");
        yield return executor.CheckpointWriter;
    }

    /// <summary>Core 기본 Scene driver가 호출합니다. 제작값 누락/다른 Scene/다른 Match는 실제 생성 전에 거부합니다.</summary>
    public EntityId PrepareFinalBoss(IMatchTime time, CancellationToken gameplay)
    {
        if (time == null || !time.IsAvailable || gameplay.IsCancellationRequested || executor == null ||
            executor.gameObject.scene != gameObject.scene || spawn == null || spawn.gameObject.scene != gameObject.scene ||
            !spawn.gameObject.activeInHierarchy || definition == null || !executor.CanSpawn)
            throw new InvalidOperationException("최종 Scene의 실제 Host Executor·Definition·활성 도착점이 필요합니다.");
        if (_simulation != null)
        {
            if (_match != time.Snapshot.MatchId) throw new InvalidOperationException("다른 Match의 보스 수명이 남아 있습니다.");
            return _identity;
        }
        try
        {
            BindBattle(time, gameplay);
            if (!executor.TrySpawnFinalBoss(definition, spawn, _match, gameplay, out _identity, out var reason))
                throw new InvalidOperationException(reason);
            return _identity;
        }
        catch { ReleaseFinalBoss(); throw; }
    }

    /// <summary>보스를 만들기 전에 전용 실행기에 보스전 시계와 소환 요청의 처리 주체를 연결합니다.</summary>
    /// <param name="time">필드 정지와 별개로 진행되는 현재 매치의 시계입니다.</param>
    /// <param name="gameplay">매치가 끝날 때 보스와 소환수의 동작을 중단하는 토큰입니다.</param>
    /// <exception cref="InvalidOperationException">실행기에 이미 다른 소환 처리 주체나 시계가 연결되어 있습니다.</exception>
    private void BindBattle(IMatchTime time, CancellationToken gameplay)
    {
        if (executor.SummonRequests != null)
            throw new InvalidOperationException("다른 소환 요청이 연결된 실행기는 보스방에서 사용할 수 없습니다.");

        _match = time.Snapshot.MatchId;
        _simulation = executor.BindFieldSimulation(time, gameplay);
        _requestSequence = 1;
        executor.SummonRequests = this;
    }

    /// <summary>실행기가 서버 권한과 부모의 소속을 확인하면 포효 한 번에 사용할 독립 요청을 만듭니다.</summary>
    /// <param name="parent">보스 또는 재도전 시 복원된 적의 생성 정보입니다.</param>
    /// <param name="enemyId">소환할 적의 카탈로그 ID입니다.</param>
    /// <param name="count">배치할 수 있는 소환 지점 수입니다.</param>
    /// <returns>같은 전투에 속한 스킬 요청입니다. 전투가 끝났거나 다른 매치의 요청이면 null을 반환합니다.</returns>
    EncounterExecutionContext IEnemySummonRequests.BeginSummon(EncounterExecutionContext parent, string enemyId, int count)
    {
        if (_simulation == null || parent == null || parent.MatchId != _match || parent.SpawnCancellation.IsCancellationRequested)
            return null;

        // 재도전으로 복원한 부모는 최초 요청 ID가 없습니다. 출처나 ID로 제한하면 복원 후 포효가 누락됩니다.
        return new EncounterExecutionContext(_match, checked(++_requestSequence), parent.Revision,
            EncounterRequestSource.EnemySkill, "Skill/" + enemyId, parent.Environment, Guid.NewGuid(),
            parent.RequestGuid, matchSeed: parent.MatchSeed, spawnCancellation: parent.SpawnCancellation);
    }

    /// <summary>실행기가 소환을 마치면 생성 실패만 기록합니다. 보호와 탈진은 실제 등록된 소환수의 생존 수를 따릅니다.</summary>
    /// <param name="request">이번 포효에 발급한 소환 요청입니다.</param>
    /// <param name="count">실행기에 전달한 위치 수입니다.</param>
    /// <param name="actual">실제로 생성한 적의 수입니다.</param>
    /// <param name="countsKnown">예외 없이 생성 결과를 집계했는지 나타냅니다.</param>
    /// <param name="reason">실행기가 확인한 실패 원인입니다.</param>
    void IEnemySummonRequests.CompleteSummon(EncounterExecutionContext request, int count, int actual, bool countsKnown, string reason)
    {
        if (countsKnown && actual < count && !request.SpawnCancellation.IsCancellationRequested)
            Debug.LogWarning($"보스방 {request.SquadOrder} 소환 결과 {actual}/{count}. {reason}", this);
    }

    /// <summary>재도전할 때 현재 시도의 적과 투사체만 정리하고 복원된 보스가 사용할 시계와 소환 연결은 유지합니다.</summary>
    public void AbandonAttemptForRecovery()
    {
        if (_simulation == null || executor == null || _match.IsEmpty)
            throw new InvalidOperationException("현재 보스전 시작 범위가 없습니다.");
        executor.AbandonFinalBossAttempt(_match);
    }

    /// <summary>실패/귀환 시 개체와 시각 연결을 모두 해제합니다. 재도전 준비와는 달리 소유 범위 자체를 닫습니다.</summary>
    public void ReleaseFinalBoss()
    {
        var simulation = _simulation;
        var match = _match;
        if (executor != null && ReferenceEquals(executor.SummonRequests, this))
            executor.SummonRequests = null;
        _simulation = null; _identity = default; _match = default;
        // Bind 실패는 기존 소유자의 수명입니다. 획득하지 못한 Executor의 개체를 정리하지 않습니다.
        try { if (simulation != null && executor != null && !match.IsEmpty) executor.DespawnForMatch(match); }
        finally { simulation?.Dispose(); }
    }
}
