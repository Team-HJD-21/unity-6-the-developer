using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>저격 충전 중에만 게이지와 화면 안 적의 약점 방향을 표시합니다. 적 프리팹에는 표시물을 붙이지 않습니다.</summary>
internal sealed class PlayerSniperWeakPoints
{
    private readonly Transform _root;
    private readonly SpriteRenderer _bar;
    private readonly List<SpriteRenderer> _arcs = new();
    private readonly List<Collider2D> _hits = new();
    private readonly Dictionary<EnemyHealth, Bounds> _visible = new();
    private readonly ContactFilter2D _filter;
    private static Sprite _arc;

    internal PlayerSniperWeakPoints(Transform player)
    {
        _root = new GameObject("Sniper Focus").transform;
        _root.SetParent(player, false);
        var background = PlayerSupportArt.Part(_root, "Charge", PlayerSupportArt.Pixel, 10);
        background.transform.localPosition = Vector3.up * 1.7f;
        background.transform.localScale = new Vector3(2.2f, .22f, 1);
        background.color = new Color32(14, 24, 39, 255);
        _bar = PlayerSupportArt.Part(_root, "Fill", PlayerSupportArt.Pixel, 11);
        _filter = new ContactFilter2D { useTriggers = true, useLayerMask = true, layerMask = LayerMask.GetMask("EnemyHurtbox") };
    }

    // 각 개체의 방향은 고정합니다. 조준을 취소했다가 다시 눌러도 유리한 방향으로 바뀌지 않습니다.
    internal static Vector2 Side(EnemyHealth enemy)
    {
        uint hash = unchecked((uint)enemy.GetHashCode() * 2654435761u);
        return (hash >> 30) switch { 0 => Vector2.right, 1 => Vector2.up, 2 => Vector2.left, _ => Vector2.down };
    }

    internal void Show(float charge, bool expose)
    {
        _root.gameObject.SetActive(true);
        _bar.transform.localScale = new Vector3(2f * charge, .11f, 1);
        _bar.transform.localPosition = new Vector3(charge - 1, 1.7f, 0);
        _bar.color = charge >= 1 ? new Color32(255, 204, 83, 255) : new Color32(87, 230, 255, 255);
        _visible.Clear();
        var camera = expose ? Camera.main : null;
        if (camera != null) Collect(camera);
        int index = 0;
        foreach (var pair in _visible)
        {
            if (index == _arcs.Count)
            {
                // 금색 외곽과 밝은 날을 가진 호를 90도씩 돌려 공격할 면을 표시합니다.
                if (_arc == null) _arc = PlayerSupportArt.Draw("Weak Side",
                    "xgxx...", ".x#gx..", "..x#gx.", "...x#gx", "...x#gx", "..cg##x",
                    "...x#gx", "...x#gx", "..x#gx.", ".x#gx..", "xgxx...");
                _arcs.Add(PlayerSupportArt.Part(_root, "Weak Side", _arc, 9));
            }
            var arc = _arcs[index++];
            var side = Side(pair.Key);
            Vector2 half = pair.Value.extents;
            float size = Mathf.Clamp(Mathf.Max(half.x, half.y) * 1.3f, .85f, 2.8f);
            float offset = Mathf.Abs(Vector2.Dot(half, side)) + .12f;
            arc.transform.SetPositionAndRotation((Vector2)pair.Value.center + side * offset,
                Quaternion.Euler(0, 0, Mathf.Atan2(side.y, side.x) * Mathf.Rad2Deg));
            arc.transform.localScale = Vector3.one * (size / _arc.bounds.size.y);
            arc.enabled = true;
        }
        for (; index < _arcs.Count; index++) _arcs[index].enabled = false;
    }

    private void Collect(Camera camera)
    {
        var scene = _root.gameObject.scene;
        var time = _root.GetComponentInParent<PlayerMatchPresence>()?.TimeSource ??
                   _root.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
        float depth = camera.WorldToViewportPoint(_root.position).z;
        Vector2 min = camera.ViewportToWorldPoint(new Vector3(0, 0, depth));
        Vector2 max = camera.ViewportToWorldPoint(new Vector3(1, 1, depth));
        scene.GetPhysicsScene2D().OverlapBox((min + max) * .5f, max - min, 0, _filter, _hits);
        foreach (var hit in _hits)
        {
            if (hit == null || hit.gameObject.scene != scene) continue;
            var enemy = hit.GetComponentInParent<EnemyHealth>();
            if (enemy == null || !enemy.CanBeAttackedBy(AttackSourceType.Player) ||
                !PlayerSpannerTargeting.SharesMatchExecution(time, enemy.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) continue;
            if (_visible.TryGetValue(enemy, out var bounds)) bounds.Encapsulate(hit.bounds);
            else bounds = hit.bounds;
            _visible[enemy] = bounds;
        }
    }

    // 발사 순간 표시한 적 중 약점 쪽에서 진입하는 탄환만 확정 치명타를 받습니다.
    internal HashSet<EnemyHealth> Snapshot(Vector2 direction)
    {
        HashSet<EnemyHealth> targets = null;
        foreach (var enemy in _visible.Keys)
            if (enemy != null && Vector2.Dot(Side(enemy), -direction) >= .7071f)
                (targets ??= new()).Add(enemy);
        return targets;
    }

    internal void Hide()
    {
        _visible.Clear();
        _root.gameObject.SetActive(false);
    }
}
