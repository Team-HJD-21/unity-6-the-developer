using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>같은 플레이어의 냉각총과 분신이 남긴 감속 지대, 연속 노출과 빙결 사망을 관리합니다.</summary>
public sealed partial class PlayerCryoSpray
{
    private sealed class Frost
    {
        internal double Start, Last, FrozenUntil, ImmuneUntil;
        internal bool Explodes;
        internal SpriteRenderer Ice;
    }
    private sealed class Patch
    {
        internal Vector2 Point;
        internal float Radius;
        internal double Until;
        internal SpriteRenderer Art;
    }
    private const float ContactGap = .18f;
    private const float ShatterRadius = 3f;
    private const int ShatterDamage = 40;
    private readonly Dictionary<EnemyHealth, Frost> _cold = new();
    private readonly List<EnemyHealth> _thawed = new();
    private readonly List<Patch> _patches = new();
    private readonly List<Collider2D> _fieldHits = new();
    private readonly HashSet<EnemyHealth> _slowed = new();
    private readonly Queue<Vector2> _bursts = new();
    private Transform _iceRoot;
    private double _nextFieldTick;
    private bool _hasActivePatches;
    private static Sprite _patchSprite, _iceSprite;

    private Transform IceRoot
    {
        get
        {
            if (_iceRoot != null) return _iceRoot;
            _iceRoot = new GameObject("Cryo Fields").transform;
            SceneManager.MoveGameObjectToScene(_iceRoot.gameObject, gameObject.scene);
            return _iceRoot;
        }
    }

    // 오래 누르거나 분신과 양손을 함께 사용해도 같은 자리에 지대를 계속 쌓지 않습니다.
    private void LeaveFrost(Vector2 origin, Vector2 axis, float range, float width)
    {
        double now = FieldSimulationTime.Seconds(this);
        for (int i = 1; i <= 4; i++)
        {
            float along = range * (i - .45f) / 4;
            Vector2 point = origin + axis * along;
            if (IsObstructed(origin, point)) break;
            float radius = Mathf.Max(.76f, Mathf.Lerp(_muzzleHalfWidth, width, along / _range));
            Patch free = null;
            foreach (var patch in _patches)
            {
                if (patch.Until <= now) { free ??= patch; continue; }
                if ((point - patch.Point).sqrMagnitude > .36f * radius * radius) continue;
                free = patch;
                break;
            }
            if (free == null)
            {
                if (_patches.Count >= 96) continue;
                if (_patchSprite == null) _patchSprite = PlayerSupportArt.Draw("Frost",
                    "....cccc.....","..ccxccccc...","..cccxcccccc.",".ccccc##cccx.","ccccccxcccccc",
                    "cc#cccxcc#ccc","cccxcccxccccc","cccx##ccxxccc",".cccxcxccc#c.",".cccxccxcccc.",
                    "..ccccccccc..","....cccccc...",".....ccc.....");
                free = new Patch { Art = PlayerSupportArt.Part(IceRoot, "Frost", _patchSprite, -2) };
                _patches.Add(free);
            }
            free.Point = point;
            free.Radius = radius;
            free.Until = now + PlayerSkillResearch.IceFieldSeconds;
            _hasActivePatches = true;
            free.Art.enabled = true;
            free.Art.color = new Color(1, 1, 1, .35f);
            free.Art.transform.position = point;
            free.Art.transform.localScale = Vector3.one * (radius * 2);
        }
    }

    internal void BreakFreezeContact()
    {
        foreach (var frost in _cold.Values) frost.Last = double.NegativeInfinity;
    }

    private void BuildFreeze(EnemyHealth target, int rank)
    {
        double now = FieldSimulationTime.Seconds(this);
        if (!_cold.TryGetValue(target, out var frost))
        {
            _cold.Add(target, new Frost { Start = now, Last = now });
            return;
        }
        if (now < frost.ImmuneUntil) return;
        if (now - frost.Last > ContactGap) frost.Start = now;
        frost.Last = now;
        if (now - frost.Start + .00001 < PlayerSkillResearch.FreezeBuildSeconds) return;
        Freeze(target, now, rank >= 5);
    }

    private void Freeze(EnemyHealth target, double now, bool explodes)
    {
        _cold.TryGetValue(target, out var frost);
        if (frost != null && now < frost.ImmuneUntil) return;
        bool boss = target.TryGetComponent<BossEnemyController>(out _) || target.TryGetComponent<BossDamageRule>(out _);
        // 적의 감속 API는 0 배율을 거부합니다. 일반 적은 감속과 경로 정지를 함께 쓰고 보스는 감속만 적용합니다.
        if (!target.TryGetComponent<IAttackSlowEffectReceiver>(out var receiver) ||
            !receiver.TryApplySlow(boss ? .4f : .0001f, PlayerSkillResearch.FreezeSeconds, AttackSourceType.Player)) return;
        if (frost == null) _cold.Add(target, frost = new Frost());
        frost.Last = double.NegativeInfinity;
        frost.ImmuneUntil = now + PlayerSkillResearch.FreezeSeconds + PlayerSkillResearch.FreezeImmunity;
        if (boss) return;
        frost.FrozenUntil = now + PlayerSkillResearch.FreezeSeconds;
        frost.Explodes = explodes;
        if (explodes) target.Died += OnFrozenDeath;
        if (target.TryGetComponent<EnemyMovement>(out var movement)) movement.Brake();
        if (_iceSprite == null) _iceSprite = PlayerSupportArt.Draw("Ice",
            ".....#.....","..#..#c....","..#c.#c..#.","#.#cc#c.#c.","c#cccccc#c#",
            "cc#cc#ccccc",".cc#ccxccx.",".xcxccxcxx.","...xxxxx...");
        frost.Ice = PlayerSupportArt.Part(IceRoot, "Freeze", _iceSprite, 6);
        frost.Ice.transform.position = target.transform.position;
        frost.Ice.transform.localScale = Vector3.one * 1.8f;
    }

    private void OnFrozenDeath(EnemyHealth target)
    {
        if (!_cold.TryGetValue(target, out var frost) || !frost.Explodes ||
            frost.FrozenUntil <= FieldSimulationTime.Seconds(this)) return;
        frost.Explodes = false;
        _bursts.Enqueue(target.transform.position);
    }

    private void TickColdEffects()
    {
        // 만료한 지대의 스프라이트는 다음 분사에 재사용하되, 대기 중인 지대만 남으면 순회를 멈춥니다.
        if (!_hasActivePatches && _cold.Count == 0 && _bursts.Count == 0) return;
        double now = FieldSimulationTime.Seconds(this);
        foreach (var pair in _cold)
        {
            var enemy = pair.Key;
            var frost = pair.Value;
            bool gone = enemy == null || enemy.IsDead || !enemy.isActiveAndEnabled;
            if (frost.Ice != null)
            {
                if (gone || now >= frost.FrozenUntil) Thaw(enemy, frost);
                else
                {
                    if (enemy.TryGetComponent<EnemyMovement>(out var movement)) movement.Brake();
                    frost.Ice.transform.position = enemy.transform.position;
                }
            }
            if (gone || (now >= frost.ImmuneUntil && now - frost.Last > ContactGap)) _thawed.Add(enemy);
        }
        foreach (var enemy in _thawed) _cold.Remove(enemy);
        _thawed.Clear();

        // 사망 콜백 안에서 다른 적에게 즉시 피해를 주면 같은 목록을 재진입하므로 별도 단계에서 처리합니다.
        while (_bursts.Count > 0) Shatter(_bursts.Dequeue(), now);
        if (!_hasActivePatches || now < _nextFieldTick) return;
        _nextFieldTick = now + .12;
        _hasActivePatches = false;
        _slowed.Clear();
        foreach (var patch in _patches)
        {
            if (patch.Until <= now) { patch.Art.enabled = false; continue; }
            _hasActivePatches = true;
            patch.Art.color = new Color(1, 1, 1, .35f * Mathf.Clamp01((float)(patch.Until - now) * 2));
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(patch.Point, patch.Radius, _enemies, _fieldHits);
            foreach (var hit in _fieldHits)
            {
                var enemy = hit.GetComponentInParent<EnemyHealth>();
                if (enemy == null || enemy.gameObject.scene != gameObject.scene || _slowed.Contains(enemy) ||
                    !IsCurrentMatchTarget(enemy) || BlockedByWall(patch.Point, hit.ClosestPoint(patch.Point))) continue;
                if (enemy.TryGetComponent<IAttackSlowEffectReceiver>(out var receiver) &&
                    receiver.TryApplySlow(SlowMultiplier, .18f, AttackSourceType.Player)) _slowed.Add(enemy);
            }
        }
        _fieldHits.Clear();
        _slowed.Clear();
    }

    private bool BlockedByWall(Vector2 from, Vector2 to)
    {
        var delta = to - from;
        if (delta.sqrMagnitude < .0001f) return false;
        gameObject.scene.GetPhysicsScene2D().Raycast(from, delta.normalized, delta.magnitude, _obstacles, _walls);
        foreach (var hit in _walls) if (PlayerBullet.IsWorldObstacle(hit.collider, gameObject)) return true;
        return false;
    }

    private void Shatter(Vector2 center, double now)
    {
        _slowed.Clear();
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, ShatterRadius, _enemies, _fieldHits);
        foreach (var hit in _fieldHits)
        {
            var enemy = hit.GetComponentInParent<EnemyHealth>();
            if (enemy == null || enemy.gameObject.scene != gameObject.scene || !IsCurrentMatchTarget(enemy) ||
                BlockedByWall(center, hit.ClosestPoint(center)) || !_slowed.Add(enemy)) continue;
            // 폭발로 새로 얼어붙은 적은 추가 폭발을 만들지 않습니다.
            if (enemy.TryTakeCryoDamage(ShatterDamage) && enemy != null && !enemy.IsDead)
                Freeze(enemy, now, false);
        }
    }

    private void Thaw(EnemyHealth enemy, Frost frost)
    {
        if (enemy != null) enemy.Died -= OnFrozenDeath;
        if (frost.Ice != null) DestroyIce(frost.Ice.gameObject);
        frost.Ice = null;
    }

    private static void DestroyIce(GameObject obj)
    {
        if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj);
    }

    internal void ClearColdEffects()
    {
        foreach (var pair in _cold) if (pair.Key != null) pair.Key.Died -= OnFrozenDeath;
        _cold.Clear();
        _patches.Clear();
        _hasActivePatches = false;
        _fieldHits.Clear();
        _bursts.Clear();
        _slowed.Clear();
        if (_iceRoot != null) DestroyIce(_iceRoot.gameObject);
        _iceRoot = null;
        _nextFieldTick = 0;
    }
}
