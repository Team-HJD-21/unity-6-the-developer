// 정규 Encounter·Enemy 스킬 소환·Stage 사건의 실제 생성·분대·NGO·관측 등록을 한곳에서 수행합니다.
// 일반 생성은 개체별로 등록하고, 전원 생성은 서버에서 모든 개체를 등록한 뒤 클라이언트 공개와 성공 통지를 진행합니다.
// 준비 중 실패한 개체는 사망 처리 없이 분대와 네트워크에서 정리합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

public partial class EnemySpawnExecutor
{
    /// <summary>실제 생성과 포효 위치 예고가 같은 씬에서 같은 에이전트의 보행면을 조회하도록 필터를 제공합니다.</summary>
    /// <param name="definition">생성할 적의 이동 설정이 담긴 정의입니다.</param>
    /// <returns>이동에 NavMesh를 사용하면 해당 에이전트의 필터를, 그 외에는 null을 반환합니다.</returns>
    internal NavMeshQueryFilter? GetAgentSpawnFilter(EnemyDefinition definition)
    {
        var movement = definition.Prefab.GetComponent<EnemyMovement>();
        return movement != null && movement.UsesNavMeshAgent
            ? movement.GetNavigationFilter(gameObject.scene)
            : null;
    }

    private static bool TrySampleAuthoredNavMesh(Vector3 position, NavMeshQueryFilter? filter, out NavMeshHit hit)
    {
        position.z = 0f;
        return filter is NavMeshQueryFilter agentFilter
            ? NavMesh.SamplePosition(position, out hit, .5f, agentFilter)
            : NavMesh.SamplePosition(position, out hit, .5f, NavMesh.AllAreas);
    }

    /// <summary>
    /// 서버가 위치를 확정한 적 한 마리를 분대와 네트워크에 연결합니다.
    /// 전원 생성 명령은 호출자가 임시 목록을 전달하고 마지막 구성원까지 준비한 뒤 추적과 통지를 확정합니다.
    /// </summary>
    /// <param name="definition">카탈로그에서 확인한 적 정의입니다.</param>
    /// <param name="position">이동면에 맞춘 월드 좌표입니다.</param>
    /// <param name="rotation">생성 시 적용할 회전입니다.</param>
    /// <param name="squad">생성 전에 가입할 분대입니다.</param>
    /// <param name="context">매치와 취소 상태를 확인할 요청 정보입니다.</param>
    /// <param name="pointId">실제 생성 이력에 남길 지점 ID입니다.</param>
    /// <param name="observeSpawn">개별 생성이 확정된 경우 실행 결과를 받을 콜백입니다.</param>
    /// <param name="observeFailure">생성 거절 사유를 받을 콜백입니다.</param>
    /// <param name="identity">스테이지 사건이 지정한 고정 ID입니다. 생략하면 새 ID를 부여합니다.</param>
    /// <param name="prepareWhilePaused">필드 시간이 멈춘 동안 미리 생성할 수 있는지 나타냅니다.</param>
    /// <param name="onSpawned">네트워크 생성 직후 소환 관계나 슬라임 파트너를 연결합니다.</param>
    /// <param name="pending">전원 생성이 끝날 때까지 이번 시도의 개체만 보관할 목록입니다. null이면 바로 등록합니다.</param>
    /// <returns>네트워크 생성과 분대 가입에 성공하면 true입니다. 실패한 개체는 호출자가 회수할 목록에 추가하지 않습니다.</returns>
    private bool TrySpawnActor(EnemyDefinition definition, Vector3 position, Quaternion rotation,
        EnemySquad squad, EncounterExecutionContext context, string pointId,
        Action<SpawnDecisionSnapshot.Actual> observeSpawn = null, Action<string> observeFailure = null,
        TeamHJD.Game.Domain.EntityId identity = default, bool prepareWhilePaused = false,
        Action<EnemyNetworkController> onSpawned = null, List<TrackedEnemy> pending = null)
    {
        if (!CanSpawn || (!CanSimulateField && !prepareWhilePaused) || _gameplay.IsCancellationRequested ||
            context?.SpawnCancellation.IsCancellationRequested == true)
        {
            Fail("Match/source is no longer running.", observeFailure);
            return false;
        }

        // Stage 사건은 저장/복원 뒤에도 같은 ID를 사용합니다. Awake 전에 지정하고 일반 생성은 기존 경로를 유지합니다.
        GameObject actor = identity.IsEmpty ? Instantiate(definition.Prefab, position, rotation) :
            CheckpointActorFactory.Instantiate(definition.Prefab, gameObject.scene,
                new CheckpointTransformState(position, rotation, definition.Prefab.transform.localScale), identity);
        EnemyController controller = actor.GetComponent<EnemyController>();
        NetworkObject network = actor.GetComponent<NetworkObject>();
        bool joined = false;
        try
        {
            if (actor.scene != gameObject.scene) SceneManager.MoveGameObjectToScene(actor, gameObject.scene);
            // Spawn 통지 전에 소속·식별자·시계를 지정해야 Host와 Client가 같은 최초 상태를 받습니다.
            joined = controller.JoinSquad(squad, definition.IsIncludedInAttackerLimit);
            if (!joined)
            {
                Destroy(actor);
                Fail("Failed to register squad member: " + definition.EnemyId, observeFailure);
                return false;
            }
            CheckpointActorFactory.EnsureIdentity(actor);
            var simulation = actor.GetComponent<EnemyNetworkController>();
            simulation.CheckpointEnemyType = definition.EnemyId;
            simulation.SetSimulationMatch(context?.MatchId ?? _fieldTime?.Snapshot.MatchId ?? default, NetworkObjectId);
            if (pending == null) network.Spawn();
            else SpawnOnServerOnly(network);
            if (network == null || !network.IsSpawned)
            {
                // NGO가 예외 없이 생성을 중단한 경우에도 임시 프리팹을 남기거나 성공으로 기록하지 않습니다.
                squad.RemoveMember(controller);
                if (actor != null) Destroy(actor);
                Fail("Network spawn did not complete: " + definition.EnemyId, observeFailure);
                return false;
            }
            var enemy = new TrackedEnemy(network, controller, simulation, squad, context, definition.EnemyId, pointId);
            // 전원 생성에서는 같은 세트의 연결만 준비합니다. 취소된 개체가 처치나 생성 이력으로 전달되지 않도록 등록을 미룹니다.
            if (pending != null)
            {
                onSpawned?.Invoke(simulation);
                pending.Add(enemy);
                return true;
            }

            TrackEnemy(enemy);
            onSpawned?.Invoke(simulation);
            PublishSpawn(enemy, observeSpawn);
            return true;
        }
        catch
        {
            if (network != null && network.IsSpawned) network.Despawn(true);
            else if (actor != null) Destroy(actor);
            if (joined) squad.RemoveMember(controller);
            throw;
        }
    }

    /// <summary>전원 생성 도중 회수할 수 있는 개체는 서버에서만 초기화해 원격 클라이언트에 생성 메시지를 보내지 않습니다.</summary>
    /// <param name="network">분대에 가입한 생성 전 개체입니다. NGO의 최초 관찰자 선정이 끝나면 원래 공개 조건을 복구합니다.</param>
    private static void SpawnOnServerOnly(NetworkObject network)
    {
        var visibility = network.CheckObjectVisibility;
        try
        {
            network.CheckObjectVisibility = static clientId => clientId == NetworkManager.ServerClientId;
            network.Spawn();
        }
        finally
        {
            network.CheckObjectVisibility = visibility;
        }
    }

    /// <summary>분대 전원을 추적 목록에 등록한 뒤 접속 중인 클라이언트에 생성 통지를 예약합니다.</summary>
    /// <param name="pending">같은 지점에서 전원 생성과 최종 점유 검사를 통과한 개체입니다.</param>
    private void ShowSquadToClients(List<TrackedEnemy> pending)
    {
        // 호스트는 이미 생성에 참여했습니다. 자동 공개가 꺼진 프리팹은 유지하고 개별 공개 조건은 NetworkShow가 검사합니다.
        foreach (ulong clientId in NetworkManager.ConnectedClientsIds)
        {
            if (clientId == NetworkManager.ServerClientId) continue;
            foreach (var enemy in pending)
            {
                var network = enemy.NetworkObject;
                if (network.SpawnWithObservers && !network.IsNetworkVisibleTo(clientId))
                    network.NetworkShow(clientId);
            }
        }
    }

    /// <summary>생성을 확정할 적을 매치의 추적 목록에 등록하고 제거, 사망 및 피해 통지를 연결합니다.</summary>
    private void TrackEnemy(TrackedEnemy enemy)
    {
        _spawnedEnemies.Add(enemy.NetworkObject.NetworkObjectId, enemy);
        enemy.NetworkController.Despawned += OnEnemyDespawned;
        enemy.NetworkController.DeathConfirmed += OnEnemyDied;
        if (enemy.Health != null) enemy.Health.DamageApplied += OnEnemyDamaged;
    }

    /// <summary>추적을 확정한 적의 실제 위치와 ID를 실행 결과와 생명주기 관측자에게 전달합니다.</summary>
    private void PublishSpawn(TrackedEnemy enemy, Action<SpawnDecisionSnapshot.Actual> observeSpawn)
    {
        if (observeSpawn != null)
            try
            {
                Vector3 position = enemy.NetworkObject.transform.position;
                observeSpawn(new SpawnDecisionSnapshot.Actual(enemy.SpawnPointId, enemy.EnemyType,
                    enemy.EntityId, new BattlefieldPoint(position.x, position.y)));
            }
            catch (Exception error) { Debug.LogException(error, this); }
        Observe(enemy, GameDiagnosticKind.EnemySpawned, "Network spawn succeeded");
    }

    /// <summary>
    /// 전원 생성에 실패하면 이번 명령에서 준비한 개체만 역순으로 회수합니다.
    /// 추적 등록 도중 예외가 발생한 경우에도 구독을 먼저 해제해 확정되지 않은 적의 제거 기록을 남기지 않습니다.
    /// </summary>
    /// <param name="pending">현재 시도에서 네트워크 생성을 마친 개체입니다. 다른 요청의 적은 포함하지 않습니다.</param>
    /// <exception cref="AggregateException">모든 개체의 회수를 시도한 뒤에도 오류가 남으면 상위 호출에 전달합니다.</exception>
    private void RollbackPendingSpawns(List<TrackedEnemy> pending)
    {
        List<Exception> errors = null;
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var enemy = pending[i];
            var network = enemy.NetworkObject;
            try
            {
                if (network != null && _spawnedEnemies.TryGetValue(network.NetworkObjectId, out var tracked) &&
                    ReferenceEquals(tracked.NetworkObject, network))
                    UntrackEnemy(network.NetworkObjectId, notifyRemoval: false);
            }
            catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            try
            {
                if (network != null && network.IsSpawned) network.Despawn(true);
                enemy.Squad.RemoveMember(enemy.Controller);
                if (enemy.Squad.IsEmpty) _squads.Remove(enemy.Squad);
            }
            catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
        }
        if (errors != null) throw new AggregateException("Squad spawn rollback failed.", errors);
    }
}
