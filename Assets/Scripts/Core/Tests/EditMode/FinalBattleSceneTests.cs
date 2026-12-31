// 도착 명단의 불변성·혼합 Scene 저장 차단·실제 Native Scene/부모/위치 원복을 확인합니다.
// 임시 Scene은 이 검사에서 만든 것만 닫으며 현재 사용자의 Scene·미저장 상태는 보존합니다.
using System;
using System.Collections.Generic;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;
using UnityEngine.TestTools;
using UnityEngine;
using UnityEngine.SceneManagement;
using EntityId = TeamHJD.Game.Domain.EntityId;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class FinalBattleSceneTests
    {
        [Test]
        public void ReadyArrivalRosterIsCopiedAndRejectsEmptyOrDuplicateIdentities()
        {
            var players = new List<PlayerId> { new("host") };
            var ready = new FinalBattleSceneReady(new MatchId("match"), new EntityId("boss"), players);
            players.Clear();
            Assert.That(ready.ArrivedPlayers.Count, Is.EqualTo(1));
            Assert.Throws<ArgumentException>(() => new FinalBattleSceneReady(default, new EntityId("boss"), ready.ArrivedPlayers));
            Assert.Throws<ArgumentException>(() => new FinalBattleSceneReady(new MatchId("match"), default, ready.ArrivedPlayers));
            Assert.Throws<ArgumentException>(() => new FinalBattleSceneReady(new MatchId("match"), new EntityId("boss"), new[] { new PlayerId("host"), new PlayerId("host") }));
        }

        private sealed class Timestamp : ITimestampSource
        {
            public bool TryReadSeconds(out double seconds) { seconds = 0; return true; }
        }

        [Test]
        public void SceneTransactionMayBlockRestoreWithoutDisablingTheWholeMatch()
        {
            var config = new MatchConfig(new MatchId("match"), MatchMode.Story, new StageId("stage-1"), new DefinitionId("normal"), "v1", 1,
                new[] { new PlayerLoadoutSnapshot(new PlayerId("host"), null) });
            using var session = new MatchSessionFactory().Create(config, new MatchState(config.MatchId, MatchPhase.Preparing), new StoryModeRules());
            session.Start();
            using var time = new MatchTimeService(session, new Timestamp(), () => true);
            bool transactionOpen = true;
            var runtime = new MatchCheckpointRuntime(session, time, () => true, () => true, default, () => { }, () => { }, _ => { },
                () => !transactionOpen, () => !transactionOpen);
            Assert.That(runtime.CanCapture, Is.False);
            Assert.That(runtime.CanRestore, Is.False);
            Assert.That(session.IsGameplayRunning, Is.True);
            transactionOpen = false;
            Assert.That(runtime.CanCapture, Is.True);
            Assert.That(runtime.CanRestore, Is.True);
        }

        [Test]
        public void BossRosterTracksRegisteredReplacementWithoutMovingTheDepartedGuest()
        {
            var host = new PlayerId("z-host");
            var guest = new PlayerId("a-guest");
            var config = new MatchConfig(new MatchId("match"), MatchMode.Cooperative, new StageId("stage-1"),
                new DefinitionId("normal"), "v1", 1,
                new[] { new PlayerLoadoutSnapshot(host, null), new PlayerLoadoutSnapshot(guest, null) });
            using var session = new MatchSessionFactory().Create(config,
                new MatchState(config.MatchId, MatchPhase.Preparing), new StoryModeRules());
            session.Start();
            using var time = new MatchTimeService(session, new Timestamp(), () => true);
            var cu = new GameObject("CU");
            var local = new GameObject("Host");
            var remote = new GameObject("Guest");
            var ally = new GameObject("Replacement");
            try
            {
                var type = typeof(InitialStageCompositionRoot).Assembly.GetType(
                    "TeamHJD.Game.Bootstrap.SceneComposition.MatchFieldSceneScope", true);
                using var scope = (IDisposable)Activator.CreateInstance(type, new object[]
                {
                    config, time, System.Threading.CancellationToken.None, (Func<bool>)(() => true),
                    Array.Empty<IFieldSimulationConsumer>(), cu, new Dictionary<PlayerId, GameObject> { [host] = local }
                });
                IDisposable Register(GameObject actor) =>
                    (IDisposable)type.GetMethod("RegisterActor").Invoke(scope, new object[] { guest, actor });
                IReadOnlyDictionary<PlayerId, GameObject> Capture() =>
                    (IReadOnlyDictionary<PlayerId, GameObject>)type.GetMethod("CaptureActors").Invoke(scope, null);

                bool Arrived(IReadOnlyDictionary<PlayerId, GameObject> party, Scene scene) =>
                    (bool)type.GetMethod("MatchesArrival").Invoke(scope, new object[] { party, scene });

                var first = Register(remote);
                var before = Capture();
                Assert.That(before[guest], Is.SameAs(remote));
                Assert.That(Arrived(before, local.scene), Is.True);
                Assert.That(Arrived(before, default), Is.False);
                first.Dispose();
                Assert.That(Arrived(before, local.scene), Is.False);
                Assert.That(Capture().ContainsKey(guest), Is.False);
                using var replacement = Register(ally);
                var after = Capture();
                Assert.That(Arrived(before, local.scene), Is.False, "도입 중 교체된 개체로 이전 도착을 확정할 수 없습니다.");
                Assert.That(Arrived(after, local.scene), Is.True, "전환 전에 교체된 개체는 새 명단으로 검증합니다.");
                Assert.That(after.Count, Is.EqualTo(2));
                Assert.That(after[host], Is.SameAs(local));
                Assert.That(after[guest], Is.SameAs(ally));
                Assert.That(before[guest], Is.SameAs(remote));
            }
            finally
            {
                foreach (var actor in new[] { cu, local, remote, ally }) UnityEngine.Object.DestroyImmediate(actor);
            }
        }

        [UnityTest]
        public IEnumerator ActorRollbackRestoresOriginalSceneParentAndPoseWithoutReloadingTheUserScene()
        {
            yield return new EnterPlayMode();
            var original = SceneManager.GetActiveScene();
            var target = SceneManager.CreateScene("Owned final rollback target " + Guid.NewGuid());
            GameObject parent = null;
            try
            {
                parent = new GameObject("Owned QA parent");
                SceneManager.MoveGameObjectToScene(parent, original);
                var actor = new GameObject("Owned QA actor");
                SceneManager.MoveGameObjectToScene(actor, original);
                actor.transform.SetParent(parent.transform, false);
                actor.transform.position = new Vector3(3, 4, 0);
                actor.transform.localScale = new Vector3(2, 2, 1);
                var type = typeof(InitialStageCompositionRoot).Assembly.GetType("TeamHJD.Game.Bootstrap.SceneComposition.FinalBattleActorSnapshot");
                var backup = Activator.CreateInstance(type, new object[] { actor });
                actor.transform.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(actor, target);
                actor.transform.position = new Vector3(100, 200, 0);
                type.GetMethod("Restore").Invoke(backup, null);
                Assert.That(actor.scene, Is.EqualTo(original));
                Assert.That(actor.transform.parent, Is.SameAs(parent.transform));
                Assert.That(Vector3.Distance(actor.transform.position, new Vector3(3, 4, 0)), Is.LessThan(.0001f));
                Assert.That(actor.transform.localScale, Is.EqualTo(new Vector3(2, 2, 1)));
            }
            finally
            {
                SceneManager.SetActiveScene(original);
                if (parent != null) UnityEngine.Object.Destroy(parent);
            }
            yield return SceneManager.UnloadSceneAsync(target);
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator BossHandoffKeepsCombatPoseAndReturnsOnlyTheAllyToTheField()
        {
            yield return new EnterPlayMode();
            var field = SceneManager.GetActiveScene();
            var room = SceneManager.CreateScene("Owned handoff room " + Guid.NewGuid());
            var guest = new GameObject("Guest");
            var ally = new GameObject("Ally");
            var parent = new GameObject("Field actor parent");
            try
            {
                guest.transform.SetParent(parent.transform, false);
                guest.transform.position = new Vector3(3, 4, 0);
                var type = typeof(InitialStageCompositionRoot).Assembly.GetType(
                    "TeamHJD.Game.Bootstrap.SceneComposition.FinalBattleActorSnapshot", true);
                var slot = Activator.CreateInstance(type, new object[] { guest });
                guest.transform.SetParent(null);
                SceneManager.MoveGameObjectToScene(guest, room);
                guest.transform.position = new Vector3(60, 70, 0);

                type.GetMethod("HandOffTo").Invoke(slot, new object[] { ally });
                Assert.That(ally.scene, Is.EqualTo(room));
                Assert.That(ally.transform.position, Is.EqualTo(guest.transform.position));
                type.GetMethod("Restore").Invoke(slot, null);
                Assert.That(guest.scene, Is.EqualTo(room));
                Assert.That(ally.scene, Is.EqualTo(field));
                Assert.That(ally.transform.parent, Is.SameAs(parent.transform));
                Assert.That(ally.transform.position, Is.EqualTo(new Vector3(3, 4, 0)));
            }
            finally
            {
                UnityEngine.Object.Destroy(guest);
                UnityEngine.Object.Destroy(ally);
                UnityEngine.Object.Destroy(parent);
            }
            yield return SceneManager.UnloadSceneAsync(room);
            yield return new ExitPlayMode();
        }

        [UnityTearDown]
        public IEnumerator StopOwnedPlayAfterFailure()
        {
            if (UnityEditor.EditorApplication.isPlaying) yield return new ExitPlayMode();
        }
    }
}
