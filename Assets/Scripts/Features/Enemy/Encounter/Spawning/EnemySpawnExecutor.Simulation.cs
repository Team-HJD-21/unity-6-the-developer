// Scene의 Enemy 생성/기존 개체를 주입된 Match 시간에 연결합니다.
// 전역 현재 Match를 보관하지 않고 NGO 생성 이벤트를 Match·Scene·Manager로 제한합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Threading;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;

/// <summary>
/// 생성 실행기와 추적 중인 적을 Match 시계 및 실행 권한에 연결한다.
/// </summary>
public partial class EnemySpawnExecutor : IFieldSimulationConsumer
{
    private IMatchTime _fieldTime;
    private CancellationToken _gameplay;
    private readonly Dictionary<EnemyNetworkController, FieldSimulationActor> _fieldActors = new();
    private bool CanSimulateField => _fieldTime == null ||
        (!_gameplay.IsCancellationRequested && _fieldTime.IsAvailable && !_fieldTime.Snapshot.IsPaused && _fieldTime.Snapshot.Rate > 0);

    /// <summary>Core Scene scope가 Host/Client 양쪽에서 연결합니다. 반환 lease는 Match 해제 때 정리합니다.</summary>
    public IDisposable BindFieldSimulation(IMatchTime time, CancellationToken gameplay)
    {
        if (time == null) throw new ArgumentNullException(nameof(time));
        if (_fieldTime != null) throw new InvalidOperationException("Enemy executor is already bound.");
        _fieldTime = time;
        _gameplay = gameplay;
        EnemyNetworkController.SpawnedInMatch += BindEnemyTime;
        EnemyNetworkController.RemovedFromMatch += UnbindEnemyTime;
        BindExistingEnemyTimes();
        return new SimulationLease(this, time);
    }

    private Coroutine _replicaClockBinding;
    private IDisposable _replicaClockLease;

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        BindExistingEnemyTimes();
        if (!IsServer && TryGetComponent<FinalBattleBossSource>(out _))
            _replicaClockBinding = StartCoroutine(BindBossRoomReplicaClock());
    }

    /// <summary>클라이언트 보스방 실행기가 생성되면 같은 매치의 공용 시계를 찾아 기존 적과 이후 소환수에 연결합니다.</summary>
    /// <returns>보스 생성 정보와 로컬 참가자의 시계가 서로 다른 프레임에 도착할 때만 재시도합니다.</returns>
    private IEnumerator BindBossRoomReplicaClock()
    {
        var retry = new WaitForSecondsRealtime(.1f);
        while (IsSpawned && _fieldTime == null)
        {
            // 서버가 부여한 실행기 ID로 매치를 먼저 식별합니다. 필드 시계는 보스방 진입 중 정지할 수 있습니다.
            foreach (var item in NetworkManager.SpawnManager.SpawnedObjectsList)
            {
                if (!item.TryGetComponent<EnemyNetworkController>(out var enemy) || enemy.SimulationOwnerId != NetworkObjectId)
                    continue;
                string matchId = enemy.SimulationMatchId;
                foreach (var player in FindObjectsByType<PlayerMatchPresence>(FindObjectsSortMode.None))
                {
                    var clock = player.TimeSource;
                    if (clock == null || !clock.IsAvailable || player.GameplayCancellation.IsCancellationRequested ||
                        clock.Snapshot.MatchId.Value != matchId) continue;
                    _replicaClockLease = BindFieldSimulation(clock, player.GameplayCancellation);
                    yield break;
                }
                break;
            }
            yield return retry;
        }
    }

    private void BindExistingEnemyTimes()
    {
        if (_fieldTime == null || !IsSpawned || NetworkManager?.SpawnManager == null) return;
        foreach (var item in NetworkManager.SpawnManager.SpawnedObjects.Values)
            if (item.TryGetComponent<EnemyNetworkController>(out var enemy)) BindEnemyTime(enemy);
    }

    private void BindEnemyTime(EnemyNetworkController enemy)
    {
        if (_fieldTime == null || !IsSpawned || enemy == null ||
            enemy.SimulationOwnerId != NetworkObjectId ||
            enemy.NetworkManager != NetworkManager || enemy.SimulationMatchId != _fieldTime.Snapshot.MatchId.Value ||
            _fieldActors.ContainsKey(enemy)) return;
        // 원격 보스는 NGO가 활성 필드 Scene에 먼저 배치할 수 있습니다. 이 경우에도 위에서 매치·Manager·실행기 ID를 확인합니다.
        if (enemy.gameObject.scene != gameObject.scene && (IsServer || !TryGetComponent<FinalBattleBossSource>(out _))) return;
        // NGO 객체의 제거는 Host Executor가 담당합니다. Client에서 직접 Destroy하지 않습니다.
        _fieldActors.Add(enemy, FieldSimulationActor.Attach(enemy.gameObject, _fieldTime, _gameplay));
        if (IsServer) BindBossRandom(enemy);
    }

    private void UnbindEnemyTime(EnemyNetworkController enemy)
    {
        if (!_fieldActors.Remove(enemy, out var actor)) return;
        if (actor != null) actor.Unbind(_fieldTime);
    }

    private void ReleaseSimulation(IMatchTime time)
    {
        if (!ReferenceEquals(_fieldTime, time)) return;
        EnemyNetworkController.SpawnedInMatch -= BindEnemyTime;
        EnemyNetworkController.RemovedFromMatch -= UnbindEnemyTime;
        foreach (var actor in _fieldActors.Values) if (actor != null) actor.Unbind(time);
        _fieldActors.Clear();
        _fieldTime = null;
        _gameplay = default;
    }

    private sealed class SimulationLease : IDisposable
    {
        private EnemySpawnExecutor _owner;
        private readonly IMatchTime _time;
        public SimulationLease(EnemySpawnExecutor owner, IMatchTime time) { _owner = owner; _time = time; }
        public void Dispose() { var owner = _owner; _owner = null; owner?.ReleaseSimulation(_time); }
    }
}
