// 실제 참가자 집합의 준비·Host 명시 시작·종료를 조율합니다.
// 연결을 자동 개설하거나 Player/터렛을 생성하지 않으며 Feature 조립은 이벤트 소비자가 수행합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Application
{
    public sealed class NetworkMatchCoordinator : IDisposable
    {
        private readonly INetworkSession _network;
        private readonly IMatchLifecycleTransport _transport;
        private readonly ulong _serverConnectionId;
        private MatchReadyBarrier _barrier;
        private long _preparationSequence;
        private bool _localReady;
        private Func<MatchSkillLoadout, bool> _validateGuestSkills;
        private readonly Dictionary<ulong, MatchSkillLoadout> _guestSkills = new();
        private bool _disposed;
        // 출격 명단과 PlayerId는 그대로 둡니다. 이탈한 연결은 이번 매치에서만 권한을 잃습니다.
        private readonly HashSet<ulong> _departed = new HashSet<ulong>();
        private readonly HashSet<ulong> _completionPending = new HashSet<ulong>();
        public NetworkMatchPhase Phase { get; private set; }
        public NetworkMatchDescriptor Descriptor { get; private set; }
        public MatchCompletion Completion { get; private set; }
        public bool IsGameplayRunning => !_disposed && Descriptor != null && Phase == NetworkMatchPhase.Running && Completion == null;
        /// <summary>현재 입력과 전송을 허용하는 사람 수입니다. Ally가 이어받은 원래 슬롯은 출격 명단에만 남습니다.</summary>
        public int ConnectedParticipantCount => Descriptor == null ? 0 : Descriptor.Participants.Count - _departed.Count;
        public bool HasPendingCompletion => _completionPending.Count > 0;
        public ulong AuthorityConnectionId => _serverConnectionId;
        public bool CanStart => !_disposed && _network.IsServer && Phase == NetworkMatchPhase.Preparing && _barrier != null && _barrier.CanStart;
        public event Action<NetworkMatchDescriptor> Preparing;
        public event Action<NetworkMatchDescriptor> Started;
        public event Action<MatchId> Ended;
        public event Action<MatchCompletion> Completed;
        public NetworkMatchCoordinator(INetworkSession network, IMatchLifecycleTransport transport, ulong serverConnectionId = 0)
        {
            _network = network ?? throw new ArgumentNullException(nameof(network));
            _transport = transport ?? throw new ArgumentNullException(nameof(transport));
            _serverConnectionId = serverConnectionId;
            _transport.DescriptorReceived += OnDescriptor;
            _transport.SignalReceived += OnSignal;
            _network.PeerDisconnected += OnPeerDisconnected;
            _network.StateChanged += OnConnectionState;
        }
        public bool TryPrepare(MatchConfig config, RegionGridDefinition grid, RegionPolicyMode mode,
            IEnumerable<MatchParticipantBinding> participants, Func<MatchSkillLoadout, bool> validateGuestSkills = null)
        {
            ThrowIfDisposed();
            if (!_network.IsServer || Phase == NetworkMatchPhase.Running) return false;
            var descriptor = new NetworkMatchDescriptor(Guid.NewGuid(), checked(_preparationSequence + 1),
                config, mode, grid, participants);
            bool localHost = false;
            foreach (MatchParticipantBinding binding in descriptor.Participants)
                if (binding.IsHost) localHost = binding.ConnectionId == _network.LocalConnectionId && binding.ConnectionId == _serverConnectionId;
            if (!localHost) return false;
            var barrier = new MatchReadyBarrier(config, descriptor.Participants, 1, descriptor.DescriptorId);
            if (Descriptor != null) TryEnd();
            if (_disposed || Descriptor != null) return false;
            _preparationSequence = descriptor.PreparationSequence;
            _validateGuestSkills = validateGuestSkills;
            Completion = null;
            Descriptor = descriptor; _barrier = barrier; _localReady = false; Phase = NetworkMatchPhase.Preparing;
            foreach (MatchParticipantBinding binding in descriptor.Participants)
                if (binding.ConnectionId != _network.LocalConnectionId && !_transport.TrySendDescriptor(binding.ConnectionId, descriptor))
                { TryEnd(); return false; }
            Notify(Preparing, descriptor);
            return !_disposed && ReferenceEquals(Descriptor, descriptor);
        }
        public MatchSkillLoadout GetGuestSkills(ulong connection) =>
            TryResolveParticipant(connection, out _) && _guestSkills.TryGetValue(connection, out var skills) ? skills : null;

        public bool MarkLocalReady(MatchSkillLoadout skills = null)
        {
            ThrowIfDisposed();
            if (Phase != NetworkMatchPhase.Preparing || Descriptor == null || _localReady) return false;
            if (!TryResolveParticipant(_network.LocalConnectionId, out _)) return false;
            var signal = new MatchLifecycleSignal(Descriptor.Config.MatchId, Descriptor.DescriptorId, skills: skills);
            if (_network.IsServer)
            {
                MatchReadinessStatus result = _barrier.MarkReady(_network.LocalConnectionId, signal.MatchId, signal.DescriptorId);
                if (result != MatchReadinessStatus.Accepted && result != MatchReadinessStatus.AlreadyReady) return false;
            }
            else
            {
                if (skills != null) _guestSkills.Add(_network.LocalConnectionId, skills);
                if (!_transport.TrySendSignal(_serverConnectionId, MatchLifecycleSignalKind.Ready, signal))
                {
                    _guestSkills.Remove(_network.LocalConnectionId);
                    return false;
                }
            }
            _localReady = true;
            return true;
        }
        public bool TryStart()
        {
            ThrowIfDisposed();
            if (!CanStart || !_barrier.TryStart(_network.LocalConnectionId)) return false;
            var current = Descriptor;
            var signal = new MatchLifecycleSignal(current.Config.MatchId, current.DescriptorId);
            foreach (MatchParticipantBinding binding in current.Participants)
                if (binding.ConnectionId != _network.LocalConnectionId &&
                    !_transport.TrySendSignal(binding.ConnectionId, MatchLifecycleSignalKind.Started, signal))
                { TryEnd(); return false; }
            if (_disposed || Descriptor != current || Phase != NetworkMatchPhase.Preparing) return false;
            Phase = NetworkMatchPhase.Running;
            Notify(Started, Descriptor);
            return true;
        }
        public bool TryEnd()
        {
            ThrowIfDisposed();
            if (!_network.IsServer || Descriptor == null || HasPendingCompletion) return false;
            EndAuthority();
            return true;
        }

        /// <summary>Host Session이 확정한 결과를 한 번 게시합니다. 연결과 결과 화면의 수명은 유지합니다.</summary>
        public bool TryPublishCompletion(MatchCompletion completion)
        {
            ThrowIfDisposed();
            if (completion == null) throw new ArgumentNullException(nameof(completion));
            if (!_network.IsServer || Descriptor == null || Phase != NetworkMatchPhase.Running ||
                completion.Result.MatchId != Descriptor.Config.MatchId) return false;
            if (Completion != null) return ReferenceEquals(Completion, completion);
            // 전송 불가능한 결과로 완료 gate를 먼저 닫지 않도록 계약 한계를 선행 검증합니다.
            _ = new MatchLifecycleSignal(Descriptor.Config.MatchId, Descriptor.DescriptorId, completion);
            Completion = completion;
            foreach (MatchParticipantBinding binding in Descriptor.Participants)
                if (binding.ConnectionId != _network.LocalConnectionId && !_departed.Contains(binding.ConnectionId))
                    _completionPending.Add(binding.ConnectionId);
            List<Exception> errors = null;
            try { FlushPendingCompletion(); } catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            try { Notify(Completed, completion); } catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            if (errors != null) throw new AggregateException("Final result committed; publication or observers failed.", errors);
            return true;
        }

        /// <summary>App pump가 재시도합니다. 같은 순서 보존 채널에 결과가 접수되기 전 정상 종료를 보류합니다.</summary>
        public void FlushPendingCompletion()
        {
            if (_disposed || Descriptor == null || Completion == null || !_network.IsServer) return;
            var current = Descriptor;
            var completion = Completion;
            var signal = new MatchLifecycleSignal(current.Config.MatchId, current.DescriptorId, completion);
            foreach (ulong connection in new List<ulong>(_completionPending))
            {
                if (!ReferenceEquals(Descriptor, current) || !ReferenceEquals(Completion, completion)) return;
                if (_transport.TrySendSignal(connection, MatchLifecycleSignalKind.Completed, signal))
                    _completionPending.Remove(connection);
            }
        }
        private void EndAuthority()
        {
            var current = Descriptor;
            var signal = new MatchLifecycleSignal(current.Config.MatchId, current.DescriptorId);
            var recipients = new List<ulong>();
            foreach (var binding in current.Participants)
                if (binding.ConnectionId != _network.LocalConnectionId && !_departed.Contains(binding.ConnectionId))
                    recipients.Add(binding.ConnectionId);
            // 먼저 로컬 소유권을 끊어 종료 알림의 재진입이 같은 Match를 다시 종료하지 않게 합니다.
            List<Exception> errors = null;
            try { EndLocal(); } catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            foreach (ulong recipient in recipients)
                try { _transport.TrySendSignal(recipient, MatchLifecycleSignalKind.Ended, signal); }
                catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            if (errors != null) throw new AggregateException("Match ended; some cleanup or notifications failed.", errors);
        }
        public bool TryResolveParticipant(ulong verifiedConnectionId, out PlayerId playerId)
        {
            if (!_disposed && Descriptor != null && !_departed.Contains(verifiedConnectionId))
                foreach (MatchParticipantBinding binding in Descriptor.Participants)
                    if (binding.ConnectionId == verifiedConnectionId) { playerId = binding.PlayerId; return true; }
            playerId = default; return false;
        }
        private void OnDescriptor(ulong sender, NetworkMatchDescriptor descriptor)
        {
            if (_disposed || _network.IsServer || sender != _serverConnectionId ||
                _network.State != NetworkConnectionState.ConnectedClient || Phase == NetworkMatchPhase.Running ||
                descriptor == null || descriptor.PreparationSequence <= _preparationSequence) return;
            bool localBound = false, correctHost = false;
            foreach (MatchParticipantBinding binding in descriptor.Participants)
            {
                if (binding.ConnectionId == _network.LocalConnectionId && !binding.IsHost) localBound = true;
                if (binding.ConnectionId == _serverConnectionId && binding.IsHost) correctHost = true;
            }
            if (!localBound || !correctHost) return;
            _guestSkills.Clear();
            Descriptor = descriptor; _preparationSequence = descriptor.PreparationSequence;
            Completion = null;
            _localReady = false; Phase = NetworkMatchPhase.Preparing;
            Notify(Preparing, descriptor);
        }
        private void OnSignal(ulong sender, MatchLifecycleSignalKind kind, MatchLifecycleSignal signal)
        {
            if (_disposed || Descriptor == null || signal.MatchId != Descriptor.Config.MatchId ||
                signal.DescriptorId != Descriptor.DescriptorId) return;
            if (_network.IsServer)
            {
                if (kind == MatchLifecycleSignalKind.Ready && Phase == NetworkMatchPhase.Preparing &&
                    sender != _network.LocalConnectionId && TryResolveParticipant(sender, out _) && !_guestSkills.ContainsKey(sender))
                {
                    if (_validateGuestSkills != null && !_validateGuestSkills(signal.Skills))
                    {
                        TryEnd();
                        return;
                    }
                    if (_barrier.MarkReady(sender, signal.MatchId, signal.DescriptorId) == MatchReadinessStatus.Accepted &&
                        signal.Skills != null)
                        _guestSkills.Add(sender, signal.Skills);
                }
                return;
            }
            if (sender != _serverConnectionId) return;
            if (kind == MatchLifecycleSignalKind.Ended) EndLocal();
            else if (kind == MatchLifecycleSignalKind.Completed && Phase == NetworkMatchPhase.Running &&
                Completion == null && signal.Completion != null)
            {
                Completion = signal.Completion;
                Notify(Completed, Completion);
            }
            else if (kind == MatchLifecycleSignalKind.Started && _localReady && Phase == NetworkMatchPhase.Preparing)
            { Phase = NetworkMatchPhase.Running; Notify(Started, Descriptor); }
        }
        private void OnPeerDisconnected(ulong connection)
        {
            if (_disposed || Descriptor == null || !TryResolveParticipant(connection, out _)) return;
            if (_network.IsServer && IsGameplayRunning && connection != _network.LocalConnectionId)
            {
                // Scene은 다음 Pump에서 같은 슬롯을 Ally로 인계합니다. NGO 콜백에서 actor를 교체하지 않습니다.
                _departed.Add(connection);
                return;
            }
            if (_network.IsServer) EndAuthority();
            else if (connection == _network.LocalConnectionId || connection == _serverConnectionId) EndLocal();
        }
        private void OnConnectionState(NetworkConnectionState state)
        {
            if (!_disposed && state == NetworkConnectionState.Disconnected && !_network.IsServer) _preparationSequence = 0;
            if (!_disposed && Descriptor != null &&
                (state == NetworkConnectionState.Disconnected || state == NetworkConnectionState.Stopping ||
                 state == NetworkConnectionState.Faulted || state == NetworkConnectionState.Disposed)) EndLocal();
        }
        private void EndLocal()
        {
            _validateGuestSkills = null;
            _guestSkills.Clear();
            var current = Descriptor;
            Descriptor = null; _barrier = null; _localReady = false;
            _departed.Clear();
            _completionPending.Clear();
            Phase = NetworkMatchPhase.Ended;
            if (current != null) Notify(Ended, current.Config.MatchId);
        }
        private static void Notify<T>(Action<T> handlers, T value)
        {
            if (handlers == null) return;
            List<Exception> errors = null;
            foreach (Action<T> handler in handlers.GetInvocationList())
                try { handler(value); } catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            if (errors != null) throw new AggregateException("Match transition committed; Feature observation failed.", errors);
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_network.IsServer && Descriptor != null) EndAuthority();
                else EndLocal();
            }
            finally
            {
                _transport.DescriptorReceived -= OnDescriptor; _transport.SignalReceived -= OnSignal;
                _network.PeerDisconnected -= OnPeerDisconnected; _network.StateChanged -= OnConnectionState;
                Preparing = null; Started = null; Ended = null; Completed = null; Phase = NetworkMatchPhase.Disposed;
            }
        }
        private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(NetworkMatchCoordinator)); }
    }
}
