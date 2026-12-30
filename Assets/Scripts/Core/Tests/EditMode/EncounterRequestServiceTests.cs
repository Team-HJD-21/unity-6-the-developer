// 정식 Encounter 요청의 이벤트 편성·위치 지정, 최신 Snapshot·권한·중복 및 부분 실행 실패를 검증합니다.
using System;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class EncounterRequestServiceTests
    {
        private static readonly MatchId Match = new MatchId("match");
        private static readonly PlayerId Host = new PlayerId("host");
        private static EncounterRequest Request(Guid? id = null, int budget = 10, PlayerId? issuer = null, MatchId? match = null)
            => new EncounterRequest(new MatchRequestContext(match ?? Match, id ?? Guid.NewGuid(), issuer ?? Host),
                new DefinitionId("Normal"), budget, EncounterRequestSource.DebugWindow);
        private sealed class Executor : IEncounterExecutor
        {
            public int Calls;
            public bool Throws;
            public Func<EncounterRequest, EncounterRequestResult> Reentrant;
            public BattlefieldSpatialSnapshot LastSnapshot;
            public EncounterRequestResult Execute(EncounterRequest request, BattlefieldSpatialSnapshot snapshot, long executionSequence)
            {
                Calls++; LastSnapshot = snapshot;
                Reentrant?.Invoke(request);
                if (Throws) throw new InvalidOperationException("Partial side effect may already exist");
                return new EncounterRequestResult(request.Context.RequestId, executionSequence, snapshot.Revision,
                    EncounterRequestStatus.PartialSpawn, 10, 3);
            }
        }
        private static BattlefieldSpatialRuntime Spatial() => new BattlefieldSpatialRuntime(Match, BattlefieldSpatialInput.Empty,
            BattlefieldDynamicSpatialInput.Empty, BattlefieldGridConfiguration.Default);

        /// <summary>위치를 자동 선정해도 지정한 분대와 세트 수를 유지하고 같은 요청 ID로 출처만 바꾸면 재실행을 거부합니다.</summary>
        [Test]
        public void EventWithAutomaticOrigin_PreservesPresetAndRejectsSourceConflict()
        {
            using var spatial = Spatial();
            var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, p => p == Host, executor);
            var context = new MatchRequestContext(Match, Guid.NewGuid(), Host);
            var preset = new DefinitionId("EventSquad");
            var eventId = Guid.NewGuid();
            var request = EncounterRequest.ForEvent(context, preset, 2, EncounterSpawnOrigin.Automatic, eventId,
                EncounterRequestSource.StageProgression);

            Assert.That(request.Source, Is.EqualTo(EncounterRequestSource.StageProgression));
            Assert.That(request.Origin.Kind, Is.EqualTo(SpawnOriginKind.Automatic));
            Assert.That(request.UsesAutomaticComposition, Is.False);
            Assert.That(request.PresetId, Is.EqualTo(preset));
            Assert.That(request.EventPresetSetCount, Is.EqualTo(2));
            Assert.That(request.CauseEventId, Is.EqualTo(eventId));
            Assert.That(service.Submit(request, Host).HasSpawned, Is.True);
            Assert.That(service.Submit(request, Host).IsReplay, Is.True);

            var otherSource = EncounterRequest.ForEvent(context, preset, 2, EncounterSpawnOrigin.Automatic, eventId);
            Assert.That(service.Submit(otherSource, Host).Status, Is.EqualTo(EncounterRequestStatus.RequestConflict));
            Assert.That(executor.Calls, Is.EqualTo(1));
        }

        /// <summary>기존 야간 기습처럼 출처를 생략하면 상황 이벤트로 분류하고 지정 위치를 보존합니다.</summary>
        [Test]
        public void EventWithExplicitOrigin_DefaultsToSituationEvent()
        {
            var context = new MatchRequestContext(Match, Guid.NewGuid(), Host);
            var origin = EncounterSpawnOrigin.AtPoint(new DefinitionId("AmbushPoint"));
            var request = EncounterRequest.ForEvent(context, new DefinitionId("AssassinSquad"), 1, origin, Guid.NewGuid());

            Assert.That(request.Source, Is.EqualTo(EncounterRequestSource.SituationEvent));
            Assert.That(request.Origin, Is.SameAs(origin));
        }

        /// <summary>일반 생산을 이벤트로 제출하거나 위치 누락과 지연 생성을 자동 위치로 대체할 수 없어야 합니다.</summary>
        [Test]
        public void EventRequest_RejectsInvalidSourceOriginCountAndCause()
        {
            var context = new MatchRequestContext(Match, Guid.NewGuid(), Host);
            var preset = new DefinitionId("EventSquad");
            var eventId = Guid.NewGuid();
            var automatic = EncounterSpawnOrigin.Automatic;
            var delayed = EncounterSpawnOrigin.AtWorld(new SpawnArea(new BattlefieldPoint(0, 0), 1, 1), SpawnDeliveryMode.AirDrop);

            Assert.Throws<ArgumentOutOfRangeException>(() => EncounterRequest.ForEvent(context, preset, 1, automatic,
                eventId, EncounterRequestSource.MatchProduction));
            Assert.Throws<ArgumentException>(() => EncounterRequest.ForEvent(context, preset, 1, null, eventId));
            Assert.Throws<ArgumentException>(() => EncounterRequest.ForEvent(context, preset, 1, delayed, eventId));
            Assert.Throws<ArgumentOutOfRangeException>(() => EncounterRequest.ForEvent(context, preset, 0, automatic, eventId));
            Assert.Throws<ArgumentException>(() => EncounterRequest.ForEvent(context, preset, 1, automatic, Guid.Empty));
        }

        [Test]
        public void AutomaticComposition_UsesTheSameAuthorityAndReplayLedger()
        {
            using var spatial = Spatial(); var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, p => p == Host, executor);
            var request = EncounterRequest.Automatic(new MatchRequestContext(Match, Guid.NewGuid(), Host),
                10, EncounterRequestSource.RuntimeUI);
            Assert.That(request.UsesAutomaticComposition, Is.True);
            Assert.That(request.PresetId.IsEmpty, Is.True);
            Assert.That(service.Submit(request, Host).HasSpawned, Is.True);
            Assert.That(service.Submit(request, Host).IsReplay, Is.True);
            Assert.That(service.Submit(Request(request.Context.RequestId), Host).Status,
                Is.EqualTo(EncounterRequestStatus.RequestConflict));
            Assert.That(executor.Calls, Is.EqualTo(1));
        }

        [Test]
        public void AutomaticComposition_CannotBypassTheVerifiedIssuer()
        {
            using var spatial = Spatial(); var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, p => p == Host, executor);
            var request = EncounterRequest.Automatic(new MatchRequestContext(Match, Guid.NewGuid(), Host),
                10, EncounterRequestSource.RuntimeUI);
            Assert.That(service.Submit(request, new PlayerId("forged")).Status, Is.EqualTo(EncounterRequestStatus.Unauthorized));
            Assert.That(executor.Calls, Is.Zero);
        }

        [Test]
        public void UsesLatestSnapshot_AndCachesPartialResultWithoutExecutingAgain()
        {
            using var spatial = Spatial();
            var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, id => id == Host, executor);
            spatial.UpdateDynamicInput(BattlefieldDynamicSpatialInput.Empty);
            EncounterRequest request = Request();
            EncounterRequestResult first = service.Submit(request, Host), replay = service.Submit(request, Host);
            Assert.That(first.Status, Is.EqualTo(EncounterRequestStatus.PartialSpawn));
            Assert.That(first.SpawnedCount, Is.EqualTo(3));
            Assert.That(executor.LastSnapshot, Is.SameAs(spatial.Snapshot));
            Assert.That(replay.IsReplay, Is.True);
            Assert.That(replay.ExecutionSequence, Is.EqualTo(first.ExecutionSequence));
            Assert.That(executor.Calls, Is.EqualTo(1));
            Assert.That(service.Submit(Request(request.Context.RequestId, 20), Host).Status, Is.EqualTo(EncounterRequestStatus.RequestConflict));
        }
        [Test]
        public void RejectsForgedIssuerUnknownParticipantAndOtherMatchBeforeExecuting()
        {
            using var spatial = Spatial(); var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, id => id == Host, executor);
            Assert.That(service.Submit(Request(), new PlayerId("intruder")).Status, Is.EqualTo(EncounterRequestStatus.Unauthorized));
            Assert.That(service.Submit(Request(issuer: new PlayerId("intruder")), new PlayerId("intruder")).Status, Is.EqualTo(EncounterRequestStatus.Unauthorized));
            Assert.That(service.Submit(Request(match: new MatchId("old")), Host).Status, Is.EqualTo(EncounterRequestStatus.DifferentMatch));
            Assert.That(executor.Calls, Is.Zero);
        }
        [Test]
        public void MissingAuthorityOrDisposedProviderDoesNotExecute()
        {
            using var spatial = Spatial(); var executor = new Executor(); bool authority = false;
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => authority, _ => true, executor);
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.Unauthorized));
            authority = true; spatial.Dispose();
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.MatchUnavailable));
            service.Dispose();
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.MatchUnavailable));
            Assert.That(executor.Calls, Is.Zero);
        }
        [Test]
        public void ExceptionsAreFinal_NoAutomaticRetryAfterPossiblePartialSideEffects()
        {
            using var spatial = Spatial(); var executor = new Executor { Throws = true };
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, _ => true, executor);
            var request = Request();
            Assert.That(service.Submit(request, Host).Status, Is.EqualTo(EncounterRequestStatus.ExecutionFailed));
            Assert.That(service.Submit(request, Host).IsReplay, Is.True);
            Assert.That(executor.Calls, Is.EqualTo(1));
        }
        [Test]
        public void ReentrantDuplicateIsInProgress_AndCapacityDoesNotEvictExecutionHistory()
        {
            using var spatial = Spatial(); var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, _ => true, executor, 1);
            executor.Reentrant = request =>
            {
                var result = service.Submit(request, Host);
                Assert.That(result.Status, Is.EqualTo(EncounterRequestStatus.InProgress));
                return result;
            };
            var first = Request();
            service.Submit(first, Host);
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.CapacityExceeded));
            Assert.That(service.Submit(first, Host).IsReplay, Is.True);
            Assert.That(executor.Calls, Is.EqualTo(1));
        }
        [Test]
        public void DisposalInsideExecutorDoesNotAccessDisposedLedger()
        {
            using var spatial = Spatial(); var executor = new Executor();
            using var service = new EncounterRequestService(Match, () => spatial.Snapshot, () => true, _ => true, executor);
            executor.Reentrant = _ => { service.Dispose(); return null; };
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.PartialSpawn));
            Assert.That(service.Submit(Request(), Host).Status, Is.EqualTo(EncounterRequestStatus.MatchUnavailable));
        }
    }
}
