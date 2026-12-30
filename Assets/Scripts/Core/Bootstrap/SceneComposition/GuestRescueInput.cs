using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>
    /// 2인 매치의 Client는 F 입력만 보낸다. 대상과 진행률은 Host가 마지막으로 인정한 상태만 사용한다.
    /// 화면 전환이나 상태 수신 중단 시 이전 누름을 재사용하지 않는다.
    /// </summary>
    internal sealed class GuestRescueInput : IPlayerRescueService, IDisposable
    {
        private readonly PlayerId _local, _host;
        private readonly IPlayerRescueConsumer _consumer;
        private double _validUntil;
        private byte _state;
        private bool _held;
        public bool IsReady => _state != 0 && Time.unscaledTimeAsDouble < _validUntil;
        public bool Held => _held && IsReady;

        public GuestRescueInput(PlayerId local, PlayerId host, GameObject actor)
        {
            _local = local;
            _host = host;
            _consumer = actor.GetComponentInChildren<IPlayerRescueConsumer>(true) ??
                throw new InvalidOperationException("Client Player에 구조 입력 연결이 없습니다.");
            _consumer.BindRescue(local, this);
        }

        // 0은 대상 없음, 1은 구조 가능, 2~255는 진행률이다. HP나 시간을 Client가 결정하지 않는다.
        public static byte Encode(IPlayerRescueService service, PlayerId guest, PlayerId host)
        {
            if (service == null || !service.TryFindTarget(guest, out var target) || target != host) return 0;
            return (byte)(1 + Mathf.RoundToInt(Mathf.Clamp01((float)service.HoldProgress(guest)) * 254));
        }

        public void Receive(byte state)
        {
            if (state == 0 || !IsReady) _held = false;
            _state = state;
            _validUntil = Time.unscaledTimeAsDouble + .5;
        }

        public bool TryFindTarget(PlayerId rescuer, out PlayerId target)
        {
            target = rescuer == _local && IsReady ? _host : default;
            return !target.IsEmpty;
        }

        public bool SetRescueHeld(PlayerId rescuer, PlayerId target, bool held)
        {
            if (rescuer != _local) return false;
            _held = held && target == _host && IsReady;
            return !held || _held;
        }

        public double HoldProgress(PlayerId rescuer) => rescuer == _local && IsReady ? (_state - 1) / 254d : 0;

        public void Dispose()
        {
            Receive(0);
            _consumer.UnbindRescue();
        }
    }
}
