using System;
using System.Collections.Generic;
using UnityEngine;

// 거리별 무기 조합과 장착 무기의 선택·유지 정책을 관리합니다.
internal sealed partial class AllyPlayerCombat
{
    // 허용 무기와 중복 금지 조건을 모두 만족하는 조합만 Inspector에 제공합니다.
    internal enum WeaponBands
    {
        [InspectorName("Spanner / CryoBlaster / DefaultGun")] SpannerCryoDefault,
        [InspectorName("Spanner / CryoBlaster / Sniper")] SpannerCryoSniper,
        [InspectorName("Spanner / DefaultGun / Sniper")] SpannerDefaultSniper,
        [InspectorName("CryoBlaster / DefaultGun / Sniper")] CryoDefaultSniper
    }

    // 무기 선택 설정
    private readonly WeaponType _nearWeapon, _middleWeapon, _farWeapon;
    private const float SwitchMargin = .5f;
    private const double MinimumWeaponSeconds = .5d;
    private float _spannerDistance = 4f, _cryoBlasterDistance = 8f, _defaultGunDistance = 30f;
    private WeaponType? _chosenWeapon;
    private double _lastWeaponAt;
    private WeaponType? _debugWeapon;

    public float SpannerDistance
    {
        get => _spannerDistance;
        set => SetWeaponDistance(ref _spannerDistance, value, 0f, CryoBlasterDistance, nameof(SpannerDistance));
    }

    public float CryoBlasterDistance
    {
        get => _cryoBlasterDistance;
        set => SetWeaponDistance(ref _cryoBlasterDistance, value, SpannerDistance, DefaultGunDistance, nameof(CryoBlasterDistance));
    }

    public float DefaultGunDistance
    {
        get => _defaultGunDistance;
        set => SetWeaponDistance(ref _defaultGunDistance, value, CryoBlasterDistance, float.PositiveInfinity, nameof(DefaultGunDistance));
    }

    private float NearDistance => GetWeaponDistance(_nearWeapon);
    private float MiddleDistance => GetWeaponDistance(_middleWeapon);

    /// <summary>거리별 무기 조합을 설정합니다.</summary>
    internal AllyPlayerCombat(WeaponBands weaponBands)
    {
        (_nearWeapon, _middleWeapon, _farWeapon) = weaponBands switch
        {
            WeaponBands.SpannerCryoDefault => (WeaponType.Spanner, WeaponType.CryoBlaster, WeaponType.DefaultGun),
            WeaponBands.SpannerCryoSniper => (WeaponType.Spanner, WeaponType.CryoBlaster, WeaponType.Sniper),
            WeaponBands.SpannerDefaultSniper => (WeaponType.Spanner, WeaponType.DefaultGun, WeaponType.Sniper),
            WeaponBands.CryoDefaultSniper => (WeaponType.CryoBlaster, WeaponType.DefaultGun, WeaponType.Sniper),
            _ => throw new ArgumentOutOfRangeException(nameof(weaponBands))
        };
    }

    /// <summary>거리 기준을 갱신하고 다음 판단에서 무기와 교전 후보를 다시 평가합니다.</summary>
    private void SetWeaponDistance(ref float distance, float value, float minimum, float maximum, string parameterName)
    {
        if (!float.IsFinite(value) || value <= minimum || value >= maximum)
            throw new ArgumentOutOfRangeException(parameterName, value, "거리 기준은 근거리부터 원거리까지 증가해야 합니다.");
        if (distance == value) return;
        distance = value;
        ResetWeapon();
        _refreshCandidatesAt = double.NegativeInfinity;
    }

    /// <summary>무기별 거리 구간의 상한을 반환합니다. 스나이퍼는 실제 사거리를 상한으로 사용합니다.</summary>
    private float GetWeaponDistance(WeaponType weapon) => weapon switch
    {
        WeaponType.Spanner => SpannerDistance,
        WeaponType.CryoBlaster => CryoBlasterDistance,
        WeaponType.DefaultGun => DefaultGunDistance,
        WeaponType.Sniper => float.PositiveInfinity,
        _ => throw new ArgumentOutOfRangeException(nameof(weapon))
    };

    /// <summary>일반 교전과 이동 사격 모두 총구와 이동 여유를 뺀 유효 사거리를 사용합니다.</summary>
    private bool TryGetCombatRange(WeaponType weapon, out float range)
    {
        range = 0f;
        if (!IsDebugWeaponAllowed(weapon) || !_selection.IsWeaponAvailable(weapon) ||
            !_attack.TryGetWeaponStats(weapon, 0, out var stats) || !(stats.Range > .1f)) return false;

        range = Mathf.Min(GetWeaponDistance(weapon), Mathf.Max(.1f, stats.Range - .35f));
        return true;
    }

    /// <summary>교전 가능한 무기 중 유지 조건을 만족한 무기와 현재 거리의 우선 무기를 먼저 평가합니다.</summary>
    private bool TryChooseWeapon(IReadOnlyList<WeaponObservation> weapons, float distance, double now,
        out WeaponObservation weapon, bool movingAttack)
    {
        WeaponType desired = distance <= NearDistance ? _nearWeapon
            : distance <= MiddleDistance ? _middleWeapon : _farWeapon;
        // 최소 유지 시간과 거리 경계 여유를 사용해 잦은 무기 전환을 줄입니다.
        bool keepCurrent = _chosenWeapon.HasValue &&
            (now - _lastWeaponAt < MinimumWeaponSeconds || InHeldBand(_chosenWeapon.Value, distance));
        int bestPriority = int.MaxValue;
        weapon = default;

        // 무기 종류마다 관측값 하나를 사용하며, 교전 가능한 후보만 한 번씩 비교합니다.
        for (int i = 0; i < weapons.Count; i++)
        {
            var candidate = weapons[i];
            if (!candidate.Available || !candidate.CanEngage || !IsDebugWeaponAllowed(candidate.Weapon)) continue;
            if (movingAttack && !candidate.CanFire) continue;
            int priority = candidate.Weapon switch
            {
                var type when keepCurrent && type == _chosenWeapon => 0,
                var type when type == desired => 1,
                var type when type == _middleWeapon => 2,
                var type when type == _farWeapon => 3,
                var type when type == _nearWeapon => 4,
                _ => 5
            };
            if (priority >= bestPriority) continue;
            bestPriority = priority;
            weapon = candidate;
            if (priority == 0) return true;
        }
        return bestPriority != int.MaxValue;
    }

    /// <summary>현재 무기를 유지할 수 있는 거리 구간인지 확인합니다.</summary>
    private bool InHeldBand(WeaponType weapon, float distance) =>
        (weapon == _nearWeapon && distance <= NearDistance + SwitchMargin) ||
        (weapon == _middleWeapon && distance >= NearDistance - SwitchMargin && distance <= MiddleDistance + SwitchMargin) ||
        (weapon == _farWeapon && distance >= MiddleDistance - SwitchMargin);

    /// <summary>Ally의 무기 조합에 스패너가 포함되어 있는지 확인합니다.</summary>
    internal bool HasSpanner => _nearWeapon == WeaponType.Spanner;

    /// <summary>테스트 씬에서 고정한 무기 또는 자동 선택을 허용합니다.</summary>
    internal bool IsDebugWeaponAllowed(WeaponType weapon) => !_debugWeapon.HasValue || _debugWeapon.Value == weapon;
}
