using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>Host의 최근 요청 한 건을 전장 시간으로 관리합니다. HUD의 실시간 표식과 수명이 다릅니다.</summary>
    internal sealed class FieldAllyPingSource : IAllyPingSource, IDisposable
    {
        internal const double DurationSeconds = 5;
        private readonly IMatchTime _time;
        private Func<bool> _canGuide;
        private AllyPingHint _hint;
        private Guid _epoch;
        private double _issuedAt;
        private double _lastObserved;

        public ulong Revision { get; private set; }

        internal FieldAllyPingSource(IMatchTime time, Func<bool> canGuide)
        {
            _time = time;
            _canGuide = canGuide;
        }

        internal void Offer(AllyPingKind kind, BattlefieldPoint position)
        {
            if (!TryGetTime(out double now, out var clock))
            {
                Clear();
                return;
            }
            _issuedAt = _lastObserved = now;
            _epoch = clock.Epoch;
            _hint = new AllyPingHint(++Revision, kind, position);
        }

        public bool TryRead(out AllyPingHint hint)
        {
            hint = default;
            if (!Refresh(out var clock) || clock.IsPaused || clock.Rate <= 0) return false;
            hint = _hint;
            return true;
        }

        // Graph가 쉬는 동안에도 전멸·인계 실패·시계 복원으로 무효가 된 요청은 다시 살아나지 않습니다.
        internal void Pump() => Refresh(out _);

        private bool Refresh(out MatchTimeSnapshot clock)
        {
            clock = null;
            if (_hint.Revision == 0) return false;
            if (!TryGetTime(out double now, out clock) || clock.Epoch != _epoch ||
                now < _lastObserved || now - _issuedAt >= DurationSeconds)
            {
                Clear();
                return false;
            }
            _lastObserved = now;
            return true;
        }

        private bool TryGetTime(out double now, out MatchTimeSnapshot clock)
        {
            now = 0;
            clock = null;
            if (_canGuide == null || !_canGuide() || !_time.IsAvailable) return false;
            clock = _time.Snapshot;
            if (clock == null || !clock.IsAvailable) return false;
            now = _time.ElapsedSeconds;
            return double.IsFinite(now) && now >= 0;
        }

        internal void Clear() => _hint = default;

        public void Dispose()
        {
            _canGuide = null;
            Clear();
        }
    }
}
