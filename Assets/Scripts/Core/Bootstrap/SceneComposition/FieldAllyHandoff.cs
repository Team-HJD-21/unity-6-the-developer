using System;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>팀의 Ally 프리팹을 기존 전장에 연결하는 조립 경계입니다.</summary>
    public interface IFieldAllyProfile
    {
        GameObject Prefab { get; }
        bool Supports(GameObject actor);
        // 현재 설치물을 그대로 넘기는 스킬은 체크포인트 복제로 같은 ID를 다시 만들지 않습니다.
        bool TransfersDirectly(ICheckpointParticipant writer);
        void Bind(GameObject actor, InitialStageCompositionRoot stage, Transform guard);
        (IMissionCompanion Companion, Action RestoreLiveState) Prepare(GameObject guest, GameObject actor);
    }

    /// <summary>Host가 보유한 한 슬롯의 상태만 인계합니다. 프로필이나 전장 저장 파일에는 접근하지 않습니다.</summary>
    internal sealed class FieldAllyHandoff : IDisposable
    {
        private readonly BinaryCheckpointPayloadCodec _codec = new();
        private CheckpointRestoreContext _transfer;

        private readonly MatchPlayerActorScope _actors;
        private readonly IMissionCompanion _companion;
        private Action _restoreLiveState;
        private IDisposable _registration;

        public FieldAllyHandoff(GameObject source, NetworkMatchDescriptor descriptor,
            InitialStageCompositionRoot scene, ulong hostConnection)
        {
            var config = descriptor.Config;
            var clock = scene.MatchTime;
            var context = new CheckpointCaptureContext(config, clock.ElapsedSeconds, clock.Snapshot.Epoch);
            var profile = Resources.Load<ScriptableObject>("Core/FieldAlly") as IFieldAllyProfile ??
                throw new InvalidOperationException("Missing Core/FieldAlly profile.");
            var sections = source.GetComponentsInChildren<MonoBehaviour>(true).OfType<ICheckpointParticipant>()
                .Where(writer => !profile.TransfersDirectly(writer))
                .Select(writer => writer.Capture(context, _codec)).ToArray();
            if (sections.Length == 0)
                throw new InvalidOperationException("The Guest has no transferable actor state.");

            var state = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, config.MatchId, config.StageId,
                config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, context.GameSeconds,
                config.Players.Count, sections);
            _transfer = new CheckpointRestoreContext(context, state, CheckpointRestorePolicy.Default);
            _actors = scene.SpawnRemoteAuthorityPlayers(descriptor, hostConnection, profile.Prefab);
            try
            {
                (_companion, _restoreLiveState) = profile.Prepare(source, _actors.Actors.Values.Single());
            }
            catch
            {
                _actors.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { if (_companion.IsStageBound) _companion.UnbindStage(); }
            finally
            {
                try { _registration?.Dispose(); }
                finally { _actors.Dispose(); }
            }
        }

        // 신규 actor에만 적용하므로 실패하면 해당 인스턴스를 폐기하고 기존 actor의 등록을 되돌립니다.
        public GameObject Register(InitialStageNetworkBinding binding, PlayerId playerId,
            InitialStageCompositionRoot scene, GameObject previous)
        {
            var state = _transfer.Target;
            var target = _actors.Actors[playerId];
            _registration = binding.RegisterAuthorityPlayerActor(state.SourceMatchId, playerId, target);
            // 등록은 Stage에서, 동행자 연결은 Host와 같은 씬에서 한다. 복원 성공 전까지 기존 보스 슬롯을 유지한다.
            if (previous.scene != target.scene)
            {
                if (!scene.IsCurrentBossActor(playerId, previous))
                    throw new InvalidOperationException("Only the current boss participant can transfer between scenes.");
                target.transform.SetParent(null, true);
                SceneManager.MoveGameObjectToScene(target, previous.scene);
            }
            scene.BindStageCompanion(_companion);
            var writers = target.GetComponentsInChildren<MonoBehaviour>(true).OfType<ICheckpointParticipant>()
                .ToDictionary(writer => writer.Key);
            foreach (var section in state.Sections.OrderBy(item => writers[item.Key].RestoreOrder))
            {
                using var step = writers[section.Key].PrepareRestore(_transfer, section, _codec);
                step.Apply();
            }
            _transfer = null; // 인계용 사본을 매치가 끝날 때까지 보관하지 않습니다.
            return target;
        }

        // 등록과 상태 복원이 끝나고 보스전에서는 슬롯까지 교체된 뒤 행동을 시작합니다.
        internal void Activate()
        {
            _companion.StartStageGraph();
            // 연결이 실패한 경우 원래 소유자에게 설치물과 잔탄을 그대로 남겨 둡니다.
            _restoreLiveState();
            _restoreLiveState = null;
        }
    }
}
