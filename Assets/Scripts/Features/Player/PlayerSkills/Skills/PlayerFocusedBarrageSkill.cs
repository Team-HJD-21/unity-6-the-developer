using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>발동 순간 조준한 방향으로 기본총을 들어 연속해서 발사합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerFocusedBarrageSkill : PlayerSkillBase
{
    public const float RechargeSeconds = 30f;
    internal const int ShotCount = 12;
    internal const float ShotInterval = .12f;
    internal const float Range = 9f;
    private const float FlashSeconds = .23f;
    private const float FallbackMuzzleDistance = .28f;
    private const float LastPoseSeconds = .14f;
    private static readonly Color ShotColor = new(1f, .77f, .39f);
    private static Sprite[] _flashFrames, _finisherFrames;
    private static Sprite _tracer;
    private PlayerAttack _attack;
    private PlayerWeaponSelection _selection;
    private PlayerInputHandler _input;
    private PlayerWeaponVisual _weaponVisual;
    private PlayerInfo _health;
    private PlayerDash _dash;
    private PlayerMatchPresence _presence;
    private GameObject _bulletPrefab;
    private SpriteRenderer _flash;
    private Sprite[] _activeFlashFrames;
    private float _flashDuration;
    private int _shotsRemaining, _castScene;
    private double _readyAt, _nextShotAt, _lastShotAt;
    private bool _posing;
    private Vector2 _direction;

    public override PlayerSkillId Id => PlayerSkillId.FocusedBarrage;
    public override bool HasPrefab => _bulletPrefab != null && _attack != null;
    public override int AvailableCount => RemainingCooldown <= 0 ? 1 : 0;
    public override float CooldownDuration => RechargeSeconds;
    public override float RemainingCooldown => (float)Math.Max(0, _readyAt - Now);
    public override bool IsReady => base.IsReady && !IsFiring && CanContinue;
    internal bool IsFiring => isActiveAndEnabled && _shotsRemaining > 0;
    internal bool IsPosing => _posing && isActiveAndEnabled;
    internal float WeaponRecoil => .17f * (1f - Mathf.Clamp01((float)(Now - _lastShotAt) / .09f));
    internal Vector2 WeaponDirection => _direction;
    internal float EffectDamage => 18f * UpgradeMultiplier;
    internal static Sprite Icon => FlashFrames.Length > 1 ? FlashFrames[1] : null;
    private double Now => FieldSimulationTime.Seconds(this);
    private bool CanContinue => _health != null && !_health.IsDestroyed && _health.curHp > 0 &&
        (_dash == null || !_dash.IsDashing);

    private static Sprite[] FlashFrames => _flashFrames ??= LoadFrames("FocusedBarrageMuzzle");

    private static Sprite[] LoadFrames(string path)
    {
        var frames = Resources.LoadAll<Sprite>(path);
        Array.Sort(frames, (left, right) => string.CompareOrdinal(left.name, right.name));
        return frames;
    }

    protected override void Awake()
    {
        base.Awake();
        _attack = GetComponent<PlayerAttack>();
        _selection = GetComponent<PlayerWeaponSelection>();
        _input = GetComponent<PlayerInputHandler>();
        _weaponVisual = GetComponent<PlayerWeaponVisual>();
        _health = GetComponent<PlayerInfo>();
        _dash = GetComponent<PlayerDash>();
        _presence = GetComponent<PlayerMatchPresence>();
        var prefab = _selection?.ResolveBulletPrefab(WeaponType.DefaultGun);
        if (prefab != null && prefab.GetComponent<PlayerBullet>() is PlayerBullet bullet && bullet.FlightSpeed > 0)
            _bulletPrefab = prefab;
    }

    protected override bool TryActivate()
    {
        if (!HasAuthority() || Controller == null || Controller.IsPrecisionAiming) return false;
        _readyAt = Now + RechargeSeconds;
        _castScene = gameObject.scene.handle;
        _shotsRemaining = ShotCount;
        Vector2 aim = _input != null && _input.HasAimTarget ? _input.MouseWorldPosition - (Vector2)transform.position : Vector2.zero;
        if (!PlayerAimUtility.IsValidDirection(aim)) aim = _input != null ? _input.AimDirection : Vector2.down;
        _direction = PlayerAimUtility.IsValidDirection(aim) ? aim.normalized : Vector2.down;
        GetComponent<PlayerSpriteMotion>()?.CancelToolAction();
        SetPose(true);
        FireShot();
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
        if (!IsFiring)
        {
            if (_posing && (!CanContinue || !Controller.CanUse || _castScene != gameObject.scene.handle ||
                Now - _lastShotAt >= LastPoseSeconds)) SetPose(false);
            return;
        }
        if (!CanContinue || !HasAuthority() || _castScene != gameObject.scene.handle || Controller == null ||
            !Controller.Loadout.Contains(Id)) { Cancel(); return; }
        if (!Controller.CanUse)
        {
            if (ControlState == null || !ControlState.IsFieldPaused || ControlState.IsBlocked) Cancel();
            return;
        }
        if (FieldSimulationTime.CanAdvance(this) && Now >= _nextShotAt) FireShot();
    }

    private void FireShot()
    {
        bool finalShot = _shotsRemaining == 1;
        _shotsRemaining--;
        _lastShotAt = Now;
        _nextShotAt = _lastShotAt + ShotInterval;
        Vector3 muzzle = transform.position + Vector3.up * .18f + (Vector3)_direction * FallbackMuzzleDistance;
        if (_weaponVisual != null && _weaponVisual.TryGetMuzzlePosition(out var displayedMuzzle)) muzzle = displayedMuzzle;
        if (!_attack.SpawnProjectile(_bulletPrefab, WeaponType.DefaultGun, muzzle, _direction,
            ShotColor, EffectDamage, out var bullet, maximumDistance: Range, barrageFinisher: finalShot)) return;
        if (bullet.IsCheckpointAlive) AddTracer(bullet, finalShot);
        _attack.PublishRangedShot(WeaponType.DefaultGun);
        float angle = Mathf.Atan2(_direction.y, _direction.x) * Mathf.Rad2Deg;
        ShowFlash(muzzle, angle, finalShot);
        if (TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active)
            echo.RepeatFlash(_flash);
    }

    internal static void AddTracer(PlayerBullet bullet, bool finalShot)
    {
        _tracer ??= Array.Find(Resources.LoadAll<Sprite>("FocusedBarrageTracer"), sprite => sprite != null);
        if (_tracer == null || !bullet.TryGetComponent(out SpriteRenderer source)) return;
        // 잔광을 실제 탄환에 붙여 충돌하거나 수명이 끝날 때 함께 사라지게 합니다.
        var effect = new GameObject("Barrage Tracer");
        effect.transform.SetParent(bullet.transform, false);
        effect.transform.localScale = Vector3.one * (finalShot ? 1.33f : 1f);
        var renderer = effect.AddComponent<SpriteRenderer>();
        renderer.sprite = _tracer;
        renderer.sharedMaterial = source.sharedMaterial;
        renderer.sortingLayerID = source.sortingLayerID;
        renderer.sortingOrder = source.sortingOrder + 1;
    }

    private void ShowFlash(Vector3 position, float angle, bool finalShot)
    {
        _activeFlashFrames = finalShot ? (_finisherFrames ??= LoadFrames("FocusedBarrageFinal")) : FlashFrames;
        if (_activeFlashFrames.Length == 0) _activeFlashFrames = FlashFrames;
        if (_activeFlashFrames.Length == 0) return;
        if (_flash == null)
        {
            var visual = new GameObject("Focused Barrage Flash");
            visual.transform.SetParent(transform, false);
            _flash = visual.AddComponent<SpriteRenderer>();
            _flash.sortingLayerName = "Entities";
            _flash.sortingOrder = 3;
        }
        _flashDuration = finalShot ? .29f : FlashSeconds;
        _flash.transform.SetPositionAndRotation(position, Quaternion.Euler(0, 0, angle));
        _flash.transform.localScale = Vector3.one * (finalShot ? 1.32f : 1f);
        _flash.sprite = _activeFlashFrames[0];
        _flash.enabled = true;
    }

    private void LateUpdate()
    {
        if (_flash == null || !_flash.enabled) return;
        float elapsed = (float)(Now - _lastShotAt);
        if (_castScene != gameObject.scene.handle || elapsed >= _flashDuration) { _flash.enabled = false; return; }
        _flash.sprite = _activeFlashFrames[Mathf.Clamp((int)(elapsed / _flashDuration * _activeFlashFrames.Length), 0, _activeFlashFrames.Length - 1)];
    }

    internal void Cancel()
    {
        _shotsRemaining = 0;
        SetPose(false);
        if (_flash != null) _flash.enabled = false;
    }

    private void SetPose(bool active)
    {
        _posing = active;
        if (_selection != null) _selection.SetBarrageStance(active);
    }

    internal override void ResetPracticeCooldown() => RestoreCooldown(0f);

    internal void RestoreCooldown(float cooldown)
    {
        Cancel();
        _readyAt = Now + cooldown;
    }

    internal Action PrepareRollback()
    {
        int shots = _shotsRemaining;
        double ready = _readyAt;
        bool posing = _posing;
        bool flashEnabled = _flash != null && _flash.enabled;
        return () =>
        {
            _shotsRemaining = shots;
            _readyAt = ready;
            SetPose(posing);
            if (_flash != null) _flash.enabled = flashEnabled;
        };
    }

    private void OnDisable() => Cancel();
}
