// Unity Test Runner가 CU와 플레이어의 타깃 연결을 검사하고 Stage_1을 직접 열어 초기 점유와 적의 이동 목적지를 검증합니다.
// 일반 몬스터는 임시 NavMesh에서 이동 직후의 좌표를, Initial_Stage에서는 실제 호스트가 생성한 적의 타깃 변경과 이동을 확인합니다.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Targeting;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

/// <summary>
/// 스테이지의 공격 대상과 적의 이동 경로가 올바르게 연결되고 타깃이 사라지면 추적을 멈추는지 검사합니다.
/// </summary>
public sealed class EnemyMovementHotfixTests
{
    /// <summary>일반 몬스터가 다음 물리 스텝 전에 화면과 판정 영역을 함께 이동하고 보스가 기존 이동 방식을 유지하는지 검사합니다.</summary>
    /// <returns>빈 씬에서 재생을 시작한 뒤 위치 고정과 해제를 같은 프레임에 검사합니다.</returns>
    [UnityTest]
    public IEnumerator RuntimeEnemies_UseExpectedMovementAndSyncCollidersBeforeNextPhysicsStep()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        int regularCount = 0;
        int bossCount = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Prefabs/Enemies/Runtime" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (!prefab.TryGetComponent<EnemyMovement>(out _))
                continue;

            // 원거리 일반 몬스터와 중간보스가 같은 부모 프리팹을 사용하므로 실제 상속 결과를 검사합니다.
            bool isBoss = path.Contains("/Boss/");
            var enemy = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
            try
            {
                var agent = enemy.GetComponent<NavMeshAgent>();
                Assert.That(agent.updatePosition, Is.EqualTo(isBoss), path);
                if (isBoss)
                    bossCount++;
                else
                {
                    AssertBodyFollowsAgent(enemy, agent);
                    regularCount++;
                }
            }
            finally
            {
                Object.DestroyImmediate(enemy);
            }
        }

        Assert.That(regularCount, Is.GreaterThanOrEqualTo(19));
        Assert.That(bossCount, Is.GreaterThanOrEqualTo(4));
    }

    /// <summary>위치 고정 중에는 이동하지 않고 해제 직후 본체와 각 콜라이더가 같은 거리만큼 이동하는지 검사합니다.</summary>
    /// <param name="enemy">재생 중 생성한 일반 몬스터입니다.</param>
    /// <param name="agent">임시 경로 위에서 이동 결과를 제공할 에이전트입니다.</param>
    private static void AssertBodyFollowsAgent(GameObject enemy, NavMeshAgent agent)
    {
        var body = enemy.GetComponent<Rigidbody2D>();
        using var navigation = new EnemyTestNavMesh(agent, Vector3.right * 5f);
        Physics2D.SyncTransforms();
        Vector2 origin = body.position;
        // 원거리와 소환형에는 터렛 전용 콜라이더가 없으므로 프리팹에 있는 판정 영역만 검사합니다.
        var colliders = enemy.GetComponentsInChildren<Collider2D>(true)
            .Where(c => c.name == "Foot" || c.name == "HitBox" || c.name == "TurretBodyCollider").ToArray();
        Assert.That(colliders.Any(c => c.name == "Foot"), Is.True, enemy.name);
        Assert.That(colliders.Any(c => c.name == "HitBox"), Is.True, enemy.name);
        if (!enemy.TryGetComponent<EnemyProjectileAbility>(out _) && !enemy.TryGetComponent<EnemySummonAbility>(out _))
            Assert.That(colliders.Any(c => c.name == "TurretBodyCollider"), Is.True, enemy.name);
        var centers = colliders.Select(c => (Vector2)c.bounds.center).ToArray();

        // 에이전트의 계산 결과만 먼저 옮겨 두고 실제 Update에서 좌표가 반영되는 시점을 검사합니다.
        agent.nextPosition += Vector3.right;
        Vector2 destination = agent.nextPosition;
        Assert.That(Vector2.Distance(origin, destination), Is.GreaterThan(0.01f));
        var controller = enemy.GetComponent<EnemyNetworkController>();
        var update = typeof(EnemyNetworkController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
        var constraints = body.constraints;
        body.constraints |= RigidbodyConstraints2D.FreezePosition;
        update.Invoke(controller, null);
        Assert.That(body.position, Is.EqualTo(origin));
        body.constraints = constraints;
        update.Invoke(controller, null);

        Assert.That(Vector2.Distance(body.position, destination), Is.LessThan(0.0001f));
        Assert.That(Vector2.Distance(enemy.transform.position, destination), Is.LessThan(0.0001f), enemy.name);
        for (int i = 0; i < colliders.Length; i++)
        {
            var collider = colliders[i];
            Assert.That(collider.enabled, Is.True, collider.name);
            Assert.That(collider.attachedRigidbody, Is.EqualTo(body), collider.name);
            Vector2 expected = centers[i] + (destination - origin);
            Assert.That(Vector2.Distance(collider.bounds.center, expected), Is.LessThan(0.0001f), collider.name);
        }
    }

    [Test]
    public void ControlUnitPrefab_UsesSharedDamageContractWithoutBecomingWeaponTurret()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/FieldTurrets/ControlUnit.prefab");
        ControlUnitHealth health = prefab.GetComponent<ControlUnitHealth>();

        Assert.That(health, Is.Not.Null);
        Assert.That(health, Is.InstanceOf<IDamageableTarget>());
        Assert.That(health.Definition, Is.Not.Null);
        Assert.That(health.Definition.Role, Is.EqualTo(FieldTurretRole.ControlUnit));
        Assert.That(prefab.GetComponent<FieldTurretBase>(), Is.Null,
            "CU must stay outside activation, power and FieldTurretInstanceRegistry flows.");
        Assert.That(prefab.GetComponent<DamageableTargetAdapter>(), Is.Not.Null);
        Assert.That(prefab.GetComponent<TargetableComponent>(), Is.Not.Null);
    }

    [Test]
    public void InitialStagePlayerPrefab_ContainsActualHealthTargetAdapter()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        Assert.That(prefab.GetComponent<PlayerTargetableAdapter>(), Is.Not.Null);
        Assert.That(prefab.GetComponent<TargetableComponent>(), Is.Not.Null);
        Assert.That(prefab.GetComponent<TargetableComponent>().TargetType, Is.EqualTo(TargetType.Player));
    }

    /// <summary>재생 중 단언이 실패해도 다음 검사에 실행 중인 매치가 남지 않도록 합니다.</summary>
    /// <returns>재생 모드에 남아 있을 때만 편집 모드로 돌아갈 때까지 기다립니다.</returns>
    [UnityTearDown]
    public IEnumerator ExitPlayModeAfterTest()
    {
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    /// <summary>Stage_1 직접 진입 시 초기 점유에 사용한 CU를 두 크기의 적이 보행면에 투영할 수 있는지 검사합니다.</summary>
    /// <returns>재생 모드로 진입한 뒤 호스트의 첫 점유 스냅샷을 최대 15초 동안 기다립니다.</returns>
    [UnityTest]
    public IEnumerator Stage1ControlUnit_CapturesInitialFootprintAndProjectsForBothAgentSizes()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();

        var binding = Object.FindAnyObjectByType<RegionSceneBinding>();
        float deadline = Time.realtimeSinceStartup + 15f;
        while (binding?.Source?.Snapshot == null && Time.realtimeSinceStartup < deadline)
        {
            yield return null;
            binding = Object.FindAnyObjectByType<RegionSceneBinding>();
        }
        Assert.That(binding?.Source?.Snapshot, Is.Not.Null, "Stage_1의 초기 점유 상태가 15초 안에 준비되지 않았습니다.");
        var controlUnit = binding.ControlUnit;
        Assert.That(controlUnit, Is.Not.Null);
        Assert.That(controlUnit.GetComponent<ControlUnitHealth>(), Is.Not.Null);
        AssertInitialControlUnitCapture(binding.Source.Snapshot, controlUnit);

        // CU 중심은 보행면 밖에 있으므로 두 크기 모두 기본 반경을 넘어 CU 전용 탐색 반경 안에서 목적지를 찾아야 합니다.
        var project = typeof(EnemyMovement).GetMethod("TryProjectTarget", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(project, Is.Not.Null);
        foreach (var name in new[] { "Humanoid", "LargeEnemy" })
        {
            int id = Enumerable.Range(0, NavMesh.GetSettingsCount()).Select(index => NavMesh.GetSettingsByIndex(index).agentTypeID)
                .Single(agent => NavMesh.GetSettingsNameFromID(agent) == name);
            var filter = new NavMeshQueryFilter { agentTypeID = id, areaMask = NavMesh.AllAreas };
            object[] args = { controlUnit, filter, null };
            Assert.That((bool)project.Invoke(null, args), Is.True, name);
            var hit = (NavMeshHit)args[2];
            float distance = Vector2.Distance(controlUnit.position, hit.position);
            Assert.That(distance, Is.GreaterThan(name == "Humanoid" ? 4 : 5.3f).And.LessThanOrEqualTo(10), name);
        }
    }

    /// <summary>CU 중심과 밑면에 해당하는 유효 셀만 점유됐는지 전체 격자를 대조해 누락과 초과를 함께 검사합니다.</summary>
    /// <param name="snapshot">Stage_1 호스트가 초기화한 정적 점유 격자입니다.</param>
    /// <param name="controlUnit">점유 격자에 연결된 CU의 중심과 밑면 콜라이더를 제공하는 트랜스폼입니다.</param>
    private static void AssertInitialControlUnitCapture(RegionGridSnapshot snapshot, Transform controlUnit)
    {
        var definition = snapshot.Definition;
        var grid = definition.Geometry;
        var center = controlUnit.position;
        Assert.That(definition.TryGetCellIndex(new BattlefieldPoint(center.x, center.y), out int centerCell), Is.True);
        Assert.That(snapshot.CapturedCells[centerCell], Is.True, "CU 중심 셀이 초기 점유에서 빠졌습니다.");
        var footprints = controlUnit.GetComponentsInChildren<CompositeCollider2D>()
            .Where(collider => collider.enabled && !collider.isTrigger)
            .Select(collider => collider.bounds).ToArray();
        Assert.That(footprints, Is.Not.Empty, "CU의 활성 밑면 콜라이더가 없습니다.");

        // 격자 크기가 바뀌어도 밑면과 면적으로 겹치는 셀만 포함합니다. 모서리나 변만 닿은 셀은 제외합니다.
        for (int y = 0; y < grid.CellsY; y++)
        for (int x = 0; x < grid.CellsX; x++)
        {
            int index = definition.GetCellIndex(x, y);
            double left = grid.MinimumX + x * grid.CellWidth;
            double bottom = grid.MinimumY + y * grid.CellHeight;
            bool overlaps = footprints.Any(bounds =>
                bounds.max.x > left && bounds.min.x < left + grid.CellWidth &&
                bounds.max.y > bottom && bounds.min.y < bottom + grid.CellHeight);
            bool expected = definition.CapturableCells[index] && (index == centerCell || overlaps);
            Assert.That(snapshot.CapturedCells[index], Is.EqualTo(expected), $"CU 초기 점유 셀 ({x}, {y})");
        }
    }

    [UnityTest]
    [Explicit("Initial_Stage Scene·NGO Host에서 이동 회귀를 확인할 때만 실행")]
    public IEnumerator InitialStage_SpawnedEnemiesMoveTowardsValidTargets()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Initial_Stage.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();

        float deadline = Time.realtimeSinceStartup + 20f;
        EnemyController[] enemies;
        do
        {
            enemies = Object.FindObjectsByType<EnemyController>(FindObjectsSortMode.None);
            if (enemies.Length > 0) break;
            yield return null;
        } while (Time.realtimeSinceStartup < deadline);

        var positions = new Dictionary<EnemyController, Vector3>();
        foreach (EnemyController enemy in enemies) positions.Add(enemy, enemy.transform.position);
        int validTargets = Object.FindObjectsByType<TargetableComponent>(FindObjectsSortMode.None)
            .Count(target => target.CanBeTargeted);
        int validPlayers = Object.FindObjectsByType<TargetableComponent>(FindObjectsSortMode.None)
            .Count(target => target.CanBeTargeted && target.TargetType == TargetType.Player);
        float start = Time.time;
        while (Time.time - start < 1f && Time.realtimeSinceStartup < deadline) yield return null;
        int moved = positions.Count(pair => pair.Key != null &&
            Vector2.Distance(pair.Value, pair.Key.transform.position) > 0.1f);
        Debug.Log($"Enemy movement diagnostic: spawned={enemies.Length}, validTargets={validTargets}, validPlayers={validPlayers}, moved={moved}");
        foreach (KeyValuePair<EnemyController, Vector3> pair in positions.Take(3))
        {
            if (pair.Key == null) continue;
            Transform target = pair.Key.GetComponent<EnemyTargeting>().Target;
            Rigidbody2D body = pair.Key.GetComponent<Rigidbody2D>();
            Debug.Log($"Enemy movement sample: target={(target == null ? "null" : target.name)}, " +
                $"positionDelta={Vector2.Distance(pair.Value, pair.Key.transform.position):F3}, rigidbodyVelocity={body.linearVelocity}.");
        }

        // 터렛이 모두 꺼진 경우를 재현해 Player 연결 자체가 정지/이동을 좌우하는지 확인합니다.
        foreach (FieldTurretBase turret in Object.FindObjectsByType<FieldTurretBase>(FindObjectsSortMode.None))
            turret.enabled = false;
        foreach (DamageableTargetAdapter adapter in Object.FindObjectsByType<DamageableTargetAdapter>(FindObjectsSortMode.None))
            adapter.enabled = false;
        PlayerTargetableAdapter playerAdapter = Object.FindAnyObjectByType<PlayerTargetableAdapter>();
        Assert.That(playerAdapter, Is.Not.Null);
        playerAdapter.enabled = false;
        positions.Clear();
        foreach (EnemyController enemy in enemies)
            if (enemy != null) positions.Add(enemy, enemy.transform.position);
        start = Time.time;
        while (Time.time - start < 0.5f && Time.realtimeSinceStartup < deadline) yield return null;
        int movedWithoutTargets = positions.Count(pair => pair.Key != null &&
            Vector2.Distance(pair.Value, pair.Key.transform.position) > 0.1f);
        bool allTargetsCleared = positions.Keys.Where(enemy => enemy != null).All(enemy =>
            enemy.GetComponent<EnemyTargeting>().Target == null);
        playerAdapter.enabled = true;
        positions.Clear();
        foreach (EnemyController enemy in enemies)
            if (enemy != null) positions.Add(enemy, enemy.transform.position);
        start = Time.time;
        while (Time.time - start < 1f && Time.realtimeSinceStartup < deadline) yield return null;
        int movedWithPlayerOnly = positions.Count(pair => pair.Key != null &&
            Vector2.Distance(pair.Value, pair.Key.transform.position) > 0.1f);
        Debug.Log($"Enemy target regression: noCandidatesMoved={movedWithoutTargets}, playerOnlyMoved={movedWithPlayerOnly}");

        TargetableComponent playerTarget = Object.FindObjectsByType<TargetableComponent>(FindObjectsSortMode.None)
            .FirstOrDefault(target => target.TargetType == TargetType.Player);
        PlayerInfo playerHealth = playerTarget != null ? playerTarget.GetComponent<PlayerInfo>() : null;
        bool healthSynchronized = playerHealth != null && playerTarget.HealthRatio > 0f;
        int currentPlayerHealth = playerHealth != null ? playerHealth.curHp : 0;
        if (playerHealth != null)
        {
            // 기존 사망 루프를 호출하지 않고 타깃 어댑터의 체력/비활성 경계만 검증합니다.
            playerHealth.curHp = 0;
            playerHealth.onHpChange.Invoke(0, playerHealth.maxHp);
        }
        bool deadPlayerRejected = playerTarget != null && !playerTarget.CanBeTargeted;
        if (playerHealth != null)
        {
            playerHealth.curHp = currentPlayerHealth;
            playerHealth.onHpChange.Invoke(currentPlayerHealth, playerHealth.maxHp);
        }

        yield return new ExitPlayMode();
        Assert.That(enemies.Length, Is.GreaterThan(0), "첫 Encounter에서 실제 적이 생성되어야 합니다.");
        Assert.That(validPlayers, Is.GreaterThan(0), "Match Player는 터렛 활성 여부와 무관하게 유효한 추적 후보여야 합니다.");
        Assert.That(moved, Is.GreaterThan(0), "서버가 생성한 적 중 하나 이상이 실제 XY 위치를 변경해야 합니다.");
        Assert.That(allTargetsCleared, Is.True, "유효 타깃이 없으면 분대의 추적 목표를 해제해야 합니다.");
        Assert.That(movedWithPlayerOnly, Is.GreaterThan(0), "터렛이 꺼져도 살아 있는 Player를 추적해야 합니다.");
        Assert.That(healthSynchronized, Is.True, "Player 실제 체력이 타깃 상태에 전달되어야 합니다.");
        Assert.That(deadPlayerRejected, Is.True, "체력이 소진된 Player는 추적 후보에서 제외되어야 합니다.");
    }
}
