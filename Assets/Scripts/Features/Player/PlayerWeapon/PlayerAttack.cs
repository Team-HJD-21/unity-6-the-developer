// 현재 무기의 입력·발사 대기와 실제 소유 탄환을 관리합니다.
using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Serialization;

/// <summary>활성 총구에서 무기별 탄환을 발사하고 실제 발사에 맞춰 효과와 재사용 시간을 갱신합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler), typeof(PlayerWeaponSelection))]
[DefaultExecutionOrder(300)]
public partial class PlayerAttack : MonoBehaviour
{
    private const float AllyShotRadius = .12f;

    [Header("References")]
    [SerializeField] private PlayerWeaponSelection _selection;
    [SerializeField] private PlayerMuzzleAnchor _muzzleAnchor;
    [SerializeField] private PlayerWeaponRig _weaponRig;
    [SerializeField] private PlayerCryoSpray _cryoSpray;
    [FormerlySerializedAs("inputHandler")]
    [SerializeField] private PlayerInputHandler _input;

    [Header("Weapons")]
    [FormerlySerializedAs("weapon1Color")]
    [FormerlySerializedAs("_shotgunColor")]
    [SerializeField] private Color _defaultGunColor = new Color(1f, .5f, .1f);
    [FormerlySerializedAs("weapon1Damage")]
    [FormerlySerializedAs("_shotgunDamage")]
    [SerializeField, Min(0f)] private float _defaultGunDamage = 13f;
    [FormerlySerializedAs("weapon1FireRate")]
    [FormerlySerializedAs("_shotgunInterval")]
    [SerializeField, Min(.01f)] private float _defaultGunInterval = .2f;
    [Header("Default Gun Spread")]
    [SerializeField, Range(1, 32)] private int _defaultGunPelletCount = 1;
    [SerializeField, Range(0f, 180f)] private float _defaultGunSpreadAngle = 25f;
    [FormerlySerializedAs("weapon2Color")]
    [SerializeField] private Color _cryoColor = new Color(.2f, .8f, 1f);
    [FormerlySerializedAs("weapon2Damage")]
    [SerializeField, Min(0f)] private float _cryoDamage = 8f;
    [FormerlySerializedAs("weapon2FireRate")]
    [SerializeField, Min(.01f)] private float _cryoInterval = .1f;
    [Header("Sniper")]
    [SerializeField] private Color _sniperColor = new Color(.85f, .92f, 1f);
    [SerializeField, Min(0f)] private float _sniperDamage = 45f;
    [SerializeField, Min(.01f)] private float _sniperInterval = .85f;
    private PlayerSkillController _skills;
    private PlayerSpriteMotion _motion;
    private PlayerWeaponAmmo _ammo;
    private PlayerBaseStats _baseStats;
    private PlayerArmory _armory;
    private PlayerWeaponVisual _visual;
    private PlayerPrecisionShotSkill _precision;
    private PlayerCryoSpray SecondarySpray => _visual != null ? _visual.SecondaryCryoSpray : null;
    private double _nextShotTime;
    private double GameSeconds => FieldSimulationTime.Seconds(this);
    private PlayerMatchPresence Presence => GetComponent<PlayerMatchPresence>();
    private bool _reportedConfigurationError;
    private GameObject _allyShotPrefab;
    private ContactFilter2D _allyShotFilter;
    private readonly List<RaycastHit2D> _allyShotHits = new(8);
    /// <summary>탄환 발사 또는 냉기 피해 틱에 성공하면 발생합니다. 막힌 입력에는 발생하지 않습니다.</summary>
    public event System.Action<WeaponType> ShotFired;
    /// <summary>실제 발사 또는 근접 휘두르기에 성공했을 때 발생합니다. 비전투 Hover 표시의 기준입니다.</summary>
    public event System.Action AttackPerformed;
    private bool HasAttackContext => isActiveAndEnabled && _selection != null && _selection.transform == transform &&
        (_skills == null || !_skills.IsPlacingSkill);
    private bool CanAttack => HasAttackContext && _selection.IsWeaponAvailable(_selection.CurrentWeapon) &&
        _selection.CanSelectWeapon;
    private GameObject CurrentBulletPrefab => _selection != null ? _selection.CurrentBulletPrefab : null;

    private void Awake()
    {
        if (_input == null) _input = GetComponent<PlayerInputHandler>();
        if (_selection == null) _selection = GetComponent<PlayerWeaponSelection>();
        if (_muzzleAnchor == null) _muzzleAnchor = GetComponentInChildren<PlayerMuzzleAnchor>(true);
        if (_weaponRig == null) _weaponRig = GetComponentInChildren<PlayerWeaponRig>(true);
        if (_cryoSpray == null) _cryoSpray = GetComponent<PlayerCryoSpray>();
        _skills = GetComponent<PlayerSkillController>();
        _motion = GetComponent<PlayerSpriteMotion>();
        _ammo = GetComponent<PlayerWeaponAmmo>();
        _baseStats = GetComponent<PlayerBaseStats>();
        _armory = GetComponent<PlayerArmory>();
        _visual = GetComponent<PlayerWeaponVisual>();
        _precision = GetComponent<PlayerPrecisionShotSkill>();
    }

    // 모든 UI Update와 설치 LateUpdate가 클릭을 처리한 뒤에만 공격합니다.
    private void LateUpdate()
    {
        bool aiming = _precision != null && _precision.IsAiming;
        bool held = _input != null && _input.ResolvePrimaryAttack(CanAttack && !aiming);
        if (held) TryFire();
        if (_cryoSpray == null) return;
        if (held && CanAttack && FieldSimulationTime.CanAdvance(this) && _selection.CurrentWeapon == WeaponType.CryoBlaster &&
            (_ammo == null || _ammo.CanFire(WeaponType.CryoBlaster)) && TryGetMuzzle(out var muzzle) && TryGetAimDirection(out var direction))
            _cryoSpray.Show(muzzle.position, direction);
        else _cryoSpray.Stop(!CanAttack || !FieldSimulationTime.CanAdvance(this));
        if (SecondarySpray != null)
        {
            if (held && CanAttack && FieldSimulationTime.CanAdvance(this) && _selection.CurrentWeapon == WeaponType.CryoBlaster &&
                (_ammo == null || _ammo.CanFire(WeaponType.CryoBlaster)) &&
                _visual.TryGetSecondaryMuzzle(out var second, out var secondDirection)) SecondarySpray.Show(second, secondDirection);
            else SecondarySpray.Stop(true);
        }
    }

    internal void UpdatePrecisionAim()
    {
        if (!isActiveAndEnabled || _input == null || !_input.isActiveAndEnabled) return;
        if (GameInput.PrimaryPointerWasPressedThisFrame && !GameInput.IsPointerOverUi() &&
            _input.TryGetPrecisionTarget(out var target) && GameInput.TryConsumePrimaryPointerPress() &&
            _precision.TryShoot(target)) return;
        _visual?.Refresh();
    }

    private void OnDisable()
    {
        if (_input != null) _input.CancelAttackGesture();
        if (_cryoSpray != null) _cryoSpray.Stop(true);
        if (SecondarySpray != null) SecondarySpray.Stop(true);
    }

    public bool TryFire()
    {
        if ((_precision != null && _precision.IsAiming) || !FieldSimulationTime.CanAdvance(this) || !CanAttack || GameSeconds < _nextShotTime) return false;
        // 재장전은 실제 발사만 막습니다. LMB 유지 입력은 보존해 완료 뒤 사격을 이어갑니다.
        if (_ammo != null && !_ammo.CanFire(_selection.CurrentWeapon)) return false;
        if (_selection.CurrentWeapon == WeaponType.Spanner) return TrySwingSpanner();
        if (!TryGetMuzzle(out Transform muzzle) || !TryGetAimDirection(out Vector2 direction)) return false;
        // AI가 판단한 뒤 자세가 바뀔 수 있으므로 실제 발사 위치에서도 확인합니다.
        if (_input.IsAllyControlled && _selection.CurrentWeapon == WeaponType.DefaultGun &&
            !IsAllyShotClear(muzzle.position, direction)) return false;

        var shot = GetShotSettings();
        if (_visual != null && _visual.IsDualWieldVisible)
            shot.damage *= GetComponent<PlayerDualWieldSkill>()?.UpgradeMultiplier ?? 1f;
        bool fired;
        if (shot.cryogenic)
        {
            if (_cryoSpray == null || !_cryoSpray.IsConfigured) return false;
            float damage = _baseStats != null ? _baseStats.ResolveWeaponDamage(shot.damage) : Mathf.Max(0, shot.damage);
            fired = _cryoSpray.ApplyDamage(muzzle.position, direction, Mathf.RoundToInt(damage));
        }
        else fired = FirePellets(muzzle.position, direction, shot.color, Mathf.Max(0f, shot.damage),
            false, shot.pelletCount, shot.spreadAngle);
        if (!fired) return false;
        if (_visual != null && _visual.TryGetSecondaryMuzzle(out var secondary, out var secondaryDirection))
        {
            if (shot.cryogenic && SecondarySpray != null)
            {
                float damage = _baseStats != null ? _baseStats.ResolveWeaponDamage(shot.damage) : Mathf.Max(0, shot.damage);
                SecondarySpray.ApplyDamage(secondary, secondaryDirection, Mathf.RoundToInt(damage));
            }
            else if (!shot.cryogenic) FirePellets(secondary, secondaryDirection, shot.color, Mathf.Max(0, shot.damage),
                false, shot.pelletCount, shot.spreadAngle);
        }

        // 한 번의 산탄 발사도 탄창에서는 한 발입니다. 생성 실패는 소비하지 않습니다.
        if (_ammo != null) _ammo.TryConsumeRound(_selection.CurrentWeapon);

        _nextShotTime = GameSeconds + Mathf.Max(.01f, shot.interval);
        if (!shot.cryogenic) _weaponRig.ShowShotFlash(shot.color);
        PublishRangedShot(_selection.CurrentWeapon);
        return true;
    }

    internal bool TryGetPrecisionAim(out Vector2 origin, out float range)
    {
        origin = default; range = 0f;
        if (!HasAttackContext || !_selection.CanOperateWeapon || _precision == null || !_precision.IsAiming ||
            !TryGetMuzzle(out var muzzle, _selection.ResolveBulletPrefab(WeaponType.Sniper)) ||
            !TryGetWeaponStats(WeaponType.Sniper, 0, out var stats)) return false;
        origin = muzzle.position;
        range = stats.Range;
        return float.IsFinite(range) && range > 0;
    }

    internal int ResolvePrecisionDamage(float multiplier)
    {
        float damage = GetShotSettings(WeaponType.Sniper).damage * multiplier;
        return Mathf.RoundToInt(_baseStats != null ? _baseStats.ResolveWeaponDamage(damage) : Mathf.Max(0f, damage));
    }

    internal void PlayPrecisionShot() => PublishRangedShot(WeaponType.Sniper);

    private void PublishRangedShot(WeaponType weapon)
    {
        if (_motion != null) _motion.PlayRangedShot();
        ShotFired?.Invoke(weapon);
        AttackPerformed?.Invoke();
        TeamHJD.Game.Presentation.GameAudioManager.Play(TeamHJD.Game.Presentation.GameSound.PlayerShot, this);
    }

    private (Color color, float damage, float interval, int pelletCount, float spreadAngle, bool cryogenic)
        GetShotSettings() => GetShotSettings(_selection.CurrentWeapon);

    private (Color color, float damage, float interval, int pelletCount, float spreadAngle, bool cryogenic)
        GetShotSettings(WeaponType weapon, int level = 0)
    {
        var shot = GetBaseShotSettings(weapon);
        if (_armory == null || !_armory.IsConfigured) return shot;
        int actualLevel = level > 0 ? level : _armory.Level(weapon);
        shot.damage *= _armory.DamageMultiplier(weapon, actualLevel);
        if (weapon == WeaponType.DefaultGun) shot.pelletCount = _armory.Settings.PelletCount(actualLevel);
        return shot;
    }

    private (Color color, float damage, float interval, int pelletCount, float spreadAngle, bool cryogenic)
        GetBaseShotSettings(WeaponType weapon) => weapon switch
        {
            WeaponType.CryoBlaster => (_cryoColor, _cryoDamage, _cryoInterval, 0, 0f, true),
            WeaponType.Sniper => (_sniperColor, _sniperDamage, _sniperInterval, 1, 0f, false),
            _ => (_defaultGunColor, _defaultGunDamage, _defaultGunInterval, _defaultGunPelletCount, _defaultGunSpreadAngle, false)
        };

    private bool TryGetMuzzle(out Transform muzzle) => TryGetMuzzle(out muzzle, CurrentBulletPrefab);

    private bool TryGetMuzzle(out Transform muzzle, GameObject bulletPrefab)
    {
        muzzle = null;
        if (_input == null || _input.transform != transform || bulletPrefab == null ||
            bulletPrefab.GetComponent<PlayerBullet>() == null || _muzzleAnchor == null ||
            _weaponRig == null || _weaponRig.PlayerRoot != transform || _muzzleAnchor.WeaponRig != _weaponRig ||
            !_muzzleAnchor.TryGetMuzzle(out muzzle))
        {
            if (!_reportedConfigurationError)
            {
                Debug.LogWarning("[PlayerAttack] 같은 플레이어의 Weapon Rig, Muzzle Anchor와 PlayerBullet 프리팹을 연결하세요. 총구가 없으면 사격하지 않습니다.", this);
                _reportedConfigurationError = true;
            }
            return false;
        }
        return true;
    }

    private bool TryGetAimDirection(out Vector2 direction)
    {
        direction = Vector2.zero;
        if (_input == null) return false;
        if (_weaponRig != null && _weaponRig.TryGetContinuousAimDirection(out direction)) return true;
        direction = _input.HasAimTarget ? _input.MouseWorldPosition - (Vector2)transform.position : _input.AimDirection;
        if (!PlayerAimUtility.IsValidDirection(direction)) direction = _input.AimDirection;
        if (!PlayerAimUtility.IsValidDirection(direction)) return false;
        direction.Normalize();
        return true;
    }

    internal bool CanAllyFireDefaultGun() =>
        TryGetMuzzle(out var muzzle) && TryGetAimDirection(out var direction) && IsAllyShotClear(muzzle.position, direction);

    // 이동 후보를 고를 때는 현재 자세 대신 해당 위치에서 표적까지의 탄환 통로를 검사합니다.
    internal bool HasClearAllyShotPath(Vector2 origin, Vector2 target)
    {
        Vector2 offset = target - origin;
        if (!PlayerAimUtility.IsValidDirection(offset) || !TryCacheAllyShotFilter()) return false;
        float distance = offset.magnitude;
        return IsAllyFlightClear(origin, offset / distance, distance);
    }

    private bool IsAllyShotClear(Vector2 muzzle, Vector2 direction)
    {
        if (!_input.HasAimTarget || !TryCacheAllyShotFilter()) return false;
        float shotDistance = Vector2.Dot(_input.MouseWorldPosition - muzzle, direction);
        if (shotDistance <= .001f) return false;

        Vector2 origin = transform.position;
        Vector2 offset = muzzle - origin;
        float muzzleDistance = offset.magnitude;
        if (muzzleDistance > .001f)
        {
            gameObject.scene.GetPhysicsScene2D().Raycast(origin, offset / muzzleDistance, muzzleDistance, _allyShotFilter, _allyShotHits);
            if (HasAllyShotObstacle()) return false;
        }
        return IsAllyFlightClear(muzzle, direction, shotDistance);
    }

    private bool TryCacheAllyShotFilter()
    {
        GameObject prefab = _selection.ResolveBulletPrefab(WeaponType.DefaultGun);
        if (prefab == null) return false;
        if (prefab == _allyShotPrefab) return true;
        if (!prefab.TryGetComponent<PlayerBullet>(out var bullet)) return false;
        _allyShotFilter = bullet.ReadFlightFilter();
        _allyShotPrefab = prefab;
        return true;
    }

    private bool IsAllyFlightClear(Vector2 origin, Vector2 direction, float distance)
    {
        // 기본총 탄환의 폭과 모서리 여유를 포함해 벽을 스치는 조준도 피합니다.
        gameObject.scene.GetPhysicsScene2D().CircleCast(origin, AllyShotRadius, direction, distance, _allyShotFilter, _allyShotHits);
        return !HasAllyShotObstacle();
    }

    private bool HasAllyShotObstacle()
    {
        foreach (var hit in _allyShotHits)
            if (PlayerBullet.IsWorldObstacle(hit.collider, gameObject)) return true;
        return false;
    }

    private bool FireProjectile(Vector3 spawnPosition, Vector2 direction, Color color, float damage, bool cryogenic)
    {
        if (_baseStats != null) damage = _baseStats.ResolveWeaponDamage(damage);
        var bullet = Instantiate(CurrentBulletPrefab, spawnPosition, Quaternion.identity).GetComponent<PlayerBullet>();
        FieldSimulationTime.BindSpawned(bullet.gameObject, this);
        bullet.SourceWeapon = _selection.CurrentWeapon;
        if (_selection.CurrentWeapon == WeaponType.Sniper && _armory != null && _armory.IsConfigured)
            bullet.ConfigurePenetration(_armory.Settings.SniperTargets(_armory.Level(WeaponType.Sniper)));
        if (bullet.Initialize(color, damage, direction, cryogenic))
        {
            if (!bullet.StopAtObstructedMuzzle(transform)) TrackProjectile(bullet);
            return true;
        }
        Destroy(bullet.gameObject);
        return false;
    }

    private bool FirePellets(Vector3 spawnPosition, Vector2 direction, Color color, float damage,
        bool cryogenic, int pelletCount, float spreadAngle)
    {
        pelletCount = Mathf.Clamp(pelletCount, 1, 32);
        spreadAngle = Mathf.Clamp(spreadAngle, 0f, 180f);
        float angleStep = pelletCount > 1 ? spreadAngle / (pelletCount - 1) : 0f;
        bool fired = false;
        for (int pelletIndex = 0; pelletIndex < pelletCount; pelletIndex++)
        {
            float angle = pelletCount > 1 ? -spreadAngle * .5f + angleStep * pelletIndex : 0f;
            Vector2 pelletDirection = Quaternion.Euler(0f, 0f, angle) * direction;
            if (FireProjectile(spawnPosition, pelletDirection, color, damage, cryogenic)) fired = true;
        }
        return fired;
    }

    private bool TrySwingSpanner()
    {
        var spanner = _selection.Spanner;
        if (spanner == null || !TryGetAimDirection(out Vector2 direction) || !spanner.TryAttack(direction)) return false;
        _nextShotTime = GameSeconds + spanner.AttackInterval;
        AttackPerformed?.Invoke();
        return true;
    }
}
