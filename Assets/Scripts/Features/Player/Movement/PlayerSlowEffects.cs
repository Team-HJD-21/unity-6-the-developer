// 적이 확정한 Player 감속을 수신하고 공용 게임 시각으로 각 효과를 만료합니다.
// 중첩은 살아 있는 효과 중 가장 강한 하나를 적용하며 각 효과의 기한은 독립적입니다.
// 실제 이동 원본은 PlayerMovement이며 이 컴포넌트는 배율과 효과 상태만 소유합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class PlayerSlowEffects : MonoBehaviour, ISlowEffectReceiver, IMovementEffectReceiver
{
    internal const int MaximumEffects = 4096;
    private readonly List<SlowEffect> _effects = new();
    private readonly Dictionary<int, float> _areaSlows = new();
    private int _effectScene = -1;
    private IMatchTime _effectClock;
    private Guid _effectEpoch;
    private double _rootUntil;
    private double _rootImmuneUntil;
    private bool _isReplica;
    private float _replicaMultiplier = 1;
    private bool _replicaRooted;
    private float _publishedMultiplier = 1;
    private int _publishedCount;
    private double GameSeconds => FieldSimulationTime.Seconds(this);
    private PlayerMatchPresence Presence => GetComponent<PlayerMatchPresence>();
    private IMatchTime EffectClock => Presence?.TimeSource ?? GetComponent<FieldSimulationActor>()?.TimeSource;

    /// <summary>발동 중에는 걷기와 대시를 멈춥니다.</summary>
    public bool IsRooted => (_isReplica ? _replicaRooted : _rootUntil > GameSeconds) && HasEffectScope();

    /// <summary>이동·Dash의 최종 속도에 적용하는 현재 배율입니다. 입력/생존 잠금은 변경하지 않습니다.</summary>
    public float SpeedMultiplier
    {
        get
        {
            if (_isReplica) return HasEffectScope() ? _replicaMultiplier : 1f;
            double now = GameSeconds;
            float multiplier = 1;
            foreach (var effect in _effects)
                if (effect.EndsAt > now)
                    multiplier = Mathf.Min(multiplier, effect.Multiplier);
            if (_areaSlows.Count > 0 && HasEffectScope())
                foreach (float areaMultiplier in _areaSlows.Values)
                    multiplier = Mathf.Min(multiplier, areaMultiplier);
            return multiplier;
        }
    }

    public int ActiveEffectCount
    {
        get
        {
            double now = GameSeconds;
            int count = 0;
            foreach (var effect in _effects)
                if (effect.EndsAt > now)
                    count++;
            return count + (_areaSlows.Count > 0 && HasEffectScope() ? _areaSlows.Count : 0);
        }
    }

    /// <summary>HUD/효과 View가 자신의 수명에서 구독합니다. 배율 또는 활성 효과 수가 바뀌면 통지합니다.</summary>
    public event Action<float, int> Changed;

    /// <summary>Host에서 적의 확정 피격 처리가 호출합니다. Client·사망·필드 정지/종료 중에는 적용하지 않습니다.</summary>
    public void ApplySlow(float speedMultiplier, float duration)
    {
        if (!float.IsFinite(speedMultiplier) || speedMultiplier <= 0 || speedMultiplier > 1)
            throw new ArgumentOutOfRangeException(nameof(speedMultiplier));
        if (!float.IsFinite(duration) || duration < 0)
            throw new ArgumentOutOfRangeException(nameof(duration));
        if (!isActiveAndEnabled || duration == 0 || speedMultiplier == 1 || !FieldSimulationTime.CanAdvance(this))
            return;
        if (!HasFieldAuthority() || GetComponent<PlayerInfo>()?.IsDestroyed == true)
            return;
        RemoveExpired();
        if (_effects.Count >= MaximumEffects)
            throw new InvalidOperationException("Player slow effects exceed the live-state limit.");
        _effects.Add(new SlowEffect(speedMultiplier, GameSeconds + duration));
        PublishChanged();
    }

    /// <summary>장판의 고유 ID에 감속 배율을 설정합니다. 같은 ID로 다시 호출하면 배율만 갱신합니다.</summary>
    public void SetAreaSlow(int sourceId, float speedMultiplier)
    {
        if (!float.IsFinite(speedMultiplier) || speedMultiplier <= 0 || speedMultiplier > 1)
            throw new ArgumentOutOfRangeException(nameof(speedMultiplier));
        if (speedMultiplier == 1f) { ClearAreaSlow(sourceId); return; }
        if (!CanApplyMovementEffect()) return;
        if (_areaSlows.TryGetValue(sourceId, out float previous) && previous == speedMultiplier) return;
        _areaSlows[sourceId] = speedMultiplier;
        PublishChanged();
    }

    /// <summary>장판 이탈 또는 제거 시 해당 장판의 감속을 해제합니다.</summary>
    public void ClearAreaSlow(int sourceId)
    {
        // 전장이 일시정지돼도 사라진 장판은 정리할 수 있습니다.
        if (_areaSlows.Remove(sourceId)) PublishChanged();
    }

    /// <summary>속박 적용에 성공한 경우에만 true를 반환합니다. 면역은 속박이 끝날 때 시작됩니다.</summary>
    public bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds)
    {
        if (!float.IsFinite(durationSeconds) || durationSeconds <= 0 ||
            !float.IsFinite(immunityAfterRootSeconds) || immunityAfterRootSeconds < 0 || !CanApplyMovementEffect())
            return false;
        double now = GameSeconds;
        if (now < _rootImmuneUntil) return false;
        _rootUntil = now + durationSeconds;
        _rootImmuneUntil = _rootUntil + immunityAfterRootSeconds;
        GetComponent<PlayerMovement>()?.StopImmediately();
        return true;
    }

    internal void BindReplica() => _isReplica = true;

    internal void ApplyReplicaEffects(float speedMultiplier, bool rooted)
    {
        if (!_isReplica || !IsInField()) return;
        RefreshEffectScope();
        bool startedRoot = rooted && !_replicaRooted;
        _replicaMultiplier = speedMultiplier;
        _replicaRooted = rooted;
        if (startedRoot) GetComponent<PlayerMovement>()?.StopImmediately();
        PublishChanged();
    }

    private bool HasFieldAuthority()
    {
        var presence = Presence;
        return !_isReplica && (presence?.TimeSource == null || (presence.CanReport && presence.CanSimulateField));
    }

    internal bool IsInField()
    {
        var presence = Presence;
        return isActiveAndEnabled && GetComponent<PlayerInfo>()?.IsDestroyed != true &&
            GetComponent<PlayerControlState>()?.IsInSpaceship != true &&
            presence?.Location != MatchPlayerLocation.Spaceship &&
            presence?.GameplayCancellation.IsCancellationRequested != true &&
            GetComponent<FieldSimulationActor>()?.GameplayCancellation.IsCancellationRequested != true;
    }

    private bool HasEffectScope()
    {
        if (_effectScene != gameObject.scene.handle || !IsInField()) return false;
        var clock = EffectClock;
        return ReferenceEquals(clock, _effectClock) && (clock == null || (clock.IsAvailable && clock.Snapshot.Epoch == _effectEpoch));
    }

    private bool CanApplyMovementEffect()
    {
        if (!HasFieldAuthority() || !IsInField() || !FieldSimulationTime.CanAdvance(this)) return false;
        RefreshEffectScope();
        return true;
    }

    private void RefreshEffectScope()
    {
        if (HasEffectScope()) return;
        ClearFieldEffects();
        _effectScene = gameObject.scene.handle;
        _effectClock = EffectClock;
        _effectEpoch = _effectClock?.Snapshot.Epoch ?? default;
    }

    private void ClearFieldEffects()
    {
        _areaSlows.Clear();
        _rootUntil = _rootImmuneUntil = 0;
        _replicaMultiplier = 1;
        _replicaRooted = false;
        _effectScene = -1;
        _effectClock = null;
    }

    private void Update()
    {
        if (_effectScene != -1 && !HasEffectScope()) ClearFieldEffects();
        RemoveExpired();
        PublishChanged();
    }

    private void OnDisable() => ClearFieldEffects();

    private void RemoveExpired()
    {
        double now = GameSeconds;
        for (int i = _effects.Count - 1; i >= 0; i--)
            if (_effects[i].EndsAt <= now)
                _effects.RemoveAt(i);
    }

    private void PublishChanged()
    {
        float multiplier = SpeedMultiplier;
        int count = ActiveEffectCount;
        if (multiplier == _publishedMultiplier && count == _publishedCount)
            return;
        _publishedMultiplier = multiplier;
        _publishedCount = count;
        if (Changed == null)
            return;
        foreach (Action<float, int> observer in Changed.GetInvocationList())
            try
            {
                observer(multiplier, count);
            }
            catch (Exception error) { Debug.LogException(error, this); }
    }

    private readonly struct SlowEffect
    {
        public readonly float Multiplier;
        public readonly double EndsAt;
        public SlowEffect(float multiplier, double endsAt)
        {
            Multiplier = multiplier;
            EndsAt = endsAt;
        }
    }
}
