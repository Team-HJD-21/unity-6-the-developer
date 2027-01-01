using System;
using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Progress = AllyPlayerActionIntent.Progress;

/// <summary>NavMesh 경로를 이동 의도로 변환합니다. Rigidbody나 Scene을 직접 조작하지 않습니다.</summary>
internal sealed class AllyPlayerNavigation
{
    private readonly NavMeshPath _path = new();
    private readonly NavMeshPath _previewPath = new();
    private readonly Vector2[] _routeStep = new Vector2[2];
    private readonly float _arrivalDistance, _sampleRadius, _refreshSeconds;
    // 기존 지면·발 크기·장애물 검사 연결 지점. 검사 없는 경로를 안전하다고 가정하지 않습니다.
    private readonly Func<Vector2[], bool, bool> _isRouteSafe;
    private Vector2[] _corners;
    private Vector2 _destination;
    private int _corner;
    internal Vector2? CurrentWaypoint => _corners != null && _corner < _corners.Length ? _corners[_corner] : null;
    private double _refreshAt;

    internal AllyPlayerNavigation(float arrivalDistance, float sampleRadius, float refreshSeconds,
        Func<Vector2[], bool> isRouteSafe)
    {
        if (!float.IsFinite(arrivalDistance) || arrivalDistance <= 0f) throw new ArgumentOutOfRangeException(nameof(arrivalDistance));
        if (!float.IsFinite(sampleRadius) || sampleRadius <= 0f) throw new ArgumentOutOfRangeException(nameof(sampleRadius));
        if (!float.IsFinite(refreshSeconds) || refreshSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(refreshSeconds));
        _arrivalDistance = arrivalDistance;
        _sampleRadius = sampleRadius;
        _refreshSeconds = refreshSeconds;
        if (isRouteSafe == null) throw new ArgumentNullException(nameof(isRouteSafe));
        _isRouteSafe = (route, _) => isRouteSafe(route);
    }

    internal AllyPlayerNavigation(GameObject owner, PlayerDirectionalColliders colliders)
    {
        _arrivalDistance = .18f;
        _sampleRadius = 1.2f;
        _refreshSeconds = .4f;
        var ground = PlayerTurretPlacementRules.FindGround(owner.scene);
        var filter = new ContactFilter2D();
        filter.SetLayerMask(Physics2D.GetLayerCollisionMask(owner.layer));
        filter.useTriggers = false;
        var hits = new List<RaycastHit2D>();
        _isRouteSafe = (route, exactFirstSegment) =>
            IsRouteSafe(owner, colliders, ground, filter, hits, route, exactFirstSegment);
    }

    private static bool IsRouteSafe(GameObject owner, PlayerDirectionalColliders colliders, Tilemap ground,
        ContactFilter2D filter, List<RaycastHit2D> hits, Vector2[] route, bool exactFirstSegment)
    {
        if (colliders == null || ground == null) return false;
        Bounds footprint = colliders.GroundBounds;
        Vector2 footOffset = (Vector2)footprint.center - (Vector2)owner.transform.position;
        Vector2 actualSize = footprint.size;
        Vector2 paddedSize = actualSize + Vector2.one * .05f;
        bool firstSegment = exactFirstSegment;
        for (int i = 1; i < route.Length; i++)
        {
            Vector2 origin = route[i - 1] + footOffset;
            Vector2 delta = route[i] - route[i - 1];
            float distance = delta.magnitude;
            int steps = Mathf.Max(1, Mathf.CeilToInt(distance * 2f));
            for (int step = 1; step <= steps; step++)
            {
                footprint.center = origin + delta * (step / (float)steps);
                if (!PlayerTurretPlacementRules.IsOnGround(ground, footprint)) return false;
            }
            if (distance < .01f) continue;
            // 구조물 가장자리에서 NavMesh로 복귀할 수 있도록 첫 이동 구간은 실제 발 크기로 검사합니다.
            Vector2 size = firstSegment ? actualSize : paddedSize;
            firstSegment = false;
            owner.scene.GetPhysicsScene2D().BoxCast(origin, size, 0f, delta / distance, distance, filter, hits);
            foreach (var hit in hits)
            {
                var obstacle = hit.collider;
                if (obstacle == null || obstacle.gameObject.scene != owner.scene ||
                    obstacle.transform.IsChildOf(owner.transform) || obstacle.CompareTag("Ground") ||
                    obstacle.gameObject == ground.gameObject ||
                    obstacle.attachedRigidbody?.bodyType == RigidbodyType2D.Dynamic ||
                    obstacle.GetComponentInParent<PlayerInfo>() != null ||
                    obstacle.GetComponentInParent<EnemyHealth>() != null) continue;
                return false;
            }
        }
        return true;
    }

    internal AllyPlayerActionIntent Tick(Vector2 position, Vector2 feet, Vector2 destination, double now, bool canAct,
        float maxPathLength = float.PositiveInfinity, bool allowSampledEnd = false)
    {
        if (!canAct) { Cancel(); return AllyPlayerActionIntent.Stop(Progress.Blocked); }
        if (!AllyPlayerMath.IsFinite(position) || !AllyPlayerMath.IsFinite(feet) ||
            !AllyPlayerMath.IsFinite(destination) || !double.IsFinite(now))
        { Cancel(); return AllyPlayerActionIntent.Stop(Progress.Failed); }
        if (Vector2.Distance(position, destination) <= _arrivalDistance)
        { Cancel(); return new(Progress.Completed, aimPoint: destination); }

        Vector2 offset = feet - position;
        if (_corners == null || now >= _refreshAt || now < _refreshAt - _refreshSeconds ||
            Vector2.Distance(_destination, destination) > _arrivalDistance ||
            (float.IsFinite(maxPathLength) && Vector2.Distance(position, _corners[^1]) <= _arrivalDistance))
        {
            Cancel();
            _destination = destination;
            _refreshAt = now + _refreshSeconds;
            if (!TryCalculateRoute(feet, destination + offset, offset, _path, out _corners, maxPathLength))
            { Cancel(); return AllyPlayerActionIntent.Stop(Progress.Failed); }
            _corner = 1;
        }
        while (_corner < _corners.Length && Vector2.Distance(position, _corners[_corner]) <= _arrivalDistance) _corner++;
        // 지점 이동은 NavMesh가 보정한 끝점에서도 완료됩니다. 전투·수리는 계획한 위치가 필요합니다.
        if (_corner >= _corners.Length)
        { Cancel(); return AllyPlayerActionIntent.Stop(allowSampledEnd ? Progress.Completed : Progress.Failed); }
        return new(Progress.Running, (_corners[_corner] - position).normalized, destination);
    }

    /// <summary>현재 이동 경로를 변경하지 않고 실제 도달 가능한 접근 위치를 계산합니다.</summary>
    internal bool TryGetReachableDestination(Vector2 position, Vector2 feet, Vector2 destination, out Vector2 reachable)
    {
        reachable = default;
        Vector2 offset = feet - position;
        if (!TryCalculateRoute(feet, destination + offset, offset, _previewPath, out var route)) return false;
        reachable = route[route.Length - 1];
        return Vector2.Distance(position, reachable) > _arrivalDistance;
    }

    /// <summary>회피·이동 사격에서 직선으로 이동할 지면과 장애물을 확인합니다.</summary>
    internal bool CanStepDirectly(Vector2 position, Vector2 feet, Vector2 destination)
    {
        Vector2 offset = feet - position;
        return NavMesh.SamplePosition(feet, out var start, .2f, NavMesh.AllAreas) &&
            NavMesh.SamplePosition(destination + offset, out var end, .2f, NavMesh.AllAreas) &&
            !NavMesh.Raycast(start.position, end.position, out _, NavMesh.AllAreas) &&
            _isRouteSafe(new[] { position, destination }, false);
    }

    internal bool CanWanderStep(Vector2 position, Vector2 feet, Vector2 destination)
    {
        Vector2 end = feet + (destination - position);
        return NavMesh.SamplePosition(feet, out var start, .02f, NavMesh.AllAreas) &&
            NavMesh.SamplePosition(end, out var finish, .02f, NavMesh.AllAreas) &&
            !NavMesh.Raycast(start.position, finish.position, out _, NavMesh.AllAreas) &&
            CanFollowRouteStep(position, destination);
    }

    // 경로가 이미 검증한 코너 쪽으로 돌아갈 때는 첫 구간과 동일한 실제 발 크기를 사용합니다.
    internal bool CanFollowRouteStep(Vector2 position, Vector2 destination)
    {
        _routeStep[0] = position;
        _routeStep[1] = destination;
        return _isRouteSafe(_routeStep, true);
    }

    private bool TryCalculateRoute(Vector2 feet, Vector2 destination, Vector2 offset, NavMeshPath path,
        out Vector2[] route, float maxPathLength = float.PositiveInfinity)
    {
        route = null;
        if (!NavMesh.SamplePosition(feet, out var start, _sampleRadius, NavMesh.AllAreas) ||
            !NavMesh.SamplePosition(destination, out var end, _sampleRadius, NavMesh.AllAreas) ||
            !NavMesh.CalculatePath(start.position, end.position, NavMesh.AllAreas, path) ||
            path.status != NavMeshPathStatus.PathComplete) return false;
        var corners = path.corners;
        if (corners.Length < 2) return false;
        // 시작점 샘플 위치가 실제 발에서 떨어지면 그 접근 구간도 검증합니다.
        bool prependStart = Vector2.Distance(feet, corners[0]) > .01f;
        int firstCorner = prependStart ? 1 : 0;
        int count = corners.Length;
        if (float.IsFinite(maxPathLength))
        {
            // 직선으로 목적지를 자르면 장애물 안에 놓일 수 있으므로 경로를 따라 이동할 구간만 남깁니다.
            Vector2 previous = feet;
            for (int i = 0; i < count; i++)
            {
                Vector2 next = corners[i];
                float length = Vector2.Distance(previous, next);
                if (length >= maxPathLength)
                {
                    corners[i] = Vector2.MoveTowards(previous, next, maxPathLength);
                    count = i + 1;
                    break;
                }
                maxPathLength -= length;
                previous = next;
            }
        }
        route = new Vector2[count + firstCorner];
        if (prependStart) route[0] = feet - offset;
        for (int i = 0; i < count; i++) route[i + firstCorner] = (Vector2)corners[i] - offset;
        return _isRouteSafe(route, true);
    }

    internal void Cancel() { _corners = null; _corner = 0; _refreshAt = 0; }
}
