using System.Collections;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class HubAllyDeploymentTests
    {
        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator SameAllyCrossesTheRealSingleLoadWithoutBecomingAHuman()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            yield return new EnterPlayMode();
            yield return Until(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu);
            var app = Object.FindAnyObjectByType<AppRoot>();
            var hub = app.GameFlow.EnterSpaceshipAsync();
            yield return Until(() => hub.IsCompleted);
            hub.GetAwaiter().GetResult();

            var profile = (IFieldAllyProfile)Resources.Load<ScriptableObject>("Core/FieldAlly");
            var ship = Object.FindAnyObjectByType<SpaceshipHubCompositionRoot>();
            Assert.That(app.TryRegisterHubAlly(ship.Player), Is.False);
            var ally = Object.Instantiate(profile.Prefab, ship.Player.transform.position, Quaternion.identity);
            var duplicate = Object.Instantiate(profile.Prefab);
            Assert.That(app.TryRegisterHubAlly(ally), Is.True);
            Assert.That(app.TryRegisterHubAlly(duplicate), Is.False);
            Assert.That(app.TryUnregisterHubAlly(duplicate), Is.False);
            Assert.That(app.TryUnregisterHubAlly(ally), Is.True);
            Assert.That(ally != null, Is.True);
            Assert.That(app.TryRegisterHubAlly(ally), Is.True);
            Object.Destroy(duplicate);

            int id = ally.GetInstanceID();
            var start = app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene);
            yield return Until(() => start.IsCompleted);
            start.GetAwaiter().GetResult();
            yield return null;
            Assert.That(ally != null && ally.activeInHierarchy, Is.True);
            Assert.That(ally.GetInstanceID(), Is.EqualTo(id));
            Assert.That(ally.scene.path, Is.EqualTo(AppRoot.DefaultStage1Scene));
            Assert.That(app.CurrentMatchConfig.Players.Count, Is.EqualTo(1));
            var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            var actorTime = ally.GetComponent<FieldSimulationActor>();
            Assert.That(actorTime.TimeSource, Is.SameAs(stage.FieldTime));
            var lifetime = actorTime.GameplayCancellation;
            Assert.That(lifetime, Is.EqualTo(stage.MatchCoordinator.GameplayCancellation));
            using (var map = app.TryPauseMatchFromTacticalMap())
            {
                double stopped = actorTime.Seconds;
                yield return null;
                yield return null;
                Assert.That(FieldSimulationTime.CanAdvance(actorTime), Is.False);
                Assert.That(actorTime.Seconds, Is.EqualTo(stopped));
                Assert.That(FieldSimulationTime.Seconds(ally.transform), Is.EqualTo(stopped));
            }
            yield return null;
            Assert.That(actorTime.CanAdvance, Is.True);

            // 행동과 쿨다운이 읽는 시각을 검사한다. Unity 배속을 한 번 더 곱하면 안 된다.
            float previousRate = Time.timeScale;
            try
            {
                Time.timeScale = 0.5f;
                yield return Until(() => stage.FieldTime.Snapshot.Rate == 0.5);
                double startSeconds = stage.FieldTime.ElapsedSeconds;
                yield return Until(() => stage.FieldTime.ElapsedSeconds > startSeconds && Time.deltaTime > 0f);
                Assert.That(FieldSimulationTime.Seconds(ally.transform), Is.EqualTo(stage.FieldTime.ElapsedSeconds));
                Assert.That(FieldSimulationTime.DeltaTime(ally.transform), Is.EqualTo(Time.deltaTime).Within(0.00001f));
            }
            finally { Time.timeScale = previousRate; }

            var owner = ally.GetComponent<PlayerActorIdentity>();
            Assert.That(owner == null || owner.PlayerId.IsEmpty, Is.True);
            Assert.That(app.TryUnregisterHubAlly(ally), Is.False);
            var back = app.GameFlow.ReturnToSpaceshipAsync();
            yield return Until(() => back.IsCompleted);
            back.GetAwaiter().GetResult();
            yield return null;
            Assert.That(lifetime.IsCancellationRequested, Is.True);
            Assert.That(ally == null, Is.True, "종료한 매치의 동료가 다음 허브에 남았습니다.");
        }

        private static IEnumerator Until(System.Func<bool> ready)
        {
            float end = Time.realtimeSinceStartup + 60;
            while (!ready() && Time.realtimeSinceStartup < end) yield return null;
            Assert.That(ready(), Is.True, "허브 또는 전장 준비 시간 초과");
        }
    }
}
