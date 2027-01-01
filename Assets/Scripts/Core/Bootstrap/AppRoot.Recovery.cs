// Scene을 교체해도 같은 Mission의 복귀 식별자를 유지합니다. HP나 복원 내용을 직접 수정하지 않습니다.
// 실제 writer/디스크 완료와 새 Scene의 준비 장벽을 통과한 뒤에만 복귀 성공으로 처리합니다.
// 체크포인트로 복귀할 때 기존 씬이 해제되어도 같은 실패를 재시도하는 동안 날씨와 추첨 순서를 유지합니다.
using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot
    {
        private InitialStageCompositionRoot _activeMission;
        private MissionEntryKind _missionEntry = MissionEntryKind.NewMission;
        private Guid _expectedMissionRun;
        private Guid _expectedRecoveryFailure;
        private string _recoveryScene;
        private CheckpointSlot _recoveryCheckpoint;
        private Guid _recoveryCheckpointId;
        // 같은 실패의 첫 캡처를 보관합니다. 복귀 기록 저장 전에 이어하기가 취소되면 재시도에 사용합니다.
        private RecoveryWeatherSnapshot _recoveryWeather;
        // 날씨가 없는 전장과 캡처 오류를 구별합니다. 해제된 씬을 참조하지 않도록 오류 설명만 유지합니다.
        private string _recoveryWeatherCaptureError;
        private Guid _recoveryAttempt;
        /// <summary>현재 복귀 시도의 기술 오류입니다. 사용자 화면은 짧게 안내하고 원문은 진단/인계에 사용합니다.</summary>
        public string LastMissionRecoveryError { get; private set; }
        /// <summary>같은 실패를 재시도할 수 있는지 표시합니다. 실제 저장 유효성은 실행할 때 다시 검사합니다.</summary>
        public bool CanRetryMissionRecovery => _recoveryAttempt == Guid.Empty &&
            (_activeMission != null
                ? !_activeMission.IsRecovering && _activeMission.Recovery?.IsRecoveryPending == true &&
                  _activeMission.Recovery.Ledger.PendingFailure != Guid.Empty
                : !string.IsNullOrEmpty(_recoveryScene) && _expectedRecoveryFailure != Guid.Empty);

        public bool CanUseMissionSafety => _recoveryAttempt == Guid.Empty && _activeMission != null &&
            !_activeMission.IsRecovering && _activeMission.Recovery?.IsAwaitingSafetyChoice == true &&
            _activeMission.Recovery.RemainingSafetyUses > 0 && string.IsNullOrEmpty(GetSceneTravelRestriction());

        /// <summary>선택 대기 중 Host가 처음 사용을 확정합니다. 기술 오류 재시도와 구분합니다.</summary>
        public async Task UseMissionSafetyAsync()
        {
            ThrowIfUnavailable();
            if (!CanUseMissionSafety) throw new InvalidOperationException("No authority safety choice is available.");
            await _activeMission.UseSafetyAsync();
            if (LastMissionRecoveryError != null) throw new InvalidOperationException(LastMissionRecoveryError);
        }

        internal void PrepareMissionEntry(MissionEntryKind entry)
        {
            _missionEntry = entry;
            if (entry != MissionEntryKind.Retry) _recoveryAttempt = Guid.Empty;
            // 이어하기를 시작한 시점에는 아직 기존 복귀가 완료되지 않았으므로 재시도 기록을 유지합니다.
            if (entry == MissionEntryKind.NewMission) CompleteMissionRecovery();
        }
        internal void BindMissionRecovery(InitialStageCompositionRoot scene, MissionRecoveryLedger ledger)
        {
            if (_activeMission != null && _activeMission != scene)
                throw new InvalidOperationException("Release the previous Mission before binding recovery.");
            if (_missionEntry == MissionEntryKind.NewMission) ledger.BeginNewMission();
            else
            {
                // 일반 이어하기는 읽은 슬롯의 실행 ID를 검사합니다. 보류된 안전장치의 실행과 실패 ID는 재시도에만 사용합니다.
                bool retry = _missionEntry == MissionEntryKind.Retry;
                Guid run = retry ? _expectedMissionRun : _checkpointArrival?.RunId ?? Guid.Empty;
                if (ledger.IsEnded || run == Guid.Empty || ledger.RunId != run ||
                    (retry && ledger.PendingFailure != _expectedRecoveryFailure))
                    throw new InvalidOperationException("The durable recovery ledger does not match this Mission arrival.");
            }
            _activeMission = scene;
        }
        internal void UnbindMissionRecovery(InitialStageCompositionRoot scene)
        {
            // 날씨 복사에 실패해도 기존 씬에서는 재시도할 수 있습니다. 원본까지 사라질 때만 재진입 경로를 닫습니다.
            if (_activeMission == scene && _recoveryWeatherCaptureError != null)
            {
                _recoveryScene = null;
                LastMissionRecoveryError = "안전장치 재진입에 필요한 날씨를 보관하지 못했습니다. " + _recoveryWeatherCaptureError;
                ClearRecoveryWeather();
            }
            if (_activeMission == scene) _activeMission = null;
        }
        private void ClearRecoveryWeather()
        {
            _recoveryWeather = null;
            _recoveryWeatherCaptureError = null;
        }
        /// <summary>안전장치를 차감한 직후 첫 비동기 작업 전에 호출합니다. 같은 실패의 기술 재시도는 최초 날씨를 덮어쓰지 않습니다.</summary>
        internal void RememberMissionRecovery(string scene, MissionRecoveryLedger ledger)
        {
            if (_expectedMissionRun != ledger.RunId || _expectedRecoveryFailure != ledger.PendingFailure ||
                _recoveryScene != scene || _recoveryCheckpointId != ledger.LastCheckpointId)
                ClearRecoveryWeather();
            _recoveryScene = scene; _expectedMissionRun = ledger.RunId; _expectedRecoveryFailure = ledger.PendingFailure;
            _recoveryCheckpoint = ledger.LastCheckpoint; _recoveryCheckpointId = ledger.LastCheckpointId;
            // 첫 저장 전에는 전장을 처음부터 시작하므로 이어받을 체크포인트가 없습니다.
            if (_recoveryCheckpoint.IsEmpty || _activeMission == null || _recoveryWeather != null) return;
            try
            {
                _recoveryWeather = _activeMission.CaptureRecoveryWeather(Services.CheckpointPayloads);
                if (_recoveryWeather != null) _recoveryWeatherCaptureError = null;
            }
            catch (Exception error)
            {
                // 같은 씬에서는 실제 날씨를 그대로 사용합니다. 복귀 전에 씬이 해제될 경우에만 이 원인을 알립니다.
                _recoveryWeatherCaptureError = error.Message;
            }
        }
        internal void ReportMissionRecoveryError(Guid failure, Exception error)
        {
            if (_expectedRecoveryFailure == failure) LastMissionRecoveryError = error.Message;
        }

        /// <summary>씬에서 저장을 마친 복귀만 닫습니다. 다른 슬롯을 불러오는 중이면 원래 임무의 재시도 정보를 보존합니다.</summary>
        /// <param name="run">복귀 완료 기록을 저장한 임무의 실행 ID입니다.</param>
        /// <param name="failure">차감 확정 전에 보관한 실패 ID입니다.</param>
        internal void CompleteMissionRecovery(Guid run, Guid failure)
        {
            if (_expectedMissionRun == run && _expectedRecoveryFailure == failure)
                CompleteMissionRecovery();
        }

        internal void CompleteMissionRecovery()
        {
            _recoveryScene = null; _expectedMissionRun = Guid.Empty; _expectedRecoveryFailure = Guid.Empty;
            LastMissionRecoveryError = null;
            _recoveryCheckpoint = default; _recoveryCheckpointId = Guid.Empty;
            ClearRecoveryWeather();
        }
        internal async Task RetryMissionForRecoveryAsync(string scene, Guid run, Guid failure)
        {
            ThrowIfUnavailable();
            if (run == Guid.Empty || failure == Guid.Empty) throw new ArgumentException("Retry only an identified failure.");
            _expectedMissionRun = run; _expectedRecoveryFailure = failure; _recoveryScene = scene;
            PrepareMissionEntry(MissionEntryKind.Retry);
            Guid attempt = _recoveryAttempt = Guid.NewGuid();
            LastMissionRecoveryError = null;
            CheckpointArrival arrival = null;
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            lifetime.CancelAfter(TimeSpan.FromSeconds(30));
            // 이 Task의 수명은 App입니다. 이전 Scene의 gameplay 토큰으로 자기 전환을 취소하지 않습니다.
            try
            {
                if (!_recoveryCheckpoint.IsEmpty)
                {
                    if (_checkpointArrival != null) throw new InvalidOperationException("Another checkpoint arrival is still active.");
                    var data = await ReadCheckpointAsync(_recoveryCheckpoint, lifetime.Token);
                    if (_recoveryAttempt != attempt || _expectedMissionRun != run || _expectedRecoveryFailure != failure)
                        throw new OperationCanceledException("A newer Mission entry superseded this recovery.");
                    if (data == null || data.CheckpointId != _recoveryCheckpointId)
                        throw new InvalidOperationException("The committed safety checkpoint is missing or was replaced.");
                    // 재시도 기록을 닫아도 진행 중인 진입 요청은 종료될 때까지 이전 날씨를 별도로 참조합니다.
                    arrival = new CheckpointArrival(data, scene, CheckpointRestorePolicy.SafetyRecovery, lifetime.Token, _recoveryWeather);
                    _checkpointArrival = arrival;
                }
                if (GameFlow != null) await GameFlow.RetryMissionAsync(scene, lifetime.Token);
                else
                {
                    await ReplaceGameplaySceneAsync(scene, lifetime.Token);
                    await new AppGameFlowHost(this).WaitForMissionReadyAsync(scene, lifetime.Token);
                }
                if (_activeMission == null || _activeMission.Recovery?.Ledger.RunId != run ||
                    _activeMission.Recovery.IsRecoveryPending)
                    throw new InvalidOperationException("The replacement Mission did not complete its recovery arrival.");
                CompleteMissionRecovery();
            }
            catch (Exception error)
            {
                // 이전 IO가 늦게 실패해도 그 사이 시작한 새 Mission의 UI를 덮지 않습니다.
                ReportMissionRecoveryError(failure, error);
                throw;
            }
            finally
            {
                if (arrival != null && ReferenceEquals(_checkpointArrival, arrival)) _checkpointArrival = null;
                if (_recoveryAttempt == attempt) _recoveryAttempt = Guid.Empty;
            }
        }
        /// <summary>실패 UI/Debugger의 공통 진입점입니다. Scene이 살아 있거나 닫혔어도 같은 실패를 추가 차감 없이 재시도합니다.</summary>
        public async Task RetryPendingMissionRecoveryAsync()
        {
            if (!CanRetryMissionRecovery) throw new InvalidOperationException("No failed Mission recovery arrival can be retried.");
            if (_activeMission != null)
            {
                await _activeMission.RetryRecoveryAsync();
                if (LastMissionRecoveryError != null)
                    throw new InvalidOperationException(LastMissionRecoveryError);
            }
            else await RetryMissionForRecoveryAsync(_recoveryScene, _expectedMissionRun, _expectedRecoveryFailure);
        }
        private Exception FlushMissionGrowthBeforeEnd()
        {
            try { if (_activeMission != null) _activeMission.FlushGrowthSaves(); return null; }
            catch (Exception error) { return error; }
        }
    }
}
