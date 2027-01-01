using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>게스트의 화면에 동료 한 명을 그립니다. 물리·입력·전투 컴포넌트는 만들지 않습니다.</summary>
internal sealed class PlayerPartnerView : IDisposable
{
    private readonly GameObject _root;
    private readonly GameObject _source;
    private readonly SpriteRenderer _body, _weapon, _flash, _cast;
    private readonly PlayerSpriteMotion _motion;
    private readonly PlayerWeaponVisual _art;
    private readonly PlayerMovementEffectsView _effects, _sourceEffects;
    private PlayerId _actor;
    private Vector3 _destination, _castPoint;
    private Vector2 _shotAim;
    private float _phase, _shotUntil, _castUntil;

    // 체력 표식은 수신한 다음 위치가 아니라 보간된 현재 몸체를 따라갑니다.
    internal Bounds? VisibleBodyBounds =>
        _body != null && _body.enabled && _body.sprite != null && _root.activeInHierarchy ? _body.bounds : null;

    internal PlayerPartnerView(GameObject source)
    {
        _source = source;
        _motion = source.GetComponent<PlayerSpriteMotion>();
        _art = source.GetComponent<PlayerWeaponVisual>();
        _sourceEffects = source.GetComponent<PlayerMovementEffectsView>();
        _root = new GameObject("Field partner");
        SceneManager.MoveGameObjectToScene(_root, source.scene);
        _root.transform.localScale = source.transform.lossyScale;
        var original = source.GetComponent<SpriteRenderer>();
        _body = _root.AddComponent<SpriteRenderer>();
        _body.sprite = original != null ? original.sprite : null;
        _body.sortingLayerName = "Entities";
        var group = _root.AddComponent<SortingGroup>();
        group.sortingLayerID = original != null ? original.sortingLayerID : _body.sortingLayerID;
        group.sortingOrder = original != null ? original.sortingOrder : 0;
        _effects = _root.AddComponent<PlayerMovementEffectsView>();
        _weapon = PlayerSupportArt.Part(_root.transform, "Weapon", null, 1);
        _flash = PlayerSupportArt.Part(_root.transform, "Muzzle", PlayerSupportArt.Pixel, 2);
        _cast = PlayerSupportArt.Part(_root.transform, "Cast", PlayerSupportArt.Pixel, 2);
        Hide();
    }

    internal void Refresh(FieldPartnerState partner, FieldActorPose pose)
    {
        if (_root == null) return;
        FollowSourceScene();
        // 이전 전장을 숨기면서 꺼진 몸체 렌더러도 현재 씬에서는 다시 표시합니다.
        _body.enabled = true;
        var target = new Vector3((float)partner.Position.X, (float)partner.Position.Y, 0);
        bool snap = !_root.activeSelf || partner.Player != _actor || (target - _destination).sqrMagnitude > 36;
        _actor = partner.Player;
        _destination = target;
        _root.transform.position = snap ? target : Vector3.Lerp(_root.transform.position, target, 1 - Mathf.Exp(-25 * Time.deltaTime));
        if (!_root.activeSelf) _root.SetActive(true);
        bool alive = partner.Health > 0;
        bool moving = (_root.transform.position - target).sqrMagnitude > .001f;
        if (_motion != null && alive) _body.sprite = _motion.PartnerFrame(ref _phase, moving) ?? _body.sprite;
        _body.color = alive ? Color.white : new Color(.65f, .65f, .65f, .7f);
        _effects.DisplayPartner(_sourceEffects, alive && pose.Speed < 1, alive && pose.Rooted);
        float recoil = Mathf.Clamp01((_shotUntil - Time.unscaledTime) / .14f);
        Vector2 aim = recoil > 0 ? _shotAim : new Vector2(pose.AimX, pose.AimY);
        if (!PlayerAimUtility.IsValidDirection(aim)) aim = Vector2.down;
        if (Mathf.Abs(aim.x) > .01f) _body.flipX = aim.x > 0;
        _weapon.enabled = alive && _art != null;
        _flash.enabled = false;
        if (_weapon.enabled && PlayerWeaponSlotMapping.TryGetWeapon(pose.Weapon, out var weapon))
        {
            if (weapon == WeaponType.Spanner && recoil > 0)
                aim = Quaternion.Euler(0, 0, Mathf.Sin(recoil * Mathf.PI * 2) * 55) * aim;
            Vector3 muzzle = _art.PosePartnerWeapon(_weapon, weapon, aim, _body.flipX, recoil * .12f);
            if (recoil > 0 && weapon != WeaponType.Spanner)
            {
                _flash.enabled = true;
                var color = weapon == WeaponType.CryoBlaster ? Color.cyan : new Color(1, .82f, .36f);
                PlayerSupportArt.Beam(_flash, muzzle, muzzle + (Vector3)aim * (.75f * recoil), .24f * recoil, color);
            }
        }
        float cast = Mathf.Clamp01((_castUntil - Time.unscaledTime) / .28f);
        _cast.enabled = alive && cast > 0;
        if (_cast.enabled) _cast.transform.position = _castPoint;
        _cast.color = new Color(.24f, .9f, 1, cast);
        _cast.transform.localScale = Vector3.one * (.25f + (1 - cast) * .55f);
    }

    internal bool IsShowing(PlayerId actor) => _root != null && _root.activeSelf && actor == _actor;

    internal void Present(PlayerId actor, FieldCombatAction action)
    {
        if (!IsShowing(actor)) return;
        var point = new Vector3(action.TargetX, action.TargetY, 0);
        if (action.Kind == FieldCombatKind.Fire)
        {
            _shotAim = (point - _destination).normalized;
            _shotUntil = Time.unscaledTime + .14f;
        }
        else if (action.Kind is FieldCombatKind.SkillQ or FieldCombatKind.SkillE)
        {
            _castPoint = point;
            _castUntil = Time.unscaledTime + .28f;
        }
    }

    internal void Hide()
    {
        _shotUntil = _castUntil = 0;
        if (_root != null && _root.activeSelf) _root.SetActive(false);
        FollowSourceScene();
    }

    private void FollowSourceScene()
    {
        if (_root != null && _source != null && _source.scene.isLoaded && _root.scene != _source.scene)
            SceneManager.MoveGameObjectToScene(_root, _source.scene);
    }

    public void Dispose()
    {
        Hide();
        if (_root != null) UnityEngine.Object.Destroy(_root);
    }
}
