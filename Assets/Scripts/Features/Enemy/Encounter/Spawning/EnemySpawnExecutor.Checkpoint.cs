// 현재 Encounter가 명시 선택한 생성기의 적·분대·소유 탄환을 저장합니다.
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
/// 추적 중인 몬스터와 공격 투사체를 저장하고 정의 및 분대 참조를 복원한다.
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
        public int Version => 15;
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
            var backup = _owner.CaptureWorld();
            return new CheckpointRestoreStep(() => _owner.ApplyWorld(target), () => _owner.ApplyWorld(backup),
                resolveReferences: _owner.ResolveCheckpointReferences, resolveRollbackReferences: _owner.ResolveCheckpointReferences);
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
    /// 추적 중인 적과 공격 투사체, 분대 타깃 참조를 저장 자료로 모은다.
    /// </summary>
    private SavedWorld CaptureWorld()
    {
        var groups = new Dictionary<EnemySquad, int>();
        var actors = new List<SavedEnemy>();
        var targets = new List<string>();
        var targetRules = new List<EnemyTargetRule>();
        foreach (var enemy in _spawnedEnemies.Values.OrderBy(item => item.NetworkController.GetComponent<SceneEntityIdentity>().EntityId.Value, StringComparer.Ordinal))
        {
            if (!groups.TryGetValue(enemy.Squad, out int group))
            {
                groups.Add(enemy.Squad, group = groups.Count);
                targets.Add(CheckpointSceneReferences.Capture(enemy.Squad.CheckpointTarget));
                targetRules.Add(enemy.Squad.TargetRule);
            }
            actors.Add(new SavedEnemy(enemy.NetworkController.GetComponent<SceneEntityIdentity>().EntityId, enemy.EnemyType,
                enemy.SpawnPointId, group, enemy.NetworkController.CaptureCheckpoint(),
                SavedSlime.Capture(enemy.NetworkController)));
        }
        var projectiles = CheckpointProjectiles().Select(p => new SavedProjectile(p.CheckpointEnemyType, p.CaptureCheckpoint())).ToArray();
        var world = new SavedWorld(actors.ToArray(), targets.ToArray(), projectiles, targetRules.ToArray());
        ValidateWorld(world);
        return world;
    }

    private EnemyDefinition ResolveCheckpointEnemy(string type)
    {
        if (string.IsNullOrWhiteSpace(type) || !enemyList.TryGetDefinition(type, out var definition) || definition.Prefab == null ||
            definition.Prefab.GetComponent<EnemyNetworkController>() == null)
            throw new InvalidDataException("Enemy content not found: " + type);
        return definition;
    }
    private EnemyDamageProjectile ResolveCheckpointProjectile(string type)
        => ResolveCheckpointEnemy(type).Prefab.GetComponent<EnemyProjectileAbility>()?.CheckpointProjectilePrefab ??
            throw new InvalidDataException("Enemy projectile content not found: " + type);

    /// <summary>
    /// 복원 전에 저장된 몬스터·투사체 정의와 상태의 유효성을 검사한다.
    /// </summary>
    private void ValidateWorld(SavedWorld world)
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
        }
        var slimes = world.Enemies.Where(e => e.Slime != null).ToDictionary(e => e.Id.Value, StringComparer.Ordinal);
        foreach (var saved in world.Enemies)
        {
            var prefab = ResolveCheckpointEnemy(saved.Type).Prefab;
            if (saved.Slime is { } slime)
            {
                bool king = prefab.TryGetComponent<SlimeKingSpikeAbility>(out _);
                if (!prefab.TryGetComponent<SlimeMidbossEnrage>(out _) ||
                    !double.IsFinite(slime.SpecialCooldown) || slime.SpecialCooldown < 0d ||
                    slime.SpecialCooldown > (king ? 10d : 3d) ||
                    (slime.Pools.Areas.Length > 0 && !prefab.TryGetComponent<SlimeQueenSplitGel>(out _)) ||
                    !double.IsFinite(slime.Cooldown) || slime.Cooldown < 0 ||
                    !double.IsFinite(slime.LeapCooldown) || slime.LeapCooldown < 0 ||
                    (slime.LeapCooldown > 0 && (!king ||
                        !prefab.TryGetComponent<SlimeKingLeap>(out _))) ||
                    (!king && (slime.Cooldown != 0 || slime.TrackingNext)) ||
                    (slime.TrackingNext && !slime.Enraged) ||
                    (slime.OpeningPending && (!slime.Enraged || slime.TrackingNext)))
                    throw new InvalidDataException("Invalid saved slime attack state.");
                if (slime.PartnerId.Length > 0 &&
                    (slime.Enraged || !slimes.TryGetValue(slime.PartnerId, out var partner) ||
                     partner.Type == saved.Type || partner.Slime.PartnerId != saved.Id.Value))
                    throw new InvalidDataException("Invalid saved slime pair.");
            }
            var ranged = prefab.GetComponent<EnemyProjectileAbility>();
            if (saved.State.Ranged != null)
            {
                if (ranged == null)
                    throw new InvalidDataException("Saved ranged ability is missing from its prefab.");
                if (ranged is SlimeQueenVolleyAbility && saved.State.Ranged.Volley.HasValue)
                {
                    if (saved.Slime is not { OpeningPending: false } queen ||
                        !SlimeQueenVolleyAbility.AllowsSavedVolley(saved.State.Ranged, queen.Enraged))
                        throw new InvalidDataException("Saved Slime Queen volley differs from her attack phase.");
                }
                ranged.ValidateAttackState(saved.State.Ranged);
            }
            else if (ranged != null)
            {
                // v1은 Animation Event 발사 상태를 기록하지 않았으므로 해당 콘텐츠의 부분 복원을 금지합니다.
                ranged.ValidateAttackState(new EnemyProjectileAbility.AttackState(false, false, false, Vector2.zero, false, false));
            }
        }
        foreach (var projectile in world.Projectiles)
            _ = ResolveCheckpointProjectile(projectile.Type);
    }

    /// <summary>
    /// 현재 추적 개체를 정리하고 저장 자료에서 몬스터·투사체·분대를 복원한다.
    /// </summary>
    private void ApplyWorld(SavedWorld world)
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
        var restoredSlimes = new Dictionary<string, SlimeMidbossEnrage>(StringComparer.Ordinal);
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
            if (saved.Slime is { } slime)
            {
                var enrage = actor.GetComponent<SlimeMidbossEnrage>();
                if (slime.Enraged) enrage.RestoreEnrage(slime.OpeningPending);
                if (slime.PartnerId.Length > 0)
                {
                    if (restoredSlimes.TryGetValue(slime.PartnerId, out var partner))
                        enrage.BindPartner(partner);
                    else
                        restoredSlimes.Add(saved.Id.Value, enrage);
                }
            }
            ngo.Spawn();
            network.RestoreCheckpoint(saved.State);
            if (saved.Slime != null && actor.TryGetComponent<SlimeKingSpikeAbility>(out var king))
            {
                king.RestorePairCooldown(saved.Slime.SpecialCooldown);
                king.RestoreGroundPattern(saved.Slime.TrackingNext, saved.Slime.Cooldown);
                actor.GetComponent<SlimeKingLeap>()?.RestoreCooldown(saved.Slime.LeapCooldown);
            }
            if (saved.Slime != null && actor.TryGetComponent<SlimeQueenVolleyAbility>(out var queen))
            {
                queen.RestoreDodge(saved.Slime.SpecialCooldown);
                actor.GetComponent<SlimeQueenSplitGel>().RestorePools(saved.Slime.Pools);
            }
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
            var projectile = Instantiate(ResolveCheckpointProjectile(saved.Type), saved.State.Pose.Position, saved.State.Pose.Rotation);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(projectile.gameObject, gameObject.scene);
            projectile.RestoreCheckpoint(saved.State, this, saved.Type);
            projectile.NetworkObject.Spawn();
            // OnNetworkSpawn establishes server physics; reapply the saved pause-safe body afterward.
            projectile.RestoreCheckpoint(saved.State, this, saved.Type);
        }

    }

    private void ResolveCheckpointReferences()
    {
        RestoreCheckpointSummons();
        foreach (var group in _restoredSquads)
            group.squad.RestoreCheckpointTarget(CheckpointSceneReferences.Resolve(gameObject.scene, group.target));
        foreach (var enemy in _restoredEnemies)
            enemy.actor.RestoreCheckpointReferences(enemy.state);
        _restoredSquads.Clear();
        _restoredEnemies.Clear();
    }

    /// <summary>전 개체 생성 후 저장된 summon/부모 논리 ID로 생존 집계와 이벤트 구독을 복구한다. 롤백도 같은 경로를 사용한다.</summary>
    private void RestoreCheckpointSummons()
    {
        const string prefix = "summon/";
        var parents = _spawnedEnemies.Values.ToDictionary(enemy => enemy.EntityId, StringComparer.Ordinal);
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
            w.Write(enemy.Slime != null);
            if (enemy.Slime is { } slime)
            {
                codec.WriteText(w, slime.PartnerId);
                w.Write(slime.Enraged);
                w.Write(slime.TrackingNext);
                w.Write(slime.Cooldown);
                w.Write(slime.OpeningPending);
                w.Write(slime.LeapCooldown);
                w.Write(slime.SpecialCooldown);
                w.Write(slime.Pools.Areas.Length);
                foreach (var pool in slime.Pools.Areas)
                {
                    w.Write(pool.Center.x);
                    w.Write(pool.Center.y);
                    w.Write(pool.EndsAt);
                }
            }
            // v11부터 슬라임 데이터 뒤에 추가 주문 상태의 유무를 기록한다.
            w.Write(false);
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
        {
            enemies[i] = new SavedEnemy(new EntityId(codec.ReadText(r)), codec.ReadText(r), codec.ReadText(r),
                r.ReadInt32(), EnemyNetworkController.State.Read(r, codec, version),
                version >= 8 && r.ReadBoolean()
                    ? new SavedSlime(codec.ReadText(r), r.ReadBoolean(), r.ReadBoolean(), r.ReadDouble(),
                        version >= 9 && r.ReadBoolean(), version >= 10 ? r.ReadDouble() : 0d,
                        version >= 15 ? r.ReadDouble() : 0d, version >= 15 ? SavedSlime.ReadPools(r) : default)
                    : null);
            if (version >= 11 && r.ReadBoolean())
                throw new InvalidDataException("Unsupported enemy spell state.");
        }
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
        public readonly SavedSlime Slime;
        public SavedEnemy(EntityId id, string type, string point, int group, EnemyNetworkController.State state,
            SavedSlime slime)
        {
            Id = id;
            Type = type;
            Point = point;
            Group = group;
            State = state;
            Slime = slime;
        }
    }

    /// <summary>킹과 퀸의 연결과 광폭화 여부, 개별 공격 대기시간과 점액 지대를 보관한다.</summary>
    private sealed class SavedSlime
    {
        public readonly string PartnerId;
        public readonly bool Enraged, TrackingNext, OpeningPending;
        public readonly double Cooldown, LeapCooldown, SpecialCooldown;
        public readonly SlimeQueenSplitGel.PoolState Pools;

        /// <summary>저장된 점액 지대의 수와 위치, 남은 시간을 검사하며 읽는다.</summary>
        internal static SlimeQueenSplitGel.PoolState ReadPools(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            if (count < 0 || count > SlimeQueenSplitGel.MaxPools)
                throw new InvalidDataException("Invalid slime pool count.");
            SlimeQueenSplitGel.PoolState pools = default;
            for (int i = 0; i < count; i++)
            {
                var center = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                double remaining = reader.ReadDouble();
                if (!float.IsFinite(center.x) || !float.IsFinite(center.y) ||
                    !double.IsFinite(remaining) || remaining <= 0d || remaining > 4d)
                    throw new InvalidDataException("Invalid slime pool.");
                pools.Areas.Add(new SlimeQueenSplitGel.Pool { Center = center, EndsAt = remaining });
            }
            return pools;
        }

        /// <summary>상대 식별자와 각 슬라임의 공격 진행 상태를 저장한다.</summary>
        public SavedSlime(string partnerId, bool enraged, bool trackingNext, double cooldown, bool openingPending,
            double leapCooldown, double specialCooldown, SlimeQueenSplitGel.PoolState pools)
        {
            PartnerId = partnerId;
            Enraged = enraged;
            TrackingNext = trackingNext;
            Cooldown = cooldown;
            OpeningPending = openingPending;
            LeapCooldown = leapCooldown;
            SpecialCooldown = specialCooldown;
            Pools = pools;
        }

        /// <summary>광폭화 전환 중에는 저장을 보류하고 전환이 끝난 뒤의 상태만 기록한다.</summary>
        public static SavedSlime Capture(EnemyNetworkController enemy)
        {
            if (!enemy.TryGetComponent<SlimeMidbossEnrage>(out var slime)) return null;
            if (slime.TransitionPending)
                throw new InvalidOperationException("Retry after the slime enrage transition finishes.");
            var king = enemy.GetComponent<SlimeKingSpikeAbility>();
            return new SavedSlime(slime.PartnerId, slime.IsEnraged,
                king != null && king.TrackingNext, king != null ? king.RemainingGroundCooldown : 0d,
                slime.OpeningPending, enemy.GetComponent<SlimeKingLeap>()?.RemainingCooldown ?? 0d,
                king != null ? king.PairRemaining : enemy.GetComponent<SlimeQueenVolleyAbility>().DodgeRemaining,
                enemy.GetComponent<SlimeQueenSplitGel>()?.CapturePools() ?? default);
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
