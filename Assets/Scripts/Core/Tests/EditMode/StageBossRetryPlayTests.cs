using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class StageBossRetryPlayTests
    {
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator WipeReturnsToFieldThenExplicitRetryWinsAndGoesHome()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            yield return new EnterPlayMode();
            yield return Until(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu, "startup");
            var app = Object.FindAnyObjectByType<AppRoot>();
            var originalCampaign = app.CampaignSlot;
            var campaign = new CheckpointSlot("boss-retry-" + System.Guid.NewGuid().ToString("N"));
            app.SelectCampaign(campaign);
            var hub = app.GameFlow.EnterSpaceshipAsync();
            yield return Until(() => hub.IsCompleted, "hub");
            hub.GetAwaiter().GetResult();
            var start = app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene);
            yield return Until(() => start.IsCompleted, "field");
            start.GetAwaiter().GetResult();
            var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            var player = stage.LocalPlayerActors.Values.Single();
            var research = player.GetComponent<IFieldTurretCampaignResearchOwner>();
            int originalStage = research.ReadCampaignResearch(originalCampaign.Value).unlockedStage;
            Assert.That(research.ReadCampaignResearch(campaign.Value).unlockedStage, Is.EqualTo(1));
            var grid = stage.RegionBinding.Source.Snapshot;
            var def = grid.Definition;
            var cells = Enumerable.Range(0, def.CapturableCells.Count).Where(i => def.CapturableCells[i]).ToArray();
            // 점유에 필요한 플레이 시간만 생략한다. 보스방 로드·생성·저장·사망·귀환은 실제 경로를 사용한다.
            stage.RegionBinding.RestoreCheckpoint(def, grid.Mode, cells, def.RegionIds.Distinct().Where(n => n > 0).ToArray());
            yield return Until(() => stage.BossBattlePhase == StageBossBattlePhase.Battle, "boss entry");
            var beforeFinal = stage.BossStartCheckpoint.LastSavedData;
            Assert.That(beforeFinal.Sections.All(section => section.Kind == CheckpointSectionKind.World), Is.True);
            Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.EqualTo(beforeFinal.CheckpointId));
            var sections = beforeFinal.Sections.Select(section => section.Key).ToArray();
            Assert.That(sections, Does.Contain("world/spatial"));
            Assert.That(sections, Does.Contain("world/field-time"));
            Assert.That(sections, Does.Contain("world/stage-progress"));
            Assert.That(sections, Does.Contain("world/encounter"));
            Assert.That(sections, Does.Contain("world/control-unit"));
            Assert.That(sections, Does.Contain("world/field-turrets"));
            var first = Boss(stage);
            Assert.That(first != null, Is.True);
            var room = first.scene;
            yield return WipeAndRecover(stage, player, 1, beforeFinal.CheckpointId);
            Assert.That(room.isLoaded, Is.False);
            Assert.That(player.scene.path, Is.EqualTo(AppRoot.DefaultStage1Scene));
            Assert.That(first == null, Is.True);
            double returnedAt = stage.FieldTime.ElapsedSeconds;
            yield return Until(() => stage.FieldTime.ElapsedSeconds > returnedAt, "field clock resumed");
            yield return CompleteLateFieldBossSave(stage, beforeFinal.CheckpointId);

            // 100% 복귀 후 Field에서 다시 쓰러져도 이전 중간보스나 새 임무로 되감지 않는다.
            stage.RegionBinding.RestoreCheckpoint(def, grid.Mode, cells.Take(cells.Length - 1).ToArray(),
                def.RegionIds.Distinct().Where(n => n > 0).ToArray());
            Assert.That(stage.RegionBinding.Source.Snapshot.CaptureRatio, Is.LessThan(1));
            yield return WipeAndRecover(stage, player, 2, beforeFinal.CheckpointId);
            using (app.TryPauseMatchFromTacticalMap())
                Assert.That(stage.TryRequestBossRetry(), Is.False);
            var input = (IStageBossRetryInput)typeof(InitialStageCompositionRoot)
                .GetField("_bossPresentation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage);
            // 안전장치 복귀 직후 늦은 필드 저장이 끝날 때까지 런타임은 재입력을 차단한다.
            yield return Until(() => input.CanRetry && !app.LocalInput.IsBlocked && !stage.Checkpoints.IsBusy, "retry input");
            Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.EqualTo(beforeFinal.CheckpointId),
                "중간보스 저장이 늦게 끝나도 최종전 복귀 지점이 유지돼야 합니다.");
            // 같은 프레임에 HUD 연결만 끊었다 복구한다. 일시정지·입력 잠금에 의한 거절과 구분한다.
            var hud = input.GetType().GetField("StageHud");
            var original = hud.GetValue(input);
            try
            {
                hud.SetValue(input, null);
                Assert.That(input.CanRetry, Is.False);
                Assert.That(stage.TryRequestBossRetry(), Is.False);
            }
            finally { hud.SetValue(input, original); }
            Assert.That(input.CanRetry, Is.True);
            Assert.That(stage.TryRequestBossRetry(), Is.True);
            yield return Until(() => stage.BossBattlePhase == StageBossBattlePhase.Battle, "second entry");
            Assert.That(stage.TryRequestBossRetry(), Is.False);
            Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.Not.EqualTo(beforeFinal.CheckpointId));
            Assert.That(stage.BossStartCheckpoint.LastSavedData.CheckpointId, Is.EqualTo(stage.Recovery.Ledger.LastCheckpointId));
            var second = Boss(stage);
            Assert.That(second != null, Is.True);
            Assert.That(research.ReadCampaignResearch(campaign.Value).unlockedStage, Is.EqualTo(1),
                "전멸이나 재도전만으로 연구 단계가 올라가면 안 됩니다.");
            second.SendMessage("TakeDamage", 100000);
            yield return Until(() => app.GameFlow.Phase == GameFlowPhase.Spaceship, "victory");
            Assert.That(app.CurrentMatchId.IsEmpty, Is.True);

            // 전장 객체의 메모리만 바뀐 경우도 잡도록 우주선에서 새로 불러온 개인 성장으로 확인합니다.
            var returned = Object.FindAnyObjectByType<SpaceshipHubCompositionRoot>().Player;
            Assert.That(returned, Is.Not.SameAs(player));
            var saved = returned.GetComponent<IFieldTurretCampaignResearchOwner>();
            Assert.That(saved.ReadCampaignResearch(campaign.Value).unlockedStage, Is.EqualTo(2));
            Assert.That(saved.ReadCampaignResearch(originalCampaign.Value).unlockedStage, Is.EqualTo(originalStage));
        }

        private static IEnumerator WipeAndRecover(InitialStageCompositionRoot stage, GameObject player,
            int expectedUses, System.Guid checkpoint)
        {
            player.SendMessage("TakeDamage", 100000);
            yield return Until(() => stage.Recovery.IsAwaitingSafetyChoice, "wipe");
            var safety = stage.UseSafetyAsync();
            yield return Until(() => safety.IsCompleted, "safety");
            safety.GetAwaiter().GetResult();
            Assert.That(stage.RecoveryError, Is.Null);
            yield return null;
            Assert.That(stage.Recovery.Ledger.SafetyUses, Is.EqualTo(expectedUses));
            Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.EqualTo(checkpoint));
            Assert.That(stage.WaitingForBossRetry, Is.True);
            Assert.That(stage.BossBattlePhase, Is.EqualTo(StageBossBattlePhase.Field));
            Assert.That(stage.StageProgress.FinalBoss.IsEmpty, Is.True);
            Assert.That(stage.RegionBinding.Source.Snapshot.CaptureRatio, Is.EqualTo(1));
        }

        // 중간보스 콘텐츠 유무나 자연 발생하는 저장 순서에 의존하지 않고 완료 시점을 고정합니다.
        private static IEnumerator CompleteLateFieldBossSave(InitialStageCompositionRoot stage, System.Guid finalId)
        {
            var service = stage.Checkpoints;
            yield return Until(() => !service.IsBusy && stage.Recovery.CanCaptureWorld, "field ready to save");
            using var weather = service.MissingParticipantKeys.Contains("world/weather")
                ? service.Register(new CaptureOnlyWeather()) : null;
            var slot = new CheckpointSlot($"stage-{stage.Recovery.Ledger.RunId:N}-defeat-66");
            var previous = service.LastSavedData?.CheckpointId;
            var save = service.SaveAsync(slot);
            yield return Until(() => save.IsCompleted, "late field boss save");
            var result = save.GetAwaiter().GetResult();
            Assert.That(result.Status, Is.EqualTo(CheckpointOperationStatus.Saved), result.Reason);
            Assert.That(result.IsCurrentScope, Is.True);
            Assert.That(service.LastSavedSlot, Is.EqualTo(slot));
            var lateId = service.LastSavedData.CheckpointId;
            Assert.That(lateId, Is.EqualTo(result.Data.CheckpointId));
            Assert.That(lateId, Is.Not.EqualTo(previous));
            Assert.That(lateId, Is.Not.EqualTo(finalId));
            var observed = typeof(InitialStageCompositionRoot).GetField("_observedFieldCheckpoint",
                BindingFlags.Instance | BindingFlags.NonPublic);
            yield return Until(() => (System.Guid)observed.GetValue(stage) == lateId, "PumpRecovery observed late save");
            Assert.That(stage.Recovery.Ledger.LastCheckpointId, Is.EqualTo(finalId));
        }

        // 날씨 저장기가 아직 없는 구성에서만 이 테스트의 필드 캡처에 참여합니다. 복원 대상이 되어서는 안 됩니다.
        private sealed class CaptureOnlyWeather : ICheckpointParticipant
        {
            public string Key => "world/weather";
            public int Version => 1;
            public CheckpointSectionKind Kind => CheckpointSectionKind.World;
            public int RestoreOrder => 0;
            public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec) =>
                new(Key, Version, Kind, new byte[] { 1 });
            public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section,
                ICheckpointPayloadCodec codec) => throw new System.InvalidOperationException("Unexpected field restore.");
        }

        private static GameObject Boss(InitialStageCompositionRoot stage) =>
            (GameObject)typeof(InitialStageCompositionRoot).GetField("_bossActor",
                BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage);

        private static IEnumerator Until(System.Func<bool> ready, string step)
        {
            float end = Time.realtimeSinceStartup + 75;
            while (!ready())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(end), step);
                yield return null;
            }
        }
    }
}
