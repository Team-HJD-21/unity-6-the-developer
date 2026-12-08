using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

/// <summary>플레이어 감지 Trigger 안의 적을 EnemyDetection에 등록합니다. Client는 상태를 쓰지 않습니다.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(CircleCollider2D))]
public sealed class PlayerEnemyDetector : MonoBehaviour
{
    [SerializeField] private Transform _owner;
    [SerializeField] private CircleCollider2D _range;
    [SerializeField] private LayerMask _enemyLayers = 1 << 23; // EnemyHurtbox
    private PlayerInfo _health;
    private PlayerMatchPresence _presence;
    private FieldSimulationActor _fieldActor;
    private int _detectorId;
    private readonly List<Collider2D> _hits = new(16);
    private readonly HashSet<EnemyDetection> _registered = new();
    private readonly HashSet<EnemyDetection> _current = new();
    private readonly List<EnemyDetection> _stale = new();
    // Core는 Player prefab의 Awake 이후에 Match presence를 추가할 수 있습니다.
    private PlayerMatchPresence Presence => _presence != null ? _presence :
        _presence = _owner != null ? _owner.GetComponent<PlayerMatchPresence>() : null;
    // 아군 AI에는 생성 후 FieldSimulationActor를 붙여 같은 Match의 필드 시계를 연결합니다.
    private FieldSimulationActor FieldActor => _fieldActor != null ? _fieldActor :
        _fieldActor = _owner != null ? _owner.GetComponentInParent<FieldSimulationActor>() : null;

    private void Awake()
    {
        if (_range == null) _range = GetComponent<CircleCollider2D>();
        if (_owner == null && _range.attachedRigidbody != null) _owner = _range.attachedRigidbody.transform;
        if (_owner != null)
        {
            _health = _owner.GetComponent<PlayerInfo>();
            _presence = _owner.GetComponent<PlayerMatchPresence>();
        }
        _detectorId = GetInstanceID();
    }

    private void OnEnable() { if (_health != null) _health.onDeath.AddListener(ClearRegistrations); }
    private void OnDisable()
    {
        if (_health != null) _health.onDeath.RemoveListener(ClearRegistrations);
        ClearRegistrations();
    }

    private bool CanDetect
    {
        get
        {
            if (!isActiveAndEnabled || _owner == null || !_owner.gameObject.activeInHierarchy ||
                _range == null || !_range.enabled || !_range.isTrigger ||
                (_health != null && (!_health.isActiveAndEnabled || _health.IsDestroyed))) return false;
            var manager = NetworkManager.Singleton;
            if (manager != null && manager.IsListening && !manager.IsServer) return false;
            var presence = Presence;
            if (presence != null && (presence.GameplayCancellation.IsCancellationRequested ||
                (presence.TimeSource != null && (!presence.CanReport ||
                    presence.Location != TeamHJD.Game.Domain.MatchPlayerLocation.Field)))) return false;
            return presence?.TimeSource != null || FieldActor?.GameplayCancellation.IsCancellationRequested != true;
        }
    }

    private void FixedUpdate() => RefreshDetection();

    /// <summary>현재 물리 겹침을 재조정해 이탈·Collider 교체·풀 재활성화에서도 등록을 보존/정리합니다.</summary>
    public void RefreshDetection()
    {
        if (!CanDetect) { ClearRegistrations(); return; }
        // Match 정지로 Rigidbody가 잠깐 빠질 때는 기존 탐지 상태를 유지합니다.
        if (!FieldSimulationTime.CanAdvance(this)) return;
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(_enemyLayers);
        _hits.Clear();
        _range.Overlap(filter, _hits);
        _current.Clear();
        var playerTime = Presence?.TimeSource ?? FieldActor?.TimeSource;
        foreach (var hit in _hits)
        {
            var target = hit != null ? hit.GetComponentInParent<EnemyDetection>() : null;
            if (IsEligible(target, playerTime)) _current.Add(target);
        }
        _stale.Clear();
        foreach (var target in _registered)
            if (target == null || !_current.Contains(target)) _stale.Add(target);
        foreach (var target in _stale)
        {
            _registered.Remove(target);
            if (target != null) target.UnregisterDetector(_detectorId);
        }
        foreach (var target in _current)
        {
            if (!CanDetect) { ClearRegistrations(); return; }
            _registered.Add(target);
            // EnemyDetection clears its IDs on disable. Idempotent registration
            // also restores the same pooled target while it is still in range.
            target.RegisterDetector(_detectorId);
        }
    }

    private bool IsEligible(EnemyDetection target, IMatchTime playerTime)
    {
        if (target == null || !target.isActiveAndEnabled || target.gameObject.scene != _owner.gameObject.scene) return false;
        var health = target.GetComponent<EnemyHealth>();
        if (health != null && (!health.isActiveAndEnabled || health.CurrentHealth <= 0)) return false;
        var network = target.GetComponent<EnemyNetworkDetection>();
        if (network != null && network.NetworkManager != null && network.NetworkManager.IsListening &&
            (!network.IsSpawned || !network.IsServer)) return false;
        var enemyTime = target.GetComponent<FieldSimulationActor>()?.TimeSource;
        if (playerTime == null) return enemyTime == null;
        if (enemyTime != null) return playerTime.Snapshot.MatchId.Equals(enemyTime.Snapshot.MatchId);
        var driver = target.GetComponent<EnemyNetworkController>();
        return driver != null && playerTime.Snapshot.MatchId.Value == driver.SimulationMatchId;
    }

    private void ClearRegistrations()
    {
        if (_registered.Count == 0) return;
        var targets = new EnemyDetection[_registered.Count];
        _registered.CopyTo(targets);
        _registered.Clear();
        foreach (var target in targets)
            if (target != null) target.UnregisterDetector(_detectorId);
    }
}
