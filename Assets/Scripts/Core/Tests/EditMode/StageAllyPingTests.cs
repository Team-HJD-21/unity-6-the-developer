using System.Collections;
using System.Linq;
using System.Threading;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class StageAllyPingTests
    {
        // Player 담당자의 실제 판단과 별개로 출격·핑·필드 시계·해제의 경계를 검사합니다.
        private sealed class Observer : MonoBehaviour, IMissionCompanion, IAllyPingConsumer
        {
            public bool RejectBinding;
            public Transform HubLeader => null;
            public bool IsStageBound { get; private set; }
            public IAllyPingSource Pings { get; private set; }
            public void BindStage(MatchSession session, IMatchTime time, CancellationToken gameplay,
                GameObject player, IInputBlocker input) => IsStageBound = true;
            public void BindAllyPings(IAllyPingSource source)
            {
                Assert.That(IsStageBound, Is.True);
                Pings = source;
                if (RejectBinding) throw new System.InvalidOperationException("test rejection");
            }
            public void StartStageGraph() { }
            public void UnbindStage() => IsStageBound = false;
            public void RestoreHub() => UnbindStage();
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator StageOneHoldsTheLocalPingDuringMapPauseAndClearsItOnDeparture()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            yield return new EnterPlayMode();
            yield return Until(() => Object.FindAnyObjectByType<AppRoot>()?.GameFlow?.Phase == GameFlowPhase.MainMenu);
            var app = Object.FindAnyObjectByType<AppRoot>();
            var hub = app.GameFlow.EnterSpaceshipAsync();
            yield return Until(() => hub.IsCompleted);
            hub.GetAwaiter().GetResult();
            var launch = app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene);
            yield return Until(() => launch.IsCompleted);
            launch.GetAwaiter().GetResult();
            var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            yield return Until(() => stage.TeamPings?.CanPlace == true && !stage.FieldTime.Snapshot.IsPaused);
            var player = stage.LocalPlayerActors.Values.Single();
            var presence = player.GetComponent<PlayerMatchPresence>();
            var observer = new GameObject("Test companion").AddComponent<Observer>();
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(observer.gameObject, stage.gameObject.scene);
            // 핑 연결 실패를 되돌린 뒤 같은 동료를 다시 등록해도 버려진 소스는 살아나지 않습니다.
            observer.RejectBinding = true;
            Assert.Throws<System.InvalidOperationException>(() => stage.BindLocalCompanion(observer));
            var rejected = observer.Pings;
            Assert.That(rejected, Is.Not.Null);
            Assert.That(observer.IsStageBound, Is.False);
            observer.RejectBinding = false;
            stage.BindLocalCompanion(observer);
            var source = observer.Pings;
            Assert.That(source, Is.Not.Null);
            Assert.That(source.Revision, Is.Zero);
            Vector2 point = player.transform.position;
            using (var map = app.TryPauseMatchFromTacticalMap())
            {
                yield return Until(() => stage.FieldTime.Snapshot.IsPaused);
                Assert.That(stage.TeamPings.TrySend(point, TeamPingKind.Defend), Is.True);
                Assert.That(source.Revision, Is.EqualTo(1));
                Assert.That(source.TryRead(out _), Is.False);
                yield return Until(() => !stage.TeamPings.TryLatest(false, out _, out _));
                Assert.That(source.TryRead(out _), Is.False);
            }
            yield return Until(() => !stage.FieldTime.Snapshot.IsPaused);
            Assert.That(source.TryRead(out var hint), Is.True);
            Assert.That(rejected.Revision, Is.Zero);
            Assert.That(rejected.TryRead(out _), Is.False);
            Assert.That(hint.Kind, Is.EqualTo(AllyPingKind.Defend));
            Assert.That(hint.Position, Is.EqualTo(new BattlefieldPoint(point.x, point.y)));
            // 같은 프레임에 복귀해도 이전 전장의 요청을 재사용하지 않아야 합니다.
            Assert.That(presence.TryReportLocation(MatchPlayerLocation.Spaceship), Is.EqualTo(MatchPresenceReportStatus.Accepted));
            Assert.That(presence.TryReportLocation(MatchPlayerLocation.Field), Is.EqualTo(MatchPresenceReportStatus.Accepted));
            Assert.That(source.TryRead(out _), Is.False);
            var back = app.GameFlow.ReturnToSpaceshipAsync();
            yield return Until(() => back.IsCompleted);
            back.GetAwaiter().GetResult();
            Assert.That(source.TryRead(out _), Is.False);
        }

        private static IEnumerator Until(System.Func<bool> ready)
        {
            float deadline = Time.realtimeSinceStartup + 60;
            while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(ready(), Is.True, "씬 전환 또는 필드 시계 대기 시간 초과");
        }
    }
}
