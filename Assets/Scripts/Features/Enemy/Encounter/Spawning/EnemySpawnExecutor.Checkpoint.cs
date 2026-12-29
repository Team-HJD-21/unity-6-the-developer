// 안전장치가 복원할 적·분대·탄환을 v7 형식으로 저장합니다.
// IMidbossCheckpoint를 구현한 중간보스는 재도전 시 새로 생성합니다. 복원 실패에 대비한 백업에만 이전 전투를 보관합니다.
// 다른 테스트 생성기는 writer로 등록하지 않습니다. 복원은 스폰 예산/분배 이력에 가산하지 않습니다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

/// <summary>
/// 추적 중인 몬스터와 공격 투사체를 저장하고 정의 및 분대 참조를 복원합니다.
/// </summary>
public partial class EnemySpawnExecutor
{
    private ICheckpointParticipant _checkpointWriter;
    internal ICheckpointParticipant CheckpointWriter => _checkpointWriter ??= new EnemyCheckpointWriter(this);
    internal FieldSimulationActor BindCheckpointProjectile(GameObject actor)
        => _fieldTime != null ? FieldSimulationActor.Attach(actor, _fieldTime, _gameplay) : null;
    private readonly List<(EnemyNetworkController actor, EnemyNetworkController.State state)> _restoredEnemies = new();
    private readonly List<(EnemySquad squad, string target)> _restoredSquads = new();

    private sealed class EnemyCheckpointWriter : ICheckpointParticipant
    {
        private readonly EnemySpawnExecutor _owner;
        public EnemyCheckpointWriter(EnemySpawnExecutor owner) => _owner = owner;
        public string Key => "world/enemies";
        public int Version => 7;
        public CheckpointSectionKind Kind => CheckpointSectionKind.World;
        public int RestoreOrder => 160;
        public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
        {
            _owner.RequireCheckpointMatch(context.Config.MatchId);
            var state = _owner.CaptureWorld();
            return codec.Write(Key, Version, Kind, w => WriteWorld(w, state, codec));
        }
        /// <summary>
        /// 저장 데이터를 읽고 검증한 뒤 실제 적용과 되돌리기를 담당할 복원 단계를 준비한다.
        /// </summary>
        public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
        {
            _owner.RequireCheckpointMatch(context.Current.Config.MatchId);
            if (section.Version < 1 || section.Version > Version)
                throw new InvalidDataException("Unsupported enemy checkpoint version.");
            var target = codec.Read(section, section.Version, r => ReadWorld(r, codec, section.Version));
            _owner.ValidateWorld(target);
            // 다른 참여자가 복원에 실패하면 Core가 먼저 필드 시각을 되돌립니다.
            // 이때만 이전 전투를 재개할 수 있도록 현재 중간보스의 상태를 메모리에 보관합니다.
            var backup = _owner.CaptureWorld(isRollback: true);
            return new CheckpointRestoreStep(() => _owner.ApplyWorld(target), () => _owner.ApplyWorld(backup, isRollback: true),
                resolveReferences: _owner.ResolveCheckpointReferences,
                resolveRollbackReferences: () => _owner.ResolveWorldReferences(backup));
        }
    }

    private void RequireCheckpointMatch(MatchId match)
    {
        if (!CanSpawn || _fieldTime == null || _fieldTime.Snapshot.MatchId != match || enemyList == null)
            throw new InvalidOperationException("Bind the current authority Enemy executor before checkpoint operations.");
    }

    private IEnumerable<EnemyDamageProjectile> CheckpointProjectiles()
    {
        foreach (var root in gameObject.scene.GetRootGameObjects())
            foreach (var projectile in root.GetComponentsInChildren<EnemyDamageProjectile>())
                if (projectile.BelongsToCheckpoint(this))
                    yield return projectile;
    }

    /// <summary>
    /// 안전장치에는 중간보스와 전용 탄환을 기록하지 않습니다. 복원 전 백업에는 살아 있는 중간보스도 포함합니다.
    /// </summary>
    /// <param name="isRollback">복원 실패에 대비해 살아 있는 중간보스와 탄환까지 메모리에 보관할 때만 true입니다.</param>
    /// <returns>공통 적 상태와 실제 포함된 적이 속한 분대, 소유 탄환입니다.</returns>
    private SavedWorld CaptureWorld(bool isRollback = false)
    {
        var groups = new Dictionary<EnemySquad, int>();
        var actors = new List<SavedEnemy>();
        var targets = new List<string>();
        var targetRules = new List<EnemyTargetRule>();
        foreach (var enemy in _spawnedEnemies.Values.OrderBy(item => item.NetworkController.GetComponent<SceneEntityIdentity>().EntityId.Value, StringComparer.Ordinal))
        {
            // 분대를 등록하기 전에 걸러야 빈 분대와 이전 타깃이 남지 않습니다.
            var midboss = enemy.NetworkController.GetComponent<IMidbossCheckpoint>();
            if (midboss != null && (!isRollback || enemy.Health.IsDead)) continue;
            if (!groups.TryGetValue(enemy.Squad, out int group))
            {
                groups.Add(enemy.Squad, group = groups.Count);
                targets.Add(CheckpointSceneReferences.Capture(enemy.Squad.CheckpointTarget));
                targetRules.Add(enemy.Squad.TargetRule);
            }
            actors.Add(new SavedEnemy(enemy.NetworkController.GetComponent<SceneEntityIdentity>().EntityId, enemy.EnemyType,
                enemy.SpawnPointId, group, enemy.NetworkController.CaptureCheckpoint(midboss?.UsesStandardAttackState ?? true),
                midboss?.CaptureRollback() ?? default));
        }
        // 발사자가 먼저 사망해도 전용 탄환은 남을 수 있습니다. 복귀 시 기존 탄환은 ApplyWorld에서 모두 정리합니다.
        var projectiles = CheckpointProjectiles()
            .Where(p => isRollback || !ResolveCheckpointEnemy(p.CheckpointEnemyType).Prefab.TryGetComponent<IMidbossCheckpoint>(out _))
            .Select(p => new SavedProjectile(p.CheckpointEnemyType, p.CaptureCheckpoint())).ToArray();
        var world = new SavedWorld(actors.ToArray(), targets.ToArray(), projectiles, targetRules.ToArray());
        ValidateWorld(world, isRollback);
        return world;
    }

    private EnemyDefinition ResolveCheckpointEnemy(string type)
    {
        if (string.IsNullOrWhiteSpace(type) || !enemyList.TryGetDefinition(type, out var definition) || definition.Prefab == null ||
            definition.Prefab.GetComponent<EnemyNetworkController>() == null)
            throw new InvalidDataException("Enemy content not found: " + type);
        return definition;
    }
    /// <summary>같은 탄환을 쓰는 적도 발사자 정의에서 중간보스 여부와 복구할 탄환을 함께 확인합니다.</summary>
    /// <param name="type">발사자가 사라진 뒤에도 탄환에 남아 있는 적 정의 ID입니다.</param>
    /// <param name="isRollback">복원 실패 시 기존 중간보스 탄환까지 허용할지 지정합니다.</param>
    /// <returns>발사자 정의에 연결된 탄환 프리팹입니다.</returns>
    /// <exception cref="InvalidDataException">발사자나 탄환 정의가 없거나 재도전 자료에 중간보스 탄환이 섞이면 발생합니다.</exception>
    private EnemyDamageProjectile ResolveCheckpointProjectile(string type, bool isRollback)
    {
        var prefab = ResolveCheckpointEnemy(type).Prefab;
        if (!isRollback && prefab.TryGetComponent<IMidbossCheckpoint>(out _))
            throw new InvalidDataException("Unexpected midboss projectile.");
        return prefab.GetComponent<EnemyProjectileAbility>()?.CheckpointProjectilePrefab ??
            throw new InvalidDataException("Enemy projectile content not found: " + type);
    }

    /// <summary>
    /// 복원 전에 저장된 적과 탄환을 검증합니다. 중간보스는 런타임 백업에만 허용합니다.
    /// </summary>
    private void ValidateWorld(SavedWorld world, bool isRollback = false)
    {
        var ids = new HashSet<EntityId>();
        if (world.Enemies.Length > 16384 || world.Projectiles.Length > 16384 || world.Targets.Length > world.Enemies.Length)
            throw new InvalidDataException("Enemy checkpoint exceeds its storage bounds.");
        if (world.TargetRules != null)
        {
            if (world.TargetRules.Length != world.Targets.Length ||
                world.TargetRules.Any(rule => !Enum.IsDefined(typeof(EnemyTargetRule), rule)))
                throw new InvalidDataException("Invalid saved squad target rules.");
        }
        foreach (var saved in world.Enemies)
        {
            var prefab = ResolveCheckpointEnemy(saved.Type).Prefab;
            CheckpointActorFactory.ValidatePrefab(prefab, saved.Id);
            if (!ids.Add(saved.Id) || saved.Group < 0 || saved.Group >= world.Targets.Length ||
                prefab.GetComponent<EnemyHealth>()?.MaxHealth != saved.State.MaximumHealth ||
                (prefab.GetComponent<EnemyMovement>() != null) != (saved.State.Movement != null) ||
                (saved.State.Exploded && prefab.GetComponent<EnemyExplosionAbility>() == null))
                throw new InvalidDataException("Saved enemy identity, group or authored configuration changed.");
            if (prefab.TryGetComponent<IMidbossCheckpoint>(out var midboss))
            {
                if (!isRollback) throw new InvalidDataException("Midbosses must respawn as a new encounter.");
                if (!midboss.UsesStandardAttackState) continue;
            }
            var ranged = prefab.GetComponent<EnemyProjectileAbility>();
            if (saved.State.Ranged != null)
            {
                if (ranged == null)
                    throw new InvalidDataException("Saved ranged ability is missing from its prefab.");
                ranged.ValidateAttackState(saved.State.Ranged);
            }
            else if (ranged != null)
            {
                // v1은 Animation Event 발사 상태를 기록하지 않았으므로 해당 콘텐츠의 부분 복원을 금지합니다.
                ranged.ValidateAttackState(new EnemyProjectileAbility.AttackState(false, false, false, Vector2.zero, false, false));
            }
        }
        foreach (var projectile in world.Projectiles)
            ResolveCheckpointProjectile(projectile.Type, isRollback);
    }

    /// <summary>
    /// 현재 추적 개체를 정리하고 저장 자료에서 몬스터·투사체·분대를 복원한다.
    /// </summary>
    private void ApplyWorld(SavedWorld world, bool isRollback = false)
    {
        foreach (var projectile in CheckpointProjectiles().ToArray())
            projectile.NetworkObject.Despawn(true);
        foreach (var old in _spawnedEnemies.Values.ToArray())
            if (old.NetworkObject != null && old.NetworkObject.IsSpawned)
                old.NetworkObject.Despawn(true);
        _spawnedEnemies.Clear();
        _squads.Clear();
        _restoredEnemies.Clear();
        _restoredSquads.Clear();
        for (int i = 0; i < world.Targets.Length; i++)
        {
            var savedMember = world.Enemies.FirstOrDefault(enemy => enemy.Group == i);
            var definition = savedMember != null ? ResolveCheckpointEnemy(savedMember.Type) : null;
            // 이전 저장은 규칙을 기록하지 않았으므로 기존 Definition 값으로 복원한다.
            EnemyTargetRule targetRule = world.TargetRules != null
                ? world.TargetRules[i]
                : definition != null ? definition.TargetRule : EnemyTargetRule.PlayerOrTurret;
            var squad = definition != null
                ? new EnemySquad(definition.SquadMode, targetRule)
                : new EnemySquad(EnemySquadMode.Shared, targetRule);
            _squads.Add(squad);
            _restoredSquads.Add((squad, world.Targets[i]));
        }
        foreach (var saved in world.Enemies)
        {
            // 저장 형식에 집계 플래그를 추가하지 않고 복원할 적의 Definition에서 다시 읽는다.
            EnemyDefinition definition = ResolveCheckpointEnemy(saved.Type);
            var actor = CheckpointActorFactory.Instantiate(definition.Prefab, gameObject.scene, saved.State.Pose, saved.Id);
            var network = actor.GetComponent<EnemyNetworkController>();
            var controller = actor.GetComponent<EnemyController>();
            network.CheckpointEnemyType = saved.Type;
            network.SetSimulationMatch(_fieldTime.Snapshot.MatchId, NetworkObjectId);
            var squad = _squads[saved.Group];
            controller.JoinSquad(squad, definition.IsIncludedInAttackerLimit);
            var ngo = actor.GetComponent<Unity.Netcode.NetworkObject>();
            ngo.Spawn();
            var midboss = actor.GetComponent<IMidbossCheckpoint>();
            network.RestoreCheckpoint(saved.State, restoreAttackState: midboss?.UsesStandardAttackState ?? true);
            saved.Rollback.RestoreState?.Invoke(actor);
            var context = new EncounterExecutionContext(_fieldTime.Snapshot.MatchId, 0, 0, EncounterRequestSource.Unspecified,
                spawnCancellation: _gameplay);
            _spawnedEnemies.Add(ngo.NetworkObjectId, new TrackedEnemy(ngo, controller, network, squad, context, saved.Type, saved.Point));
            network.Despawned += OnEnemyDespawned;
            network.DeathConfirmed += OnEnemyDied;
            var health = actor.GetComponent<EnemyHealth>();
            if (health != null) health.DamageApplied += OnEnemyDamaged;
            _restoredEnemies.Add((network, saved.State));
        }
        foreach (var saved in world.Projectiles)
        {
            var projectile = Instantiate(ResolveCheckpointProjectile(saved.Type, isRollback), saved.State.Pose.Position, saved.State.Pose.Rotation);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(projectile.gameObject, gameObject.scene);
            projectile.RestoreCheckpoint(saved.State, this, saved.Type);
            projectile.NetworkObject.Spawn();
            // OnNetworkSpawn establishes server physics; reapply the saved pause-safe body afterward.
            projectile.RestoreCheckpoint(saved.State, this, saved.Type);
        }

    }

    private void ResolveCheckpointReferences() => ResolveWorldReferences(null);

    /// <summary>모든 개체를 생성한 뒤 소환수와 분대 타깃을 연결합니다. 롤백일 때만 중간보스 간 참조도 복구합니다.</summary>
    /// <param name="backup">복원 직전의 메모리 백업입니다. 재도전 시에는 null입니다.</param>
    private void ResolveWorldReferences(SavedWorld backup)
    {
        var actors = _spawnedEnemies.Values.ToDictionary(enemy => enemy.EntityId, StringComparer.Ordinal);
        RestoreCheckpointSummons(actors);
        if (backup != null)
        {
            GameObject ResolveActor(string id) => actors[id].NetworkController.gameObject;
            foreach (var enemy in backup.Enemies)
                enemy.Rollback.RestoreReferences?.Invoke(ResolveActor(enemy.Id.Value), ResolveActor);
        }
        foreach (var group in _restoredSquads)
            group.squad.RestoreCheckpointTarget(CheckpointSceneReferences.Resolve(gameObject.scene, group.target));
        foreach (var enemy in _restoredEnemies)
            enemy.actor.RestoreCheckpointReferences(enemy.state);
        _restoredSquads.Clear();
        _restoredEnemies.Clear();
    }

    /// <summary>개체를 모두 생성한 뒤 부모 논리 ID로 소환수의 생존 집계와 이벤트 구독을 복구합니다.</summary>
    private void RestoreCheckpointSummons(Dictionary<string, TrackedEnemy> parents)
    {
        const string prefix = "summon/";
        foreach (var enemy in _spawnedEnemies.Values)
        {
            if (enemy.SpawnPointId == null || !enemy.SpawnPointId.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            string parentId = enemy.SpawnPointId.Substring(prefix.Length);
            // 소환 주체가 이미 죽거나 제거된 경우 소환수만 독립적으로 유지한다.
            if (!parents.TryGetValue(parentId, out var parent))
                continue;
            if (parent.EntityId == enemy.EntityId ||
                !parent.NetworkController.TryGetComponent<EnemySummonGenerator>(out var generator))
                throw new InvalidDataException("Saved summon parent is invalid: " + parentId);

            generator.RegisterSummon(enemy.NetworkController);
        }
    }

    /// <summary>
    /// 몬스터와 타깃·투사체 상태를 체크포인트 payload 형식으로 기록한다.
    /// </summary>
    private static void WriteWorld(BinaryWriter w, SavedWorld state, ICheckpointPayloadCodec codec)
    {
        w.Write(state.Targets.Length);
        foreach (string target in state.Targets)
            codec.WriteText(w, target);
        w.Write(state.Enemies.Length);
        foreach (var enemy in state.Enemies)
        {
            codec.WriteText(w, enemy.Id.Value);
            codec.WriteText(w, enemy.Type);
            codec.WriteText(w, enemy.Point);
            w.Write(enemy.Group);
            enemy.State.Write(w);
        }
        w.Write(state.Projectiles.Length);
        foreach (var projectile in state.Projectiles)
        {
            codec.WriteText(w, projectile.Type);
            projectile.State.Write(w);
        }
        // 분대별 실제 규칙을 저장해 프리셋 변경과 무관하게 동일한 행동으로 복원한다.
        for (int i = 0; i < state.Targets.Length; i++)
            w.Write((int)state.TargetRules[i]);
    }

    /// <summary>
    /// 체크포인트 버전에 맞춰 저장된 몬스터·타깃·투사체 자료를 읽는다.
    /// </summary>
    private static SavedWorld ReadWorld(BinaryReader r, ICheckpointPayloadCodec codec, int version)
    {
        var targets = new string[codec.ReadCount(r, 16384)];
        for (int i = 0; i < targets.Length; i++)
            targets[i] = codec.ReadText(r);
        var enemies = new SavedEnemy[codec.ReadCount(r, 16384)];
        for (int i = 0; i < enemies.Length; i++)
            enemies[i] = new SavedEnemy(new EntityId(codec.ReadText(r)), codec.ReadText(r), codec.ReadText(r),
            r.ReadInt32(), EnemyNetworkController.State.Read(r, codec, version));
        var projectiles = new SavedProjectile[codec.ReadCount(r, 16384)];
        for (int i = 0; i < projectiles.Length; i++)
            projectiles[i] = new SavedProjectile(codec.ReadText(r), EnemyDamageProjectile.State.Read(r, version >= 5));
        EnemyTargetRule[] targetRules = null;
        if (version >= 3)
        {
            targetRules = new EnemyTargetRule[targets.Length];
            for (int i = 0; i < targetRules.Length; i++)
                targetRules[i] = (EnemyTargetRule)r.ReadInt32();
        }
        return new SavedWorld(enemies, targets, projectiles, targetRules);
    }
    private sealed class SavedWorld
    {
        public readonly SavedEnemy[] Enemies; public readonly string[] Targets; public readonly SavedProjectile[] Projectiles;
        public readonly EnemyTargetRule[] TargetRules;
        public SavedWorld(SavedEnemy[] enemies, string[] targets, SavedProjectile[] projectiles,
            EnemyTargetRule[] targetRules = null)
        {
            Enemies = enemies;
            Targets = targets;
            Projectiles = projectiles;
            TargetRules = targetRules;
        }
    }
    private sealed class SavedEnemy
    {
        public readonly EntityId Id; public readonly string Type, Point; public readonly int Group; public readonly EnemyNetworkController.State State;
        // 중간보스 전투는 복원에 실패했을 때만 되돌립니다. v7 저장 자료에는 포함하지 않습니다.
        public readonly MidbossRollback Rollback;
        public SavedEnemy(EntityId id, string type, string point, int group, EnemyNetworkController.State state,
            MidbossRollback rollback = default)
        {
            Id = id;
            Type = type;
            Point = point;
            Group = group;
            State = state;
            Rollback = rollback;
        }
    }
    private sealed class SavedProjectile
    {
        public readonly string Type; public readonly EnemyDamageProjectile.State State;
        public SavedProjectile(string type, EnemyDamageProjectile.State state)
        {
            Type = type;
            State = state;
        }
    }
}
