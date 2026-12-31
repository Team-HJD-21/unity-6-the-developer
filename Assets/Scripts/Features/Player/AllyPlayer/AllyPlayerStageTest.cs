using System.Collections;
using System.Collections.Generic;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

/// <summary>Stage 1 테스트 사본에만 기존 Match와 함께 움직이는 AI를 추가합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(InitialStageCompositionRoot))]
// 전술 HUD가 지도 설정을 읽기 전에 테스트 씬용 스타일을 연결합니다.
[DefaultExecutionOrder(-251)]
public sealed class AllyPlayerStageTest : MonoBehaviour
{
    private static readonly Rect DebugPanel = new(12, 12, 370, 138);
    private static readonly Rect MonsterPanel = new(12, 158, 370, 126);
    private static readonly string[] WeaponLabels = { "Auto", "Spanner", "Cryo", "DefaultGun" };
    private static readonly WeaponType?[] DebugWeapons =
        { null, WeaponType.Spanner, WeaponType.CryoBlaster, WeaponType.DefaultGun };

    [SerializeField] private AllyPlayerBrain _allyPrefab;
    [SerializeField] private PlayerStart _allyStart;
    private LocalPlayerActorSpawner _spawner;
    private AllyPlayerBrain _ally;
    private AllyPlayerActor _allyActor;
    private PlayerInputHandler _allyInput;
    private TacticalHudStyle _testHudStyle;
    private PlayerWeaponSelection _allyWeapons;
    private PlayerMovement _allyMovement;
    private int _weaponMode;
    private bool _movementLocked;
    private bool _previousCanMove;
    private InitialStageCompositionRoot _stage;
    private EnemySpawnExecutor _monsterSpawner;
    private readonly List<NetworkObject> _testMonsters = new();
    private string _monsterStatus = "Adds Slimes at the nearest available spawn point.";

    private void Awake()
    {
        var scene = gameObject.scene;
        foreach (var root in scene.GetRootGameObjects())
        {
            var tactical = root.GetComponentInChildren<TacticalCommandController>(true);
            if (tactical == null || tactical.Style == null) continue;

            // Stage 1의 최신 지도 텍스처와 좌표는 공유하고 씬 경로만 테스트 사본에 맞춥니다.
            _testHudStyle = Instantiate(tactical.Style);
            _testHudStyle.TerrainScene = scene.path;
            tactical.Style = _testHudStyle;
            break;
        }
    }

    private IEnumerator Start()
    {
        if (_allyPrefab == null)
        {
            Debug.LogError("스테이지 테스트에 아군 플레이어 프리팹을 연결하세요.", this);
            yield break;
        }

        var stage = GetComponent<InitialStageCompositionRoot>();
        _stage = stage;
        var regions = stage.RegionBinding;
        // AI는 조립이 끝난 Host의 필드 시계와 점유 상태를 읽습니다.
        while (stage.MatchCoordinator?.IsGameplayRunning != true || stage.FieldTime == null ||
               regions?.Source?.Snapshot == null) yield return null;

        foreach (var root in gameObject.scene.GetRootGameObjects())
            if (root.TryGetComponent<AllyPlayerActor>(out var companion) && companion.IsStageBound)
            {
                BindDebugAlly(companion);
                yield break;
            }

        var app = FindFirstObjectByType<AppRoot>();
        _spawner = new LocalPlayerActorSpawner(_allyPrefab.gameObject, transform, app.PresentationRandom);
        var actor = _spawner.Spawn(new PlayerId("stage-1-ally-test"), _allyStart);
        actor.name = "Ally Player";
        var allyActor = actor.GetComponent<AllyPlayerActor>() ?? actor.AddComponent<AllyPlayerActor>();
        var gameplay = stage.MatchCoordinator.GameplayCancellation;
        try
        {
            stage.BindLocalCompanion(allyActor);
            allyActor.StartStageGraph();
        }
        catch
        {
            _spawner.Dispose();
            _spawner = null;
            throw;
        }
        BindDebugAlly(allyActor);

        while (!gameplay.IsCancellationRequested) yield return null;
        _spawner.Dispose();
        _spawner = null;
    }

    private void BindDebugAlly(AllyPlayerActor actor)
    {
        _allyActor = actor;
        _ally = actor.GetComponent<AllyPlayerBrain>();
        _allyInput = actor.GetComponent<PlayerInputHandler>();
        _allyWeapons = actor.GetComponent<PlayerWeaponSelection>();
        _allyMovement = actor.GetComponent<PlayerMovement>();
    }

    private void Update()
    {
        if (_ally == null) return;
        // IMGUI 패널을 누른 클릭이 사람 Player의 월드 공격으로 전달되지 않도록 소비합니다.
        Vector2 pointer = GameInput.PointerPosition;
        var panelPointer = new Vector2(pointer.x, Screen.height - pointer.y);
        if (GameInput.PrimaryPointerWasPressedThisFrame &&
            (DebugPanel.Contains(panelPointer) || MonsterPanel.Contains(panelPointer)))
            GameInput.TryConsumePrimaryPointerPress();

        ApplyWeaponLock();
        _testMonsters.RemoveAll(monster => monster == null || !monster.IsSpawned);
    }

    private void OnGUI()
    {
        if (_ally == null) return;
        DrawDebugPanel();
        DrawMonsterPanel();
        var camera = CameraManager.Current?.OutputCamera ?? Camera.main;
        if (camera == null) return;
        Vector3 position = camera.WorldToScreenPoint(_ally.transform.position + Vector3.up * 1.45f);
        if (position.z > 0 && position.x >= 0 && position.x <= Screen.width && position.y >= 0 && position.y <= Screen.height)
            GUI.Box(new Rect(position.x - 36, Screen.height - position.y - 20, 72, 20), "ALLY AI");
    }

    private void DrawDebugPanel()
    {
        var action = _ally.StageAction;
        var availability = _allyActor.GraphAvailability;
        string state = availability.HasValue && availability.Value != AllyPlayerDecision.Availability.Normal
            ? availability.Value.ToString() : action.Action?.ToString() ?? "Idle";
        if (action.NeedsApproach) state += " / Approaching";
        GUI.Box(DebugPanel, $"ALLY AI DEBUG  /  {state}");
        Transform target = action.Target;
        string distance = target != null ? Vector2.Distance(_ally.transform.position, target.position).ToString("F2") : "-";
        GUI.Label(new Rect(22, 38, 350, 20), $"Weapon: {_allyWeapons?.CurrentWeapon.ToString() ?? "-"}   Distance: {distance}");
        if (action.Action == AllyPlayerDecision.State.Combat)
        {
            bool attacking = !action.NeedsApproach && _allyInput != null && _allyInput.IsAttackPressed;
            string phase = action.NeedsApproach ? "Approaching" : _ally.Combat?.CurrentPhase.ToString() ?? "-";
            GUI.Label(new Rect(22, 60, 350, 20), $"{phase}  /  {(attacking ? "Attacking" : "Not attacking")}");
        }

        bool wasEnabled = GUI.enabled;
        GUI.enabled = wasEnabled && _ally.Combat != null && _allyWeapons != null;
        int weaponMode = GUI.Toolbar(new Rect(22, 86, 350, 28), _weaponMode, WeaponLabels);
        GUI.enabled = wasEnabled && _allyMovement != null;
        bool movementLocked = GUI.Toggle(new Rect(22, 122, 350, 20), _movementLocked, "Lock movement / dash");
        GUI.enabled = wasEnabled;

        if (weaponMode != _weaponMode || movementLocked != _movementLocked)
            SetDebugControls(weaponMode, movementLocked);
    }

    private void DrawMonsterPanel()
    {
        GUI.Box(MonsterPanel, $"TEST MONSTERS  /  {_testMonsters.Count}");
        bool enabled = GUI.enabled;
        GUI.enabled = enabled && _stage.MatchCoordinator?.IsGameplayRunning == true;
        if (GUI.Button(new Rect(22, 184, 82, 26), "+1 Slime")) AddTestMonsters(1);
        if (GUI.Button(new Rect(111, 184, 82, 26), "+5 Slimes")) AddTestMonsters(5);
        GUI.enabled = GUI.enabled && _testMonsters.Count > 0;
        if (GUI.Button(new Rect(200, 184, 82, 26), "-1")) RemoveTestMonsters(1);
        if (GUI.Button(new Rect(289, 184, 82, 26), "Clear")) RemoveTestMonsters(_testMonsters.Count);

        // 정규 생산 예약만 종료합니다. 테스트 패널은 Executor에 직접 생성 요청을 보냅니다.
        var production = _stage.MatchCoordinator?.EncounterProduction;
        bool running = production?.IsRunning == true;
        GUI.enabled = enabled && running;
        if (GUI.Button(new Rect(22, 217, 350, 24),
            running ? "Stop auto spawn (this run)" : "Auto spawn off"))
            production.Dispose();

        GUI.enabled = enabled;
        GUI.Label(new Rect(22, 249, 350, 24), _monsterStatus);
    }

    private void AddTestMonsters(int count)
    {
        if (_monsterSpawner == null)
            foreach (var executor in FindObjectsByType<EnemySpawnExecutor>(FindObjectsSortMode.None))
                if (executor.gameObject.scene == gameObject.scene && executor.CanSpawn)
                {
                    _monsterSpawner = executor;
                    break;
                }

        var field = _stage.FieldTime;
        if (_monsterSpawner == null || !_monsterSpawner.CanSpawn || field?.IsAvailable != true)
        {
            _monsterStatus = "Host spawn is unavailable.";
            return;
        }

        SpawnPoint nearest = null;
        float bestDistance = float.PositiveInfinity;
        var points = _monsterSpawner.SpawnPointList;
        if (points != null)
            foreach (var point in points.GetAvailableSpawnPoints())
            {
                if (point == null || point.gameObject.scene != gameObject.scene) continue;
                float distance = ((Vector2)(point.Position - _ally.transform.position)).sqrMagnitude;
                if (distance >= bestDistance) continue;
                nearest = point;
                bestDistance = distance;
            }
        if (nearest == null)
        {
            _monsterStatus = "No available spawn point.";
            return;
        }

        const string order = "IndividualTest";
        var instruction = new SpawnInstruction(order, nearest.SpawnPointId, new[] { new EnemySpawnEntry("Slime", count) });
        var context = new EncounterExecutionContext(field.Snapshot.MatchId, 0, 0,
            EncounterRequestSource.Unspecified, order, spawnCancellation: _stage.MatchCoordinator.GameplayCancellation);
        var ids = new HashSet<string>();
        string failure = null;
        int spawned = _monsterSpawner.Execute(instruction, context,
            actual => ids.Add(actual.EntityId), reason => failure = reason);
        foreach (var identity in FindObjectsByType<SceneEntityIdentity>(FindObjectsSortMode.None))
            if (identity.gameObject.scene == gameObject.scene && ids.Contains(identity.EntityId.Value) &&
                identity.TryGetComponent<NetworkObject>(out var monster) && monster.IsSpawned)
                _testMonsters.Add(monster);

        _monsterStatus = spawned > 0 ? $"Added {spawned}/{count} Slimes." : failure ?? "No Slimes spawned.";
    }

    private void RemoveTestMonsters(int count)
    {
        if (_monsterSpawner == null || !_monsterSpawner.CanSpawn) return;
        int removed = 0;
        while (_testMonsters.Count > 0 && removed < count)
        {
            int last = _testMonsters.Count - 1;
            var monster = _testMonsters[last];
            _testMonsters.RemoveAt(last);
            if (monster == null || !monster.IsSpawned) continue;
            monster.Despawn(true);
            removed++;
        }
        _monsterStatus = $"Removed {removed} test Slimes.";
    }

    /// <summary>무기와 이동 고정을 현재 테스트 Ally에만 적용합니다.</summary>
    private void SetDebugControls(int weaponMode, bool movementLocked)
    {
        if (_ally == null || _ally.Combat == null) return;
        WeaponType? weapon = DebugWeapons[weaponMode];
        if (!weapon.HasValue || (_allyWeapons != null && _allyWeapons.IsWeaponAvailable(weapon.Value)))
            _weaponMode = weaponMode;

        if (_allyMovement != null && movementLocked != _movementLocked)
        {
            if (movementLocked)
            {
                _previousCanMove = _allyMovement.CanMove;
                _allyMovement.CanMove = false;
                _allyMovement.StopImmediately();
            }
            else
                _allyMovement.CanMove = _previousCanMove;
            _movementLocked = movementLocked;
        }

        _ally.Combat.SetDebugOverrides(DebugWeapons[_weaponMode], _movementLocked);
        _ally.StopStageAction();
        ApplyWeaponLock();
    }

    private void ApplyWeaponLock()
    {
        WeaponType? weapon = DebugWeapons[_weaponMode];
        if (weapon.HasValue && _allyWeapons != null && _allyWeapons.CurrentWeapon != weapon.Value)
            _allyWeapons.TrySelectWeapon(weapon.Value);
    }

    private void OnDisable()
    {
        if (_movementLocked && _allyMovement != null) _allyMovement.CanMove = _previousCanMove;
        if (_ally != null) _ally.Combat?.SetDebugOverrides(null, false);
        _movementLocked = false;
        _weaponMode = 0;
    }

    private void OnDestroy()
    {
        _spawner?.Dispose();
        if (_testHudStyle != null) Destroy(_testHudStyle);
    }
}
