// 비콘 선택·설치와 생성된 효과 장치의 진행을 관리합니다.
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

[DisallowMultipleComponent]
public sealed partial class PlayerBeaconSkill : PlayerPlacementSkillBase
{
    [SerializeField] private PlayerFieldDevice _prefab;
    [SerializeField, Min(.1f)] private float _cooldown = 14;
    [SerializeField, Min(20f)] private float _duration = 20;
    [SerializeField, Min(.1f)] private float _radius = 12;
    [SerializeField, Min(1)] private float _health = 80;
    private PlayerFieldDevice _active;
    private float _remainingCooldown;
    public override PlayerSkillId Id => PlayerSkillId.LureBeacon;
    public override bool HasPrefab => _prefab != null && HasPlacementPreview;
    public override int AvailableCount => CanDeploy ? 1 : 0;
    public float Cooldown => Mathf.Max(.1f, _cooldown);
    public override float CooldownDuration => Cooldown;
    public override float RemainingCooldown => _remainingCooldown;
    internal override void ResetPracticeCooldown() => _remainingCooldown = 0f;
    public bool CanDeploy => _remainingCooldown <= 0;
    public float EffectRadius => _radius * UpgradeMultiplier;
    public float EffectHealth => _health * UpgradeMultiplier;
    public float EffectDuration => Mathf.Max(20f, _duration) * UpgradeMultiplier;
    internal void TakeOverFrom(PlayerBeaconSkill previous)
    {
        _remainingCooldown = previous._remainingCooldown;
        _active = previous._active;
        if (_active != null) _active.GetComponent<PlayerDeviceSortingOrder>()?.Bind(transform);
        previous._active = null;
    }

    private void Update() => Tick(FieldSimulationTime.DeltaTime(this));
    public void Tick(float elapsed)
    {
        if (!FieldSimulationTime.CanAdvance(this)) return;
        if (elapsed <= 0 || float.IsNaN(elapsed) || float.IsInfinity(elapsed)) return;
        _remainingCooldown = Mathf.Max(0, _remainingCooldown - elapsed);
    }
    protected override string GetPlacementFailure(Vector3 position)
    {
        if (!PlayerSkillPlacementUtility.TryGetDeviceFootprint(_prefab, position, 0, out Bounds footprint))
            return "비콘 본체 설정을 확인해 주세요.";
        return PlayerSkillDescriptions.TurretPlacementFailure(EvaluateFootprint(footprint));
    }

    protected override bool TryPlace(Vector3 position, out bool complete)
    {
        complete = true;
        if (_active != null) PlayerFieldDevice.Dispose(_active.gameObject);
        _active = Instantiate(_prefab, position, Quaternion.identity);
        MoveToOwnerScene(_active.gameObject);
        _active.Initialize(PlayerFieldDeviceKind.Beacon, position, position, .3f, EffectHealth, EffectDuration, EffectRadius, transform);
        _active.GetComponent<PlayerPlacementPresentation>()?.Play();
        _remainingCooldown = Cooldown;
        return true;
    }
    protected override void OnDestroy() { base.OnDestroy(); if (_active != null) PlayerFieldDevice.Dispose(_active.gameObject); }
}
