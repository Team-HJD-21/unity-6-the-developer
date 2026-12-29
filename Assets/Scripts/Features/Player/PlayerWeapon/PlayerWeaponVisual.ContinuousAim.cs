using UnityEngine;

public sealed partial class PlayerWeaponVisual
{
    [System.Serializable]
    private sealed class AimWeapon
    {
        public Sprite sprite;
        [Min(.1f)] public float length = 2f;
        public Vector2 grip = new Vector2(.4f, .4f);
        public Vector2 muzzle = new Vector2(.9f, .55f);
        public bool IsConfigured => sprite != null && length > 0f && !float.IsInfinity(length) &&
            !float.IsNaN(length) && IsFinite(grip) && IsFinite(muzzle);
        private static bool IsFinite(Vector2 v) => !float.IsNaN(v.x) && !float.IsNaN(v.y) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y);
    }

    [Header("Continuous mouse aim")]
    [SerializeField] private bool _continuousAim;
    [SerializeField] private Vector2 _aimMount = new Vector2(0f, .65f);
    [SerializeField, Min(0f)] private float _aimRadius = .35f;
    [SerializeField] private AimWeapon _aimDefaultGun = new AimWeapon();
    [SerializeField] private AimWeapon _aimCryoBlaster = new AimWeapon();
    [SerializeField] private AimWeapon _aimSniper = new AimWeapon();
    [SerializeField] private AimWeapon _aimSpanner = new AimWeapon();
    [Header("Spanner attack area")]
    [SerializeField, Min(1f)] private float _spannerAttackScale = 1.6f;
    [SerializeField, Min(0f)] private float _spannerBodyClearance = .12f;
    // The existing slash's first visible pixel is 89 px ahead of its pivot;
    // its authored outer radius is 178 px. Keep its visible area outside the body.
    private const float SpannerSlashInnerForwardRatio = .5f;
    private readonly System.Collections.Generic.Dictionary<Sprite, Vector2[]> _spannerBodyMeshes = new();
    private PlayerInputHandler _aimInput;
    private PlayerControlState _aimControls;
    private PlayerSkillController _aimSkills;
    [SerializeField] private SpriteRenderer _secondaryWeapon;
    [SerializeField] private PlayerCryoSpray _secondaryCryoSpray;
    [SerializeField, Min(0f)] private float _dualWieldSpacing = .45f;
    private PlayerDualWieldSkill _dualWield;
    public bool IsDualWieldConfigured => _continuousAim && IsConfigured && _secondaryWeapon != null && _secondaryCryoSpray != null && _secondaryCryoSpray.IsConfigured;
    internal SpriteRenderer SecondaryRenderer => _secondaryWeapon;
    public PlayerCryoSpray SecondaryCryoSpray => _secondaryCryoSpray;
    public bool IsDualWieldVisible => IsDualWieldConfigured && _dualWield != null && _dualWield.IsActive &&
        _selection.CurrentWeapon != WeaponType.Spanner && !_motion.IsHoldingRepair &&
        (_aimSkills == null || (!_aimSkills.IsPrecisionAiming && !_aimSkills.IsCryoCharging && !_aimSkills.IsBarragePosing)) &&
        (_aimControls == null || !_aimControls.IsInSpaceship) && _weapon.enabled;

    public bool UsesContinuousAim => _continuousAim;

    internal Vector2 ContinuousAimOrigin => transform.TransformPoint(AimMount);
    private Vector2 AimMount => MountFor(_body != null && _body.flipX);

    private Vector2 MountFor(bool faceRight)
    {
        Vector2 mount = _aimMount;
        if (_aimSkills != null && _aimSkills.IsPrecisionAiming) mount.y -= .07f;
        if (_motion != null && _motion.UsesSpaceManBody && faceRight) mount.x = -mount.x;
        return mount;
    }

    private bool IsContinuousAimConfigured => _aimDefaultGun != null && _aimDefaultGun.IsConfigured &&
        _aimCryoBlaster != null && _aimCryoBlaster.IsConfigured &&
        _aimSniper != null && _aimSniper.IsConfigured && _aimSpanner != null && _aimSpanner.IsConfigured;
    private AimWeapon CurrentAimWeapon => _motion != null && _motion.IsHoldingRepair ? _aimSpanner : ArtFor(_selection.DisplayedWeapon);
    private AimWeapon ArtFor(WeaponType weapon) => weapon switch
        {
            WeaponType.CryoBlaster => _aimCryoBlaster,
            WeaponType.Sniper => _aimSniper,
            WeaponType.Spanner => _aimSpanner,
            _ => _aimDefaultGun
        };

    /// <summary>동료 무기는 같은 손잡이와 총구 좌표를 쓰되 로컬 캐릭터의 자세에 영향받지 않습니다.</summary>
    internal Vector3 PosePartnerWeapon(SpriteRenderer image, WeaponType weapon, Vector2 aim, bool right, float recoil)
    {
        var art = ArtFor(weapon);
        if (art == null || !art.IsConfigured) return image.transform.position;
        var anchor = _aimMount;
        if (right) anchor.x = -anchor.x;
        bool flip = aim.x < 0;
        Quaternion rotation = Quaternion.Euler(0, 0, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg);
        float scale = art.length / art.sprite.bounds.size.x;
        image.sprite = art.sprite;
        image.flipY = flip;
        image.transform.localScale = new Vector3(scale, scale, 1);
        image.transform.localRotation = rotation;
        image.transform.localPosition = (Vector3)(anchor + aim * (_aimRadius - recoil)) -
            rotation * (SpritePoint(art.sprite, art.grip, flip) * scale);
        return image.transform.TransformPoint(SpritePoint(art.sprite, art.muzzle, flip));
    }

    private void InitializeContinuousAim()
    {
        _aimInput = GetComponent<PlayerInputHandler>();
        _aimControls = GetComponent<PlayerControlState>();
        _aimSkills = GetComponent<PlayerSkillController>();
        _dualWield = GetComponent<PlayerDualWieldSkill>();
    }

    public bool TryGetContinuousAimDirection(out Vector2 direction)
    {
        direction = Vector2.down;
        if (!_continuousAim || !isActiveAndEnabled || !IsConfigured || _aimInput == null) return false;
        // Shots can query the mount before body LateUpdate. Resolve its flip
        // first so that this frame's projectile and displayed muzzle agree.
        _motion.RefreshSpaceManBody();
        if (_aimSkills != null && _aimSkills.IsCryoCharging)
        {
            direction = new Vector2(.27f, -1f).normalized;
            return true;
        }
        if (_aimSkills != null && _aimSkills.IsBarragePosing)
        {
            direction = _aimSkills.BarrageAimDirection;
            return true;
        }
        bool canFace = (_aimControls == null || _aimControls.CanMove) &&
            (_aimSkills == null || !_aimSkills.IsSelectionOpen);
        if (!canFace) return true;
        if (_selection.DisplayedWeapon == WeaponType.Spanner && _selection.Spanner != null &&
            _selection.Spanner.TryGetSwingDirection(out var swing))
            direction = swing;
        else if (_aimSkills != null && _aimSkills.IsPrecisionAiming && _aimInput.TryGetPrecisionTarget(out var target))
            direction = target - ContinuousAimOrigin;
        else if (_aimInput.HasAimTarget)
        {
            direction = _aimInput.MouseWorldPosition - ContinuousAimOrigin;
        }
        else direction = _aimInput.AimDirection;
        if (!PlayerAimUtility.IsValidDirection(direction)) direction = _aimInput.AimDirection;
        if (!PlayerAimUtility.IsValidDirection(direction)) direction = Vector2.down;
        direction.Normalize();
        return true;
    }

    private static Vector2 SpritePoint(Sprite sprite, Vector2 normalized, bool flipY)
    {
        Vector2 point = (normalized * sprite.rect.size - sprite.pivot) / sprite.pixelsPerUnit;
        if (flipY) point.y = -point.y;
        return point;
    }

    /// <summary>확대한 검기의 보이는 부분과 타격 범위를 몸체 바깥에 배치합니다.</summary>
    public bool TryGetSpannerStrikeGeometry(Vector2 worldDirection, out Vector2 origin, out float range)
        => TryGetSpannerStrikeGeometry(worldDirection, out origin, out range, out _);

    public bool TryGetSpannerStrikeGeometry(Vector2 worldDirection, out Vector2 origin, out float range,
        out float minimumForward)
    {
        origin = default; range = 0f; minimumForward = 0f;
        if (!_continuousAim || !isActiveAndEnabled || _aimSpanner == null || !_aimSpanner.IsConfigured ||
            _body == null || _body.sprite == null || !PlayerAimUtility.IsValidDirection(worldDirection)) return false;
        worldDirection.Normalize();
        Vector2 direction = transform.InverseTransformDirection(worldDirection).normalized;
        origin = transform.TransformPoint(AimMount + direction * _aimRadius);
        Vector2 head = SpritePoint(_aimSpanner.sprite, _aimSpanner.muzzle, direction.x < 0f);
        Vector2 grip = SpritePoint(_aimSpanner.sprite, _aimSpanner.grip, direction.x < 0f);
        var rotation = Quaternion.FromToRotation(Vector3.right, direction);
        range = transform.TransformVector(rotation * ((Vector3)(head - grip) *
            (_aimSpanner.length / _aimSpanner.sprite.bounds.size.x))).magnitude * Mathf.Max(1f, _spannerAttackScale);
        if (range <= .01f || float.IsNaN(range) || float.IsInfinity(range)) return false;
        minimumForward = range * SpannerSlashInnerForwardRatio;
        if (!_spannerBodyMeshes.TryGetValue(_body.sprite, out var vertices))
        {
            vertices = _body.sprite.vertices;
            _spannerBodyMeshes.Add(_body.sprite, vertices);
        }
        float bodyFront = float.NegativeInfinity;
        foreach (var vertex in vertices)
        {
            Vector2 point = vertex;
            if (_body.flipX) point.x = -point.x;
            if (_body.flipY) point.y = -point.y;
            Vector2 worldPoint = _body.transform.TransformPoint(point);
            bodyFront = Mathf.Max(bodyFront, Vector2.Dot(worldPoint - origin, worldDirection));
        }
        if (vertices.Length > 0)
        {
            float clearance = transform.TransformVector(direction * _spannerBodyClearance).magnitude;
            origin += worldDirection * (bodyFront + clearance - minimumForward);
        }
        return true;
    }

    // 본체와 투영체의 회전, 손잡이, 반동을 같은 계산으로 결정합니다. 원본 렌더러를 돌리지 않습니다.
    private void GetAimPose(AimWeapon art, Vector2 worldDirection, Vector2 anchor,
        out Vector2 direction, out bool flipped, out Quaternion rotation, out float scale,
        out Vector3 grip, out Vector3 mount)
    {
        direction = transform.InverseTransformDirection(worldDirection).normalized;
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        // 왼쪽 조준 시 총이 거꾸로 뒤집히지 않도록 세로축을 반전합니다.
        flipped = direction.x < 0f;
        Vector2 gripPoint = art.grip;
        if ((_selection.DisplayedWeapon == WeaponType.Spanner || _motion.IsHoldingRepair) && _motion.IsPlayingToolAction)
        {
            float phase = _motion.ToolActionProgress;
            float halfArc = (_selection.Spanner != null ? _selection.Spanner.AttackArc : 100f) * .5f;
            float swing;
            if (_motion.IsHoldingRepair)
                swing = phase < .5f ? Mathf.Lerp(halfArc, 0f, phase * 2f) : Mathf.Lerp(0f, halfArc, (phase - .5f) * 2f);
            else
            {
                // 휘두르기의 중간 프레임에서 조준선을 통과합니다.
                float arc = Mathf.Max(halfArc, 85f);
                if (phase < .2f) swing = Mathf.SmoothStep(0f, arc, phase / .2f);
                else if (phase < .68f) swing = Mathf.Lerp(arc, -arc * .6f, (phase - .2f) / .48f);
                else swing = Mathf.SmoothStep(-arc * .6f, 0f, (phase - .68f) / .32f);
                float reach = phase < .2f ? Mathf.SmoothStep(0f, 1f, phase / .2f) :
                    phase < .68f ? 1f : Mathf.SmoothStep(1f, 0f, (phase - .68f) / .32f);
                gripPoint.x = Mathf.Lerp(art.grip.x, .22f, reach);
            }
            angle += flipped ? -swing : swing;
        }
        rotation = Quaternion.Euler(0f, 0f, angle);
        scale = art.length / art.sprite.bounds.size.x;
        grip = SpritePoint(art.sprite, gripPoint, flipped) * scale;
        float recoil = _aimSkills != null ? _aimSkills.BarrageRecoil : 0f;
        mount = anchor + direction * (_aimRadius - recoil);
    }

    internal bool TryProjectWeapon(Vector3 center, Vector2 target, bool secondary, SpriteRenderer image,
        out Vector3 muzzle)
    {
        muzzle = center;
        if (!_continuousAim || !isActiveAndEnabled || !IsConfigured) return false;
        var art = CurrentAimWeapon;
        Vector2 anchor = MountFor(target.x >= center.x);
        if (secondary) anchor.x -= _dualWieldSpacing;
        Vector2 axis = target - (Vector2)(center + transform.TransformVector(anchor));
        if (_aimSkills != null && _aimSkills.IsCryoCharging) axis = new Vector2(.27f, -1f);
        if (!PlayerAimUtility.IsValidDirection(axis)) axis = Vector2.down;
        GetAimPose(art, axis, anchor, out _, out bool flipped, out var rotation, out float scale,
            out var grip, out var mount);
        Vector3 position = center + transform.TransformVector(mount - rotation * grip);
        muzzle = position + transform.TransformVector(rotation * (SpritePoint(art.sprite, art.muzzle, flipped) * scale));
        if (image != null)
        {
            image.transform.SetPositionAndRotation(position, transform.rotation * rotation);
            image.flipY = flipped;
        }
        return true;
    }

    private void RefreshContinuousAim()
    {
        if (!isActiveAndEnabled || !IsConfigured || !_motion.OwnsDisplay || !_body.enabled ||
            (_aimControls != null && _aimControls.IsInSpaceship) ||
            !TryGetContinuousAimDirection(out var worldDirection))
        { Hide(); return; }

        var art = CurrentAimWeapon;
        GetAimPose(art, worldDirection, AimMount, out var direction, out bool flipped, out var rotation,
            out float scale, out var grip, out var mount);
        _weapon.sprite = art.sprite;
        _weapon.transform.localScale = new Vector3(scale, scale, 1f);
        _weapon.transform.localRotation = rotation;
        _weapon.transform.localPosition = mount - rotation * grip;
        _weapon.flipX = false;
        _weapon.flipY = flipped;
        _weapon.color = _body.color;
        _weapon.sortingLayerID = _body.sortingLayerID;
        // The weapon covers the body hands within the actor SortingGroup.
        _weapon.sortingOrder = _body.sortingOrder + 1;
        _sortingGroup.sortingLayerID = _body.sortingLayerID;
        _sortingGroup.sortingOrder = _body.sortingOrder;
        _weapon.enabled = true;
        RefreshSecondaryWeapon(direction, art, rotation, grip, mount, flipped);
        if (_foregroundHands != null) { _foregroundHands.enabled = false; _foregroundHands.sprite = null; }
        RefreshRepairSorting(worldDirection);
    }

    // 시전 연출의 마지막 단계에서만 덮어씁니다. 사격 시작은 연출을 먼저 취소합니다.
    internal void ApplySkillCastPose(float blend, Vector2 gripPosition)
    {
        if (!_continuousAim || !IsConfigured || !_weapon.enabled) return;
        var art = CurrentAimWeapon;
        float currentAngle = _weapon.transform.localEulerAngles.z;
        float restingAngle = _body.flipX ? -40f : -140f;
        // 살짝 내리는 동작입니다. 긴 총의 개머리판이 얼굴을 가리지 않도록 회전은 18도로 제한합니다.
        float targetAngle = currentAngle + Mathf.Clamp(Mathf.DeltaAngle(currentAngle, restingAngle), -18f, 18f);
        var rotation = Quaternion.Euler(0, 0, Mathf.LerpAngle(currentAngle, targetAngle, blend));
        Vector3 grip = SpritePoint(art.sprite, art.grip, _weapon.flipY) * _weapon.transform.localScale.x;
        Vector3 currentGrip = _weapon.transform.localPosition + _weapon.transform.localRotation * grip;
        _weapon.transform.localRotation = rotation;
        _weapon.transform.localPosition = Vector3.Lerp(currentGrip, gripPosition, blend) - rotation * grip;
        if (_secondaryWeapon != null && _secondaryWeapon.enabled)
        {
            _secondaryWeapon.transform.localRotation = rotation;
            _secondaryWeapon.transform.localPosition = _weapon.transform.localPosition + Vector3.left * _dualWieldSpacing;
        }
    }

    private void RefreshSecondaryWeapon(Vector2 direction, AimWeapon art, Quaternion rotation, Vector3 grip, Vector3 mount, bool flipped)
    {
        if (_secondaryWeapon == null) return;
        _secondaryWeapon.enabled = IsDualWieldVisible;
        if (!_secondaryWeapon.enabled) return;
        // Keep the original gun in its normal pose and tuck the second hand
        // just to its left. Both barrels still converge on the same pointer.
        Vector3 offset = Vector3.left * _dualWieldSpacing;
        _secondaryWeapon.sprite = art.sprite;
        _secondaryWeapon.transform.localScale = _weapon.transform.localScale;
        _secondaryWeapon.transform.localRotation = rotation;
        _secondaryWeapon.transform.localPosition = mount + offset - rotation * grip;
        _secondaryWeapon.flipX = false; _secondaryWeapon.flipY = flipped;
        _secondaryWeapon.color = _weapon.color;
        _secondaryWeapon.sortingLayerID = _body.sortingLayerID;
        _secondaryWeapon.sortingOrder = _body.sortingOrder - 1;
        if (_aimInput != null && _aimInput.HasAimTarget)
        {
            Vector2 hand = transform.TransformPoint(mount + offset);
            Vector2 toTarget = _aimInput.MouseWorldPosition - hand;
            if (PlayerAimUtility.IsValidDirection(toTarget))
            {
                Vector2 localDirection = transform.InverseTransformDirection(toTarget).normalized;
                bool ownFlip = localDirection.x < 0f;
                Vector3 ownGrip = SpritePoint(art.sprite, art.grip, ownFlip) * _weapon.transform.localScale.x;
                var ownRotation = Quaternion.Euler(0, 0, Mathf.Atan2(localDirection.y, localDirection.x) * Mathf.Rad2Deg);
                _secondaryWeapon.flipY = ownFlip;
                _secondaryWeapon.transform.localRotation = ownRotation;
                _secondaryWeapon.transform.localPosition = mount + offset - ownRotation * ownGrip;
            }
        }
    }

    public bool TryGetSecondaryMuzzle(out Vector3 position, out Vector2 direction)
    {
        position = default; direction = default;
        if (!IsDualWieldConfigured) return false;
        RefreshContinuousAim();
        if (!IsDualWieldVisible || !_secondaryWeapon.enabled) return false;
        var art = CurrentAimWeapon;
        position = _secondaryWeapon.transform.TransformPoint(SpritePoint(art.sprite, art.muzzle, _secondaryWeapon.flipY));
        direction = _aimInput != null && _aimInput.HasAimTarget ? _aimInput.MouseWorldPosition - (Vector2)position : (Vector2)_secondaryWeapon.transform.right;
        if (!PlayerAimUtility.IsValidDirection(direction)) return false;
        direction.Normalize(); return true;
    }

    internal bool IsSniperVisible(SpriteRenderer image) =>
        image != null && image.enabled && image.sprite != null && image.sprite == _aimSniper?.sprite;

    private bool TryGetContinuousMuzzlePosition(out Vector3 position)
    {
        position = default;
        if (!isActiveAndEnabled || !IsConfigured || !_motion.OwnsDisplay || !_body.enabled) return false;
        // Rig Update and the actual first shot may run before visual LateUpdate.
        RefreshContinuousAim();
        if (!_weapon.enabled) return false;
        var art = CurrentAimWeapon;
        position = _weapon.transform.TransformPoint(SpritePoint(art.sprite, art.muzzle, _weapon.flipY));
        return true;
    }
}
