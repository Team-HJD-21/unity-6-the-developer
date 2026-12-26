using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>저격 연속 명중과 충전 상태를 표시하고 조준한 약점과 실제 명중을 구분합니다.</summary>
internal sealed class PlayerSniperWeakPoints
{
    private sealed class Mark
    {
        internal SpriteRenderer Sight;
        internal TextMeshPro Result;
        internal EnemyHealth Enemy;
        internal float Radius;
        internal int Volley;
        internal double Until;
        internal Vector2 Point, TargetOffset;
        internal bool Aligned(Vector2 origin, Vector2 direction)
        {
            Vector2 delta = Point - origin;
            float along = Vector2.Dot(delta, direction);
            return along > 0 && (delta - direction * along).sqrMagnitude <= Radius * Radius;
        }
    }

    private readonly Transform _root;
    private readonly SpriteRenderer _background, _bar;
    private readonly PlayerWeaponVisual _visual;
    private SpriteRenderer _primaryAura, _secondaryAura;
    private readonly List<Mark> _marks = new();
    private readonly List<Collider2D> _hits = new();
    private readonly Dictionary<EnemyHealth, Collider2D> _visible = new();
    private readonly Dictionary<EnemyHealth, (Vector2 Offset, float Radius)> _chargePoints = new();
    private readonly ContactFilter2D _filter;
    private int _charge, _count;
    private static Sprite _open, _locked, _impact, _aura;

    internal PlayerSniperWeakPoints(Transform player, PlayerWeaponVisual visual)
    {
        _visual = visual;
        _root = new GameObject("Sniper Focus").transform;
        _root.SetParent(player, false);
        // 플레이어가 적 뒤에 있어도 조준점과 명중 배율은 적의 몸 위에 보이도록 독립 정렬합니다.
        var overlay = _root.gameObject.AddComponent<SortingGroup>();
        overlay.sortAtRoot = true;
        overlay.sortingLayerName = "PlayerSkillPreview";
        overlay.sortingOrder = 19;
        if (_open == null)
        {
            _open = PlayerSupportArt.Draw("Weak Point",
                ".....xxx.....","....xxcxx....","...xxc#cxx...","..xxc...cxx..",".xxc.....cxx.",
                "xxc...x...cxx","xc#..x#x..#cx","xxc...x...cxx",".xxc.....cxx.","..xxc...cxx..",
                "...xxc#cxx...","....xxcxx....",".....xxx.....");
            _locked = PlayerSupportArt.Draw("Weak Lock",
                "x....xgx....x",".x..xg#gx..x.","..xxg###gxx..","..xg#xxx#gx..",".xg#x.g.x#gx.",
                "xg#x.g#g.x#gx","g##xg###gx##g","xg#x.g#g.x#gx",".xg#x.g.x#gx.","..xg#xxx#gx..",
                "..xxg###gxx..",".x..xg#gx..x.","x....xgx....x");
            _impact = PlayerSupportArt.Draw("Weak Hit",
                "g....#....g",".#...#...#.","..#..#..#..","...ggggg...","...g###g...",
                "###g###g###","...g###g...","...ggggg...","..#..#..#..",".#...#...#.","g....#....g");
        }
        _background = Part("Charge", PlayerSupportArt.Pixel, 20);
        _background.transform.localPosition = Vector3.up * 1.68f;
        _background.transform.localScale = new Vector3(2.4f, .26f, 1);
        _background.color = new Color32(14, 24, 39, 255);
        _bar = Part("Fill", PlayerSupportArt.Pixel, 21);
        _filter = new ContactFilter2D { useTriggers = true, useLayerMask = true, layerMask = LayerMask.GetMask("EnemyHurtbox") };
        EndCharge();
    }

    private SpriteRenderer Part(string name, Sprite sprite, int order)
    {
        var part = PlayerSupportArt.Part(_root, name, sprite, order);
        part.sortingLayerName = "PlayerSkillPreview";
        return part;
    }

    internal void SetVisible(bool visible)
    {
        _root.gameObject.SetActive(visible);
        if (visible) return;
        if (_primaryAura != null) _primaryAura.enabled = false;
        if (_secondaryAura != null) _secondaryAura.enabled = false;
    }

    // 무기 전체의 오라와 총구 섬광, 다음 탄환이 같은 연속 명중 색을 사용합니다.
    internal static Color StreakColor(int streak) => streak switch
    {
        1 => new Color32(255, 195, 85, 255),
        2 => new Color32(255, 131, 48, 255),
        3 => new Color32(255, 71, 76, 255),
        4 => new Color32(255, 76, 171, 255),
        _ => new Color32(203, 111, 255, 255)
    };

    // 스나이퍼 원화(128×64)에서 개머리판, 몸체, 조준경, 손잡이와 총열을 따라 빛을 연결합니다.
    // 가장자리까지 빛이 번지도록 사방에 16픽셀의 여백을 두며 양손이 한 장을 공유합니다.
    private const float AuraPadding = 16f;

    private static Sprite CreateAura()
    {
        const int width = 80, height = 48;
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
        {
            name = "Sniper Aura", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            float u = (x + .5f) * 2f - AuraPadding;
            float v = (height - y - .5f) * 2f - AuraPadding;
            float stock = Glow(u, v, 13, 36, 31, 7);
            float body = Glow(u, v, 34, 79, 28, 7);
            float scope = Glow(u, v, 45, 66, 17, 4);
            float grip = Glow(u, v, 35, 39, 41, 6);
            float barrel = Glow(u, v, 76, 116, 28, 3);
            float alpha = Mathf.Max(Mathf.Max(stock, body), Mathf.Max(Mathf.Max(scope, grip), barrel));
            texture.SetPixel(x, y, new Color(1, 1, 1, alpha));
        }
        texture.Apply(false, true);
        var sprite = Sprite.Create(texture, new Rect(0, 0, width, height), Vector2.one * .5f, width, 0, SpriteMeshType.FullRect);
        sprite.name = texture.name;
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;

        static float Glow(float x, float y, float left, float right, float axis, float radius)
        {
            float dx = x - Mathf.Clamp(x, left, right);
            float dy = y - axis;
            float distance = Mathf.Sqrt(dx * dx + dy * dy) - radius;
            return Mathf.SmoothStep(1f, 0f, distance / AuraPadding);
        }
    }

    private void DrawAura(ref SpriteRenderer aura, SpriteRenderer gun, int streak, double now)
    {
        if (streak == 0 || !_visual.IsSniperVisible(gun))
        {
            if (aura != null) aura.enabled = false;
            return;
        }
        if (_aura == null) _aura = CreateAura();
        if (aura == null) aura = PlayerSupportArt.Part(gun.transform, "Sniper Aura", _aura, 0);
        float power = (float)streak / PlayerSkillResearch.MaximumSniperStreak;
        float pulse = power >= 1f ? .1f * Mathf.Sin((float)now * 9f) : 0f;
        var sprite = gun.sprite;
        Vector2 center = (sprite.rect.size * .5f - sprite.pivot) / sprite.pixelsPerUnit;
        if (gun.flipY) center.y = -center.y;
        aura.transform.localPosition = center;
        aura.flipY = gun.flipY;
        float scale = (sprite.rect.width + 2 * AuraPadding) / sprite.pixelsPerUnit;
        aura.transform.localScale = new Vector3(scale, scale * (1f + pulse), 1);
        aura.sortingLayerID = gun.sortingLayerID;
        aura.sortingOrder = gun.sortingOrder - 1;
        var tint = StreakColor(streak);
        tint.a = (.45f + power * .45f + pulse) * gun.color.a;
        aura.color = tint;
        aura.enabled = true;
    }

    internal void BeginCharge()
    {
        _charge++;
        // 원거리 명중 직후 다시 조준해도 이전 명중 애니메이션이 새 표식을 끄지 않게 합니다.
        foreach (var mark in _marks)
        {
            mark.Until = 0;
            mark.Volley = 0;
            if (mark.Result != null) mark.Result.enabled = false;
        }
    }

    internal void Tick(int streak, double now)
    {
        if (!_root.gameObject.activeSelf) return;
        if (_visual != null)
        {
            DrawAura(ref _primaryAura, _visual.Renderer, streak, now);
            DrawAura(ref _secondaryAura, _visual.SecondaryRenderer, streak, now);
        }
        foreach (var mark in _marks)
        {
            // 표시물의 부모는 플레이어입니다. 발사 후에는 플레이어의 이동 대신 피격 대상의 이동을 따릅니다.
            if (mark.Volley != 0 && mark.Enemy != null)
            {
                mark.Point = (Vector2)mark.Enemy.transform.position + mark.TargetOffset;
                mark.Sight.transform.position = mark.Point;
            }
            if (mark.Until <= 0) continue;
            mark.Sight.transform.position = mark.Point;
            float remaining = Mathf.Clamp01((float)(mark.Until - now) / .55f);
            mark.Result.transform.position = mark.Point + Vector2.up * (1.6f - remaining * .7f);
            mark.Result.alpha = Mathf.Min(1f, remaining * 3);
            mark.Sight.enabled = remaining > .6f;
            if (remaining > 0) continue;
            mark.Result.enabled = false;
            mark.Until = 0;
        }
    }

    // 처음 보인 순간의 플레이어 쪽 반원에서 한 번만 추첨합니다. 적이 화면을 벗어나도 같은 충전이면 유지합니다.
    private (Vector2 Offset, float Radius) ChargePoint(EnemyHealth enemy, Collider2D body)
    {
        if (_chargePoints.TryGetValue(enemy, out var point)) return point;
        var bounds = body.bounds;
        Vector2 center = bounds.center;
        Vector2 front = ((Vector2)_root.position - center).normalized;
        if (front == Vector2.zero) front = Vector2.down;
        float radius = Mathf.Min(bounds.extents.x, bounds.extents.y);

        // 좌우 위치는 직전 충전과 간격을 두고, 앞뒤 깊이도 바꿔 한 줄에만 놓이지 않게 합니다.
        uint seed = unchecked((uint)enemy.GetHashCode() * 2654435761u);
        uint roll = unchecked((seed ^ (uint)_charge * 2246822519u) * 3266489917u);
        float jitter = (roll >> 8) / 16777216f * .18f;
        float lateral = Mathf.Repeat((seed >> 8) / 16777216f + _charge * .618034f + jitter, 1f) * 1.36f - .68f;
        float depth = Mathf.Lerp(.28f, .7f, (roll & 255u) / 255f);
        Vector2 offset = (front * depth + Vector2.Perpendicular(front) * lateral) * radius;
        Vector2 hit = body.ClosestPoint(center + offset);
        point = (hit - (Vector2)enemy.transform.position, Mathf.Clamp(radius * .43f, .24f, .9f));
        _chargePoints.Add(enemy, point);
        return point;
    }

    internal void Show(float charge, bool expose, Vector2 origin, Vector2 direction)
    {
        _background.enabled = _bar.enabled = true;
        _bar.transform.localScale = new Vector3(2.2f * charge, .14f, 1);
        _bar.transform.localPosition = new Vector3((charge - 1) * 1.1f, 1.68f);
        _bar.color = charge >= 1 ? new Color32(255, 204, 83, 255) : new Color32(87, 230, 255, 255);
        _visible.Clear();
        if (expose)
        {
            var camera = CameraManager.Current != null ? CameraManager.Current.OutputCamera : Camera.main;
            if (camera != null) Collect(camera);
        }
        _count = 0;
        foreach (var pair in _visible)
        {
            if (_count == _marks.Count) _marks.Add(new Mark { Sight = Part("Weak Point", _open, 19) });
            var mark = _marks[_count++];
            mark.Enemy = pair.Key;
            (mark.TargetOffset, mark.Radius) = ChargePoint(pair.Key, pair.Value);
            mark.Point = (Vector2)pair.Key.transform.position + mark.TargetOffset;
            mark.Sight.sprite = mark.Aligned(origin, direction) ? _locked : _open;
            mark.Sight.transform.position = mark.Point;
            mark.Sight.transform.localScale = Vector3.one * (mark.Radius * 2.6f);
            mark.Sight.enabled = true;
        }
        for (int i = _count; i < _marks.Count; i++) _marks[i].Sight.enabled = false;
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
            // 떨어진 두 콜라이더 사이의 빈 곳에 약점이 생기지 않도록 가장 큰 피격체를 씁니다.
            if (!_visible.TryGetValue(enemy, out var other) || hit.bounds.size.sqrMagnitude > other.bounds.size.sqrMagnitude)
                _visible[enemy] = hit;
        }
    }

    // 화면에 그린 지점과 각 총구의 실제 탄도로 발사 당시의 판정을 보관합니다.
    internal HashSet<EnemyHealth> Snapshot(Vector2 origin, Vector2 direction, int volley)
    {
        HashSet<EnemyHealth> targets = null;
        for (int i = 0; i < _count; i++)
        {
            var mark = _marks[i];
            if (mark.Enemy == null) continue;
            mark.Point = (Vector2)mark.Enemy.transform.position + mark.TargetOffset;
            if (!mark.Aligned(origin, direction)) continue;
            (targets ??= new()).Add(mark.Enemy);
            mark.Volley = volley;
            mark.Sight.sprite = _locked;
        }
        return targets;
    }

    // 탄도가 겹쳐도 벽에 막히거나 피해가 거부되면 명중 표시는 띄우지 않습니다.
    internal void Confirm(EnemyHealth target, int volley, double now, float multiplier)
    {
        foreach (var mark in _marks)
        {
            if (mark.Volley != volley || mark.Enemy != target) continue;
            mark.Volley = 0;
            mark.Until = now + .55;
            mark.Sight.sprite = _impact;
            if (mark.Result == null)
            {
                var text = mark.Result = new GameObject("Weak Hit Bonus", typeof(RectTransform)).AddComponent<TextMeshPro>();
                text.transform.SetParent(_root, false);
                text.sortingLayerID = mark.Sight.sortingLayerID;
                text.sortingOrder = 22;
                text.fontSize = 7.5f;
                text.alignment = TextAlignmentOptions.Center;
                text.fontStyle = FontStyles.Bold;
                text.color = new Color32(255, 217, 102, 255);
            }
            mark.Result.text = $"x{multiplier:0.##}";
            mark.Result.transform.position = mark.Point + Vector2.up;
            mark.Result.enabled = true;
            break;
        }
    }

    internal void Retire(int volley)
    {
        foreach (var mark in _marks)
        {
            if (mark.Volley != volley) continue;
            mark.Volley = 0;
            mark.Sight.enabled = false;
        }
    }

    internal void EndCharge()
    {
        _background.enabled = _bar.enabled = false;
        _chargePoints.Clear();
        _visible.Clear();
        for (int i = 0; i < _count; i++)
            if (_marks[i].Volley == 0) _marks[i].Sight.enabled = false;
        _count = 0;
    }

    internal void Hide()
    {
        if (!_root.gameObject.activeSelf && _count == 0) return;
        EndCharge();
        foreach (var mark in _marks)
        {
            mark.Until = mark.Volley = 0;
            if (mark.Result != null) mark.Result.enabled = false;
            mark.Sight.enabled = false;
        }
        SetVisible(false);
    }
}
