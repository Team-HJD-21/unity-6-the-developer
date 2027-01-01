using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>스나이퍼 평타의 홀드 입력, 거리 보정과 발사 단위 연속 명중 기록입니다.</summary>
public partial class PlayerAttack
{
    private const double WeakPointDelaySeconds = .2;
    private PlayerSkillResearch _sniperResearch;
    private int SniperRank => (_sniperResearch ??= GetComponent<PlayerSkillResearch>())?.PassiveRank(PlayerPassiveSkill.SniperTrait) ?? 0;
    private readonly List<int> _sniperHits = new(PlayerSkillResearch.MaximumSniperStreak + 1);
    private int _shotSequence, _lastMiss;
    private SniperVolley _volley;
    private PlayerSniperWeakPoints _focus;
    private PlayerInputController _chargeInput;
    private double _chargeStart;
    private float _chargeDuration;

    private bool HandleSniperInput(bool held, bool aiming)
    {
        if (_selection == null || _selection.CurrentWeapon != WeaponType.Sniper || SniperRank < 2 ||
            _input == null || _input.ActiveController is not (LocalPlayerInputController or RemotePlayerInputController))
        {
            CancelSniperCharge();
            _focus?.Hide();
            return false;
        }
        var owner = _input.ActiveController;
        var local = owner as LocalPlayerInputController;
        if (local != null) _focus ??= new PlayerSniperWeakPoints(transform, _visual);
        _focus?.SetVisible(local != null && !aiming && CanAttack && !TeamHJD.Game.Presentation.HudPresentationVisibility.IsSuppressed);
        if (SniperRank < 3)
        {
            CancelSniperCharge();
            return false;
        }
        if (aiming || !CanAttack || !FieldSimulationTime.CanAdvance(this) ||
            (_ammo != null && !_ammo.CanFire(WeaponType.Sniper)) || GameSeconds < _nextShotTime ||
            (_chargeInput != null && _chargeInput != owner))
        {
            CancelSniperCharge();
            return true;
        }
        if (held && _chargeInput == null)
        {
            _chargeInput = owner;
            _chargeStart = GameSeconds;
            _chargeDuration = PlayerSkillResearch.SniperChargeSeconds * (SniperRank >= 4 ? 1f - .1f * _sniperHits.Count : 1f);
            _focus?.BeginCharge();
        }
        if (_chargeInput == null)
        {
            // 한 프레임 안에 눌렀다 놓으면 충전 상태를 거치지 않고 일반 위력으로 한 번 발사합니다.
            if (local?.TappedPrimary == true) FireWeapon(0f);
            return true;
        }
        float charge = Mathf.Clamp01((float)(GameSeconds - _chargeStart) / _chargeDuration);
        if (held)
        {
            if (local == null) return true;
            if (SniperRank >= 5 && GameSeconds >= _chargeStart + WeakPointDelaySeconds &&
                TryGetPrimaryShot(out var muzzle, out var direction))
                _focus.Show(charge, true, muzzle.position, direction);
            else
                _focus.Show(charge, false, default, default);
        }
        else
        {
            if (local?.ReleasedPrimary == true || owner is RemotePlayerInputController { ReleasedPrimary: true })
                FireWeapon(charge);
            CancelSniperCharge();
        }
        return true;
    }

    private void CancelSniperCharge()
    {
        if (_chargeInput == null) return;
        _chargeInput = null;
        _focus?.EndCharge();
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused || _combatControls != null && _combatControls.IsRemoteCombat) return;
        CancelSniperCharge();
        _input?.CancelAttackGesture();
    }

    // 먼저 발사한 탄이 늦게 소멸해도 그 이후에 명중시킨 발사 기록은 지우지 않습니다.
    private void ResolveVolley(int sequence, bool hit)
    {
        if (sequence <= _lastMiss) return;
        if (!hit)
        {
            _lastMiss = sequence;
            _sniperHits.RemoveAll(id => id <= sequence);
            return;
        }
        _sniperHits.Add(sequence);
        _sniperHits.Sort();
        if (_sniperHits.Count > PlayerSkillResearch.MaximumSniperStreak) _sniperHits.RemoveAt(0);
    }

    /// <summary>양손과 관통탄이 한 발의 결과를 공유합니다. 분신의 탄은 여기에 등록하지 않습니다.</summary>
    internal sealed class SniperVolley
    {
        private readonly PlayerAttack _owner;
        internal readonly int Id, Rank;
        internal bool Hit { get; private set; }
        internal int Remaining;
        internal SniperVolley(PlayerAttack owner, int id, int rank, bool hit)
        {
            _owner = owner;
            Id = id;
            Rank = rank;
            Hit = hit;
        }

        internal void Confirm(EnemyHealth weakTarget)
        {
            if (weakTarget != null && _owner != null && _owner._baseStats != null)
                _owner._focus?.Confirm(weakTarget, Id, _owner.GameSeconds, _owner._baseStats.CriticalDamageMultiplier);
            if (Hit) return;
            Hit = true;
            if (Rank >= 2 && _owner != null) _owner.ResolveVolley(Id, true);
        }

        internal void Retire()
        {
            if (--Remaining != 0 || _owner == null) return;
            _owner._focus?.Retire(Id);
            if (!Hit && Rank >= 2) _owner.ResolveVolley(Id, false);
        }
    }
}
