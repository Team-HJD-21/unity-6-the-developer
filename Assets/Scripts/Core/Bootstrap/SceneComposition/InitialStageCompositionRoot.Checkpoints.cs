// 현재 Host Match에 실제 writer·필수 목록·명시 저장 요청을 조립합니다.
// 범용 API는 저장 시점을 선택하지 않습니다. Stage 진행의 전용 관찰자는 명시 저장을 요청합니다.
// 전체 저장과 일반 이어하기는 필수 항목을 모두 요구하며, 안전장치 복귀는 날씨 항목을 제외합니다.
// API/진단은 이 파일, Feature 원본 캡처와 적용은 각 Feature의 .Checkpoint에 있습니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class InitialStageCompositionRoot
    {
        private MatchCheckpointScope _checkpointScope;
        private bool _restoringCheckpoint;
        /// <summary>현재 Host의 실행 API입니다. Scene/Match 해제 후 이전 참조를 재사용하지 않습니다.</summary>
        public CheckpointService Checkpoints => _checkpointScope?.Service;
        /// <summary>기획이 정한 사건의 관찰자가 저장/복원 의도를 Publish합니다. 범용 저장기는 발동 시점을 결정하지 않습니다.</summary>
        public CheckpointRequestChannel CheckpointRequests => _checkpointScope?.Requests;
        public IReadOnlyList<string> MissingCheckpointParticipants => Checkpoints?.MissingParticipantKeys ?? Array.Empty<string>();

        private void BindCheckpoints()
        {
            if (_checkpointScope != null)
                throw new InvalidOperationException("A checkpoint scope already exists.");
            if (!(_matchHost is AppRoot app))
                return; // 독립 조립 검사에는 App 파일 저장소를 강제하지 않습니다.
            _checkpointScope = CreateFieldCheckpointScope(app, forBossRetry: false);
        }

        // 최종전은 같은 전장의 안전장치만 사용한다. 일반 이어하기의 날씨 저장 계약은 유지한다.
        private MatchCheckpointScope CreateFieldCheckpointScope(AppRoot app, bool forBossRetry)
        {
            var session = _matchSession;
            var coordinator = _coordinator;
            MatchId match = session.Config.MatchId;
            var required = new HashSet<string>(StringComparer.Ordinal)
            {
                "core/random", "world/spatial", "world/region-start", "world/control-unit", "world/field-turrets", "world/enemies", "world/encounter"
            };
            if (!forBossRetry && _weatherSource != null)
                required.Add(WeatherStateKeys.CheckpointSection);
            if (_timeOfDaySource != null)
                required.Add("world/time-of-day");
            AddRequiredPlayerWorldWriters(required);
            required.Add("world/campaign");
            var participants = FindSceneBehaviours().OfType<ICheckpointParticipant>().ToList();
            if (_encounterConsumer is ICheckpointParticipantProvider provider)
                foreach (var writer in provider.GetCheckpointParticipants())
                    if (!participants.Contains(writer))
                        participants.Add(writer);
            if (coordinator.EncounterProduction != null)
            {
                required.Add("world/encounter-production");
                participants.Add(new EncounterProductionCheckpointParticipant(match, coordinator.EncounterProduction));
            }
            required.Add("world/field-time");
            required.Add("world/stage-progress");
            participants.Add(new StageProgressCheckpointParticipant(coordinator.StageProgression));
            participants.Add(new FieldTimeCheckpointParticipant(_matchTime.FieldClock));
            participants.Add(new CampaignCheckpointParticipant(app.CampaignSlot, _recoveryLedger.RunId));
            participants.Add(session.CreateRandomCheckpointParticipant());
            participants.Add(new MatchSpatialCheckpointParticipant(session, _regionBinding.RestoreCheckpoint));
            // 최신 성장은 독립된 저장소에서 유지한다. 안전장치 파일에는 전장 데이터만 담는다.
            if (forBossRetry)
            {
                participants.RemoveAll(p => p.Kind != CheckpointSectionKind.World);
                // 보스전 중 Guest가 나가면 저장 당시의 컴포넌트가 사라집니다.
                // 같은 슬롯의 현재 개체에서만 저장/복원하므로 원래 체크포인트는 다시 쓰지 않습니다.
                for (int i = 0; i < participants.Count; i++)
                    if (participants[i] is Component writer &&
                        writer.GetComponentInParent<PlayerActorIdentity>(true) is { } identity)
                        participants[i] = new BossPlayerWriter(_fieldScope, identity.PlayerId, participants[i]);
            }
            var runtime = new MatchCheckpointRuntime(session, _matchTime,
                () => HasCurrentMatch && _matchSession == session,
                () => coordinator.IsGameplayRunning,
                coordinator.GameplayCancellation,
                BeginCheckpointRestore,
                FinishCheckpointRestore,
                error =>
                {
                    // 기술적 복원 실패를 전투 패배/보상으로 바꾸지 않습니다. 잘못된 월드로 진행을 계속하지 않습니다.
                    _restoringCheckpoint = false;
                    Debug.LogException(error, this);
                    if (!app.TryEndMatch(match))
                        throw new InvalidOperationException("The faulted Match could not be released.", error);
                },
                () => Recovery?.CanCaptureWorld == true && AllowsFieldCheckpointWorld &&
                    (forBossRetry ? BossBattlePhase == StageBossBattlePhase.Preparing : BossBattlePhase == StageBossBattlePhase.Field),
                () => AllowsFieldCheckpointWorld);
            return app.CreateCheckpointScope(runtime, participants, required);
        }

        // 필드와 보스는 각각 저장 범위를 정하고, 참가자마다 같은 Player 월드 원본을 요구합니다.
        private void AddRequiredPlayerWorldWriters(HashSet<string> required)
        {
            for (int slot = 0; slot < _matchSession.Config.Players.Count; slot++)
            {
                string prefix = "world/player/" + slot;
                required.Add(prefix + "/actor");
                required.Add(prefix + "/weapon");
                required.Add(prefix + "/loadout");
                required.Add(prefix + "/movement-effects");
            }
        }

        private sealed class BossPlayerWriter : ICheckpointParticipant
        {
            private readonly MatchFieldSceneScope _field;
            private readonly PlayerId _player;
            public string Key { get; }
            public int Version { get; }
            public CheckpointSectionKind Kind => CheckpointSectionKind.World;
            public int RestoreOrder { get; }

            public BossPlayerWriter(MatchFieldSceneScope field, PlayerId player, ICheckpointParticipant writer)
            {
                _field = field;
                _player = player;
                Key = writer.Key;
                Version = writer.Version;
                RestoreOrder = writer.RestoreOrder;
            }

            private ICheckpointParticipant Current()
            {
                var actor = _field.CaptureActors()[_player];
                return actor.GetComponentsInChildren<MonoBehaviour>(true).OfType<ICheckpointParticipant>()
                    .Single(w => w.Key == Key && w.Kind == Kind && w.Version == Version && w.RestoreOrder == RestoreOrder);
            }

            public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
                => Current().Capture(context, codec);

            public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section,
                ICheckpointPayloadCodec codec) => Current().PrepareRestore(context, section, codec);
        }

        private void BeginCheckpointRestore()
        {
            // 월드를 되감기 전에 현재 성장을 저장합니다. 저장에 실패하면 복원을 시작하지 않습니다.
            FlushGrowthSaves();
            _restoringCheckpoint = true;
        }

        /// <summary>런타임 Feature writer 생성자가 원본 등록 후 호출합니다. 교체/Despawn 시 반환 lease를 해제합니다.</summary>
        public IDisposable RegisterCheckpointParticipant(ICheckpointParticipant participant)
            => _checkpointScope?.Register(participant) ?? throw new InvalidOperationException("No Host checkpoint scope exists.");

        private IDisposable RegisterActorCheckpointScope(PlayerId player, GameObject actor)
        {
            if (_fieldScope == null)
                throw new InvalidOperationException("No authority field scope exists.");
            var leases = new List<IDisposable> { _fieldScope.RegisterActor(player, actor) };
            try
            {
                leases.Add(RegisterRescueActor(player, actor, false));
                if (_checkpointScope != null)
                    foreach (var writer in actor.GetComponentsInChildren<MonoBehaviour>(true).OfType<ICheckpointParticipant>())
                        leases.Add(_checkpointScope.Register(writer));
                return new ActorCheckpointLease(leases);
            }
            catch
            {
                new ActorCheckpointLease(leases).Dispose();
                throw;
            }
        }

        private void FinishCheckpointRestore()
        {
            _regionBinding.RefreshDynamicAfterRestore();
            _restoringCheckpoint = false;
            OnTurretLayoutChanged();
            RefreshDynamicInput();
            (_environmentScope as MatchEnvironmentSceneScope)?.PublishCurrent();
            _nextBattlefieldSampleTime = 0;
            PublishGrowthRestoreWarnings();
            Recovery?.OnWorldRestored();
        }

        private void ReleaseCheckpoints()
        {
            var scope = _checkpointScope;
            _checkpointScope = null;
            _observedFieldCheckpoint = default;
            _restoringCheckpoint = false;
            scope?.Dispose();
        }

        private sealed class ActorCheckpointLease : IDisposable
        {
            private List<IDisposable> _leases;
            public ActorCheckpointLease(List<IDisposable> leases) => _leases = leases;
            public void Dispose()
            {
                var leases = _leases;
                _leases = null;
                if (leases == null)
                    return;
                var errors = new List<Exception>();
                for (int index = leases.Count - 1; index >= 0; index--)
                    try
                    {
                        leases[index].Dispose();
                    }
                    catch (Exception error) { errors.Add(error); }
                if (errors.Count > 0)
                    throw new AggregateException("Player registrations could not all be released.", errors);
            }
        }
    }
}
