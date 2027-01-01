// 정규 Encounter·Enemy 스킬 소환·Stage 사건의 실제 생성·분대·NGO·관측 등록을 한곳에서 수행합니다.
// 편성이나 예산은 다시 결정하지 않으며, 실패한 생성 객체는 분대와 네트워크에서 정리합니다.
using System;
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

    private bool TrySpawnActor(EnemyDefinition definition, Vector3 position, Quaternion rotation,
        EnemySquad squad, EncounterExecutionContext context, string pointId,
        Action<SpawnDecisionSnapshot.Actual> observeSpawn = null, Action<string> observeFailure = null,
        TeamHJD.Game.Domain.EntityId identity = default, bool prepareWhilePaused = false,
        Action<EnemyNetworkController> onSpawned = null)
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
            network.Spawn();
            _spawnedEnemies.Add(network.NetworkObjectId,
                new TrackedEnemy(network, controller, simulation, squad, context, definition.EnemyId, pointId));
            simulation.Despawned += OnEnemyDespawned;
            simulation.DeathConfirmed += OnEnemyDied;
            var health = actor.GetComponent<EnemyHealth>();
            if (health != null) health.DamageApplied += OnEnemyDamaged;
            // 생성과 추적 등록이 끝난 실제 소환 개체만 소환 주체에게 전달한다.
            onSpawned?.Invoke(simulation);
            if (observeSpawn != null)
                try
                {
                    observeSpawn(new SpawnDecisionSnapshot.Actual(pointId, definition.EnemyId,
                        actor.GetComponent<SceneEntityIdentity>().EntityId.Value,
                        new BattlefieldPoint(actor.transform.position.x, actor.transform.position.y)));
                }
                catch (Exception error) { Debug.LogException(error, this); }
            Observe(_spawnedEnemies[network.NetworkObjectId], GameDiagnosticKind.EnemySpawned, "Network spawn succeeded");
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
}
