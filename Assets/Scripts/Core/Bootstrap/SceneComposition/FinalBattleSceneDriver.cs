// Core의 기본 최종 Scene 조립부입니다. 실제 참가자를 배치하고 Enemy 보스 원본·선택적 연출을 준비합니다.
// 저장/NGO Scene 로드·실패 참가자 원복은 Root가 맡고, 이 클래스는 자기 보스/연출/카메라만 정리합니다.
using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using Unity.Netcode;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    [DisallowMultipleComponent]
    public sealed class FinalBattleSceneDriver : MonoBehaviour, IFinalBattleSceneDriver
    {
        [SerializeField, Tooltip("Build Settings의 실제 최종 Boss Scene 전체 경로입니다.")]
        private string scenePath;
        [SerializeField, Tooltip("보스전 동안만 정지할 Field의 NavMesh Surface입니다. 물리·그림은 같은 Scene에서 자동 보류합니다.")]
        private Behaviour[] fieldNavigationSources = Array.Empty<Behaviour>();
        private readonly List<Action> _restoreWorld = new();
        private IFinalBattleBossSource _boss;
        private PlayableDirector _intro;
        private DirectorUpdateMode _originalUpdateMode;
        private IDisposable _view;
        private bool _prepared;
        public string ScenePath => scenePath;

        /// <summary>Root가 Scene 로드와 전환 범위 준비 뒤 호출합니다. 실제 도착점·보스 준비와 선택적 Timeline 종료를 기다립니다.</summary>
        public async Task<FinalBattleSceneReady> PrepareAsync(InitialStageCompositionRoot stage, CancellationToken cancellation)
        {
            if (stage == null || !stage.CanPrepareFinalBossScene || _prepared ||
                stage.MatchCoordinator?.IsGameplayRunning != true)
                throw new InvalidOperationException("준비된 현재 Host의 최종 진입 범위가 필요합니다.");
            cancellation.ThrowIfCancellationRequested();
            var destination = SceneManager.GetSceneByPath(scenePath);
            if (!destination.IsValid() || !destination.isLoaded || destination == stage.gameObject.scene)
                throw new InvalidOperationException("실제로 로드된 별도 Boss Scene이 필요합니다.");
            var actors = stage.FinalBattleParty.ToArray();
            var layout = RequireLayout(destination, actors.Length);
            if (layout.bossSource == null || !layout.bossSource.isActiveAndEnabled ||
                layout.bossSource.gameObject.scene != destination || !(layout.bossSource is IFinalBattleBossSource source))
                throw new InvalidOperationException("같은 Boss Scene의 실제 IFinalBattleBossSource가 필요합니다.");
            if (!float.IsFinite(layout.cameraBlendSeconds) || layout.cameraBlendSeconds < 0 ||
                (layout.intro != null && layout.intro.gameObject.scene != destination) ||
                (layout.introView != null && layout.introView.gameObject.scene != destination))
                throw new InvalidOperationException("연출·시점은 같은 Boss Scene과 유효한 배속/블렌딩 설정을 사용해야 합니다.");
            // NGO Scene 이동을 따르지 않는 원격 개체를 도착 완료라고 보고하지 않습니다.
            foreach (var pair in actors)
                if (pair.Value.TryGetComponent<NetworkObject>(out var network) && network.IsSpawned && !network.SceneMigrationSynchronization)
                    throw new InvalidOperationException("참가자 NetworkObject의 SceneMigrationSynchronization이 필요합니다.");

            _prepared = true;
            _boss = source;
            try
            {
                for (int index = 0; index < actors.Length; index++)
                    MoveToStart(actors[index].Value, layout.playerStarts[index]);
                Physics2D.SyncTransforms();
                SuspendFieldPresentation(stage.gameObject.scene, destination);
                var identity = source.PrepareFinalBoss(stage.MatchTime, stage.MatchCoordinator.GameplayCancellation);
                if (identity.IsEmpty) throw new InvalidOperationException("실제 보스 생성 ID가 없습니다.");
                SnapLocalCamera();
                if (layout.intro != null)
                {
                    _intro = layout.intro;
                    _originalUpdateMode = _intro.timeUpdateMode;
                    if (!double.IsFinite(_intro.duration) || _intro.duration <= 0 || _intro.extrapolationMode == DirectorWrapMode.Loop)
                        throw new InvalidOperationException("도입 Timeline은 유한한 길이의 단발 연출이어야 합니다.");
                    if (layout.introView != null)
                    {
                        if (CameraManager.Current == null) throw new InvalidOperationException("연출을 표시할 현재 로컬 Camera가 없습니다.");
                        _view = CameraManager.Current.PushView(layout.introView, layout.cameraBlendSeconds);
                    }
                    _intro.timeUpdateMode = DirectorUpdateMode.UnscaledGameTime;
                    _intro.time = 0;
                    _intro.Play();
                    while (_intro != null && _intro.state == PlayState.Playing)
                    { cancellation.ThrowIfCancellationRequested(); await Task.Yield(); }
                }
                cancellation.ThrowIfCancellationRequested();
                ReleasePresentation();
                return new FinalBattleSceneReady(stage.MatchTime.Snapshot.MatchId, identity, actors.Select(p => p.Key));
            }
            catch { StopMatch(); throw; }
        }

        private static FinalBattleSceneLayout RequireLayout(Scene destination, int count)
        {
            if (!destination.IsValid() || !destination.isLoaded || count < 1)
                throw new InvalidOperationException("로드된 보스방과 출격 참가자가 필요합니다.");
            var layouts = destination.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FinalBattleSceneLayout>(true)).ToArray();
            if (layouts.Length != 1 || !layouts[0].isActiveAndEnabled)
                throw new InvalidOperationException("Boss Scene에는 활성 FinalBattleSceneLayout 하나가 필요합니다.");
            var layout = layouts[0];
            if (layout.playerStarts == null || layout.playerStarts.Length < count ||
                layout.playerStarts.Take(count).Any(p => p == null || !p.gameObject.activeInHierarchy ||
                    p.gameObject.scene != destination) ||
                layout.playerStarts.Take(count).Select(p => (Vector2)p.position).Distinct().Count() != count)
                throw new InvalidOperationException("각 참가자는 서로 다른 유효한 보스방 도착점이 필요합니다.");
            return layout;
        }

        private static void MoveToStart(GameObject actor, Transform start)
        {
            actor.transform.SetParent(null, true);
            SceneManager.MoveGameObjectToScene(actor, start.gameObject.scene);
            actor.transform.SetPositionAndRotation(start.position, start.rotation);
            if (actor.TryGetComponent<Rigidbody2D>(out var body))
            {
                body.position = start.position;
                body.rotation = start.eulerAngles.z;
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0;
            }
        }

        // Client의 로컬 개체는 Host의 권위 개체와 별개입니다. 보스 생성과 전투 판정은 Host만 수행합니다.
        internal FinalBattleActorSnapshot EnterReplica(GameObject actor, int slot, int count, NetworkObject boss)
        {
            var destination = SceneManager.GetSceneByPath(scenePath);
            var layout = RequireLayout(destination, count);
            if (_prepared || actor == null || !actor.activeInHierarchy || actor.scene != gameObject.scene ||
                destination == gameObject.scene || slot < 0 || slot >= count)
                throw new InvalidOperationException("현재 Field에 있는 로컬 참가자와 출격 슬롯이 필요합니다.");
            var snapshot = new FinalBattleActorSnapshot(actor);
            _prepared = true;
            try
            {
                // NGO의 동적 복제본은 아직 활성 씬인 Field에 생성될 수 있다.
                // Host가 지목한 루트만 옮겨야 필드 보류가 보스의 렌더러와 충돌체를 끄지 않는다.
                if (boss == null || !boss.IsSpawned || boss.InScenePlaced || boss.transform.parent != null ||
                    (boss.gameObject.scene != destination && boss.gameObject.scene != gameObject.scene))
                    throw new InvalidOperationException("이번 입장의 최종 보스 복제본이 필요합니다.");
                if (boss.gameObject.scene != destination)
                    SceneManager.MoveGameObjectToScene(boss.gameObject, destination);
                MoveToStart(actor, layout.playerStarts[slot]);
                Physics2D.SyncTransforms();
                SuspendFieldPresentation(gameObject.scene, destination);
                SnapLocalCamera();
                return snapshot;
            }
            catch { RestoreReplica(snapshot); throw; }
        }

        internal void RestoreReplica(FinalBattleActorSnapshot snapshot)
        {
            StopMatch();
            snapshot.Restore();
            Physics2D.SyncTransforms();
            SnapLocalCamera();
        }

        /// <summary>Core가 참가자를 Field로 원복하기 전에 소유한 Enemy/연출만 정리합니다.</summary>
        public Task RollbackAsync(CancellationToken cancellation)
        { StopMatch(); cancellation.ThrowIfCancellationRequested(); return Task.CompletedTask; }

        /// <summary>Match 종료/실패에서 반복 호출할 수 있습니다. Scene 해제·참가자 이동은 Root만 수행합니다.</summary>
        public void StopMatch()
        {
            try { ReleasePresentation(); }
            finally
            {
                var boss = _boss;
                _boss = null; _prepared = false;
                try { boss?.ReleaseFinalBoss(); }
                finally
                {
                    for (int i = _restoreWorld.Count - 1; i >= 0; i--) _restoreWorld[i]();
                    _restoreWorld.Clear();
                }
            }
        }

        private void SuspendFieldPresentation(UnityEngine.SceneManagement.Scene field, UnityEngine.SceneManagement.Scene arena)
        {
            // 두 Additive 맵의 좌표가 겹쳐도 옛 Field의 충돌체/NavMesh가 새 전투에 섞이면 안 됩니다.
            foreach (var root in field.GetRootGameObjects())
            {
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    if (renderer.enabled) { renderer.enabled = false; _restoreWorld.Add(() => { if (renderer != null) renderer.enabled = true; }); }
                foreach (var collider in root.GetComponentsInChildren<Collider2D>(true))
                    if (collider.enabled) { collider.enabled = false; _restoreWorld.Add(() => { if (collider != null) collider.enabled = true; }); }
            }
            foreach (var navigation in fieldNavigationSources)
                if (navigation != null && navigation.enabled)
                { navigation.enabled = false; _restoreWorld.Add(() => { if (navigation != null) navigation.enabled = true; }); }
            // 출력은 기존 Player CameraManager 하나를 유지합니다.
            foreach (var root in arena.GetRootGameObjects())
            {
                foreach (var camera in root.GetComponentsInChildren<Camera>(true))
                    if (camera.enabled) { camera.enabled = false; _restoreWorld.Add(() => { if (camera != null) camera.enabled = true; }); }
                foreach (var listener in root.GetComponentsInChildren<AudioListener>(true))
                    if (listener.enabled) { listener.enabled = false; _restoreWorld.Add(() => { if (listener != null) listener.enabled = true; }); }
            }
        }

        private void ReleasePresentation()
        {
            try
            {
                if (_intro != null) { _intro.Stop(); _intro.timeUpdateMode = _originalUpdateMode; }
            }
            finally { _intro = null; _view?.Dispose(); _view = null; SnapLocalCamera(); }
        }

        private static void SnapLocalCamera()
        {
            var output = CameraManager.Current?.OutputCamera;
            if (output != null && output.TryGetComponent<MatchCameraFollow>(out var follow)) follow.SnapToTarget();
        }
    }
}
