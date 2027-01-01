// 기존 입력 우선순위를 유지하며 사용 가능한 무기의 선택 상태를 소유합니다.
using System;
using UnityEngine;

/// <summary>현재 무기와 숫자키·휠·Tab 선택을 관리하고, 장착 외형과 변경 알림을 갱신합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler))]
// 입력 수집(-200)과 스킬 상태 결정(100) 이후, 공격 LateUpdate(300) 전에 선택을 반영합니다.
[DefaultExecutionOrder(200)]
public sealed class PlayerWeaponSelection : MonoBehaviour
{
    [Header("Equipment")]
    [SerializeField] private WeaponType _currentWeapon = WeaponType.DefaultGun;
    [SerializeField] private GameObject _bulletPrefab;
    [SerializeField] private GameObject _sniperBulletPrefab;
    [SerializeField] private PlayerSpannerWeapon _spannerPrefab;
    [Header("References")]
    [SerializeField] private PlayerInputHandler _input;
    [SerializeField] private PlayerWeaponRig _weaponRig;
    private PlayerSpannerWeapon _spanner;
    private PlayerControlState _control;
    private PlayerSkillController _skills;
    private PlayerArmory _armory;
    private bool _precisionStance;
    private bool _cryoStance;
    private bool _barrageStance;

    public WeaponType CurrentWeapon => _currentWeapon;
    internal WeaponType DisplayedWeapon => _cryoStance ? WeaponType.CryoBlaster : _precisionStance ? WeaponType.Sniper :
        _barrageStance ? WeaponType.DefaultGun : _currentWeapon;
    public event Action<WeaponType> WeaponChanged;
    public bool CanSelectWeapon => !_precisionStance && !_cryoStance && CanOperateWeapon;
    internal bool CanOperateWeapon => isActiveAndEnabled && Time.timeScale > 0 &&
        (_control == null || _control.CanOperateCombat) && (_skills == null || _skills.CanUse);
    public GameObject CurrentBulletPrefab => _currentWeapon == WeaponType.Sniper ? _sniperBulletPrefab : _bulletPrefab;
    public PlayerSpannerWeapon Spanner => _spanner;

    private void Awake()
    {
        if (_input == null) _input = GetComponent<PlayerInputHandler>();
        if (_weaponRig == null) _weaponRig = GetComponentInChildren<PlayerWeaponRig>(true);
        _control = GetComponent<PlayerControlState>();
        _skills = GetComponent<PlayerSkillController>();
        _armory = GetComponent<PlayerArmory>();
        if (_spannerPrefab != null)
        {
            _spanner = Instantiate(_spannerPrefab, transform);
            _spanner.Bind(transform, _input);
        }
        RefreshLoadout();
    }

    private void Update()
    {
        if (_input == null || !CanSelectWeapon) return;
        if (_input.RequestedWeaponSlot > 0) TrySelectWeaponSlot(_input.RequestedWeaponSlot);
        else if (_input.WeaponScrollStep != 0) SelectAdjacentWeapon(_input.WeaponScrollStep);
        else if (_input.WasWeaponSwitchPressed) SelectNextWeapon();
    }

    public bool IsWeaponAvailable(WeaponType weapon) => IsWeaponAuthored(weapon) &&
        (_armory == null || _armory.State.IsEquipped(weapon));

    public bool IsWeaponAuthored(WeaponType weapon) => weapon switch
    {
        WeaponType.Spanner => _spanner != null,
        WeaponType.DefaultGun or WeaponType.CryoBlaster => _bulletPrefab != null,
        WeaponType.Sniper => _sniperBulletPrefab != null,
        _ => false
    };

    public bool TrySelectWeaponSlot(int slot) =>
        PlayerWeaponSlotMapping.TryGetWeapon(slot, out var weapon) && TrySelectWeapon(weapon);

    public bool TrySelectWeapon(WeaponType weapon)
    {
        if (!CanSelectWeapon || !IsWeaponAvailable(weapon)) return false;
        if (_control != null && _control.IsCombatReplica)
            return _control.RequestEquip(weapon);
        if (_currentWeapon == weapon) return true;
        _currentWeapon = weapon;
        RefreshEquippedObjects();
        WeaponChanged?.Invoke(weapon);
        _control?.ConfirmEquip(weapon);
        return true;
    }

    public void SelectNextWeapon() => SelectAdjacentWeapon(1);

    internal void DisplayConfirmedWeapon(WeaponType weapon)
    {
        if (_control == null || !_control.IsCombatReplica || !IsWeaponAuthored(weapon) || _currentWeapon == weapon) return;
        _currentWeapon = weapon;
        RefreshEquippedObjects();
        WeaponChanged?.Invoke(weapon);
    }

    internal void RefreshLoadout()
    {
        if (!IsWeaponAvailable(_currentWeapon)) _currentWeapon = IsWeaponAvailable(WeaponType.Spanner)
            ? WeaponType.Spanner : _armory.State.First;
        RefreshEquippedObjects();
        WeaponChanged?.Invoke(_currentWeapon);
    }

    public bool SelectAdjacentWeapon(int direction)
    {
        if (!CanSelectWeapon || direction == 0) return false;
        if (_control != null && _control.IsCombatReplica) return _control.RequestAdjacentWeapon(direction);
        int slot = PlayerWeaponSlotMapping.GetSlot(_currentWeapon);
        int step = direction > 0 ? 1 : -1;
        if (slot == 0) slot = step > 0 ? 0 : 1;
        for (int attempt = 0; attempt < PlayerWeaponSlotMapping.Count; attempt++)
        {
            slot = (slot - 1 + step + PlayerWeaponSlotMapping.Count) % PlayerWeaponSlotMapping.Count + 1;
            if (PlayerWeaponSlotMapping.TryGetWeapon(slot, out var candidate) && IsWeaponAvailable(candidate))
                return TrySelectWeapon(candidate);
        }
        return false;
    }

    /// <summary>무기 writer가 탄환의 제작 종류를 해석합니다. 현재 선택을 변경하지 않습니다.</summary>
    internal GameObject ResolveBulletPrefab(WeaponType weapon) => weapon == WeaponType.Sniper ? _sniperBulletPrefab : _bulletPrefab;

    /// <summary>Host의 저장 복원만 사용합니다. 정지 중 입력 자격 검사를 우회하되 제작 무기 유효성을 검사합니다.</summary>
    internal void RestoreWeapon(WeaponType weapon)
    {
        if (!IsWeaponAvailable(weapon)) throw new InvalidOperationException("The saved weapon is not authored on this Player.");
        _currentWeapon = weapon;
        RefreshEquippedObjects();
        WeaponChanged?.Invoke(weapon);
    }

    internal void SetPrecisionStance(bool active)
    {
        if (_precisionStance == active) return;
        _precisionStance = active;
        RefreshEquippedObjects();
    }

    internal void SetCryoStance(bool active)
    {
        if (_cryoStance == active) return;
        _cryoStance = active;
        RefreshEquippedObjects();
    }

    internal void SetBarrageStance(bool active)
    {
        if (_barrageStance == active) return;
        _barrageStance = active;
        RefreshEquippedObjects();
    }

    private void RefreshEquippedObjects()
    {
        bool melee = DisplayedWeapon == WeaponType.Spanner && _spanner != null;
        if (_weaponRig != null) _weaponRig.SetRangedWeaponVisible(!melee);
        if (_spanner != null) _spanner.gameObject.SetActive(melee);
    }
}
