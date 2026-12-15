using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;

/// <summary>발동 위치를 고정해 외곽 네 곳을 차례로 타격한 뒤 전체 범위에 주포를 내립니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerOrbitalStrikeSkill : PlayerSupportSkill
{
    public override PlayerSkillId Id => PlayerSkillId.OrbitalStrike;
    public override float CooldownDuration => 90;
    public override float Duration => 3.4f;
    protected override float MaximumDuration => Duration;
    public float Radius => 12f * (1 + .05f * Rank(PlayerPassiveSkill.BlastRadius));
    internal float Damage => 220f * UpgradeMultiplier;
    private static readonly float[] Arrival = { .78f, 1.02f, 1.26f, 1.5f, 2.26f };
    private readonly PlayerSupportTargets _targets = new();
    private PlayerHologramSkill _echo;
    private PlayerAttackDroneSkill _drone;
    private Transform _root;
    private PlayerOrbitalStrikeView _view;
    private int _next;
    private bool _mirrored;
    // 진행도에는 발동 시점의 분신 참여 여부도 보관합니다.
    protected override int InitialProgress => TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active ? 6 : 0;
    protected override int Progress => _next + (_mirrored ? 6 : 0);
    protected override int MaxProgress => 11;

    protected override void Begin(int progress)
    {
        _echo = GetComponent<PlayerHologramSkill>();
        _drone = GetComponent<PlayerAttackDroneSkill>();
        _mirrored = progress >= 6;
        _next = progress % 6;
        _root = CreateRoot("Orbital bombardment");
        _view = new PlayerOrbitalStrikeView(_root, Radius, Arrival);
        _view.Show(Duration - Remaining);
    }

    protected override void Tick()
    {
        float elapsed = Duration - Remaining;
        while (_next < Arrival.Length && elapsed >= Arrival[_next])
        {
            int index = _next++;
            Impact(index);
            if (_root == null) return;
        }
        _view.Show(elapsed);
    }

    private void Impact(int index)
    {
        var center = _view.Position(index);
        bool final = index == Arrival.Length - 1;
        int amount = Mathf.RoundToInt(Damage * (final ? 1 : .25f));
        bool copy = _mirrored && _echo != null && _echo.Active;
        if (copy) _echo.Flash(_echo.Position, center);
        if (final || index == 0)
            TeamHJD.Game.Presentation.GameAudioManager.Play(TeamHJD.Game.Presentation.GameSound.Explosion, this);
        Physics2D.SyncTransforms();
        foreach (var enemy in _targets.Within(this, center, _view.Radius(index)))
        {
            if (enemy == null) continue;
            if (enemy.TryTakeDamage(amount, AttackSourceType.Player) && _drone != null) _drone.OnHit(enemy, false);
            if (copy && enemy != null && !enemy.IsDead && enemy.TryTakeDamage(_echo.Scale(amount), AttackSourceType.Player)
                && _drone != null) _drone.OnHit(enemy, true);
        }
    }

    protected override void End()
    {
        if (_root != null) Destroy(_root.gameObject);
        _root = null;
        _view = null;
    }
}
