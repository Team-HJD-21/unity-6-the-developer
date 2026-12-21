using System.Collections.Generic;
using UnityEngine;

/// <summary>지정한 위치에 외형만 투영합니다. 이동·설치 입력, 인벤토리, 독립적인 플레이어는 생성하지 않습니다.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(320)]
public sealed class PlayerHologramSkill : PlayerSupportSkill
{
    public override PlayerSkillId Id => PlayerSkillId.Hologram;
    public override float CooldownDuration => 24;
    public override float Duration => 10 + Rank(PlayerPassiveSkill.ProjectionTime);
    protected override float MaximumDuration => 15;
    internal float Power => .5f * UpgradeMultiplier;
    internal Vector3 Position => Center;
    private Transform _root;
    private SpriteRenderer _scan, _flash;
    private double _flashUntil;
    private PlayerWeaponVisual _weapon;
    private SpriteRenderer _flashSource, _skillFlash;

    private Vector2 AimPoint
    {
        get
        {
            if (Controller.IsPrecisionAiming && InputOwner.TryGetPrecisionTarget(out var point)) return point;
            if (InputOwner.HasAimTarget) return InputOwner.MouseWorldPosition;
            return (Vector2)Center + InputOwner.AimDirection * 20f;
        }
    }

    // 커서가 본체와 분신 사이에 있으면 서로 반대 방향을 향합니다.
    internal Vector2 DirectionFrom(Vector2 position, Vector2 fallback)
    {
        Vector2 delta = AimPoint - position;
        return PlayerAimUtility.IsValidDirection(delta) ? delta.normalized : fallback;
    }

    internal Vector3 Muzzle(Vector3 fallback, bool secondary = false) =>
        _weapon != null && _weapon.TryProjectWeapon(Center, AimPoint, secondary, null, out var muzzle)
            ? muzzle : Translate(fallback);

    private readonly List<(SpriteRenderer source, SpriteRenderer image)> _parts = new();
    private readonly List<PlayerBullet> _shots = new();
    private readonly List<Collider2D> _obstacles = new();

    protected override bool ValidPoint(Vector3 point)
    {
        var filter = new ContactFilter2D { useTriggers = false };
        gameObject.scene.GetPhysicsScene2D().OverlapCircle(point, .35f, filter, _obstacles);
        foreach (var obstacle in _obstacles)
            if (PlayerBullet.IsWorldObstacle(obstacle, gameObject)) return false;
        return true;
    }

    protected override void Begin(int progress)
    {
        _root = CreateRoot("Stationary hologram");
        _weapon = GetComponent<PlayerWeaponVisual>();
        Copy(GetComponent<SpriteRenderer>());
        if (_weapon != null)
        {
            Copy(_weapon.Renderer);
            Copy(_weapon.SecondaryRenderer);
            Copy(_weapon.ForegroundHandsRenderer);
        }
        _scan = PlayerSupportArt.Part(_root, "Projection scan", PlayerSupportArt.Pixel, 16);
        _flash = PlayerSupportArt.Part(_root, "Echo flash", PlayerSupportArt.Pixel, 15);
        _flashUntil = 0;
        Tick();
    }

    private void Copy(SpriteRenderer part)
    {
        if (part != null) _parts.Add((part, PlayerSupportArt.Part(_root, part.name, part.sprite, 0)));
    }

    internal Vector3 Translate(Vector3 point) => Center + (point - transform.position);
    internal int Scale(int damage) => Mathf.RoundToInt(damage * Power);

    protected override void Tick()
    {
        float t = (float)Now;
        var color = new Color(.18f, .95f, 1, (.72f + .09f * Mathf.Sin(t * 12)) * Mathf.Clamp01(Remaining * 3));
        Vector2 target = AimPoint;
        foreach (var (source, image) in _parts)
        {
            image.enabled = source != null && source.enabled && source.gameObject.activeInHierarchy;
            if (!image.enabled) continue;
            image.sprite = source.sprite;
            image.sortingLayerID = source.sortingLayerID;
            image.sortingOrder = source.sortingOrder;
            image.flipX = source.flipX;
            image.flipY = source.flipY;
            image.color = color;
            image.transform.SetPositionAndRotation(Translate(source.transform.position), source.transform.rotation);
            image.transform.localScale = source.transform.lossyScale;
            if (_weapon != null && (source == _weapon.Renderer || source == _weapon.SecondaryRenderer))
                _weapon.TryProjectWeapon(Center, target, source == _weapon.SecondaryRenderer, image, out _);
            else image.flipX = target.x >= Center.x;
        }
        var line = Center + Vector3.up * Mathf.Sin(t * 4);
        PlayerSupportArt.Beam(_scan, line - Vector3.right * .8f, line + Vector3.right * .8f, .045f, color);
        _flash.enabled = Now < _flashUntil;
        if (_skillFlash != null)
        {
            _skillFlash.enabled = _flashSource != null && _flashSource.enabled;
            if (_skillFlash.enabled) _skillFlash.sprite = _flashSource.sprite;
        }
    }

    internal void RepeatFlash(SpriteRenderer source, Vector2? target = null)
    {
        if (!Active || source == null || !source.enabled) return;
        _flashSource = source;
        if (_skillFlash == null) _skillFlash = PlayerSupportArt.Part(_root, "Projected muzzle flash", source.sprite, 17);
        Vector3 position = Muzzle(source.transform.position);
        Vector2 axis = (target ?? AimPoint) - (Vector2)position;
        _skillFlash.transform.SetPositionAndRotation(position, Quaternion.Euler(0, 0, Mathf.Atan2(axis.y, axis.x) * Mathf.Rad2Deg));
        _skillFlash.transform.localScale = source.transform.lossyScale;
        _skillFlash.sprite = source.sprite;
        _skillFlash.enabled = true;
        _flashUntil = 0;
    }

    internal void Flash(Vector3 from, Vector3 to)
    {
        _flashUntil = Now + .09;
        _flash.enabled = true;
        PlayerSupportArt.Beam(_flash, from, to, .16f, new Color(.45f, 1, 1, .8f));
    }

    // 복제 탄은 일반 탄의 피해·산탄 간격을 그대로 받아 따로 충돌합니다. 탄약, 치명타와 발사 이벤트는 재실행하지 않습니다.
    internal void RepeatProjectile(GameObject prefab, PlayerBullet original, Vector3 muzzle, Vector2 direction,
        float damage, float distance, bool secondary, float spread, bool? barrageFinisher)
    {
        if (!Active) return;
        var origin = Muzzle(muzzle, secondary);
        direction = Quaternion.Euler(0, 0, spread) * DirectionFrom(origin, direction);
        var bullet = Instantiate(prefab, origin, Quaternion.identity).GetComponent<PlayerBullet>();
        TeamHJD.Game.Presentation.Scene.FieldSimulationTime.BindSpawned(bullet.gameObject, this);
        bullet.SourceWeapon = original.SourceWeapon;
        if (original.MaximumEnemyTargets > 0) bullet.ConfigurePenetration(original.MaximumEnemyTargets);
        bullet.BindDrone(GetComponent<PlayerAttackDroneSkill>(), true);
        if (!bullet.Initialize(Color.cyan, damage * Power, direction)) { Destroy(bullet.gameObject); return; }
        bullet.SetRound(original.Round);
        if (original.SourceWeapon == WeaponType.Sniper) bullet.CopySniperFlight(original, origin);
        bullet.LimitFlightDistance(distance);
        if (!bullet.StopAtObstructedMuzzle(_root))
        {
            if (barrageFinisher.HasValue)
                PlayerFocusedBarrageSkill.AddTracer(bullet, barrageFinisher.Value);
            _shots.Add(bullet);
            bullet.Retired += Forget;
        }
        Flash(origin, origin + (Vector3)direction * .72f);
    }

    private void Forget(PlayerBullet bullet) => _shots.Remove(bullet);
    protected override void End()
    {
        foreach (var shot in _shots)
        {
            if (shot == null) continue;
            shot.Retired -= Forget;
            shot.gameObject.SetActive(false);
            Destroy(shot.gameObject);
        }
        _shots.Clear();
        _parts.Clear();
        _flashSource = _skillFlash = null;
        if (_root != null) Destroy(_root.gameObject);
    }
}
