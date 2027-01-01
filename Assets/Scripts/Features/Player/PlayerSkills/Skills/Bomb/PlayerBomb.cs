// 폭탄 배치 의도와 설치된 폭탄의 남은 진행을 관리합니다.
using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>시한폭탄 설치와 보유 수량 충전을 담당합니다.</summary>
public sealed partial class PlayerBomb : PlayerPlacementSkillBase
{
    private const float DefaultRechargeSeconds = 30f;

    [Header("폭탄 기본 설정")]
    [SerializeField] private GameObject bombPrefab;
    [SerializeField] private int maxBombCount = 5;
    [SerializeField] private float bombRechargeTime = DefaultRechargeSeconds;
    [SerializeField] private float bombCooldown = 1f;
    private PlayerSkillCharges _charges;
    // Awake를 다시 거치지 않는 런타임 스크립트 재로딩에도 충전 로직이 멈추지 않게 합니다.
    // 이미 초기화된 인스턴스는 유지하여 재활성화·저장 복원 시 수량을 채우지 않습니다.
    private PlayerSkillCharges Charges => _charges ??= new PlayerSkillCharges(MaxBombCount, bombRechargeTime);
    private float _remainingCooldown;
    private PlayerBombPlacementResult _placementFeedback;
    private float _feedbackUntil;
    internal event Action<PlayerBombExplosion> Placed;

    internal void PresentReplica(Vector3 position)
    {
        if (bombPrefab != null && bombPrefab.TryGetComponent(out PlayerBombExplosion bomb))
            bomb.PresentReplica(this, position);
    }
    public override PlayerSkillId Id => PlayerSkillId.Bomb;
    public override bool HasPrefab => bombPrefab != null && HasPlacementPreview;
    public override int AvailableCount => Charges.Current;
    internal void AccelerateNextCharge(float seconds) => Charges.Tick(Mathf.Min(seconds, Charges.Remaining));
    internal override void ResetPracticeCooldown() { Charges.Refill(); _remainingCooldown = 0f; }
    public int CurrentBombCount => AvailableCount;
    public int MaxBombCount => Mathf.Max(1, maxBombCount);
    internal float RechargeSeconds => Charges.CaptureState().RechargeSeconds;
    public float EffectDamage => EffectDamageAtLevel(Controller?.Research?.Level(Id) ?? 1);
    internal float EffectDamageAtLevel(int level) =>
        bombPrefab != null && bombPrefab.TryGetComponent(out PlayerBombExplosion explosion) ? explosion.DamageAtLevel(level) : 0;
    public override float RemainingCooldown => _remainingCooldown;
    public override float CooldownDuration => Mathf.Max(.1f, bombCooldown);
    public PlayerBombPlacementResult PlacementFeedback => IsPlacing || Time.unscaledTime < _feedbackUntil
        ? _placementFeedback : PlayerBombPlacementResult.Allowed;
    protected override void Awake()
    {
        base.Awake();
        _ = Charges;
    }
    private void Update()
    {
        float delta = FieldSimulationTime.DeltaTime(this);
        if (delta <= 0) return;
        Charges.Tick(delta);
        _remainingCooldown = Mathf.Max(0, _remainingCooldown - delta);
    }
    protected override string GetPlacementFailure(Vector3 position)
    {
        _placementFeedback = PlayerBombPlacementRules.Evaluate(bombPrefab, position, gameObject);
        _feedbackUntil = Time.unscaledTime + 2f;
        if (_placementFeedback != PlayerBombPlacementResult.Allowed) return PlayerSkillDescriptions.BombPlacementFailure(_placementFeedback);
        if (!PlayerBombPlacementRules.TryGetFootprint(bombPrefab, position, out Bounds footprint)) return "시한폭탄 본체 설정을 확인해 주세요.";
        var result = EvaluateFootprint(footprint);
        if (result == PlayerTurretPlacementResult.OverlapsPlayer) _placementFeedback = PlayerBombPlacementResult.BlockedByObstacle;
        return PlayerSkillDescriptions.TurretPlacementFailure(result);
    }

    protected override bool TryPlace(Vector3 position, out bool complete)
    {
        complete = true;
        if (!Charges.TryConsume()) return false;
        var bomb = Instantiate(bombPrefab, position, Quaternion.identity);
        MoveToOwnerScene(bomb);
        TrackBomb(bomb);
        if (bomb.TryGetComponent(out PlayerBombExplosion explosion)) explosion.BindOwner(transform);
        bomb.GetComponent<PlayerPlacementPresentation>()?.Play();
        _remainingCooldown = CooldownDuration;
        _feedbackUntil = 0;
        Placed?.Invoke(explosion);
        return true;
    }
    protected override void OnPlacementCancelled() { _feedbackUntil = 0; _placementFeedback = PlayerBombPlacementResult.Allowed; }
    public void TryDropBomb()
    {
        if (Controller != null) Controller.TryUse(Id);
        else TryUseSkill();
    }
    // 기존 Scene 호출의 호환 진입점입니다. 현재 HUD는 스킬 상태를 직접 읽습니다.
    public void SyncBombUI() { }
}
