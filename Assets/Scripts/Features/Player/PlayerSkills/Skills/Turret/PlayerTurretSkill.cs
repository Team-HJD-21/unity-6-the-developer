// Player 터렛의 선택·배치 의도와 실제 소유 생성물을 관리합니다.
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>고정 슬롯 선택·설치·회수 체력과 파괴 후 복구를 담당합니다.</summary>
public sealed partial class PlayerTurretSkill : PlayerSavedSkillBase, IPlayerTurretRecall
{
    private const float PreviewCheckInterval = .05f;

    [Header("Turret Prefab")]
    [SerializeField] private GameObject turretPrefab;
    [SerializeField] private PlayerTurretPlacementPreview _previewPrefab;
    [Header("Skill Settings")]
    [SerializeField, Min(.1f)] private float skillCooldown = 3f;
    [SerializeField, Min(1)] private int maxTurretCount = 3;
    [SerializeField, Min(.1f)] private float recoveryRange = 2.5f;
    [SerializeField, Min(0)] private float _maximumRepairSeconds = 30;
    [Header("Placement")]
    [Tooltip("미지정 시 현재 씬에서 Collider가 있는 가장 큰 Tilemap을 사용합니다.")]
    [SerializeField] private Tilemap _placementGround;
    [Tooltip("플레이어 중심의 3×3 격자 간격입니다. 가운데를 제외한 8칸에 설치합니다.")]
    [SerializeField, Min(.1f)] private float _placementCellSize = 4f;

    private float _installationRemaining;
    private PlayerTurretPlacementPreview _preview;
    private PlayerInputHandler _input;
    private float _nextPreviewCheck;
    private int _placementStartFrame;
    private PlayerTurretPlacementResult _placementFeedback;
    private PlayerTurretInventory _inventory;
    private bool _selecting;
    private int _selectedSlot = -1;
    private readonly HashSet<PlayerTurret> _deployed = new();
    public override PlayerSkillId Id => PlayerSkillId.PlayerTurret;
    public override bool HasPrefab => turretPrefab != null && turretPrefab.GetComponent<PlayerTurret>() != null
        && _previewPrefab != null && _previewPrefab.IsConfigured;
    public bool IsPlacing => _preview != null;
    public bool IsSelecting => _selecting;
    public bool IsPending => IsSelecting || IsPlacing;
    public int SelectedSlotIndex => _selectedSlot;
    public string PlacementHint => IsPlacing ? "왼쪽 클릭으로 설치 · 오른쪽 클릭 / Esc로 취소" : "";
    public override int AvailableCount => _replicaInventory?.Available ?? _inventory?.Available ?? 0;
    public int CurrentTurretCount => AvailableCount;
    public int MaxTurretCount => Mathf.Max(1, maxTurretCount);
    public float EffectDamage => turretPrefab != null && turretPrefab.GetComponent<PlayerTurret>() is PlayerTurret turret ? turret.ShotDamage * UpgradeMultiplier : 0;
    public float EffectHealth => turretPrefab != null && turretPrefab.TryGetComponent<PlayerTurretHealth>(out var health) ? health.BaseMaxHealth * UpgradeMultiplier : 0;
    internal override void ResetPracticeCooldown()
    {
        _installationRemaining = 0f;
        if (_inventory != null) _inventory.Tick(_inventory.MaximumRepairSeconds);
    }
    public float CurrentCooldownTimer => RemainingCooldown;
    public float SkillCooldown => Mathf.Max(.1f, skillCooldown);
    internal float MaximumRepairSeconds => _inventory?.MaximumRepairSeconds ?? Mathf.Max(0, _maximumRepairSeconds);
    public bool IsCooldown => (Controller?.ReplicaSkill(Id)?.Cooldown ?? _installationRemaining) > 0;
    public float RepairRemaining => _replicaInventory?.RepairRemaining ?? _inventory?.RepairRemaining ?? 0;
    public override float RemainingCooldown => Controller?.ReplicaSkill(Id)?.Cooldown ??
        (AvailableCount > 0 ? _installationRemaining : Mathf.Max(_installationRemaining, RepairRemaining));
    public override float CooldownDuration => AvailableCount > 0 || RepairRemaining <= _installationRemaining ? SkillCooldown : Mathf.Max(.1f, _maximumRepairSeconds);
    // 사용 입력은 수량·쿨다운 중에도 상태 창을 열 수 있습니다. 실제 설치는 슬롯 선택에서 검사합니다.
    public override bool IsReady => HasPrefab;
    public PlayerTurret RecoverableTurret => FindRecoverableTurret();
    public PlayerTurretPlacementResult PlacementFeedback =>
        IsPlacing ? _placementFeedback : PlayerTurretPlacementResult.Allowed;
    protected override void Awake()
    {
        base.Awake();
        _inventory = new PlayerTurretInventory(MaxTurretCount, _maximumRepairSeconds);
        _input = GetComponent<PlayerInputHandler>();
    }
    private void Update() => Tick(FieldSimulationTime.DeltaTime(this));
    public void Tick(float elapsed)
    {
        if (IsReplica || !FieldSimulationTime.CanAdvance(this)) return;
        if (elapsed <= 0 || float.IsNaN(elapsed) || float.IsInfinity(elapsed)) return;
        _installationRemaining = Mathf.Max(0, _installationRemaining - elapsed);
        _inventory?.Tick(elapsed);
    }
    protected override bool TryActivate()
    {
        if (ControlState != null && ControlState.IsRemoteCombat)
        {
            if (_input.ActiveController is not RemotePlayerInputController remote || !_input.HasAimTarget) return false;
            int slot = remote.Command.Slot;
            if (_installationRemaining > 0 || slot >= MaxTurretCount ||
                _inventory.GetSlot(slot).Status != PlayerTurretInventory.SlotStatus.Available) return false;
            _selectedSlot = slot;
            bool deployed = Deploy(GetPlacementPosition(_input.MouseWorldPosition));
            if (!deployed) CancelPlacement();
            return deployed;
        }
        GameInput.ReservePrimaryPointerForPlacement();
        if (IsPending) { CancelPlacement(); return true; }
        _selecting = true;
        return true;
    }

    public PlayerTurretInventory.Slot GetSlot(int index) => (_replicaInventory ?? _inventory).GetSlot(index);
    public bool CanSelectSlot(int index) => IsSelecting && CanContinueSelection() && !IsCooldown &&
        index >= 0 && index < MaxTurretCount && GetSlot(index).Status == PlayerTurretInventory.SlotStatus.Available;

    public bool TrySelectSlot(int index)
    {
        if (!CanSelectSlot(index)) return false;
        GameInput.ReservePrimaryPointerForPlacement();
        _selectedSlot = index;
        _selecting = false;
        _preview = Instantiate(_previewPrefab, transform.position, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(_preview.gameObject, gameObject.scene);
        _preview.SetVisible(false);
        _placementStartFrame = Time.frameCount;
        _nextPreviewCheck = 0f;
        return true;
    }

    // UI의 Update가 끝난 뒤 확정하여 같은 클릭이 기존 포탑 선택에도 쓰이지 않게 합니다.
    private void LateUpdate()
    {
        if (IsSelecting)
        {
            GameInput.ReservePrimaryPointerForPlacement();
            if (!CanContinueSelection() || GameInput.SecondaryPointerWasPressedThisFrame || GameInput.WasPressedThisFrame(GameKey.Escape))
                CancelPlacement();
            return;
        }
        if (!IsPlacing) return;
        GameInput.ReservePrimaryPointerForPlacement();
        if (!CanContinuePlacement() || GameInput.SecondaryPointerWasPressedThisFrame || GameInput.WasPressedThisFrame(GameKey.Escape))
        { CancelPlacement(); return; }
        if (_input == null || !_input.HasAimTarget) { _preview.SetVisible(false); return; }

        Vector3 position = GetPlacementPosition(_input.MouseWorldPosition);
        if (Time.unscaledTime >= _nextPreviewCheck)
        {
            _nextPreviewCheck = Time.unscaledTime + PreviewCheckInterval;
            _placementFeedback = EvaluatePlacement(position);
        }
        _preview.Refresh(position, _placementFeedback == PlayerTurretPlacementResult.Allowed);
        if (Time.frameCount > _placementStartFrame && !GameInput.IsPointerOverUi()
            && GameInput.TryConsumePrimaryPointerPress())
            TryConfirmPlacement(position);
    }

    private bool CanContinueSelection() => isActiveAndEnabled && Time.timeScale > 0f && HasPrefab
        && (ControlState == null || ControlState.CanAct)
        && (Controller == null || Controller.CanUse && Controller.Loadout.Contains(Id));
    private bool CanContinuePlacement() => CanContinueSelection() && !IsCooldown &&
        _selectedSlot >= 0 && _selectedSlot < MaxTurretCount &&
        GetSlot(_selectedSlot).Status == PlayerTurretInventory.SlotStatus.Available;

    /// <summary>커서까지의 거리와 관계없이 플레이어 주변 8칸 중 조준 방향의 한 칸을 반환합니다.</summary>
    public Vector3 GetPlacementPosition(Vector2 pointerPosition)
    {
        return PlayerSkillPlacementUtility.GetPosition(transform.position, pointerPosition,
            _input != null ? _input.AimDirection : Vector2.down, _placementCellSize);
    }

    private PlayerTurretPlacementResult EvaluatePlacement(Vector3 position)
    {
        if (float.IsNaN(position.x) || float.IsInfinity(position.x) ||
            float.IsNaN(position.y) || float.IsInfinity(position.y)) return PlayerTurretPlacementResult.InvalidFootprint;
        position.z = transform.position.z;
        Physics2D.SyncTransforms();
        if (_placementGround == null || _placementGround.gameObject.scene != gameObject.scene)
            _placementGround = PlayerTurretPlacementRules.FindGround(gameObject.scene);
        return PlayerTurretPlacementRules.Evaluate(turretPrefab, position, gameObject, _placementGround);
    }

    /// <summary>확정 시 다시 검사하고 성공한 경우에만 수량과 쿨타임을 소모합니다.</summary>
    public bool TryConfirmPlacement(Vector3 pointerPosition)
    {
        if (!IsPlacing || !CanContinuePlacement()) return false;
        if (float.IsNaN(pointerPosition.x) || float.IsInfinity(pointerPosition.x) ||
            float.IsNaN(pointerPosition.y) || float.IsInfinity(pointerPosition.y)) return false;
        Vector3 position = GetPlacementPosition(pointerPosition);
        return Deploy(position);
    }

    private bool Deploy(Vector3 position)
    {
        _placementFeedback = EvaluatePlacement(position);
        if (_preview != null) _preview.Refresh(position, _placementFeedback == PlayerTurretPlacementResult.Allowed);
        if (ControlState != null && ControlState.IsCombatReplica)
        {
            if (_placementFeedback != PlayerTurretPlacementResult.Allowed ||
                !ControlState.RequestPlacement(Id, position, _selectedSlot)) return false;
            CancelPlacement();
            return true;
        }
        if (_placementFeedback != PlayerTurretPlacementResult.Allowed || !_inventory.TryDeploy(_selectedSlot))
        {
            if (Controller != null) Controller.NotifyPlacementRejected(PlayerSkillDescriptions.TurretPlacementFailure(_placementFeedback));
            return false;
        }

        var turret = Instantiate(turretPrefab, position, Quaternion.identity).GetComponent<PlayerTurret>();
        FieldSimulationTime.BindSpawned(turret.gameObject, this);
        turret.Health.SetDeploymentHealth(_inventory.GetSlot(_selectedSlot).HealthRatio, UpgradeMultiplier);
        turret.AssignOwner(this, _selectedSlot);
        turret.GetComponent<PlayerPlacementPresentation>()?.Play();
        _deployed.Add(turret);
        _installationRemaining = SkillCooldown;
        CancelPlacement();
        Controller?.NotifyCastPerformed(Id, position);
        return true;
    }

    public void CancelPlacement()
    {
        _selecting = false;
        _selectedSlot = -1;
        if (_preview != null)
        {
            _preview.SetVisible(false);
            PlayerFieldDevice.Dispose(_preview.gameObject);
            _preview = null;
        }
        _placementFeedback = PlayerTurretPlacementResult.Allowed;
    }

    void IPlayerTurretRecall.RecallForSceneTravel()
    {
        if (IsReplica) return;
        CancelPlacement();
        RemoveProjectiles();
        // 회수에 성공한 터렛은 즉시 설치 목록에서 빠집니다. 복구 중인 슬롯과 설치 간격은 유지합니다.
        if (_deployed.Count == 0) return;
        foreach (var turret in new List<PlayerTurret>(_deployed))
            if (turret != null) turret.TryReturnToSlot(this);
    }

    public bool TryRecoverNearest()
    {
        if (!isActiveAndEnabled || IsPending || (Controller != null && !Controller.CanRecover)) return false;
        var turret = FindRecoverableTurret();
        if (IsReplica) return turret != null && Controller != null && Controller.TryRecoverNearest();
        return turret != null && turret.TryRecover(this);
    }
    private PlayerTurret FindRecoverableTurret()
    {
        if (!isActiveAndEnabled || IsPending || (Controller != null && !Controller.CanRecover)) return null;
        float distanceLimit = recoveryRange * recoveryRange;
        PlayerTurret nearest = null;
        if (IsReplica)
        {
            foreach (var turret in _replicaTurrets) Consider(turret);
        }
        else
        {
            foreach (var turret in _deployed) Consider(turret);
        }
        return nearest;

        void Consider(PlayerTurret turret)
        {
            // 정지된 전장 콜라이더는 거리가 0으로 나올 수 있으므로 보스방에서 먼저 제외합니다.
            if (turret == null || turret.gameObject.scene != gameObject.scene ||
                !turret.isActiveAndEnabled || turret.Health == null || !turret.Health.IsAlive) return;
            // 커진 본체 바깥에서도 회수할 수 있도록 중심 대신 표면까지의 XY 거리를 사용합니다.
            float distance = (turret.Health.ApproachPoint(transform.position) - (Vector2)transform.position).sqrMagnitude;
            if (distance > distanceLimit) return;
            // 같은 거리의 후보는 양쪽에서 슬롯 번호가 작은 터렛을 고릅니다.
            if (distance == distanceLimit && nearest != null && turret.SlotIndex >= nearest.SlotIndex) return;
            nearest = turret; distanceLimit = distance;
        }
    }
    internal bool ReleaseTurret(PlayerTurret turret, float healthRatio)
    {
        if (!_deployed.Contains(turret) || !_inventory.Return(turret.SlotIndex, healthRatio)) return false;
        _deployed.Remove(turret);
        return true;
    }

    internal void UpdateTurretHealth(PlayerTurret turret)
    {
        if (_deployed.Contains(turret)) _inventory.UpdateHealth(turret.SlotIndex, turret.Health.HealthRatio);
    }

    private void OnDisable()
    {
        CancelPlacement();
        ClearReplicaTurrets();
    }

    private void OnDestroy()
    {
        CancelPlacement();
        foreach (var turret in _deployed)
        {
            if (turret == null) continue;
            turret.AssignOwner(null);
            PlayerFieldDevice.Dispose(turret.gameObject);
        }
        _deployed.Clear();
    }
}
