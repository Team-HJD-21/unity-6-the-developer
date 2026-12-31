// 개별 스킬의 사용 조건·재사용 대기와 실제 진행 상태를 관리합니다.
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>스킬의 사용 조건·보유 상태·쿨타임과 입력 진입점을 통일합니다.</summary>
public abstract class PlayerSkillBase : MonoBehaviour
{
    private PlayerSkillController _controller;
    private PlayerControlState _control;
    public abstract PlayerSkillId Id { get; }
    public abstract bool HasPrefab { get; }
    public abstract int AvailableCount { get; }
    public abstract float RemainingCooldown { get; }
    public abstract float CooldownDuration { get; }
    public virtual bool IsReady => HasPrefab && AvailableCount > 0 && RemainingCooldown <= 0;
    protected PlayerSkillController Controller => _controller != null ? _controller : _controller = GetComponent<PlayerSkillController>();
    protected PlayerControlState ControlState => _control != null ? _control : _control = GetComponent<PlayerControlState>();
    public float UpgradeMultiplier => GetComponent<PlayerSkillResearch>()?.Multiplier(Id) ?? 1f;
    protected virtual void Awake() { _controller = GetComponent<PlayerSkillController>(); _control = GetComponent<PlayerControlState>(); }
    public bool TryUseSkill()
    {
        if (ControlState != null && ControlState.IsCombatReplica && this is not (PlayerPlacementSkillBase or PlayerTurretSkill))
            return false;
        // 게스트의 설치 UI도 호스트가 계산한 스킬별 준비 조건을 따릅니다.
        if (!FieldSimulationTime.CanAdvance(this) || !isActiveAndEnabled ||
            !(Controller?.ReplicaSkill(Id)?.IsReady ?? IsReady)) return false;
        if (Controller != null)
        {
            if (!Controller.CanUse || Controller.IsExclusiveSkillActive || !Controller.Loadout.Contains(Id)) return false;
            if (Controller.Research != null && (!Controller.IsAvailable(Id) || !Controller.IsCandidate(Id))) return false;
        }
        else if (ControlState != null && !ControlState.CanAct) return false;
        return TryActivate();
    }
    internal virtual void ResetPracticeCooldown() { }
    protected abstract bool TryActivate();
}
