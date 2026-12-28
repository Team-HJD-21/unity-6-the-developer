using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>이 플레이어의 직접 명중만 받습니다. 분신의 명중은 분신 옆 레이저로만 연결합니다.</summary>
[DisallowMultipleComponent, DefaultExecutionOrder(325)]
public sealed class PlayerAttackDroneSkill : PlayerSupportSkill
{
    public override PlayerSkillId Id => PlayerSkillId.AttackDrone;
    public override float CooldownDuration => 25;
    public override float Duration => 15;
    protected override float MaximumDuration => 15;
    internal float Damage => 8f * UpgradeMultiplier * (1 + .1f * Rank(PlayerPassiveSkill.LaserAmplifier));
    private PlayerHologramSkill _echo;
    private Transform _root;
    private Emitter _primary, _copy;
    internal bool HasCopy => Active && _echo != null && _echo.Active;
    protected override void Begin(int progress)
    {
        _echo = GetComponent<PlayerHologramSkill>();
        _root = CreateRoot("Attack drones");
        _primary = new Emitter(_root, false);
        _copy = new Emitter(_root, true);
        Tick();
    }

    protected override void Tick()
    {
        _primary.Follow(transform.position, Now);
        if (HasCopy) _copy.Follow(_echo.Position, Now);
        else _copy.Hide();
    }

    // 복제 탄환도 발사한 분신이 아직 유지될 때만 추가타를 냅니다. 추가타 자체는 이 경로로 돌아오지 않습니다.
    internal void OnHit(EnemyHealth target, bool replica)
    {
        if (!Active || !FieldSimulationTime.CanAdvance(this) || target == null || target.IsDead ||
            (replica && !HasCopy) || !PlayerSupportTargets.Valid(this, target)) return;
        var emitter = replica ? _copy : _primary;
        var origin = replica ? _echo.Position : transform.position;
        var point = target.transform.position;
        int amount = Mathf.RoundToInt(Damage * (replica ? _echo.Power : 1f));
        if (!target.TryTakeDamage(amount, AttackSourceType.Player) || !Active) return;
        emitter.Follow(origin, Now);
        emitter.Fire(point, Now);
    }

    protected override void End()
    {
        if (_root != null) Destroy(_root.gameObject);
        _primary = _copy = null;
    }

    // 범위 공격도 각 적에게 광선이 보이도록 짧은 잔광을 재사용합니다.
    private sealed class Emitter
    {
        private static Sprite _chassis;
        private readonly SpriteRenderer _body, _leftJet, _rightJet, _lens;
        private readonly Color _color;
        private readonly List<(SpriteRenderer beam, double until)> _beams = new();
        public Emitter(Transform root, bool replica)
        {
            if (_chassis == null) _chassis = Resources.Load<Sprite>("PlayerAttackDrone");
            _body = PlayerSupportArt.Part(root, replica ? "Projection drone" : "Player drone", _chassis, 14);
            _body.transform.localScale = Vector3.one * (2.2f / _chassis.bounds.size.x);
            _leftJet = PlayerSupportArt.Part(root, "Drone port jet", PlayerSupportArt.Pixel, 13);
            _rightJet = PlayerSupportArt.Part(root, "Drone starboard jet", PlayerSupportArt.Pixel, 13);
            _lens = PlayerSupportArt.Part(root, "Drone emitter", PlayerSupportArt.Pixel, 15);
            _lens.enabled = false;
            _lens.transform.localScale = new Vector3(.2f, .14f, 1);
            if (replica) _body.color = new Color(.25f, .95f, 1, .8f);
            _color = replica ? new Color(.25f, .95f, 1) : new Color(1, .41f, .13f);
        }

        public void Follow(Vector3 anchor, double now)
        {
            _body.enabled = true;
            float t = (float)now;
            _body.transform.SetPositionAndRotation(anchor + new Vector3(-1.72f, 2.24f + .15f * Mathf.Sin(t * 5), 0),
                Quaternion.Euler(0, 0, 4f * Mathf.Sin(t * 3)));
            DrawJet(_leftJet, -.78f, t);
            DrawJet(_rightJet, .78f, t + .04f);
            _lens.transform.position = _body.transform.position - _body.transform.up * .18f;
            _lens.enabled = false;
            foreach (var (beam, until) in _beams)
            {
                if (until <= now) beam.enabled = false;
                else if (beam.enabled) _lens.enabled = true;
            }
        }

        private void DrawJet(SpriteRenderer jet, float x, float time)
        {
            var rig = _body.transform;
            Vector3 exhaust = rig.position + rig.right * x - rig.up * .28f;
            jet.enabled = true;
            PlayerSupportArt.Beam(jet, exhaust, exhaust - rig.up * (.28f + .065f * Mathf.Sin(41f * time)),
                .095f, new Color(.34f, .92f, 1f, .8f));
        }

        public void Fire(Vector3 point, double now)
        {
            int index = 0;
            while (index < _beams.Count && _beams[index].until > now) index++;
            if (index == _beams.Count)
            {
                if (index >= 32) return;
                _beams.Add((PlayerSupportArt.Part(_body.transform.parent, "Laser", PlayerSupportArt.Pixel, 13), 0));
            }
            var beam = _beams[index].beam;
            beam.enabled = true;
            _lens.color = Color.Lerp(_color, Color.white, .6f);
            _lens.enabled = true;
            PlayerSupportArt.Beam(beam, _lens.transform.position, point, .085f, _color);
            _beams[index] = (beam, now + .105);
        }

        public void Hide()
        {
            if (!_body.enabled) return;
            _body.enabled = _leftJet.enabled = _rightJet.enabled = _lens.enabled = false;
            foreach (var pair in _beams) pair.beam.enabled = false;
        }
    }
}
