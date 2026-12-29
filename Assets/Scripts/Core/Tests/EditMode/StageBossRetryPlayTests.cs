using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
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
            var hub = app.GameFlow.EnterSpaceshipAsync();
            yield return Until(() => hub.IsCompleted, "hub");
            hub.GetAwaiter().GetResult();
            var start = app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene);
            yield return Until(() => start.IsCompleted, "field");
            start.GetAwaiter().GetResult();
            var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            var player = stage.LocalPlayerActors.Values.Single();
            var grid = stage.RegionBinding.Source.Snapshot;
            var def = grid.Definition;
            var cells = Enumerable.Range(0, def.CapturableCells.Count).Where(i => def.CapturableCells[i]).ToArray();
            // 점유에 필요한 플레이 시간만 생략한다. 보스방 로드·생성·저장·사망·귀환은 실제 경로를 사용한다.
            stage.RegionBinding.RestoreCheckpoint(def, grid.Mode, cells, def.RegionIds.Distinct().Where(n => n > 0).ToArray());
            yield return Until(() => stage.BossBattlePhase == StageBossBattlePhase.Battle, "boss entry");
            var first = Boss(stage);
            Assert.That(first != null, Is.True);
            player.SendMessage("TakeDamage", 100000);
            yield return Until(() => stage.Recovery.IsAwaitingSafetyChoice, "wipe");
            var safety = stage.UseSafetyAsync();
            yield return Until(() => safety.IsCompleted, "safety");
            safety.GetAwaiter().GetResult();
            Assert.That(stage.RecoveryError, Is.Null);
            yield return null;
            Assert.That(player.scene.path, Is.EqualTo(AppRoot.DefaultStage1Scene));
            Assert.That(first == null, Is.True);
            Assert.That(stage.Recovery.Ledger.SafetyUses, Is.EqualTo(1));
            Assert.That(stage.WaitingForBossRetry, Is.True);
            Assert.That(stage.BossBattlePhase, Is.EqualTo(StageBossBattlePhase.Field));
            using (app.TryPauseMatchFromTacticalMap())
                Assert.That(stage.TryRequestBossRetry(), Is.False);
            var input = (IStageBossRetryInput)typeof(InitialStageCompositionRoot)
                .GetField("_bossPresentation", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stage);
            yield return Until(() => input.CanRetry && !app.LocalInput.IsBlocked, "retry input");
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
            Boss(stage).SendMessage("TakeDamage", 100000);
            yield return Until(() => app.GameFlow.Phase == GameFlowPhase.Spaceship, "victory");
            Assert.That(app.CurrentMatchId.IsEmpty, Is.True);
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
