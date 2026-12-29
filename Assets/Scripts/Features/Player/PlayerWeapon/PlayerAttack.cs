// 현재 무기의 입력·발사 대기와 실제 소유 탄환을 관리합니다.
using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>활성 총구에서 무기별 탄환을 발사하고 실제 발사에 맞춰 효과와 재사용 시간을 갱신합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler), typeof(PlayerWeaponSelection))]
[DefaultExecutionOrder(300)]
public partial class PlayerAttack : MonoBehaviour
{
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
    private int _defaultGunShots, _fireRateStacks;
    // 격발 판정과 탄약판이 같은 주기를 사용합니다. 재장전과 무기 교체는 누적 횟수를 바꾸지 않습니다.
    internal (int Period, int Fired) EnhancedCycle
    {
        get
        {
            if (_selection == null || _selection.CurrentWeapon != WeaponType.DefaultGun) return default;
            int period = EnhancedPeriod(_ammo?.MagazineTraitRank ?? 0);
            return period == 0 ? default : (period, Mathf.Min(_defaultGunShots, period - 1));
        }
    }
    private static int EnhancedPeriod(int rank) => rank < 2 ? 0 :
        rank >= 5 ? PlayerSkillResearch.OverclockShotPeriod : PlayerSkillResearch.EnhancedShotPeriod;
    private double _keepFireRateUntil = double.NegativeInfinity;
    private PlayerMatchPresence Presence => GetComponent<PlayerMatchPresence>();
    private bool _reportedConfigurationError;
    private Func<WeaponType, Vector2, Vector2, bool> _primaryShotConstraint;
    /// <summary>탄환 발사 또는 냉기 피해 틱에 성공하면 발생합니다. 막힌 입력에는 발생하지 않습니다.</summary>
    public event System.Action<WeaponType> ShotFired;
    /// <summary>실제 발사 또는 근접 휘두르기에 성공했을 때 발생합니다. 비전투 Hover 표시의 기준입니다.</summary>
    public event System.Action AttackPerformed;
    private PlayerControlState _combatControls;
    private float _replicaSprayUntil;
    private bool HasAttackContext => isActiveAndEnabled && _selection != null && _selection.transform == transform &&
        (_skills == null || (!_skills.IsPlacingSkill && !_skills.IsExclusiveSkillActive));
    private bool CanAttack => HasAttackContext && _selection.IsWeaponAvailable(_selection.CurrentWeapon) &&
        _selection.CanSelectWeapon;
    private GameObject CurrentBulletPrefab => _selection != null ? _selection.CurrentBulletPrefab : null;

    private void Awake()
    {
        _combatControls = GetComponent<PlayerControlState>();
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
        if (_combatControls != null && _combatControls.IsCombatReplica)
        {
            _combatControls.ReadGuestAttack(held, CanAttack);
            if (_cryoSpray != null && _cryoSpray.IsEmitting && Time.unscaledTime >= _replicaSprayUntil)
                _cryoSpray.Stop();
            return;
        }
        if (!HandleSniperInput(held, aiming) && held) TryFire();
        _focus?.Tick(_sniperHits.Count, GameSeconds);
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
        if (_input.TryConsumePrimaryAttackPress(out var target) && _precision.TryShoot(target)) return;
        _visual?.Refresh();
    }

    private void OnDisable()
    {
        CancelSniperCharge();
        _focus?.Hide();
        if (_input != null) _input.CancelAttackGesture();
        if (_cryoSpray != null) _cryoSpray.Stop(true);
        if (SecondarySpray != null) SecondarySpray.Stop(true);
    }

    public bool TryFire() => FireWeapon(0f);

    /// <summary>호스트가 성공한 사격만 보여줍니다. 탄환·피해·공격 이벤트는 생성하지 않습니다.</summary>
    internal void PresentConfirmedShot(Vector2 target)
    {
        if (_selection == null) return;
        if (_selection.DisplayedWeapon == WeaponType.Spanner)
        {
            _motion?.PlayToolAction(false);
            return;
        }
        _motion?.PlayRangedShot();
        if (_selection.DisplayedWeapon == WeaponType.CryoBlaster && _cryoSpray != null &&
            TryGetMuzzle(out var muzzle))
        {
            _replicaSprayUntil = Time.unscaledTime + Mathf.Max(.15f, _cryoInterval * 1.5f);
            _cryoSpray.Show(muzzle.position, (target - (Vector2)muzzle.position).normalized);
        }
        else _weaponRig?.ShowShotFlash();
        TeamHJD.Game.Presentation.GameAudioManager.Play(TeamHJD.Game.Presentation.GameSound.PlayerShot, this);
    }

    // 한 무기의 특성을 비교해도 다른 무기의 준비 상태는 유지합니다. 전체 초기화만 인자 없이 호출합니다.
    internal void ResetPracticeWeaponState(PlayerPassiveSkill? trait = null)
    {
        if (!TryGetComponent(out PlayerSkillResearch research) || !research.PracticeEnabled) return;
        if (trait is null or PlayerPassiveSkill.DefaultGunTrait)
        {
            _defaultGunShots = _fireRateStacks = 0;
            _keepFireRateUntil = 0;
        }
        if (trait is null or PlayerPassiveSkill.SniperTrait)
        {
            _lastMiss = _shotSequence;
            _sniperHits.Clear();
            CancelSniperCharge();
            _focus?.Hide();
        }
        if (trait is null or PlayerPassiveSkill.CryoTrait) _cryoSpray?.ClearColdEffects();
    }

    private bool FireWeapon(float charge)
    {
        if (_combatControls != null && _combatControls.IsCombatReplica) return false;
        if ((_precision != null && _precision.IsAiming) || !FieldSimulationTime.CanAdvance(this) || !CanAttack || GameSeconds < _nextShotTime) return false;
        // 재장전은 실제 발사만 막습니다. LMB 유지 입력은 보존해 완료 뒤 사격을 이어갑니다.
        if (_ammo != null && !_ammo.CanFire(_selection.CurrentWeapon)) return false;
        if (_selection.CurrentWeapon == WeaponType.Spanner) return TrySwingSpanner();
        if (!TryGetPrimaryShot(out var muzzle, out var direction)) return false;
        if (_primaryShotConstraint?.Invoke(_selection.CurrentWeapon, muzzle.position, direction) == false) return false;

        var shot = GetShotSettings();
        // 한 번의 발사에 속한 모든 산탄과 양손 총구에 같은 판정을 전달합니다.
        bool defaultGun = _selection.CurrentWeapon == WeaponType.DefaultGun;
        int rank = defaultGun ? _ammo?.MagazineTraitRank ?? 0 : 0;
        int period = EnhancedPeriod(rank);
        bool enhanced = period > 0 && _defaultGunShots + 1 >= period;
        var round = PlayerBullet.RoundType.Normal;
        if (enhanced)
        {
            round = rank >= 4 ? PlayerBullet.RoundType.Explosive : PlayerBullet.RoundType.Enhanced;
            shot.damage *= PlayerSkillResearch.EnhancedShotDamage;
            shot.color = new Color(1f, .85f, .25f);
        }
        if (_visual != null && _visual.IsDualWieldVisible)
            shot.damage *= GetComponent<PlayerDualWieldSkill>()?.UpgradeMultiplier ?? 1f;
        if (_selection.CurrentWeapon == WeaponType.Sniper && SniperRank > 0)
        {
            shot.damage *= PlayerSkillResearch.SniperChargeMultiplier(charge) * (1f + .1f * _sniperHits.Count);
            if (_sniperHits.Count > 0) shot.color = PlayerSniperWeakPoints.StreakColor(_sniperHits.Count);
            _volley = new SniperVolley(this, ++_shotSequence, SniperRank, false);
        }
        bool fired;
        if (shot.cryogenic)
        {
            if (_cryoSpray == null || !_cryoSpray.IsConfigured) return false;
            float damage = _baseStats != null ? _baseStats.ResolveWeaponDamage(shot.damage) : Mathf.Max(0, shot.damage);
            fired = _cryoSpray.ApplyDamage(muzzle.position, direction, Mathf.RoundToInt(damage));
        }
        else fired = FirePellets(muzzle.position, direction, shot.color, Mathf.Max(0f, shot.damage),
            round, shot.pelletCount, shot.spreadAngle);
        if (!fired) { _volley = null; return false; }
        if (_visual != null && _visual.TryGetSecondaryMuzzle(out var secondary, out var secondaryDirection))
        {
            if (shot.cryogenic && SecondarySpray != null)
            {
                float damage = _baseStats != null ? _baseStats.ResolveWeaponDamage(shot.damage) : Mathf.Max(0, shot.damage);
                SecondarySpray.ApplyDamage(secondary, secondaryDirection, Mathf.RoundToInt(damage));
            }
            else if (!shot.cryogenic) FirePellets(secondary, secondaryDirection, shot.color, Mathf.Max(0, shot.damage),
                round, shot.pelletCount, shot.spreadAngle, secondary: true);
        }

        _volley = null;
        // 한 번의 산탄 발사도 탄창에서는 한 발입니다. 생성 실패는 소비하지 않습니다.
        // 양손과 분신의 마지막 분사까지 판정한 뒤 실제로 탄창을 비운 한 번만 터뜨립니다.
        if (_ammo != null && _ammo.TryConsumeRound(_selection.CurrentWeapon) && shot.cryogenic &&
            _ammo.GetRounds(WeaponType.CryoBlaster) == 0)
            _cryoSpray.TriggerIceAge();

        if (defaultGun)
            _defaultGunShots = rank < 2 || enhanced ? 0 : _defaultGunShots + 1;
        if (rank >= 3)
        {
            _fireRateStacks = GameSeconds <= _keepFireRateUntil
                ? Mathf.Min(PlayerSkillResearch.MaxFireRateStacks, _fireRateStacks + 1) : 0;
            _keepFireRateUntil = GameSeconds + shot.interval + .15;
            shot.interval /= 1f + _fireRateStacks * PlayerSkillResearch.FireRatePerStack;
        }
        else
        {
            _fireRateStacks = 0;
            _keepFireRateUntil = double.NegativeInfinity;
        }
        _nextShotTime = GameSeconds + Mathf.Max(.01f, shot.interval);
        if (!shot.cryogenic) _weaponRig.ShowShotFlash(shot.color, enhanced);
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

    internal void PublishRangedShot(WeaponType weapon)
    {
        if (_motion != null) _motion.PlayRangedShot();
        ShotFired?.Invoke(weapon);
        _combatControls?.ConfirmFire();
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

    // 조작 컨트롤러도 실제 발사 경로와 같은 총구·조준 정보를 조회합니다.
    internal bool TryGetPrimaryShot(out Transform muzzle, out Vector2 direction)
    {
        direction = default;
        return TryGetMuzzle(out muzzle) && TryGetAimDirection(out direction);
    }

    // 실제 탄환 생성 및 탄약 소비 직전에 현재 발사 조건을 검사합니다.
    internal void SetPrimaryShotConstraint(Func<WeaponType, Vector2, Vector2, bool> constraint)
        => _primaryShotConstraint = constraint;

    internal void ClearPrimaryShotConstraint(Func<WeaponType, Vector2, Vector2, bool> constraint)
    {
        if (_primaryShotConstraint == constraint) _primaryShotConstraint = null;
    }

    /// <summary>평타와 별도 발사에서 피해·벽 충돌·체크포인트 소유권을 같은 방식으로 처리합니다.</summary>
    internal bool SpawnProjectile(GameObject prefab, WeaponType weapon, Vector3 spawnPosition, Vector2 direction,
        Color color, float damage, out PlayerBullet bullet, bool cryogenic = false, float maximumDistance = float.PositiveInfinity,
        bool secondary = false, float spread = 0f, bool? barrageFinisher = null,
        PlayerBullet.RoundType round = PlayerBullet.RoundType.Normal)
    {
        float critical = _volley != null && _volley.Rank >= 5 && _baseStats != null
            ? _baseStats.GuaranteedCriticalDamage(damage) : 0;
        if (_baseStats != null) damage = _baseStats.ResolveWeaponDamage(damage);
        bullet = Instantiate(prefab, spawnPosition, Quaternion.identity).GetComponent<PlayerBullet>();
        FieldSimulationTime.BindSpawned(bullet.gameObject, this);
        bullet.SourceWeapon = weapon;
        if (weapon == WeaponType.Sniper && _armory != null && _armory.IsConfigured)
            bullet.ConfigurePenetration(_armory.Settings.SniperTargets(_armory.Level(WeaponType.Sniper)));
        if (bullet.Initialize(color, damage, direction, cryogenic))
        {
            bullet.SetRound(round);
            if (_volley != null && weapon == WeaponType.Sniper)
                bullet.BindSniper(_volley, spawnPosition, critical,
                    _volley.Rank >= 5 ? _focus?.Snapshot(spawnPosition, direction, _volley.Id) : null);
            bullet.LimitFlightDistance(maximumDistance);
            if (TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active)
                echo.RepeatProjectile(prefab, bullet, spawnPosition, direction, damage, maximumDistance, secondary, spread, barrageFinisher);
            if (!bullet.StopAtObstructedMuzzle(transform)) TrackProjectile(bullet);
            return true;
        }
        Destroy(bullet.gameObject);
        return false;
    }

    private bool FirePellets(Vector3 spawnPosition, Vector2 direction, Color color, float damage,
        PlayerBullet.RoundType round, int pelletCount, float spreadAngle, bool secondary = false)
    {
        pelletCount = Mathf.Clamp(pelletCount, 1, 32);
        spreadAngle = Mathf.Clamp(spreadAngle, 0f, 180f);
        float angleStep = pelletCount > 1 ? spreadAngle / (pelletCount - 1) : 0f;
        bool fired = false;
        for (int pelletIndex = 0; pelletIndex < pelletCount; pelletIndex++)
        {
            float angle = pelletCount > 1 ? -spreadAngle * .5f + angleStep * pelletIndex : 0f;
            Vector2 pelletDirection = Quaternion.Euler(0f, 0f, angle) * direction;
            if (SpawnProjectile(CurrentBulletPrefab, _selection.CurrentWeapon, spawnPosition, pelletDirection,
                color, damage, out _, secondary: secondary, spread: angle, round: round)) fired = true;
        }
        return fired;
    }

    private bool TrySwingSpanner()
    {
        var spanner = _selection.Spanner;
        if (spanner == null || !TryGetAimDirection(out Vector2 direction) || !spanner.TryAttack(direction)) return false;
        _nextShotTime = GameSeconds + spanner.AttackInterval;
        _combatControls?.ConfirmFire();
        AttackPerformed?.Invoke();
        return true;
    }
}
