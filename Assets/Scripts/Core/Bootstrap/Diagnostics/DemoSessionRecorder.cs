using System;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Infrastructure;
using UnityEngine;
using UnityEngine.SceneManagement;
using PlayerApp = UnityEngine.Application;

namespace TeamHJD.Game.Bootstrap.Diagnostics
{
    /// <summary>비공개 검수 시 본인 PC의 시간·매치·통신 상태만 관측한다. 상대에게 로그를 보내지 않는다.</summary>
    internal sealed class DemoSessionRecorder : MonoBehaviour
    {
        [Serializable]
        private sealed class Sample
        {
            public string kind, utc, build, role, scene, connection, match, phase, platform;
            public int protocol, people, lobby, frames, stalls, collections, dropped;
            public bool development, focused;
            public uint appId;
            public double seconds, window, maxFrameMs, managedMiB;
            public float timeScale;
            // 미연결 상태를 ping 0ms나 패킷 손실 100%로 오해하지 않도록 구분한다.
            public int pingMs = -1;
            public float quality = -1, inBytesPerSecond = -1, outBytesPerSecond = -1;
            public int connected, disconnected, faults;
            public SessionIssues.Counts issues;
        }

        private AppRoot _root;
        private DemoSessionLog _log;
        private INetworkSession _session;
        private readonly SessionIssues _issues = new();
        private int _connected, _disconnected, _faults, _frames, _stalls, _collections;
        private double _start, _window, _last, _maxMs;

        internal static bool Requested(string[] args) => args != null && Array.IndexOf(args, "-teamhjd-diag") >= 0;

        internal static void AttachIfRequested(AppRoot root, string[] args)
        {
            if (!Requested(args)) return;
            DemoSessionRecorder recorder = null;
            try
            {
                recorder = root.gameObject.AddComponent<DemoSessionRecorder>();
                recorder.Begin(root);
            }
            catch (Exception)
            {
                if (recorder != null) recorder.Close();
                Debug.LogWarning("COOP_DIAG startup failed");
            }
        }

        private void Begin(AppRoot root)
        {
            _root = root;
            _log = new DemoSessionLog(Path.Combine(PlayerApp.persistentDataPath, "Diagnostics"));
            PlayerApp.logMessageReceivedThreaded += _issues.Observe;
            _start = _window = _last = Time.realtimeSinceStartupAsDouble;
            _collections = GC.CollectionCount(0);
            Write("start", _start);
        }

        private void LateUpdate()
        {
            try
            {
                if (_log == null) return;
                if (_log.Failed || _log.Full)
                {
                    bool failed = _log.Failed;
                    Close();
                    Debug.LogWarning(failed ? "COOP_DIAG write failed" : "COOP_DIAG file limit reached");
                    return;
                }
                if (!ReferenceEquals(_root.NetworkSession, _session)) Observe(_root.NetworkSession);
                double now = Time.realtimeSinceStartupAsDouble;
                double ms = (now - _last) * 1000;
                _last = now;
                _frames++;
                _maxMs = Math.Max(_maxMs, ms);
                if (ms >= 100) _stalls++;
                if (now - _window >= 1) Write("sample", now);
            }
            catch (Exception)
            {
                Close();
                Debug.LogWarning("COOP_DIAG sampling stopped");
            }
        }

        // 같은 초 안에 접속 후 이탈해도 해당 이벤트는 남긴다. 연결 ID와 계정 정보는 기록하지 않는다.
        private void Observe(INetworkSession session)
        {
            if (_session != null)
            {
                _session.PeerConnected -= OnConnected;
                _session.PeerDisconnected -= OnDisconnected;
                _session.StateChanged -= OnState;
            }
            _session = session;
            if (session == null) return;
            session.PeerConnected += OnConnected;
            session.PeerDisconnected += OnDisconnected;
            session.StateChanged += OnState;
        }

        private void OnConnected(ulong id) => _connected++;
        private void OnDisconnected(ulong id) => _disconnected++;
        private void OnState(NetworkConnectionState state)
        {
            if (state == NetworkConnectionState.Faulted) _faults++;
        }

        // Unity 및 Steam API는 메인 스레드에서만 호출한다. 첫 행은 서비스 초기화 이전이다.
        private void Write(string kind, double now)
        {
            var platform = _root.Platform as IPlatformRuntime;
            var network = _root.NetworkMatches;
            var state = _session?.State ?? NetworkConnectionState.Disconnected;
            string match = network?.Descriptor?.Config.MatchId.Value ?? _root.CurrentMatchId.Value;
            int collections = GC.CollectionCount(0);
            var sample = new Sample
            {
                kind = kind, utc = DateTime.UtcNow.ToString("O"), seconds = now - _start, window = now - _window,
                build = PlayerApp.buildGUID, development = Debug.isDebugBuild, protocol = NgoNetworkSession.CoreProtocolVersion,
                appId = platform?.ApplicationId ?? 0,
                platform = !_root.IsInitialized ? "startup" : platform == null ? "local" :
                    platform.CurrentUser != null ? "ready" : _root.IsPlatformSigningIn ? "signingIn" :
                    !string.IsNullOrEmpty(_root.PlatformSignInError) ? "failed" : "unavailable",
                lobby = (_root.Platform as IPlatformLobbyService)?.CurrentLobby?.MemberIds.Count ?? 0,
                connection = state.ToString(),
                role = _session?.IsServer == true ? "host" :
                    state == NetworkConnectionState.ConnectedClient ? "guest" : "none",
                people = network?.ConnectedParticipantCount ?? 0,
                match = Guid.TryParse(match, out var id) ? id.ToString("N") : "",
                phase = network?.Phase.ToString() ?? "", scene = SceneManager.GetActiveScene().name,
                timeScale = Time.timeScale, focused = PlayerApp.isFocused, frames = _frames, maxFrameMs = _maxMs,
                stalls = _stalls, collections = collections - _collections,
                managedMiB = GC.GetTotalMemory(false) / 1048576d, dropped = _log.Dropped,
                connected = _connected, disconnected = _disconnected, faults = _faults, issues = _issues.Take()
            };
            if (_session is NgoNetworkSession ngo && ngo.IsListening &&
                ngo.Manager.NetworkConfig.NetworkTransport is SteamLobbyTransport steam && steam.TrySamplePartner(out var link))
            {
                sample.pingMs = link.PingMs;
                sample.quality = link.Quality;
                sample.inBytesPerSecond = link.InBytesPerSecond;
                sample.outBytesPerSecond = link.OutBytesPerSecond;
            }
            _log.Append(JsonUtility.ToJson(sample));
            _window = now;
            _maxMs = 0;
            _frames = _stalls = _connected = _disconnected = _faults = 0;
            _collections = collections;
        }

        private void OnApplicationQuit() => Close();
        private void OnDestroy() => Close();

        private void Close()
        {
            enabled = false;
            if (_log == null) return;
            PlayerApp.logMessageReceivedThreaded -= _issues.Observe;
            try { Write("end", Time.realtimeSinceStartupAsDouble); }
            catch (Exception) { _log.Append("{\"kind\":\"endIncomplete\"}"); }
            finally
            {
                Observe(null);
                _log.Dispose();
                _log = null;
            }
        }
    }

    /// <summary>멀티스레드 로그에서 오류 종류와 건수만 읽는다. 메시지·스택·사용자 입력은 원문 로그에만 둔다.</summary>
    internal sealed class SessionIssues
    {
        [Serializable]
        internal struct Counts { public int warnings, errors, exceptions, asserts; }
        private readonly object _gate = new();
        private Counts _counts;

        internal void Observe(string message, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            lock (_gate)
            {
                switch (type)
                {
                    case LogType.Warning: _counts.warnings++; break;
                    case LogType.Error: _counts.errors++; break;
                    case LogType.Exception: _counts.exceptions++; break;
                    case LogType.Assert: _counts.asserts++; break;
                }
            }
        }

        internal Counts Take()
        {
            lock (_gate)
            {
                var snapshot = _counts;
                _counts = default;
                return snapshot;
            }
        }
    }
}
