using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>같은 플레이어의 냉각총과 분신이 남긴 감속 지대와 동상, 탄창 소진 시 빙하기를 관리합니다.</summary>
public sealed partial class PlayerCryoSpray
{
    private sealed class Frost
    {
        internal double FrozenUntil, ImmuneUntil;
        internal SpriteRenderer Ice;
    }
    private sealed class Patch
    {
        internal Vector2 Point;
        internal double Started, Until, BurstUntil;
        internal float MaxRadius;
        internal SpriteRenderer Art;
        private float _radius, _opacity;
        private PlayerCryoArt.SpireCluster _crystals;

        internal float Radius(double now) =>
            MaxRadius * Mathf.Lerp(.12f, 1f, (float)(now - Started) / SpreadSeconds);

        internal float Draw(double now)
        {
            float radius = Radius(now);
            float opacity = .88f * Mathf.Clamp01((float)(Until - now) * 2f);
            // 펼쳐진 뒤 녹기 전까지는 매 프레임 스프라이트와 크기를 다시 쓰지 않습니다.
            if (_radius == radius && _opacity == opacity) return radius;
            _radius = radius;
            _opacity = opacity;
            PlayerCryoArt.DrawGround(Art, radius, MaxRadius, opacity);
            return radius;
        }

        // 감속은 즉시 끝내고, 결정이 솟는 동안 바닥 얼음만 차츰 걷어냅니다.
        internal void DrawBurst(double now, ref Material material)
        {
            float t = 1f - Mathf.Clamp01((float)(BurstUntil - now) / BurstSeconds);
            PlayerCryoArt.DrawGround(Art, MaxRadius, MaxRadius, PlayerCryoArt.BurstOpacity(t));
            _crystals ??= new PlayerCryoArt.SpireCluster("Ice Age", field: true);
            _crystals.Raise(Art.transform.parent, ref material, Point, MaxRadius, t);
        }

        internal void Hide()
        {
            if (_radius == 0) return;
            _radius = 0;
            Art.enabled = false;
            _crystals?.Hide();
        }
    }
    private const float BurstSeconds = .55f;
    private const float SpreadSeconds = .35f;
    private const float RefreshDistance = .5f;
    private const int ShatterDamage = 40;
    private readonly Dictionary<EnemyHealth, Frost> _cold = new();
    private readonly List<EnemyHealth> _thawed = new();
    private readonly List<Patch> _patches = new();
    private readonly List<Collider2D> _fieldHits = new();
    private readonly HashSet<EnemyHealth> _slowed = new();
    private Transform _iceRoot;
    private double _nextFieldTick;
    private bool _hasActivePatches;
    private static Sprite _iceSprite;
    private Material _fieldMaterial, _spireMaterial;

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

    private static Vector2 FrostOrigin(EnemyHealth target)
    {
        var foot = target.transform.Find("Foot");
        if (foot == null) return target.transform.position;
        return foot.TryGetComponent<Collider2D>(out var body) ? foot.TransformPoint(body.offset) : foot.position;
    }

    private static float FieldRadius(Collider2D hitbox)
    {
        Vector2 size = hitbox.bounds.size;
        return Mathf.Clamp(1.75f + Mathf.Max(size.x, size.y) * .5f, 2f, 4f);
    }

    private bool OnIce(Collider2D hit)
    {
        double now = FieldSimulationTime.Seconds(this);
        foreach (var patch in _patches)
        {
            if (patch.Until <= now) continue;
            Vector2 point = hit.ClosestPoint(patch.Point);
            float radius = patch.Radius(now);
            if ((point - patch.Point).sqrMagnitude <= radius * radius && !BlockedByWall(patch.Point, point)) return true;
        }
        return false;
    }

    private void LeaveFrost(Vector2 point, float radius)
    {
        double now = FieldSimulationTime.Seconds(this);
        Patch free = null;
        foreach (var patch in _patches)
        {
            if (patch.BurstUntil > now) continue;
            if (patch.Until <= now) { free ??= patch; continue; }
            if ((point - patch.Point).sqrMagnitude > RefreshDistance * RefreshDistance) continue;
            // 같은 자리에 연속 적중하면 진행도와 중심은 유지하고 더 큰 적의 반경을 사용합니다.
            patch.MaxRadius = Mathf.Max(patch.MaxRadius, radius);
            patch.Until = now + PlayerSkillResearch.IceFieldSeconds;
            return;
        }
        if (free == null)
        {
            if (_patches.Count >= 96) return;
            var ground = new GameObject("Frost");
            ground.transform.SetParent(IceRoot, false);
            free = new Patch { Art = PlayerCryoArt.CreateGround(ground, ref _fieldMaterial) };
            _patches.Add(free);
        }
        free.Hide();
        free.Point = point;
        free.MaxRadius = radius;
        free.Started = now;
        free.Until = now + PlayerSkillResearch.IceFieldSeconds;
        free.Art.transform.position = point;
        free.Draw(now);
        _hasActivePatches = true;
    }

    // 양손과 분신이 같은 지대를 사용합니다. 같은 적이 여러 지대에 걸쳐도 한 번만 피해를 받습니다.
    internal void TriggerIceAge()
    {
        if (!_hasActivePatches || !TryGetComponent<PlayerSkillResearch>(out var research) ||
            research.PassiveRank(PlayerPassiveSkill.CryoTrait) < 5) return;
        double now = FieldSimulationTime.Seconds(this);
        _slowed.Clear();
        foreach (var patch in _patches)
        {
            if (patch.Until <= now) continue;
            patch.Until = now;
            patch.BurstUntil = now + BurstSeconds;
            patch.DrawBurst(now, ref _spireMaterial);
            Shatter(patch.Point, patch.MaxRadius, now);
        }
        _fieldHits.Clear();
        _slowed.Clear();
    }

    private static bool IsBoss(EnemyHealth target) =>
        target.TryGetComponent<BossEnemyController>(out _) || target.TryGetComponent<BossDamageRule>(out _);

    private void ApplyIceAge(EnemyHealth target, double now)
    {
        _cold.TryGetValue(target, out var frost);
        if (frost != null && now < frost.ImmuneUntil) return;
        if (!target.TryGetComponent<IAttackSlowEffectReceiver>(out var receiver)) return;
        if (IsBoss(target))
        {
            if (!receiver.TryApplySlow(.4f, PlayerSkillResearch.FreezeSeconds, AttackSourceType.Player)) return;
            if (frost == null) _cold.Add(target, frost = new Frost());
        }
        else
        {
            frost = Freeze(target, receiver, now, PlayerSkillResearch.FreezeSeconds);
            if (frost == null) return;
        }
        frost.ImmuneUntil = now + PlayerSkillResearch.FreezeSeconds + PlayerSkillResearch.FreezeImmunity;
    }

    // 완충 궁극기는 빙하기의 재빙결 면역과 독립적으로 적용하며 보스는 감속만 받습니다.
    internal bool TryFreezeFromBurst(EnemyHealth target, IAttackSlowEffectReceiver receiver, float seconds) =>
        !IsBoss(target) && Freeze(target, receiver, FieldSimulationTime.Seconds(this), seconds) != null;

    private Frost Freeze(EnemyHealth target, IAttackSlowEffectReceiver receiver, double now, float seconds)
    {
        // 적 감속 API는 0을 허용하지 않으므로 속도를 최소화하고 매 프레임 추적 이동을 멈춥니다.
        if (!receiver.TryApplySlow(.0001f, seconds, AttackSourceType.Player)) return null;
        if (!_cold.TryGetValue(target, out var frost)) _cold.Add(target, frost = new Frost());
        frost.FrozenUntil = System.Math.Max(frost.FrozenUntil, now + seconds);
        if (target.TryGetComponent<EnemyMovement>(out var movement)) movement.Brake();
        if (_iceSprite == null) _iceSprite = PlayerSupportArt.Draw("Ice",
            ".....#.....","..#..#c....","..#c.#c..#.","#.#cc#c.#c.","c#cccccc#c#",
            "cc#cc#ccccc",".cc#ccxccx.",".xcxccxcxx.","...xxxxx...");
        if (frost.Ice == null) frost.Ice = PlayerSupportArt.Part(IceRoot, "Freeze", _iceSprite, 6);
        frost.Ice.transform.position = target.transform.position;
        frost.Ice.transform.localScale = Vector3.one * 1.8f;
        return frost;
    }

    private void TickColdEffects()
    {
        // 만료한 지대의 스프라이트는 다음 분사에 재사용하되, 대기 중인 지대만 남으면 순회를 멈춥니다.
        if (!_hasActivePatches && _cold.Count == 0) return;
        double now = FieldSimulationTime.Seconds(this);
        foreach (var pair in _cold)
        {
            var enemy = pair.Key;
            var frost = pair.Value;
            bool gone = enemy == null || enemy.IsDead || !enemy.isActiveAndEnabled;
            if (frost.Ice != null)
            {
                if (gone || now >= frost.FrozenUntil) Thaw(frost);
                else
                {
                    if (enemy.TryGetComponent<EnemyMovement>(out var movement)) movement.Brake();
                    frost.Ice.transform.position = enemy.transform.position;
                }
            }
            if (gone || (now >= frost.FrozenUntil && now >= frost.ImmuneUntil)) _thawed.Add(enemy);
        }
        foreach (var enemy in _thawed) _cold.Remove(enemy);
        _thawed.Clear();

        if (!_hasActivePatches) return;
        // 결빙은 매 프레임 펼치고, 적 감속 판정만 기존 주기로 검사합니다.
        bool checkSlow = now >= _nextFieldTick;
        if (checkSlow) _nextFieldTick = now + .12;
        _hasActivePatches = false;
        _slowed.Clear();
        foreach (var patch in _patches)
        {
            if (patch.BurstUntil > now)
            {
                _hasActivePatches = true;
                patch.DrawBurst(now, ref _spireMaterial);
                continue;
            }
            if (patch.Until <= now) { patch.Hide(); continue; }
            _hasActivePatches = true;
            float radius = patch.Draw(now);
            if (!checkSlow) continue;
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(patch.Point, radius, _enemies, _fieldHits);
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

    private void Shatter(Vector2 center, float radius, double now)
    {
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, radius, _enemies, _fieldHits);
        foreach (var hit in _fieldHits)
        {
            var enemy = hit.GetComponentInParent<EnemyHealth>();
            if (enemy == null || enemy.gameObject.scene != gameObject.scene || !IsCurrentMatchTarget(enemy) ||
                BlockedByWall(center, hit.ClosestPoint(center)) || !_slowed.Add(enemy)) continue;
            if (enemy.TryTakeCryoDamage(ShatterDamage) && enemy != null && !enemy.IsDead)
                ApplyIceAge(enemy, now);
        }
    }

    private void Thaw(Frost frost)
    {
        if (frost.Ice != null) DestroyIce(frost.Ice.gameObject);
        frost.Ice = null;
    }

    private static void DestroyIce(Object obj)
    {
        if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj);
    }

    internal void ClearColdEffects()
    {
        _cold.Clear();
        _patches.Clear();
        _hasActivePatches = false;
        _fieldHits.Clear();
        _slowed.Clear();
        if (_iceRoot != null) DestroyIce(_iceRoot.gameObject);
        _iceRoot = null;
        if (_fieldMaterial != null) DestroyIce(_fieldMaterial);
        _fieldMaterial = null;
        if (_spireMaterial != null) DestroyIce(_spireMaterial);
        _spireMaterial = null;
        _nextFieldTick = 0;
    }
}
