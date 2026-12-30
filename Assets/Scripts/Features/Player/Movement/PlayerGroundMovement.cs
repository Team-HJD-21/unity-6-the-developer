using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>같은 씬의 이동 지면을 모아 걷기·대시·외력에 의한 이동 경로를 검사합니다.</summary>
public sealed class PlayerGroundMovement
{
    private readonly Tilemap[] _maps;
    private readonly float _stride;

    private PlayerGroundMovement(params Tilemap[] maps)
    {
        _maps = maps;
        float smallest = float.PositiveInfinity;
        foreach (var map in maps)
        {
            Vector3 cell = map.layoutGrid != null ? map.layoutGrid.cellSize : map.cellSize;
            Vector3 scale = map.transform.lossyScale;
            smallest = Mathf.Min(smallest, Mathf.Min(Mathf.Abs(cell.x * scale.x), Mathf.Abs(cell.y * scale.y)));
        }
        _stride = Mathf.Max(.01f, smallest * .25f);
    }

    public static PlayerGroundMovement Find(Scene scene)
    {
        var maps = new List<Tilemap>();
        var markers = new List<WalkableGround>();
        foreach (var root in scene.GetRootGameObjects())
        {
            root.GetComponentsInChildren(false, markers);
            foreach (var marker in markers)
                if (marker.isActiveAndEnabled) maps.Add(marker.GetComponent<Tilemap>());
        }
        if (maps.Count != 0) return new PlayerGroundMovement(maps.ToArray());

        // 아직 지면을 지정하지 않은 기존 씬은 종전의 육지 판정을 유지합니다.
        Tilemap land = PlayerTurretPlacementRules.FindGround(scene);
        return land != null ? new PlayerGroundMovement(land) : null;
    }

    internal bool IsAvailable
    {
        get
        {
            foreach (var map in _maps)
                if (map != null && map.isActiveAndEnabled) return true;
            return false;
        }
    }

    public bool Contains(Bounds feet)
    {
        if (_maps.Length == 1) return PlayerTurretPlacementRules.IsOnGround(_maps[0], feet);
        if (!PlayerSkillPlacementUtility.IsFinite(feet.center) || !PlayerSkillPlacementUtility.IsFinite(feet.size))
            return false;
        return Covers(0, feet.min, feet.max, feet.max);
    }

    // 직교 격자의 빈 셀과 발이 겹친 부분만 다음 지면에서 검사합니다.
    // 다리와 육지의 원점이 달라도 각 지면의 월드 좌표 경계로 잘라 틈을 구분합니다.
    private bool Covers(int index, Vector2 min, Vector2 max, Vector2 footprintMax)
    {
        while (index < _maps.Length && (_maps[index] == null || !_maps[index].isActiveAndEnabled)) index++;
        if (index == _maps.Length) return false;
        Tilemap map = _maps[index];
        float z = map.transform.position.z;
        Vector3Int first = map.WorldToCell(new Vector3(min.x, min.y, z));
        Vector3Int last = map.WorldToCell(new Vector3(max.x, max.y, z));
        // 셀 내부에서 자른 경계만 인접 셀에 맡기고, 발 자체의 끝점은 물까지 검사합니다.
        if (index > 0)
        {
            Vector3 lastOrigin = map.CellToWorld(last);
            if (max.x < footprintMax.x && last.x > first.x && lastOrigin.x >= max.x) last.x--;
            if (max.y < footprintMax.y && last.y > first.y && lastOrigin.y >= max.y) last.y--;
        }
        for (int y = first.y; y <= last.y; y++)
        for (int x = first.x; x <= last.x; x++)
        {
            var cell = new Vector3Int(x, y, first.z);
            if (map.HasTile(cell)) continue;
            if (index + 1 == _maps.Length) return false;
            Vector2 lower = map.CellToWorld(cell);
            Vector2 upper = map.CellToWorld(cell + new Vector3Int(1, 1, 0));
            if (!Covers(index + 1, Vector2.Max(min, lower), Vector2.Min(max, upper), footprintMax)) return false;
        }
        return true;
    }

    public static Vector2 ConstrainVelocity(Tilemap ground, Bounds feet, Vector2 velocity, float seconds)
    {
        if (ground == null || !ground.isActiveAndEnabled || seconds <= 0) return velocity;
        return new PlayerGroundMovement(ground).ConstrainVelocity(feet, velocity, seconds);
    }

    public Vector2 ConstrainVelocity(Bounds feet, Vector2 velocity, float seconds)
    {
        if (seconds <= 0 || !IsAvailable) return velocity;
        Vector2 delta = velocity * seconds;
        if (delta.sqrMagnitude <= 0) return velocity;
        Vector2 travel = Sweep(feet, delta);
        if ((travel - delta).sqrMagnitude < .00000001f) return velocity;

        // 해안을 비스듬히 밀 때 유효한 축 방향 이동은 유지합니다.
        Vector2 horizontal = Sweep(feet, new Vector2(delta.x, 0));
        Vector2 vertical = Sweep(feet, new Vector2(0, delta.y));
        if (horizontal.sqrMagnitude > travel.sqrMagnitude) travel = horizontal;
        if (vertical.sqrMagnitude > travel.sqrMagnitude) travel = vertical;
        return travel / seconds;
    }

    private Vector2 Sweep(Bounds feet, Vector2 delta)
    {
        // 끝점만 검사하면 대시가 좁은 바다를 건너뛸 수 있으므로 셀보다 짧게 나눕니다.
        int steps = Mathf.Max(1, Mathf.CeilToInt(delta.magnitude / _stride));
        float previous = 0;
        for (int i = 1; i <= steps; i++)
        {
            float fraction = (float)i / steps;
            if (Contains(feet, delta * fraction)) { previous = fraction; continue; }
            // 충돌 직전까지 접근하되 물 셀에는 발을 넣지 않습니다.
            float low = previous, high = fraction;
            for (int search = 0; search < 10; search++)
            {
                float mid = (low + high) * .5f;
                if (Contains(feet, delta * mid)) low = mid;
                else high = mid;
            }
            return delta * low;
        }
        return delta;
    }

    private bool Contains(Bounds feet, Vector2 delta)
    {
        feet.center += (Vector3)delta;
        return Contains(feet);
    }
}
