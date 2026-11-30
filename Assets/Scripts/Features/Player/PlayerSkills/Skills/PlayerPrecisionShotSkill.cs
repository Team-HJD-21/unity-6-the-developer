using System;
using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 정밀 저격 스킬입니다. 발동 중 전용 스나이퍼를 들고 조준하며 좌클릭으로 최대 세 발을 발사합니다.
/// </summary>
/// <remarks>조준이 끝나면 직전에 장착한 무기로 돌아갑니다.</remarks>
[DisallowMultipleComponent, DefaultExecutionOrder(250)]
public sealed class PlayerPrecisionShotSkill : PlayerSkillBase
{
    public const int ShotLimit = 3;
    public const float AimDuration = 4f;
    public const float RechargeSeconds = 25f;
    public const float TargetRadius = .55f;
    private const float ShotInterval = .35f;
    private const float BaseFinisherBonus = .5f;
    private const float MuzzleFlashSeconds = .085f;
    private const float ScorchSeconds = 1.05f;
    private static readonly Color HotScorch = new(.46f, .2f, .085f, .95f);
    private static readonly Color CooledScorch = new(.17f, .12f, .09f, .88f);

    [SerializeField] private Sprite _icon, _muzzleFlashSprite;
    private PlayerWeaponSelection _selection;
    private PlayerAttack _attack;
    private PlayerInfo _health;
    private PlayerMovement _movement;
    private PlayerMatchPresence _presence;
    private double _aimUntil, _readyAt, _nextShot;
    private int _rounds, _aimScene;
    private ContactFilter2D _enemies, _solids;
    private readonly List<Collider2D> _hurtboxes = new(8);
    private readonly HashSet<EnemyHealth> _shotTargets = new();
    private readonly HashSet<EnemyHealth> _sequenceTargets = new();
    private readonly List<RaycastHit2D> _obstacles = new(8);
    private IDisposable _viewLease;
    private CameraManager _viewCamera;
    private readonly ScorchMark[] _scorchMarks = new ScorchMark[ShotLimit];
    private SpriteRenderer _muzzleFlash;
    private Texture2D _scorchTexture;
    private Sprite _scorchSprite;
    private Vector3 _flashOrigin;
    private double _lastShotAt;
    private int _nextScorch;
    private int? _shotScene;

    private sealed class ScorchMark
    {
        public SpriteRenderer Renderer;
        public Vector3 Position;
        public double StartedAt;
    }

    public override PlayerSkillId Id => PlayerSkillId.PrecisionShot;
    public Sprite Icon => _icon;
    public override bool HasPrefab => _attack != null && _selection != null && _selection.IsWeaponAuthored(WeaponType.Sniper);
    public override int AvailableCount => IsAiming ? _rounds : RemainingCooldown <= 0 ? 1 : 0;
    public override float CooldownDuration => RechargeSeconds;
    public override float RemainingCooldown => (float)Math.Max(0, _readyAt - Now);
    public override bool IsReady => base.IsReady && IsAlive && !IsAiming;
    public bool IsAiming => isActiveAndEnabled && _rounds > 0 && Now < _aimUntil && _aimScene == gameObject.scene.handle &&
        HasPrefab && IsAlive;
    public int RoundsRemaining => IsAiming ? _rounds : 0;
    public float FinisherBonus => BaseFinisherBonus * UpgradeMultiplier;
    internal event Action<Vector2> ShotRecoil;
    private double Now => FieldSimulationTime.Seconds(this);
    private bool IsAlive => _health != null && !_health.IsDestroyed && _health.curHp > 0;

    protected override void Awake()
    {
        base.Awake();
        _selection = GetComponent<PlayerWeaponSelection>();
        _attack = GetComponent<PlayerAttack>();
        _health = GetComponent<PlayerInfo>();
        _movement = GetComponent<PlayerMovement>();
        _enemies = new ContactFilter2D { useTriggers = true };
        _enemies.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        _solids = new ContactFilter2D { useTriggers = false };
    }

    protected override bool TryActivate()
    {
        if (!HasAuthority() || !HasPrefab) return false;
        double now = Now;
        _readyAt = now + RechargeSeconds;
        _aimUntil = now + AimDuration;
        _nextShot = now;
        _rounds = ShotLimit;
        _aimScene = gameObject.scene.handle;
        _sequenceTargets.Clear();
        _selection.SetPrecisionStance(true);
        _movement?.StopImmediately();
        GetComponent<PlayerSkillCastPresentation>()?.Cancel();
        GetComponent<PlayerSpriteMotion>()?.CancelToolAction();
        GameInput.ReservePrimaryPointerForPlacement();
        UpdateView();
        return true;
    }

    private bool HasAuthority()
    {
        if (_presence == null) _presence = GetComponent<PlayerMatchPresence>();
        var network = Unity.Netcode.NetworkManager.Singleton;
        return (network == null || !network.IsListening || network.IsServer) &&
            (_presence == null || _presence.TimeSource == null || _presence.CanReport);
    }

    private void Update()
    {
        if (_rounds == 0) return;
        if (!IsAiming || !HasAuthority() || (Controller != null && !Controller.Loadout.Contains(Id)))
        {
            Cancel();
            return;
        }
        if (Controller != null && !Controller.CanUse)
        {
            if (ControlState == null || !ControlState.IsFieldPaused || ControlState.IsBlocked) Cancel();
            return;
        }
        UpdateView();
    }

    private void LateUpdate() => UpdateShotEffects();

    /// <summary><see cref="PlayerAttack"/>에서 전달한 조준점으로 한 발을 쏩니다.</summary>
    internal bool TryShoot(Vector2 target)
    {
        if (!IsAiming || !HasAuthority() || !FieldSimulationTime.CanAdvance(this) ||
            (Controller != null && !Controller.CanUse) || Now < _nextShot ||
            !_attack.TryGetPrecisionAim(out var origin, out float range) ||
            !float.IsFinite(target.x) || !float.IsFinite(target.y)) return false;

        Vector2 delta = target - origin;
        float distance = delta.magnitude;
        if (distance > range || distance <= .001f) return false;
        Vector2 direction = delta / distance;

        var physics = gameObject.scene.GetPhysicsScene2D();
        _shotTargets.Clear();
        // 조준점이 장애물에 가려지면 적 범위를 검사하기 전에 장애물에 명중한 것으로 처리합니다.
        if (TryFindObstacle(physics, origin, target, out var impact))
        {
            SpendShot(origin, impact, direction);
            return true;
        }

        physics.OverlapCircle(target, TargetRadius, _enemies, _hurtboxes);
        var playerTime = _presence?.TimeSource ?? GetComponent<FieldSimulationActor>()?.TimeSource;
        foreach (var hurtbox in _hurtboxes)
        {
            var enemy = hurtbox.GetComponentInParent<EnemyHealth>();
            if (enemy == null || _shotTargets.Contains(enemy) || enemy.gameObject.scene != gameObject.scene || enemy.IsDead ||
                !enemy.CanBeAttackedBy(AttackSourceType.Player) || !FieldSimulationTime.CanAdvance(enemy) ||
                !PlayerSpannerTargeting.SharesMatchExecution(playerTime, enemy.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) continue;
            Vector2 contact = hurtbox.ClosestPoint(target);
            if (Vector2.Distance(origin, contact) <= range && !TryFindObstacle(physics, origin, contact, out _))
                _shotTargets.Add(enemy);
        }

        SpendShot(origin, target, direction);
        return true;
    }

    private bool TryFindObstacle(PhysicsScene2D physics, Vector2 origin, Vector2 point, out Vector2 impact)
    {
        impact = point;
        Vector2 delta = point - origin;
        float distance = delta.magnitude;
        if (distance <= .001f) return false;
        physics.Raycast(origin, delta / distance, distance, _solids, _obstacles);
        foreach (var hit in _obstacles)
        {
            if (!PlayerBullet.IsWorldObstacle(hit.collider, gameObject)) continue;
            impact = hit.point;
            return true;
        }
        return false;
    }

    private void SpendShot(Vector2 origin, Vector2 point, Vector2 direction)
    {
        int round = _rounds;
        _nextShot = Now + ShotInterval;
        int damage = _attack.ResolvePrecisionDamage(1f);
        int bonusDamage = round == 1 ? _attack.ResolvePrecisionDamage(1f + FinisherBonus) : damage;
        foreach (var enemy in _shotTargets)
        {
            if (enemy == null) continue;
            bool finisher = round == 1 && _sequenceTargets.Contains(enemy);
            bool applied = enemy.TryTakeDamage(finisher ? bonusDamage : damage, AttackSourceType.Player);
            if (round == ShotLimit && applied) _sequenceTargets.Add(enemy);
            if (round == ShotLimit - 1 && !applied) _sequenceTargets.Remove(enemy);
        }
        if (round == ShotLimit - 1) _sequenceTargets.IntersectWith(_shotTargets);
        _shotTargets.Clear();

        ShotRecoil?.Invoke(direction);
        ShowShotEffects(origin, point, direction);
        _attack.PlayPrecisionShot();
        if (_rounds > 0 && --_rounds == 0) Cancel();
    }

    internal void Cancel()
    {
        _rounds = 0;
        _sequenceTargets.Clear();
        if (_selection != null) _selection.SetPrecisionStance(false);
        _viewLease?.Dispose();
        _viewLease = null;
        _viewCamera = null;
    }

    private void UpdateView()
    {
        var camera = CameraManager.Current;
        if (_viewCamera != camera)
        {
            _viewLease?.Dispose();
            _viewLease = null;
            _viewCamera = camera;
        }
        if (_viewLease == null && camera != null && camera.isActiveAndEnabled &&
            !camera.HasOverride && camera.ActiveTarget == transform && camera.OutputCamera.orthographic)
            _viewLease = camera.PushView(transform, .2f, camera.OutputCamera.orthographicSize * 1.12f);
    }

    internal void RestoreCooldown(float cooldown)
    {
        Cancel();
        HideShotEffects();
        _readyAt = Now + cooldown;
    }

    internal Action PrepareRollback()
    {
        double ready = _readyAt, until = _aimUntil, next = _nextShot;
        int rounds = _rounds, scene = _aimScene;
        var targets = new List<EnemyHealth>(_sequenceTargets);
        return () =>
        {
            _readyAt = ready;
            _aimUntil = until;
            _nextShot = next;
            _rounds = rounds;
            _aimScene = scene;
            _sequenceTargets.Clear();
            _sequenceTargets.UnionWith(targets);
            if (_selection != null) _selection.SetPrecisionStance(IsAiming);
        };
    }

    private void ShowShotEffects(Vector2 origin, Vector2 impact, Vector2 direction)
    {
        int scene = gameObject.scene.handle;
        if (_shotScene.HasValue && _shotScene != scene) HideShotEffects();
        _shotScene = scene;
        _lastShotAt = Now;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        if (_muzzleFlashSprite != null)
        {
            if (_muzzleFlash == null)
                _muzzleFlash = CreateEffectSprite("Precision muzzle flash", _muzzleFlashSprite, 10);
            _flashOrigin = new Vector3(origin.x, origin.y, transform.position.z);
            _muzzleFlash.transform.SetPositionAndRotation(_flashOrigin, Quaternion.Euler(0f, 0f, angle));
            _muzzleFlash.transform.localScale = Vector3.one * 1.8f;
            _muzzleFlash.color = Color.white;
            _muzzleFlash.enabled = true;
        }

        int slot = _nextScorch;
        _nextScorch = (slot + 1) % _scorchMarks.Length;
        if (_scorchSprite == null) CreateScorchSprite();
        var mark = _scorchMarks[slot] ??= new ScorchMark
        {
            Renderer = CreateEffectSprite("Precision scorch mark", _scorchSprite, 0)
        };
        mark.Position = new Vector3(impact.x, impact.y, transform.position.z);
        mark.StartedAt = _lastShotAt;
        mark.Renderer.transform.SetPositionAndRotation(mark.Position, Quaternion.Euler(0f, 0f, angle));
        mark.Renderer.transform.localScale = new Vector3(1.18f, .87f, 1f);
        mark.Renderer.color = HotScorch;
        mark.Renderer.enabled = true;
    }

    private SpriteRenderer CreateEffectSprite(string name, Sprite sprite, int order)
    {
        var visual = new GameObject(name);
        visual.transform.SetParent(transform, false);
        var sorting = visual.AddComponent<SortingGroup>();
        sorting.sortAtRoot = true;
        sorting.sortingLayerName = "Entities";
        sorting.sortingOrder = order;
        var renderer = visual.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        return renderer;
    }

    private void CreateScorchSprite()
    {
        const int size = 19;
        var pixels = new Color[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var offset = new Vector2(2f * (x + .5f) / size - 1f, 2f * (y + .5f) / size - 1f);
            float edge = offset.magnitude + (Mathf.PerlinNoise(x * .48f, y * .48f) - .5f) * .6f;
            float opacity = Mathf.Clamp01((.91f - edge) * 2.5f);
            float shade = Mathf.Lerp(.48f, 1f, edge);
            pixels[y * size + x] = new Color(shade, shade, shade, opacity);
        }
        _scorchTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        _scorchTexture.SetPixels(pixels);
        _scorchTexture.Apply(false, true);
        _scorchSprite = Sprite.Create(_scorchTexture, new Rect(0, 0, size, size), new Vector2(.5f, .5f), size,
            0, SpriteMeshType.FullRect);
    }

    private void UpdateShotEffects()
    {
        if (!_shotScene.HasValue) return;
        double now = Now;
        if (_shotScene != gameObject.scene.handle || now - _lastShotAt >= ScorchSeconds)
        {
            HideShotEffects();
            return;
        }

        if (_muzzleFlash != null && _muzzleFlash.enabled)
        {
            float age = (float)(now - _lastShotAt);
            _muzzleFlash.enabled = age < MuzzleFlashSeconds;
            _muzzleFlash.transform.position = _flashOrigin;
            _muzzleFlash.color = new Color(1f, 1f, 1f, Mathf.Clamp01(1f - age / MuzzleFlashSeconds));
        }
        foreach (var mark in _scorchMarks)
        {
            if (mark == null || !mark.Renderer.enabled) continue;
            float age = (float)(now - mark.StartedAt);
            mark.Renderer.enabled = age < ScorchSeconds;
            mark.Renderer.transform.position = mark.Position;
            Color color = Color.Lerp(HotScorch, CooledScorch, age / .13f);
            color.a *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.45f, ScorchSeconds, age));
            mark.Renderer.color = color;
        }
    }

    private void HideShotEffects()
    {
        _shotScene = null;
        if (_muzzleFlash != null) _muzzleFlash.enabled = false;
        foreach (var mark in _scorchMarks)
            if (mark?.Renderer != null) mark.Renderer.enabled = false;
    }

    private void OnDisable()
    {
        Cancel();
        HideShotEffects();
    }

    private void OnDestroy()
    {
        if (_scorchSprite != null) Destroy(_scorchSprite);
        if (_scorchTexture != null) Destroy(_scorchTexture);
    }
}
