// Stage_1 호스트에서 점유 셀 갱신, 전투 피해, 안전장치 선택을 통해 Core의 진행·저장·복귀와 Enemy의 생성을 함께 검증합니다.
// 1. 시작 영역에서 연결된 셀을 늘려 두 임계값을 순서대로 넘거나 한 번에 66%까지 도달합니다.
// 2. 네트워크 생성 시점의 저장 슬롯과 실제 개체를 확인하고 전투 중 신규 점유가 제한되는지 검사합니다.
// 3. 마지막 구성원의 사망 뒤에만 처치 저장과 다음 단계가 진행되는지 확인합니다.
// 4. 전투 도중 플레이어가 사망하면 안전장치로 복귀해 해당 분대만 초기 상태로 다시 생성되는지 검사합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using EntityId = TeamHJD.Game.Domain.EntityId;
using Object = UnityEngine.Object;

/// <summary>실제 매치의 점유 갱신 API를 사용합니다. 테스트에서 중간보스 생성이나 진행 판정을 직접 호출하지 않습니다.</summary>
public sealed class Stage1MidbossProgressionTests
{
    private InitialStageCompositionRoot _stage;
    private MatchSession _session;
    private StageProgressSnapshot Progress => _stage.StageProgress;

    // 처음 점유한 셀부터 상하좌우로 확장한 순서입니다. 앞에서부터 필요한 수만큼 취하면 시작 영역이 유지됩니다.
    private List<int> _cells;
    // 다음 저장이 이전 슬롯을 덮어쓰기 전에 각 중간보스의 실제 네트워크 생성 시점을 기록합니다.
    private readonly List<string> _spawnSlots = new();

    /// <summary>실제 저장소를 소유하는 앱에서 Stage1에 출격하고 매치의 점유 원본과 체크포인트 서비스를 구합니다.</summary>
    [UnitySetUp]
    public IEnumerator StartHost()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
        yield return new EnterPlayMode();
        yield return WaitFor(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu, "시작 화면");
        var flow = Object.FindAnyObjectByType<AppRoot>().GameFlow;
        yield return WaitForTask(flow.EnterSpaceshipAsync(), "우주선 입장");
        yield return WaitForTask(flow.LaunchMissionAsync(AppRoot.DefaultStage1Scene), "Stage1 출격");
        _stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        Assert.That(_stage, Is.Not.Null);
        yield return WaitFor(() => Progress != null && _stage.Checkpoints != null, "Stage1 매치 초기화");

        // 씬이 공개하는 격자는 읽기 전용입니다. 실제 점유 쓰기 API의 소유자만 테스트에서 조회합니다.
        var field = typeof(InitialStageCompositionRoot).GetField("_matchSession", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(field, Is.Not.Null);
        _session = (MatchSession)field.GetValue(_stage);
        Assert.That(_session.Config.MatchId, Is.EqualTo(Progress.MatchId));
        var grid = _session.Regions.Snapshot;
        Assert.That(grid.CaptureRatio, Is.LessThan(.33));
        _cells = ConnectedCells(grid);
        Assert.That(_cells.Count, Is.GreaterThan(Threshold(66)), "66% 이후 확장을 시험할 연결 셀이 부족합니다.");
        _spawnSlots.Clear();
        EnemyNetworkController.SpawnedInMatch += RecordSpawn;
    }

    /// <summary>검증 실패 시에도 호스트의 생성 구독을 해제하고 재생 모드를 종료합니다.</summary>
    [UnityTearDown]
    public IEnumerator StopHost()
    {
        EnemyNetworkController.SpawnedInMatch -= RecordSpawn;
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    /// <summary>임계값 한 셀 전에는 생성하지 않고, 처치 후 점유율이 하락했다가 다시 도달해도 같은 사건을 반복하지 않아야 합니다.</summary>
    [UnityTest, Explicit("Stage1 점유율 경계와 중간보스 전투 전후 실제 저장을 검증합니다.")]
    public IEnumerator CaptureMilestones_SaveBeforeSpawningAndAfterLastDeath()
    {
        yield return ReachBoundary(33);
        yield return DefeatSlimes();
        yield return ReachBoundary(66);
        yield return DefeatMage();

        // 두 사건의 경계를 모두 다시 넘겨도 완료한 전투와 저장을 반복하지 않습니다.
        var saved = _stage.Checkpoints.LastSavedData.CheckpointId;
        yield return SetCapture(Threshold(33) - 1);
        yield return SetCapture(Threshold(66));
        Assert.That(Progress.FirstFieldBossDefeated && Progress.SecondFieldBossDefeated, Is.True);
        Assert.That(Progress.FieldBossActive, Is.False);
        AssertSpawnSlots(33, 33, 66);
        Assert.That(_stage.Checkpoints.LastSavedData.CheckpointId, Is.EqualTo(saved));
        Assert.That(_stage.PendingStageCheckpoints, Is.Empty);
    }

    /// <summary>한 표본에서 두 조건이 충족돼도 슬라임 전원 처치 이후에만 메이지가 등장해야 합니다.</summary>
    [UnityTest, Explicit("Stage1 점유율이 66%로 뛰었을 때 두 사건의 실행 순서를 검증합니다.")]
    public IEnumerator CaptureJumpTo66_ResolvesSlimesBeforeMage()
    {
        yield return SetCapture(Threshold(66));
        yield return DefeatSlimes();
        yield return DefeatMage();
        AssertSpawnSlots(33, 33, 66);
    }

    /// <summary>킹 처치 후와 메이지 전투 중에 각각 사망합니다. 재도전은 전투 전 상태에서 시작하고 이전 처치 기록은 유지해야 합니다.</summary>
    [UnityTest, Explicit("Stage1에서 두 중간보스 전투 중 실제 플레이어 사망과 안전장치 복귀를 검증합니다.")]
    public IEnumerator CaptureMilestones_DeathRestartsEachMidbossFromPreFightCheckpoint()
    {
        yield return ReachBoundary(33);
        yield return WaitFor(() => !Progress.FirstFieldBoss.IsEmpty, "첫 슬라임 분대 생성");
        var (king, queen) = ActiveSlimes();
        var kingId = ActorId(king);
        var queenId = ActorId(queen);
        yield return DefeatKing(king, queen);
        yield return DieAndRecover(33, queen.GetComponent<EnemyHealth>());

        // 점유율을 다시 입력하지 않아도 사망한 킹과 광폭화했던 퀸이 모두 새 개체로 돌아와야 합니다.
        yield return DefeatSlimes(kingId, queenId);

        yield return SetCapture(Threshold(66));
        yield return WaitFor(() => !Progress.SecondFieldBoss.IsEmpty, "첫 메이지 생성");
        var mage = ActiveMage();
        var mageId = ActorId(mage);
        yield return DieAndRecover(66, mage.GetComponent<EnemyHealth>());

        // 66% 복귀에서 33% 처치 기록까지 되돌리면 슬라임이 다시 등장하거나 메이지 생성이 막힙니다.
        Assert.That(Progress.FirstFieldBossDefeated, Is.True);
        yield return DefeatMage(mageId);
        Assert.That(Object.FindObjectsByType<SlimeMidbossEnrage>(FindObjectsSortMode.None).Any(s => s.IsSpawned), Is.False);
        AssertSpawnSlots(33, 33, 33, 33, 66, 66);
        Assert.That(Progress.FirstFieldBossDefeated && Progress.SecondFieldBossDefeated, Is.True);
        Assert.That(_stage.PendingStageCheckpoints, Is.Empty);
    }

    /// <summary>남은 중간보스의 체력을 깎고 플레이어에게 치명타를 가합니다. 실제 사망 선택에서 해당 전투 직전 저장을 한 번만 사용해야 합니다.</summary>
    /// <param name="percent">복귀할 전투의 점유율 단계입니다.</param>
    /// <param name="survivor">이전 시도의 피해가 재도전에 남는지 구분할 생존 개체입니다.</param>
    private IEnumerator DieAndRecover(int percent, EnemyHealth survivor)
    {
        CheckExpansionBlocked();
        string key = $"before-{percent}";
        yield return WaitForSave(key);
        var checkpoint = _stage.Checkpoints.LastSavedData.CheckpointId;
        var epoch = _stage.Checkpoints.Epoch;
        var capturedCells = _session.Regions.Snapshot.CapturedCells.ToArray();
        var ledger = _stage.Recovery.Ledger;
        int uses = ledger.SafetyUses;
        // 저장 직후에는 다음 씬 갱신에서 안전장치가 새 슬롯을 인식할 때까지 기다립니다.
        yield return WaitFor(() => ledger.LastCheckpointId == checkpoint, key + " 안전장치 등록");
        var player = _stage.LocalPlayerActors.Values.Single().GetComponent<PlayerInfo>();
        yield return WaitFor(() => !player.IsHitInvulnerable, "플레이어 피격 보호 종료");
        Assert.That(player.IsDestroyed, Is.False);
        survivor.TakeDamage(survivor.CurrentHealth / 2);
        Assert.That(survivor.CurrentHealth, Is.InRange(1, survivor.MaxHealth - 1));
        player.TakeDamage(100000);
        Assert.That(player.IsDestroyed, Is.True);
        yield return WaitFor(() => _stage.Recovery.IsAwaitingSafetyChoice, key + " 사망 후 안전장치 선택");
        Assert.That(ledger.LastCheckpointId, Is.EqualTo(checkpoint));
        yield return WaitForTask(_stage.UseSafetyAsync(), key + " 안전장치 복귀");
        Assert.That(_stage.RecoveryError, Is.Null);
        Assert.That(_stage.Recovery.IsRecoveryPending, Is.False);
        Assert.That(_stage.Recovery.Ledger.SafetyUses, Is.EqualTo(uses + 1));
        Assert.That(_stage.Checkpoints.Epoch, Is.Not.EqualTo(epoch));
        Assert.That(player.IsDestroyed, Is.False);
        Assert.That(player.CurrentHealth, Is.EqualTo(player.MaxHealth));
        Assert.That(_session.Regions.Snapshot.CapturedCells, Is.EqualTo(capturedCells));
    }

    private static EntityId ActorId(Component actor) => actor.GetComponent<SceneEntityIdentity>().EntityId;

    /// <summary>풀에서 같은 오브젝트를 재사용할 수 있으므로 논리 ID와 체력으로 새 전투의 개체인지 확인합니다.</summary>
    private static void AssertFreshBoss(Component actor, EntityId[] previousIds)
    {
        var health = actor.GetComponent<EnemyHealth>();
        var id = ActorId(actor);
        Assert.That(id.IsEmpty, Is.False);
        Assert.That(previousIds.Contains(id), Is.False, $"이전 전투의 개체 ID가 남아 있습니다. {id}");
        Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
    }

    /// <summary>점유 가능 셀을 분모로 임계값 이상이 되는 최소 셀 수를 올림 계산합니다.</summary>
    private int Threshold(int percent) => (_session.Regions.Snapshot.Definition.CapturableCellCount * percent + 99) / 100;

    /// <summary>시작 영역을 보존하고 점유 불가 셀과 행 경계를 가로지르지 않도록 너비 우선으로 셀 순서를 만듭니다.</summary>
    private static List<int> ConnectedCells(RegionGridSnapshot grid)
    {
        int width = grid.Definition.Geometry.CellsX;
        var visited = new bool[grid.CapturedCells.Count];
        var cells = new List<int>();
        void Add(int cell)
        {
            if ((uint)cell >= visited.Length || visited[cell] || !grid.Definition.CapturableCells[cell]) return;
            visited[cell] = true;
            cells.Add(cell);
        }
        for (int i = 0; i < visited.Length; i++)
            if (grid.CapturedCells[i]) Add(i);
        for (int i = 0; i < cells.Count; i++)
        {
            int cell = cells[i];
            if (cell % width > 0) Add(cell - 1);
            if (cell % width < width - 1) Add(cell + 1);
            Add(cell - width);
            Add(cell + width);
        }
        return cells;
    }

    /// <summary>현재 격자의 점유 셀을 교체하고 실제 씬 갱신에서 Core가 같은 비율을 관측할 때까지 기다립니다.</summary>
    private IEnumerator SetCapture(int count)
    {
        var basis = _session.Regions.Snapshot;
        var status = _session.UpdateRegionCapture(basis, _cells.Take(count), RegionCaptureUpdateMode.Replace);
        Assert.That(status, Is.EqualTo(RegionUpdateStatus.Applied));
        double ratio = (double)count / basis.Definition.CapturableCellCount;
        yield return WaitFor(() => Progress.CaptureRatio == ratio, $"점유 셀 {count}개 반영");
    }

    /// <summary>첫 도달 직전에는 저장과 생성이 모두 보류되고 한 셀을 추가해야 사건을 시작합니다.</summary>
    private IEnumerator ReachBoundary(int percent)
    {
        int count = Threshold(percent);
        yield return SetCapture(count - 1);
        Assert.That(Progress.HighestCaptureRatio, Is.LessThan(percent / 100d));
        Assert.That(Progress.FieldBossActive, Is.False);
        Assert.That(_stage.PendingStageCheckpoints, Is.Empty);
        Assert.That(_spawnSlots, Has.Count.EqualTo(percent == 33 ? 0 : 2));
        yield return SetCapture(count);
    }

    /// <summary>일반 적을 제외한 분대 구성원마다 생성 순간에 디스크 쓰기가 끝난 마지막 슬롯을 기록합니다.</summary>
    private void RecordSpawn(EnemyNetworkController enemy)
    {
        if (enemy.TryGetComponent<SlimeMidbossEnrage>(out _) || enemy.TryGetComponent<GoblinMageBossAbility>(out _))
            _spawnSlots.Add(_stage.Checkpoints.LastSavedSlot.Value);
    }

    private string Slot(string key) => $"stage-{Progress.RunId:N}-{key}";

    /// <summary>첫 시도부터 재도전까지 생성된 개체별로 저장 순서와 마릿수를 함께 검사합니다.</summary>
    private void AssertSpawnSlots(params int[] percentages) =>
        Assert.That(_spawnSlots, Is.EqualTo(percentages.Select(percent => Slot($"before-{percent}"))));

    /// <summary>실제 신규 셀을 요청해 전투 중에만 확장이 거절되는지 확인합니다.</summary>
    private void CheckExpansionBlocked()
    {
        Assert.That(Progress.FieldBossActive && _session.IsExpansionSuspended, Is.True);
        var grid = _session.Regions.Snapshot;
        int next = _cells.First(cell => !grid.CapturedCells[cell]);
        Assert.That(_session.UpdateRegionCapture(grid, new[] { next }, RegionCaptureUpdateMode.Union),
            Is.EqualTo(RegionUpdateStatus.FieldBossActive));
        Assert.That(_session.Regions.Snapshot, Is.SameAs(grid));
    }

    /// <summary>풀에 반환된 개체를 제외하고 실제 등록된 킹과 퀸이 한 쌍만 있는지 확인합니다.</summary>
    private (SlimeMidbossEnrage king, SlimeMidbossEnrage queen) ActiveSlimes()
    {
        var slimes = Object.FindObjectsByType<SlimeMidbossEnrage>(FindObjectsSortMode.None).Where(s => s.IsSpawned).ToArray();
        Assert.That(slimes, Has.Length.EqualTo(2));
        Assert.That(slimes.Select(ActorId), Does.Contain(Progress.FirstFieldBoss));
        var king = slimes.Single(s => s.TryGetComponent<SlimeKingSpikeAbility>(out _));
        var queen = slimes.Single(s => s.TryGetComponent<SlimeQueenVolleyAbility>(out _));
        return (king, queen);
    }

    /// <summary>킹만 처치하면 퀸이 광폭화하고 처치 저장과 점유 확장은 아직 허용되지 않아야 합니다.</summary>
    private IEnumerator DefeatKing(SlimeMidbossEnrage king, SlimeMidbossEnrage queen)
    {
        CheckExpansionBlocked();
        king.GetComponent<EnemyHealth>().TakeDamage(9999);
        yield return null;
        Assert.That(queen.IsEnraged, Is.True);
        Assert.That(Progress.FirstFieldBossDefeated, Is.False);
        Assert.That(Progress.SecondFieldBoss.IsEmpty, Is.True);
        Assert.That(_stage.Checkpoints.LastSavedSlot.Value, Is.EqualTo(Slot("before-33")));
        CheckExpansionBlocked();
    }

    /// <summary>킹에 이어 퀸까지 처치해야 확장이 재개되고 33% 처치 저장이 완료됩니다.</summary>
    /// <param name="previousIds">재도전 시 이전 킹과 퀸의 ID를 전달합니다. 첫 전투에서는 생략합니다.</param>
    private IEnumerator DefeatSlimes(params EntityId[] previousIds)
    {
        yield return WaitFor(() => !Progress.FirstFieldBoss.IsEmpty, "33% 슬라임 생성");
        if (previousIds.Length == 0) AssertSpawnSlots(33, 33);
        else AssertSpawnSlots(33, 33, 33, 33);
        var (king, queen) = ActiveSlimes();
        Assert.That(king.IsEnraged || queen.IsEnraged, Is.False);
        Assert.That(ActorId(king), Is.Not.EqualTo(ActorId(queen)));
        AssertFreshBoss(king, previousIds);
        AssertFreshBoss(queen, previousIds);
        yield return DefeatKing(king, queen);
        queen.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(Progress.FirstFieldBossDefeated, Is.True);
        Assert.That(_session.IsExpansionSuspended, Is.False);
        yield return WaitForSave("defeat-33");
    }

    /// <summary>중복 생성이나 이전 개체 잔존 없이 현재 진행에 등록된 메이지만 존재해야 합니다.</summary>
    private GoblinMageBossAbility ActiveMage()
    {
        var mage = Object.FindObjectsByType<GoblinMageBossAbility>(FindObjectsSortMode.None)
            .Single(m => m.GetComponent<EnemyNetworkController>().IsSpawned);
        Assert.That(ActorId(mage), Is.EqualTo(Progress.SecondFieldBoss));
        return mage;
    }

    /// <summary>메이지 한 마리의 실제 사망으로 66% 사건이 종료되고 다음 셀의 확보가 허용됩니다.</summary>
    /// <param name="previousIds">재도전 시 이전 메이지의 ID를 전달합니다. 첫 전투에서는 생략합니다.</param>
    private IEnumerator DefeatMage(params EntityId[] previousIds)
    {
        yield return WaitFor(() => !Progress.SecondFieldBoss.IsEmpty, "66% 메이지 생성");
        var mage = ActiveMage();
        AssertFreshBoss(mage, previousIds);
        CheckExpansionBlocked();
        mage.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(Progress.SecondFieldBossDefeated, Is.True);
        Assert.That(_session.IsExpansionSuspended, Is.False);
        yield return WaitForSave("defeat-66");
        yield return SetCapture(Threshold(66) + 1);
    }

    /// <summary>대기열에서 사라지는 것만으로 성공을 판단하지 않고 현재 실행의 저장 슬롯과 월드 데이터를 확인합니다.</summary>
    private IEnumerator WaitForSave(string key)
    {
        yield return WaitFor(() => _stage.Checkpoints.LastSavedSlot.Value == Slot(key), key);
        var data = _stage.Checkpoints.LastSavedData;
        Assert.That(data.SourceMatchId, Is.EqualTo(Progress.MatchId));
        Assert.That(data.Sections.Select(section => section.Key), Does.Contain("world/stage-progress"));
    }

    /// <summary>씬 이동과 안전장치 복귀 작업이 예외로 끝나면 다음 검증을 시작하기 전에 원인을 보고합니다.</summary>
    private IEnumerator WaitForTask(System.Threading.Tasks.Task task, string step)
    {
        yield return WaitFor(() => task.IsCompleted, step);
        task.GetAwaiter().GetResult();
    }

    /// <summary>각 단계는 실제 시간으로 최대 30초 대기하며 저장 오류와 진행이 멈춘 원인을 구분합니다.</summary>
    private IEnumerator WaitFor(Func<bool> ready, string step)
    {
        double deadline = Time.realtimeSinceStartupAsDouble + 30;
        while (true)
        {
            // 필수 저장 참여자가 없더라도 실제 임계값을 지나 저장 시도와 차단 원인을 함께 확인합니다.
            if (_stage != null && _stage.StageCheckpointError != null)
                Assert.Fail($"{step} 중 저장 실패. 점유율 {Progress?.CaptureRatio:P2}, " +
                    $"저장 대기 {string.Join(", ", _stage.PendingStageCheckpoints)}, 원인 {_stage.StageCheckpointError}, " +
                    $"미등록 {string.Join(", ", _stage.MissingCheckpointParticipants)}, " +
                    $"중간보스 {_spawnSlots.Count}마리, 확장 중단 {_session?.IsExpansionSuspended}");
            if (ready()) yield break;
            if (Time.realtimeSinceStartupAsDouble >= deadline)
                Assert.Fail(_stage == null ? $"{step} 시간 초과." :
                    $"{step} 시간 초과. 점유율 {Progress?.CaptureRatio:P2}, 진행 {Progress?.PendingReason}, " +
                    $"저장 대기 {string.Join(", ", _stage.PendingStageCheckpoints)}");
            yield return null;
        }
    }
}
