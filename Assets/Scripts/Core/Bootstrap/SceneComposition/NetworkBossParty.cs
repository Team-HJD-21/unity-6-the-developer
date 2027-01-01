using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Infrastructure;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>NGO의 씬 로드 완료와 별개로, 출격한 Client의 실제 로컬 개체가 이동했는지 확인합니다.</summary>
    internal sealed class NetworkBossParty : IDisposable
    {
        private enum Step : byte { Enter, Return, Arrived, Failed, BossHealth }
        // 이동 요청 순번과 직전 씬의 마지막 상태 순번은 각각 다른 채널에서 증가한다.
        private const int PacketSize = 1 + sizeof(uint) + sizeof(uint);
        private readonly NetworkManager _manager;
        private readonly NetworkMatchCoordinator _matches;
        private readonly NetworkMatchDescriptor _descriptor;
        private readonly InitialStageCompositionRoot _stage;
        private readonly FinalBattleSceneDriver _driver;
        private readonly NgoMessageChannel _channel;
        private readonly HashSet<ulong> _waiting = new();
        private FinalBattleActorSnapshot _replica;
        private uint _sequence;
        private uint _lastPreviousState;
        private readonly Func<uint> _pauseStateTransfer;
        private readonly Action<Scene, uint> _setCombatScene;
        private bool _failed, _disposed;
        private IStageBossBattlePresentation _guestHud;
        private bool _inBattle;
        private BossHealthFrame? _lastSent, _pendingHealth;
        private ulong _bossId;
        private bool _waitingForReplica;
        private float _spawnDeadline;

        // 같은 채널을 사용하되 이동 확인을 체력 갱신으로 덮어쓰지 않는다.
        // 출격은 채널 이름, 재도전은 이동 순번, 보스 개체는 NGO ID로 구분한다.
        private readonly struct BossHealthFrame
        {
            public const int Size = 1 + sizeof(uint) + sizeof(ulong) + 2 * sizeof(int);
            public readonly ulong ObjectId;
            public readonly int Current, Maximum;

            public BossHealthFrame(ulong objectId, int current, int maximum)
            {
                ObjectId = objectId;
                Current = current;
                Maximum = maximum;
            }

            public byte[] Encode(uint sequence)
            {
                var bytes = new byte[Size];
                bytes[0] = (byte)Step.BossHealth;
                BitConverter.TryWriteBytes(bytes.AsSpan(1), sequence);
                BitConverter.TryWriteBytes(bytes.AsSpan(5), ObjectId);
                BitConverter.TryWriteBytes(bytes.AsSpan(13), Current);
                BitConverter.TryWriteBytes(bytes.AsSpan(17), Maximum);
                return bytes;
            }

            public static bool TryRead(byte[] bytes, uint sequence, out BossHealthFrame frame)
            {
                frame = default;
                if (bytes.Length != Size || BitConverter.ToUInt32(bytes, 1) != sequence) return false;
                frame = new BossHealthFrame(BitConverter.ToUInt64(bytes, 5),
                    BitConverter.ToInt32(bytes, 13), BitConverter.ToInt32(bytes, 17));
                return frame.Maximum > 0 && frame.Current >= 0 && frame.Current <= frame.Maximum;
            }
        }

        internal NetworkBossParty(NetworkManager manager, NetworkMatchCoordinator matches,
            InitialStageCompositionRoot stage, FinalBattleSceneDriver driver,
            Func<uint> pauseStateTransfer, Action<Scene, uint> setCombatScene)
        {
            _manager = manager;
            _matches = matches;
            _descriptor = matches.Descriptor;
            _stage = stage;
            _driver = driver;
            _pauseStateTransfer = pauseStateTransfer;
            _setCombatScene = setCombatScene;
            _channel = new NgoMessageChannel(manager, "teamhjd.boss-party." + _descriptor.DescriptorId.ToString("N"), PacketSize);
            _channel.MessageReceived += Receive;
        }

        internal void Pump()
        {
            if (_waitingForReplica && ReferenceEquals(_matches.Descriptor, _descriptor))
                CompleteGuestMove(Step.Enter);
            if (_inBattle && ReferenceEquals(_matches.Descriptor, _descriptor))
            {
                if (_manager.IsServer) PublishHealth();
                else ApplyHealthAfterSpawn();
            }
            _channel.Pump();
        }

        private void PublishHealth()
        {
            if (!_stage.TryReadFinalBoss(out ulong id, out int current, out int maximum)) return;
            if (_lastSent is { } sent && sent.ObjectId == id && sent.Current == current && sent.Maximum == maximum) return;
            var frame = new BossHealthFrame(id, current, maximum);
            foreach (var peer in _descriptor.Participants)
            {
                if (peer.IsHost || !_matches.TryResolveParticipant(peer.ConnectionId, out var player) ||
                    player != peer.PlayerId) continue;
                if (!_channel.TrySend(peer.ConnectionId, frame.Encode(_sequence))) return;
            }
            _lastSent = frame;
        }

        // 이동 메시지가 NGO Spawn보다 먼저 도착할 수 있다. 최신 값 하나만 대기하고 같은 방의 실제 개체만 연결한다.
        private void ApplyHealthAfterSpawn()
        {
            if (_guestHud == null || _pendingHealth is not { } frame || _manager.SpawnManager == null ||
                !_manager.SpawnManager.SpawnedObjects.TryGetValue(frame.ObjectId, out var boss) ||
                boss == null || !boss.IsSpawned || boss.gameObject.scene != SceneManager.GetSceneByPath(_driver.ScenePath)) return;
            _guestHud.ShowReplicaHealth(boss.gameObject, InitialStageCompositionRoot.FinalBossName, frame.Current, frame.Maximum);
            _pendingHealth = null;
        }

        internal Task EnterAsync(ulong bossId, CancellationToken cancellation)
        {
            _bossId = bossId;
            return MoveAsync(Step.Enter, cancellation);
        }
        internal Task ReturnAsync(CancellationToken cancellation) => MoveAsync(Step.Return, cancellation);

        private async Task MoveAsync(Step step, CancellationToken cancellation)
        {
            if (step == Step.Return && (_disposed || _sequence == 0)) return;
            if (_disposed || !_manager.IsServer || !ReferenceEquals(_matches.Descriptor, _descriptor))
                throw new InvalidOperationException("현재 출격의 Host만 보스방 이동을 요청할 수 있습니다.");

            cancellation.ThrowIfCancellationRequested();
            _inBattle = false;
            _lastSent = null;
            _waiting.Clear();
            _failed = false;
            _sequence++;
            // 특히 복귀 때는 Client 응답을 기다리는 동안 Host 개체가 아직 보스방에 있다.
            _lastPreviousState = _pauseStateTransfer();
            foreach (var peer in _descriptor.Participants)
            {
                // 이미 대체된 슬롯의 실제 개체는 Host가 배치하며 연결이 없는 슬롯의 응답은 기다리지 않습니다.
                if (peer.IsHost || !_matches.TryResolveParticipant(peer.ConnectionId, out var id)) continue;
                if (id != peer.PlayerId) throw new InvalidOperationException("출격 중 참가자 슬롯이 바뀌었습니다.");
                _waiting.Add(peer.ConnectionId);
                Send(peer.ConnectionId, step);
            }
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                if (_disposed || _failed || !ReferenceEquals(_matches.Descriptor, _descriptor) ||
                    _waiting.Any(id => !_manager.ConnectedClients.ContainsKey(id)))
                    throw new InvalidOperationException("참가자의 보스방 이동을 확인하지 못했습니다.");
                if (_waiting.Count == 0) break;
                await Task.Yield();
            }
            UseDestination(step);
        }

        private void UseDestination(Step step)
        {
            var scene = step == Step.Enter ? SceneManager.GetSceneByPath(_driver.ScenePath) : _stage.gameObject.scene;
            if (!scene.isLoaded) throw new InvalidOperationException("참가자가 이동한 전장이 로드되어 있지 않습니다.");
            _setCombatScene(scene, _lastPreviousState);
            _inBattle = step == Step.Enter;
        }

        // 슬롯·좌표·플레이어 ID는 수신하지 않습니다. 채널은 출격마다, 순번은 이동 시도마다 구분합니다.
        private void Send(ulong target, Step step)
        {
            var payload = new byte[step == Step.Enter ? PacketSize + sizeof(ulong) : PacketSize];
            if (step == Step.Enter) BitConverter.TryWriteBytes(payload.AsSpan(PacketSize), _bossId);
            payload[0] = (byte)step;
            BitConverter.TryWriteBytes(payload.AsSpan(1), _sequence);
            BitConverter.TryWriteBytes(payload.AsSpan(1 + sizeof(uint)), _lastPreviousState);
            if (!_channel.TrySend(target, payload)) throw new InvalidOperationException("보스방 이동 메시지 전송 실패");
        }

        private void Receive(ulong sender, byte[] payload)
        {
            if (_disposed || payload.Length == 0 || !ReferenceEquals(_matches.Descriptor, _descriptor)) return;
            var step = (Step)payload[0];
            if (step == Step.BossHealth)
            {
                if (_manager.IsServer || sender != NetworkManager.ServerClientId || !_inBattle ||
                    !BossHealthFrame.TryRead(payload, _sequence, out var frame) ||
                    _bossId != frame.ObjectId) return;
                _pendingHealth = frame;
                return;
            }
            if (payload.Length != (step == Step.Enter ? PacketSize + sizeof(ulong) : PacketSize)) return;
            uint sequence = BitConverter.ToUInt32(payload, 1);
            if (_manager.IsServer)
            {
                if (sequence != _sequence || !_waiting.Contains(sender)) return;
                if (step == Step.Failed) _failed = true;
                if (step == Step.Arrived) _waiting.Remove(sender);
                return;
            }
            if (sender != NetworkManager.ServerClientId || sequence <= _sequence ||
                (step != Step.Enter && step != Step.Return)) return;

            _sequence = sequence;
            _lastPreviousState = BitConverter.ToUInt32(payload, 1 + sizeof(uint));
            if (step == Step.Enter)
            {
                _bossId = BitConverter.ToUInt64(payload, PacketSize);
                _spawnDeadline = Time.realtimeSinceStartup + 10f;
                _waitingForReplica = true;
            }
            CompleteGuestMove(step);
        }

        private void CompleteGuestMove(Step step)
        {
            try
            {
                if (step == Step.Return) Restore();
                else
                {
                    // Spawn과 이동 요청은 서로 다른 메시지다. 둘 다 관측하기 전에는 도착을 확정하지 않는다.
                    if (_manager.SpawnManager == null ||
                        !_manager.SpawnManager.SpawnedObjects.TryGetValue(_bossId, out var boss) ||
                        boss == null || !boss.IsSpawned)
                    {
                        if (Time.realtimeSinceStartup < _spawnDeadline) return;
                        throw new TimeoutException("Guest가 최종 보스의 네트워크 생성을 확인하지 못했습니다.");
                    }
                    _waitingForReplica = false;
                    if (!_descriptor.TryGetSlot(_manager.LocalClientId, out int slot) ||
                        !_stage.LocalPlayerActors.TryGetValue(_descriptor.Participants[slot].PlayerId, out var actor))
                        throw new InvalidOperationException("보스방으로 이동할 로컬 슬롯이 없습니다.");
                    _replica = _driver.EnterReplica(actor, slot, _descriptor.Participants.Count, boss);
                    _guestHud = _stage.ResolveGuestBattlePresentation();
                    _guestHud?.BeginReplicaBattle(actor);
                }
                UseDestination(step);
                Send(NetworkManager.ServerClientId, Step.Arrived);
            }
            catch (Exception error)
            {
                Restore();
                Debug.LogException(error);
                Send(NetworkManager.ServerClientId, Step.Failed);
            }
        }

        private void Restore()
        {
            _inBattle = false;
            _waitingForReplica = false;
            _pendingHealth = null;
            _guestHud?.ResetBattle();
            _guestHud = null;
            if (_replica == null || _driver == null) return;
            _driver.RestoreReplica(_replica);
            _replica = null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _channel.MessageReceived -= Receive;
            _channel.Dispose();
            Restore();
        }
    }
}
