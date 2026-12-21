// 터렛의 개체 상태·활성화·공격·교체 수명을 관리합니다.
// 논리 ID는 별도 제작/생성 메타데이터에서 읽고 로컬 InstanceId와 구분합니다.
using System.Collections;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Content;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;
using UnityEngine.Rendering;

namespace TeamHJD.Game.FieldTurrets
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "TeamHJD.Game.Turrets", sourceAssembly: "TeamHJD.Game.Turrets", sourceClassName: "TurretBase")]
    public abstract partial class FieldTurretBase : MonoBehaviour, IFieldTurretActivationRequester, IDamageableTarget
    {
        // Keep serialized field names unchanged so existing prefab values remain mapped.
        //제발 바꾸지 말아주세요요요요!
        [Header("Common References")]
        [SerializeField] protected Transform turret;
        [SerializeField] protected Transform turretRotationPoint;
        [SerializeField] protected LayerMask enemyMask;
        [SerializeField] protected LayerMask playerMask;
        [SerializeField] protected Animator animator;
        [SerializeField] protected SpriteRenderer gunRenderer;
        [SerializeField] protected SpriteRenderer rangeRenderer;
        [SerializeField] protected Transform rangeTransform;

        [Header("Gun Visuals")]
        [SerializeField] private bool disableInactiveGunTint;

        [Header("Heat Wave")]
        [SerializeField] private Material heatWaveMaterial;
        [SerializeField, Min(1f)] private float heatWaveScale = 1.1f;

        // Authored per prefab. Hidden from the normal Inspector and read-only to callers.
        [SerializeField, HideInInspector] private float minimumRange = 3f;

        [Header("Definition and State")]
        [SerializeField] private FieldTurretDefinition _definition;
        [SerializeField] private FieldTurretRuntimeState _runtimeState = new();

        private FieldTurretActivationController _activationController;
        protected FieldTurretResearchProgress AppliedResearch { get; private set; }
        [SerializeField] private FieldTurretController _turretController;
        private IFieldTurretPowerSource _configuredPowerSource;
        private SpriteRenderer _minimumRangeRenderer;
        private float _lastVisualRange = -1f;
        private float _lastVisualMinimumRange = -1f;
        private FieldTurretInitializationData _initializationData;
        private bool _initialActivationPending;
        private Coroutine _initialActivationRoutine;
        private double _coolingEndsAt;
        private float _coolingDuration;
        private float _coolingInitialHeatRatio;
        private float _gunHeatStrength;
        private SpriteRenderer _gunHeatWave;
        private Material _gunHeatWaveMaterial;
        private bool _heatWaveIsLocalized;
        private Sprite _heatWaveGunSprite;
        private static readonly int HeatWaveTex = Shader.PropertyToID("_HeatWaveTex");
        private static readonly int HeatWaveAlphaTex = Shader.PropertyToID("_HeatWaveAlphaTex");
        private static readonly int HeatWaveUseSplitAlpha = Shader.PropertyToID("_HeatWaveUseSplitAlpha");
        private static readonly int HeatWaveUvRect = Shader.PropertyToID("_HeatWaveUvRect");
        private static readonly int HeatWaveScaleId = Shader.PropertyToID("_HeatWaveUvScale");
        private static readonly int HeatWaveLocalized = Shader.PropertyToID("_HeatWaveLocalized");
        private static readonly int HeatWaveGunTexture = Shader.PropertyToID("_HeatWaveGunTexture");
        private static readonly int HeatWaveGunU = Shader.PropertyToID("_HeatWaveGunU");
        private static readonly int HeatWaveGunV = Shader.PropertyToID("_HeatWaveGunV");
        private static readonly int HeatWaveGunTransform = Shader.PropertyToID("_HeatWaveGunTransform");
        private static readonly int HeatWaveGunBounds = Shader.PropertyToID("_HeatWaveGunBounds");
        private static readonly int HeatWaveGunTint = Shader.PropertyToID("_HeatWaveGunTint");
        private const float HeatWavePartPadding = 7f;
        private FieldTurretTreeMask _treeMask;
        private FieldTurretStatusFx _statusFx;
        private bool _isResolvingDestruction;
        public bool IsInitialized => _activationController != null;
        // Shared by active overheat recovery and cooling after switching off.
        // IsActivated determines whether completion resumes attacks or only permits activation.
        public bool IsCoolingDown => FieldSeconds < _coolingEndsAt;
        public float CoolingDownRemaining => (float)System.Math.Max(0, _coolingEndsAt - FieldSeconds);
        public FieldTurretActivationResult? LastInitialActivationResult { get; private set; }

        public FieldTurretDefinition Definition => _definition;
        public virtual FieldTurretKind Kind => FieldTurretKind.Unknown;
        public FieldTurretRuntimeState RuntimeState => _runtimeState;
        public bool HasEverActivated => _runtimeState.HasEverActivated;
        public int InstanceId => _runtimeState.InstanceId;
        public bool TryGetEntityId(out TeamHJD.Game.Domain.EntityId entityId)
        {
            entityId = default;
            foreach (MonoBehaviour component in GetComponents<MonoBehaviour>())
            {
                if (!(component is IEntityIdentity identity) || identity.EntityId.IsEmpty) continue;
                if (!entityId.IsEmpty && entityId != identity.EntityId)
                    throw new System.InvalidOperationException("A turret has conflicting logical identities.");
                entityId = identity.EntityId;
            }
            return !entityId.IsEmpty;
        }
        public string DisplayName => _definition != null ? _definition.DisplayName : name;
        public bool IsActivated => _runtimeState.IsActivated;
        public bool HasStateAuthority => !(_configuredPowerSource is FieldTurretController controller) || controller.HasWriteAuthority;
        public bool IsOperational => HasStateAuthority && _runtimeState.IsOperational;
        public bool IsDestroyed => _runtimeState.IsDestroyed;
        public int ReservedPower => _activationController?.ReservedPower ?? 0;
        public bool IsLocked => _runtimeState.IsLocked;
        public int CurrentHealth => _runtimeState.CurrentHealth;
        public int MaxHealth => _definition == null ? 0 : AppliedResearch?.TurretHealth(_definition.MaxHealth) ?? _definition.MaxHealth;
        public int EffectiveDamage => _definition == null ? 0 : AppliedResearch == null
            ? _runtimeState.GetEffectiveDamage(_definition.Damage)
            : Kind == FieldTurretKind.Laser ? GetLaserDamage(0f)
            : (int)System.Math.Clamp((long)AppliedResearch.AttackDamage(_definition.Damage) + _runtimeState.DamageBonus, 0, int.MaxValue);
        public int EffectivePower => _definition == null ? 0 : GetPowerForResearch(AppliedResearch);
        public virtual int ProjectilesPerShot => 1;
        public virtual float TheoreticalDps => _definition == null ? 0f : EffectiveDamage * FireRate * ProjectilesPerShot;
        public float DpsPerPower => EffectivePower > 0 ? TheoreticalDps / EffectivePower : 0f;
        public float EffectiveRange
        {
            get
            {
                if (_definition == null) return 0f;
                float upgradedRange = _definition.Range * (1f + _runtimeState.RangeModifierRatio);
                return Mathf.Max(0f, AppliedResearch?.Range(upgradedRange) ?? upgradedRange);
            }
        }
        public bool ShowRange { get; set; }
        // Spec upgrades change the outer radius only. Keep the physical dead zone fixed.
        public float MinimumRange => UsesMinimumRange
            ? Mathf.Clamp(minimumRange, 0f, EffectiveRange)
            : 0f;
        protected virtual bool UsesMinimumRange => false;
        protected virtual bool RequiresClearLineOfSight => true;

        protected Transform TurretRotationPoint => turretRotationPoint;
        protected LayerMask EnemyDetectionMask => enemyMask;
        protected Animator Animator => animator;
        protected SpriteRenderer GunRenderer => gunRenderer;
        protected SpriteRenderer RangeRenderer => rangeRenderer;
        protected float Range => EffectiveRange;
        protected virtual float RotationSpeed => _definition.RotationSpeed;
        public float EffectiveFireRate => _definition == null ? 0f : AppliedResearch?.FireRate(_definition.FireRate, Kind) ?? _definition.FireRate;
        protected float FireRate => EffectiveFireRate;
        protected int GetLaserDamage(float focusBonus) => AppliedResearch == null ? EffectiveDamage :
            AppliedResearch.LaserDamage(_definition.Damage, _runtimeState.DamageBonus, focusBonus);
        protected int Power => EffectivePower;
        protected int Level => _definition.Level;
        protected int RPM => (int)(60 / (1 / FireRate));
        protected float TargetingAngle => _definition.TargetingAngle;

        // Runtime state is not configured in the Inspector.
        protected int Damage => EffectiveDamage;
        protected float TimeTilFire;

        protected bool CanSeeTarget(Transform target)
        {
            return FieldTurretTargetingUtility.IsInAttackRange(turret, target, MinimumRange, Range) &&
                   FieldTurretTargetingUtility.CanAttackEnemy(target) &&
                   (!RequiresClearLineOfSight || FieldTurretTargetingUtility.HasClearLineOfSight(turret.position, target.position, transform));
        }

        protected Transform FindNearestVisibleTarget(List<Collider2D> candidates)
        {
            FieldTurretTargetingUtility.CollectByDistance(turret.position, Range, EnemyDetectionMask, candidates, MinimumRange);
            foreach (Collider2D candidate in candidates)
            {
                Transform target = candidate.attachedRigidbody != null ? candidate.attachedRigidbody.transform : candidate.transform;
                if (CanSeeTarget(target))
                    return target;
            }

            return null;
        }

        /// <summary>버튼 요청 시점에만 호출한다. 동일 Rigidbody의 여러 Collider는 한 적으로 센다.</summary>
        public int CountEnemiesInAttackRange()
        {
            Vector2 origin = turret != null ? turret.position : transform.position;
            Collider2D[] hits = Physics2D.OverlapCircleAll(origin, EffectiveRange, EnemyDetectionMask);
            var enemies = new System.Collections.Generic.HashSet<int>();
            foreach (Collider2D hit in hits)
            {
                if (hit == null || !hit.gameObject.activeInHierarchy) continue;
                Transform target = hit.attachedRigidbody != null ? hit.attachedRigidbody.transform : hit.transform;
                if (FieldTurretTargetingUtility.IsInAttackRange(origin, hit.transform.position, MinimumRange, EffectiveRange) &&
                    FieldTurretTargetingUtility.CanAttackEnemy(target))
                    enemies.Add(target.GetInstanceID());
            }
            return enemies.Count;
        }

        protected bool ConfigureSceneActivation()
        {
            if (_configuredPowerSource == null)
            {
                if (_turretController == null)
                    _turretController = FieldTurretController.GetOrCreateForScene(gameObject.scene);
                _configuredPowerSource = _turretController;
            }
            return ConfigureActivation(_configuredPowerSource);
        }

        /// <summary>Only call on a new inactive instance, before its first Awake. Never overwrite a live turret.</summary>
        public void PrepareInitialization(FieldTurretInitializationData data, IFieldTurretPowerSource powerSource)
        {
            if (data == null) throw new System.ArgumentNullException(nameof(data));
            data.Validate();
            if (gameObject.activeInHierarchy || IsInitialized || _initializationData != null)
                throw new System.InvalidOperationException("Initial state can only be prepared once on a new inactive turret.");
            if (_definition != data.Definition)
                throw new System.ArgumentException("Initialization definition must match the prefab.", nameof(data));
            if (powerSource == null || powerSource is Object unityObject && unityObject == null)
                throw new System.ArgumentNullException(nameof(powerSource));
            _initializationData = data;
            _configuredPowerSource = powerSource;
            // 복원·Factory 생성도 전달받은 소유자의 공용 시간과 발사체 바인딩을 사용합니다.
            if (powerSource is FieldTurretController controller)
                _turretController = controller;
        }

        internal bool UsesPowerSource(IFieldTurretPowerSource source) => ReferenceEquals(_configuredPowerSource, source);

        internal int GetPowerForResearch(FieldTurretResearchProgress research) =>
            research?.ActivationCost(_definition.Power) ?? _runtimeState.GetEffectivePower(_definition.Power);

        // The owner reconciles all active reservations and publishes the shared budget after applying every actor.
        internal void ApplyResearch(FieldTurretResearchProgress research)
        {
            if (ReferenceEquals(AppliedResearch, research)) return;

            int previousMaximum = MaxHealth;
            AppliedResearch = research;
            _runtimeState.RescaleHealth(previousMaximum, MaxHealth);
            _activationController.ApplyResearchCost(EffectivePower);
            RefreshRangeVisual();
        }

        internal void PublishResearch() => FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);

        protected bool ConfigureActivation(IFieldTurretPowerSource powerSource)
        {
            if (IsInitialized) return true;
            if (_definition == null)
            {
                Debug.LogError($"Field Turret Definition is missing on {name}.", this);
                return false;
            }

            if (powerSource == null ||
                powerSource is Object unityObject && unityObject == null)
            {
                Debug.LogError($"Turret power source is missing on {name}.", this);
                return false;
            }

            AppliedResearch = (powerSource as FieldTurretController)?.Research;
            bool shouldStartActivated = _runtimeState.IsActivated;
            if (_initializationData != null)
            {
                _runtimeState.Initialize(_initializationData);
                _runtimeState.RescaleHealth(_definition.MaxHealth, MaxHealth);
                shouldStartActivated = _initializationData.ShouldActivate;
            }
            _configuredPowerSource = powerSource;
            _runtimeState.SetActivated(false);
            _runtimeState.InitializeHealth(MaxHealth);
            _activationController = new FieldTurretActivationController(
                _runtimeState,
                powerSource,
                Power);

            RefreshRangeVisual();

            _initialActivationPending = shouldStartActivated;

            return true;
        }

        protected void RefreshRangeVisual()
        {
            if (rangeTransform == null || rangeRenderer == null || rangeRenderer.sprite == null)
            {
                return;
            }

            // Sprite.bounds already accounts for Pixels Per Unit. Compensate for the
            // parent hierarchy so the rendered diameter matches the attack range.
            Vector2 spriteSize = rangeRenderer.sprite.bounds.size;
            Vector3 parentScale = rangeTransform.parent != null
                ? rangeTransform.parent.lossyScale
                : Vector3.one;
            float width = spriteSize.x * Mathf.Abs(parentScale.x);
            float height = spriteSize.y * Mathf.Abs(parentScale.y);
            if (width <= Mathf.Epsilon || height <= Mathf.Epsilon)
            {
                return;
            }

            float diameter = Range * 2f;
            Vector3 localScale = rangeTransform.localScale;
            localScale.x = diameter / width;
            localScale.y = diameter / height;
            rangeTransform.localScale = localScale;

            if (UsesMinimumRange && _minimumRangeRenderer == null)
            {
                GameObject innerCircle = new("MinimumRangeCircle");
                innerCircle.layer = rangeTransform.gameObject.layer;
                innerCircle.transform.SetParent(rangeTransform.parent, false);
                _minimumRangeRenderer = innerCircle.AddComponent<SpriteRenderer>();
            }

            if (_minimumRangeRenderer != null)
            {
                Transform innerTransform = _minimumRangeRenderer.transform;
                innerTransform.localPosition = rangeTransform.localPosition;
                innerTransform.localRotation = rangeTransform.localRotation;
                innerTransform.localScale = new Vector3(
                    MinimumRange * 2f / width, MinimumRange * 2f / height, localScale.z);
                _minimumRangeRenderer.sprite = rangeRenderer.sprite;
                _minimumRangeRenderer.sharedMaterial = rangeRenderer.sharedMaterial;
                _minimumRangeRenderer.sortingLayerID = rangeRenderer.sortingLayerID;
                _minimumRangeRenderer.sortingOrder = rangeRenderer.sortingOrder + 1;
                _minimumRangeRenderer.color = new Color(1f, 0.35f, 0.25f, rangeRenderer.color.a);
            }
            _lastVisualRange = Range;
            _lastVisualMinimumRange = MinimumRange;
        }

        protected void UpdateRangeVisibility()
        {
            if (_lastVisualRange != Range || _lastVisualMinimumRange != MinimumRange)
                RefreshRangeVisual();
            if (rangeRenderer != null)
                rangeRenderer.enabled = ShowRange;
            if (_minimumRangeRenderer != null)
                _minimumRangeRenderer.enabled = ShowRange && MinimumRange > 0f;
        }

#if UNITY_EDITOR
        protected void OnDrawGizmos()
        {
            float radius = EffectiveRange;
            if (radius <= 0f) return;

            Vector3 center = turret != null ? turret.position : transform.position;
            using var drawing = new UnityEditor.Handles.DrawingScope(Color.magenta);
            UnityEditor.Handles.DrawWireDisc(center, Vector3.forward, radius);

            float minimum = MinimumRange;
            if (minimum <= 0f || minimum >= radius) return;

            UnityEditor.Handles.color = new Color(1f, 0.35f, 0.25f);
            UnityEditor.Handles.DrawWireDisc(center, Vector3.forward, minimum);
        }
#endif

        public bool IsManualOperationBlocked =>
            _configuredPowerSource is FieldTurretController controller && controller.IsAutoActivationRunning;

        // Retained for existing activation UI consumers.
        public bool IsManualActivationBlocked => IsManualOperationBlocked;

        public bool CanModifyUpgrades => HasStateAuthority && IsInitialized && isActiveAndEnabled &&
            !IsLocked && !IsDestroyed;

        public bool CanRepair => IsInitialized && isActiveAndEnabled &&
            !IsManualOperationBlocked && !IsLocked && !IsDestroyed && CurrentHealth > 0 && CurrentHealth < MaxHealth;

        private bool RejectManualOperation()
        {
            if (!IsManualOperationBlocked) return false;
            Debug.Log("자동 활성화 진행 중에는 터렛을 수동으로 조작할 수 없습니다.", this);
            return true;
        }

        public FieldTurretActivationResult RequestActivation(bool shouldActivate)
        {
            if (!HasStateAuthority) return FieldTurretActivationResult.NotAuthoritative;
            if (RejectManualOperation())
            {
                return FieldTurretActivationResult.AutoActivationInProgress;
            }
            return RequestSystemActivation(shouldActivate);
        }

        internal FieldTurretActivationResult RequestSystemActivation(bool shouldActivate)
        {
            // Any explicit request supersedes a queued startup intent.
            CancelInitialActivation();
            if (IsDestroyed || _isResolvingDestruction)
            {
                return FieldTurretActivationResult.Destroyed;
            }

            if (shouldActivate && IsLocked)
            {
                return FieldTurretActivationResult.Locked;
            }

            if (shouldActivate && !IsActivated && IsCoolingDown)
            {
                return FieldTurretActivationResult.CoolingDown;
            }

            if (_activationController == null)
            {
                return FieldTurretActivationResult.PowerSourceUnavailable;
            }

            bool wasOperational = IsOperational;
            FieldTurretActivationResult result =
                _activationController.RequestActivation(shouldActivate);

            if (result is FieldTurretActivationResult.Activated or
                FieldTurretActivationResult.Deactivated)
            {
                if (shouldActivate && GunRenderer != null) GunRenderer.color = Color.white;
                OnActivationChanged(shouldActivate);
                TeamHJD.Game.Presentation.GameAudioManager.Play(shouldActivate ? TeamHJD.Game.Presentation.GameSound.TurretOn
                    : TeamHJD.Game.Presentation.GameSound.TurretOff, this);
                FieldTurretInstanceRegistry.NotifyActivationChanged(this, shouldActivate);

                if (wasOperational != IsOperational)
                {
                    FieldTurretInstanceRegistry.NotifyOperationalStateChanged(this, IsOperational);
                }
            }

            return result;
        }

        public bool SetLocked(bool isLocked)
        {
            if (!HasStateAuthority) return false;
            if (RejectManualOperation()) return false;
            if (!isLocked && _configuredPowerSource is FieldTurretController controller &&
                !controller.CanUnlock(this)) return false;
            return ApplyZoneLocked(isLocked);
        }

        internal bool ApplyZoneLocked(bool isLocked)
        {
            if (isLocked) CancelInitialActivation();
            if (_runtimeState.IsLocked == isLocked)
            {
                return false;
            }

            if (isLocked && IsActivated)
            {
                if (RequestSystemActivation(false) != FieldTurretActivationResult.Deactivated)
                {
                    return false;
                }
            }

            _runtimeState.SetLocked(isLocked);
            FieldTurretInstanceRegistry.NotifySnapshotChanged(this);
            return true;
        }

        protected void SetTemporarilySuspended(bool isSuspended)
        {
            bool wasOperational = IsOperational;
            _runtimeState.SetTemporarilySuspended(isSuspended);

            if (wasOperational != IsOperational)
            {
                FieldTurretInstanceRegistry.NotifyOperationalStateChanged(this, IsOperational);
            }
        }

        protected void BeginCooling(float duration, float initialHeatRatio = 1f)
        {
            // Switching off during cooling keeps the same deadline and heat progression.
            if (!IsCoolingDown)
            {
                _coolingDuration = Mathf.Max(0f, duration);
                _coolingInitialHeatRatio = Mathf.Clamp01(initialHeatRatio);
                _coolingEndsAt = FieldSeconds + _coolingDuration;
            }

            TimeTilFire = 0f;
            if (Animator != null) Animator.SetBool("isShoot", false);
            SetTemporarilySuspended(IsActivated && IsCoolingDown);
            UpdateCooling();
        }

        protected virtual void Update()
        {
            if (!CanSimulateField) return;
            if (_coolingDuration > 0f) UpdateCooling();
        }

        private void UpdateCooling()
        {
            float remaining = CoolingDownRemaining;
            float heatRatio = _coolingDuration > 0f
                ? _coolingInitialHeatRatio * remaining / _coolingDuration
                : 0f;
            ApplyCoolingHeat(heatRatio);
            SetGunHeatVisual(heatRatio);
            if (remaining > 0f) return;

            _coolingEndsAt = 0f;
            _coolingDuration = 0f;
            if (GunRenderer != null)
                GunRenderer.color = IsActivated ? Color.white : InactiveGunColor;
            SetTemporarilySuspended(false);
        }

        protected Color InactiveGunColor => disableInactiveGunTint ? Color.white : Color.gray;

        protected virtual void ApplyCoolingHeat(float heatRatio) { }

        protected void SetGunHeatVisual(float heatRatio)
        {
            _gunHeatStrength = Mathf.Clamp01(heatRatio);
            if (GunRenderer != null)
                GunRenderer.color = IsActivated ? Color.white : InactiveGunColor;
        }

        protected virtual void LateUpdate()
        {
            if (GunRenderer == null || !IsInitialized) return;

            double now = FieldSeconds;
            int maxHealth = MaxHealth;
            int smokeCount = maxHealth > 0 ? Mathf.Clamp((int)(4L * (maxHealth - CurrentHealth) / maxHealth), 0, 3) : 0;
            if (_statusFx == null && (IsDestroyed || smokeCount > 0 || _gunHeatStrength > 0f))
                _statusFx = FieldTurretStatusFx.Create(GunRenderer);
            _statusFx?.Update(now, IsDestroyed, smokeCount, IsLocked ? 0f : _gunHeatStrength);
            UpdateHeatWave();

            if (_treeMask != null)
            {
                Bounds bounds = GunRenderer.bounds;
                if (_gunHeatWave != null && _gunHeatWave.enabled) bounds.Encapsulate(_gunHeatWave.bounds);
                _statusFx?.Encapsulate(ref bounds);
                _treeMask.Update(bounds);
            }

            if (_gunHeatWave != null && _gunHeatWave.maskInteraction != GunRenderer.maskInteraction)
                _gunHeatWave.maskInteraction = GunRenderer.maskInteraction;
            _statusFx?.ApplyGunMask();
        }

        private void UpdateHeatWave()
        {
            SpriteRenderer source = GunRenderer;
            SpriteRenderer hotParts = _statusFx?.HeatGlowRenderer;
            bool localized = hotParts != null;
            bool showHeat = IsCoolingDown || (localized && IsActivated);
            if (!showHeat || _gunHeatStrength <= 0f || IsLocked || IsDestroyed || heatWaveMaterial == null || source == null ||
                !source.enabled || !source.gameObject.activeInHierarchy || source.forceRenderingOff || source.sprite == null)
            {
                if (_gunHeatWave != null) _gunHeatWave.enabled = false;
                return;
            }

            if (_gunHeatWave == null)
            {
                var overlay = new GameObject("Heat Wave") { layer = source.gameObject.layer };
                overlay.transform.SetParent(source.transform, false);
                _gunHeatWave = overlay.AddComponent<SpriteRenderer>();
                _gunHeatWaveMaterial = new Material(heatWaveMaterial) { hideFlags = HideFlags.DontSave };
                _gunHeatWave.sharedMaterial = _gunHeatWaveMaterial;
            }

            SpriteRenderer footprint = localized ? hotParts : source;
            Sprite sprite = footprint.sprite;
            Vector3 expansion = localized
                ? new Vector3(1f + 2f * HeatWavePartPadding / sprite.rect.width, 1f + 2f * HeatWavePartPadding / sprite.rect.height, 1f)
                : new Vector3(Mathf.Max(1f, heatWaveScale), Mathf.Max(1f, heatWaveScale), 1f);
            bool spriteChanged = _gunHeatWave.sprite != sprite;
            if (spriteChanged)
            {
                _gunHeatWave.sprite = sprite;
                Vector2 min = Vector2.one, max = Vector2.zero;
                foreach (Vector2 uv in sprite.uv)
                {
                    min = Vector2.Min(min, uv);
                    max = Vector2.Max(max, uv);
                }

                Texture2D splitAlpha = sprite.associatedAlphaSplitTexture;
                _gunHeatWaveMaterial.SetTexture(HeatWaveTex, sprite.texture);
                _gunHeatWaveMaterial.SetTexture(HeatWaveAlphaTex, splitAlpha);
                _gunHeatWaveMaterial.SetFloat(HeatWaveUseSplitAlpha, splitAlpha != null ? 1f : 0f);
                _gunHeatWaveMaterial.SetVector(HeatWaveUvRect, new Vector4(min.x, min.y, max.x, max.y));
            }

            if (spriteChanged || _heatWaveIsLocalized != localized)
            {
                _gunHeatWaveMaterial.SetFloat(HeatWaveLocalized, localized ? 1f : 0f);
                _heatWaveIsLocalized = localized;
            }

            Vector3 footprintScale = localized ? footprint.transform.localScale : Vector3.one;
            Vector3 scale = Vector3.Scale(footprintScale, expansion);
            if (spriteChanged || _gunHeatWave.transform.localScale != scale)
                _gunHeatWaveMaterial.SetVector(HeatWaveScaleId, new Vector4(expansion.x, expansion.y, 0f, 0f));

            Vector3 center = sprite.bounds.center;
            center.x *= footprint.flipX ? -1f : 1f;
            center.y *= footprint.flipY ? -1f : 1f;
            Vector3 origin = localized ? footprint.transform.localPosition : Vector3.zero;
            Vector3 position = origin + Vector3.Scale(center, footprintScale - scale);
            _gunHeatWave.transform.localPosition = position;
            _gunHeatWave.transform.localScale = scale;
            if (localized)
            {
                if (_heatWaveGunSprite != source.sprite) BindHeatWaveGunSprite(source.sprite);
                _gunHeatWaveMaterial.SetVector(HeatWaveGunTransform, new Vector4(scale.x, scale.y,
                    footprint.flipX ? -position.x : position.x, footprint.flipY ? -position.y : position.y));
                _gunHeatWaveMaterial.SetColor(HeatWaveGunTint, source.color);
            }
            _gunHeatWave.flipX = footprint.flipX;
            _gunHeatWave.flipY = footprint.flipY;
            _gunHeatWave.maskInteraction = source.maskInteraction;
            _gunHeatWave.sortingLayerID = source.sortingLayerID;
            _gunHeatWave.sortingOrder = source.sortingOrder + 6; // 과열 발광과 같은 나무 마스크 안에서 그 위에 그린다.
            float intensity = localized ? _statusFx.HeatGlowStrength : _gunHeatStrength;
            _gunHeatWave.color = new Color(1f, 1f, 1f, intensity);
            _gunHeatWave.enabled = true;
        }

        private void BindHeatWaveGunSprite(Sprite sprite)
        {
            // The UV basis follows cropped frames and packed atlas rotations.
            Vector2[] vertices = sprite.vertices;
            Vector2[] uv = sprite.uv;
            ushort[] triangle = sprite.triangles;
            int a = triangle[0], b = triangle[1], c = triangle[2];
            Vector2 first = vertices[b] - vertices[a];
            Vector2 second = vertices[c] - vertices[a];
            Vector2 firstUv = uv[b] - uv[a];
            Vector2 secondUv = uv[c] - uv[a];
            float determinant = first.x * second.y - first.y * second.x;
            Vector2 dx = (firstUv * second.y - secondUv * first.y) / determinant;
            Vector2 dy = (secondUv * first.x - firstUv * second.x) / determinant;
            Vector2 origin = uv[a] - dx * vertices[a].x - dy * vertices[a].y;

            Bounds bounds = sprite.bounds;
            Vector3 min = bounds.min, max = bounds.max;
            _gunHeatWaveMaterial.SetTexture(HeatWaveGunTexture, sprite.texture);
            _gunHeatWaveMaterial.SetVector(HeatWaveGunU, new Vector4(dx.x, dy.x, origin.x, 0f));
            _gunHeatWaveMaterial.SetVector(HeatWaveGunV, new Vector4(dx.y, dy.y, origin.y, 0f));
            _gunHeatWaveMaterial.SetVector(HeatWaveGunBounds, new Vector4(min.x, min.y, max.x, max.y));
            _heatWaveGunSprite = sprite;
        }

        protected virtual void OnActivationChanged(bool isActivated)
        {
        }

        protected virtual void OnDestroyed()
        {
        }

        protected virtual void OnRestored()
        {
        }

        protected virtual void OnEnable()
        {
            if (!IsInitialized) return;
            ApplyResearch((_configuredPowerSource as FieldTurretController)?.Research);
            if (!FieldTurretInstanceRegistry.Register(this))
            {
                enabled = false;
                return;
            }
            if (GunRenderer != null && GunRenderer.TryGetComponent(out SortingGroup gunGroup) && gunGroup.sortAtRoot)
                _treeMask = new FieldTurretTreeMask(transform, GunRenderer);
            if (_initialActivationPending)
                _initialActivationRoutine = StartCoroutine(RequestInitialActivation());
        }

        protected virtual void OnDisable()
        {
            _treeMask?.Dispose();
            _treeMask = null;
            if (_gunHeatWave != null) _gunHeatWave.enabled = false;
            _statusFx?.Reset();
            ReleaseMatchOperations();
            FieldTurretInstanceRegistry.Unregister(this);
        }

        internal void ReleaseMatchOperations()
        {
            CancelInitialActivation();
            if (_minimumRangeRenderer != null)
                _minimumRangeRenderer.enabled = false;
            bool wasOperational = IsOperational;
            bool wasActivated = IsActivated;

            if (_activationController != null &&
                _activationController.ReleaseForShutdown())
            {
                if (wasActivated)
                {
                    FieldTurretInstanceRegistry.NotifyActivationChanged(this, false);
                }

                if (wasOperational)
                {
                    FieldTurretInstanceRegistry.NotifyOperationalStateChanged(this, false);
                }
            }

            _runtimeState.SetTemporarilySuspended(false);
        }

        protected virtual void OnDestroy()
        {
            _activationController?.ReleaseForRemoval();
            if (_gunHeatWaveMaterial != null) Destroy(_gunHeatWaveMaterial);
        }

        private IEnumerator RequestInitialActivation()
        {
            yield return null;
            // 제작된 시작 의도를 준비/필드 정지 프레임에 실패로 소비하지 않습니다.
            while (_initialActivationPending && isActiveAndEnabled && (!HasStateAuthority || !CanSimulateField))
                yield return null;
            _initialActivationRoutine = null;
            if (!_initialActivationPending || !isActiveAndEnabled) yield break;
            _initialActivationPending = false;
            LastInitialActivationResult = RequestActivation(true);
        }

        private void CancelInitialActivation()
        {
            _initialActivationPending = false;
            if (_initialActivationRoutine == null) return;
            StopCoroutine(_initialActivationRoutine);
            _initialActivationRoutine = null;
        }

        public void SetDamageBonus(int damageBonus)
        {
            if (!HasStateAuthority) return;
            if (RejectManualOperation() || !CanModifyUpgrades) return;
            _runtimeState.SetDamageBonus(damageBonus);
            FieldTurretInstanceRegistry.NotifySnapshotChanged(this);
        }

        public void AddDamageBonus(int damageBonus)
        {
            if (!HasStateAuthority) return;
            if (RejectManualOperation() || !CanModifyUpgrades) return;
            _runtimeState.AddDamageBonus(damageBonus);
            FieldTurretInstanceRegistry.NotifySnapshotChanged(this);
        }

        public FieldTurretUpgradeResult ApplyUpgrade(FieldTurretUpgradeDefinition upgrade)
        {
            return ChangeUpgradeLevel(upgrade, 1);
        }

        public FieldTurretUpgradeResult DowngradeUpgrade(FieldTurretUpgradeDefinition upgrade)
        {
            return ChangeUpgradeLevel(upgrade, -1);
        }

        private FieldTurretUpgradeResult ChangeUpgradeLevel(FieldTurretUpgradeDefinition upgrade, int direction)
        {
            if (!HasStateAuthority) return FieldTurretUpgradeResult.NotAuthoritative;
            if (AppliedResearch != null) return FieldTurretUpgradeResult.CampaignResearchActive;
            if (IsLocked)
                return FieldTurretUpgradeResult.Locked;
            if (IsDestroyed)
                return FieldTurretUpgradeResult.Destroyed;

            if (_definition == null || upgrade == null)
            {
                return FieldTurretUpgradeResult.MissingDefinition;
            }

            if (string.IsNullOrWhiteSpace(upgrade.Id))
            {
                return FieldTurretUpgradeResult.InvalidUpgradeId;
            }

            if (!upgrade.IsCompatibleWith(_definition.Id))
            {
                return FieldTurretUpgradeResult.IncompatibleDefinition;
            }

            if (_runtimeState.UpgradeLevel > 0 && _runtimeState.SelectedUpgradeId != upgrade.Id)
            {
                return FieldTurretUpgradeResult.BranchLocked;
            }

            int targetLevel = Mathf.Clamp(_runtimeState.UpgradeLevel + direction,
                0, FieldTurretRuntimeState.MaximumUpgradeLevel);
            if (targetLevel == _runtimeState.UpgradeLevel)
                return direction > 0 ? FieldTurretUpgradeResult.MaximumLevel : FieldTurretUpgradeResult.MinimumLevel;

            if (_activationController == null || !isActiveAndEnabled)
            {
                return FieldTurretUpgradeResult.NotInitialized;
            }

            int upgradedPower = FieldTurretRuntimeState.CalculateScaledStat(
                _definition.Power, upgrade.PowerModifierRatio * targetLevel);
            PowerCostChangeResult powerResult = SetUpgradePowerCost(upgradedPower);

            switch (powerResult)
            {
                case PowerCostChangeResult.InsufficientPower:
                    return FieldTurretUpgradeResult.InsufficientPower;
                case PowerCostChangeResult.PowerSourceUnavailable:
                    return FieldTurretUpgradeResult.PowerSourceUnavailable;
                case PowerCostChangeResult.InvalidPowerCost:
                    return FieldTurretUpgradeResult.InvalidPowerCost;
            }

            _runtimeState.SetUpgradeLevel(
                upgrade.Id,
                targetLevel,
                upgrade.DamageModifierRatio,
                upgrade.PowerModifierRatio,
                upgrade.RangeModifierRatio);
            RefreshRangeVisual();
            if (direction > 0)
                FieldTurretInstanceRegistry.NotifyUpgradeApplied(this, upgrade);
            else
                FieldTurretInstanceRegistry.NotifyUpgradeDowngraded(this, upgrade);
            return direction > 0 ? FieldTurretUpgradeResult.Applied : FieldTurretUpgradeResult.Downgraded;
        }

        public FieldTurretLevelUpgradeResult RequestLevelUpgrade(
            FieldTurretBase nextLevelPrefab, out FieldTurretBase upgradedTurret)
        {
            return RequestLevelChange(nextLevelPrefab, 1, out upgradedTurret);
        }

        public FieldTurretLevelUpgradeResult RequestLevelDowngrade(
            FieldTurretBase previousLevelPrefab, out FieldTurretBase downgradedTurret)
        {
            return RequestLevelChange(previousLevelPrefab, -1, out downgradedTurret);
        }

        private FieldTurretLevelUpgradeResult RequestLevelChange(
            FieldTurretBase targetLevelPrefab, int levelDelta, out FieldTurretBase changedTurret)
        {
            changedTurret = null;
            if (!HasStateAuthority) return FieldTurretLevelUpgradeResult.NotAuthoritative;
            if (IsLocked)
                return FieldTurretLevelUpgradeResult.Locked;
            if (IsDestroyed)
                return FieldTurretLevelUpgradeResult.Destroyed;
            if (_activationController == null || !isActiveAndEnabled)
                return FieldTurretLevelUpgradeResult.NotInitialized;
            if (targetLevelPrefab == null || targetLevelPrefab.Definition == null ||
                _definition == null || targetLevelPrefab.Definition.Level != _definition.Level + levelDelta ||
                targetLevelPrefab.GetType().BaseType != GetType().BaseType)
                return levelDelta > 0
                    ? FieldTurretLevelUpgradeResult.InvalidNextLevel
                    : FieldTurretLevelUpgradeResult.InvalidPreviousLevel;

            bool showRange = ShowRange;
            int baseTargetPower = targetLevelPrefab.Definition.Power;
            int targetPower = AppliedResearch?.ActivationCost(baseTargetPower) ?? _runtimeState.GetEffectivePower(baseTargetPower);

            // Keep the replacement asleep until its ID and health have been transferred.
            GameObject staging = new GameObject("Field Turret Level Change Staging");
            staging.SetActive(false);
            GameObject replacementObject = Instantiate(
                targetLevelPrefab.gameObject, transform.position, transform.rotation, staging.transform);
            FieldTurretBase replacement = replacementObject.GetComponent<FieldTurretBase>();
            if (replacement == null)
            {
                Destroy(replacementObject);
                Destroy(staging);
                return levelDelta > 0
                    ? FieldTurretLevelUpgradeResult.InvalidNextLevel
                    : FieldTurretLevelUpgradeResult.InvalidPreviousLevel;
            }

            PowerCostChangeResult powerResult = SetUpgradePowerCost(targetPower);
            if (powerResult != PowerCostChangeResult.Changed)
            {
                Destroy(replacementObject);
                Destroy(staging);
                return powerResult == PowerCostChangeResult.InsufficientPower
                    ? FieldTurretLevelUpgradeResult.InsufficientPower
                    : FieldTurretLevelUpgradeResult.PowerSourceUnavailable;
            }

            replacement.AppliedResearch = AppliedResearch;
            _runtimeState.CopyForLevelChange(
                replacement._runtimeState, MaxHealth, replacement.MaxHealth);
            replacement._configuredPowerSource = _configuredPowerSource;
            replacement._turretController = _turretController;
            replacement._coolingEndsAt = _coolingEndsAt;
            replacement._coolingDuration = _coolingDuration;
            replacement._coolingInitialHeatRatio = _coolingInitialHeatRatio;
            Transform originalParent = transform.parent;
            bool transferReservation = IsActivated;
            _activationController.DetachReservationForLevelUpgrade();
            gameObject.SetActive(false);
            replacementObject.transform.SetParent(originalParent, true);
            // 비활성 프리팹도 상태 이전이 끝난 뒤 공통 Awake/등록 경로를 실행해야 합니다.
            replacementObject.SetActive(true);
            Destroy(staging);

            if (!replacement.isActiveAndEnabled || replacement._activationController == null)
            {
                replacementObject.SetActive(false);
                Destroy(replacementObject);
                gameObject.SetActive(true);
                if (transferReservation) _activationController.AdoptReservationForLevelUpgrade();
                SetUpgradePowerCost(EffectivePower);
                return FieldTurretLevelUpgradeResult.ReplacementInitializationFailed;
            }

            if (transferReservation)
            {
                replacement._activationController.AdoptReservationForLevelUpgrade();
                replacement.SetTemporarilySuspended(replacement.IsCoolingDown);
                replacement.OnActivationChanged(true);
            }
            replacement.ShowRange = showRange;
            replacement.RefreshRangeVisual();
            changedTurret = replacement;
            if (levelDelta > 0)
                FieldTurretInstanceRegistry.NotifyLevelUpgraded(this, replacement);
            else
                FieldTurretInstanceRegistry.NotifyLevelDowngraded(this, replacement);
            Destroy(gameObject);
            return levelDelta > 0
                ? FieldTurretLevelUpgradeResult.Upgraded
                : FieldTurretLevelUpgradeResult.Downgraded;
        }

        // 예약을 늘릴 수 없으면 기존 전력을 반환하고 강화된 터렛은 OFF로 둡니다.
        private PowerCostChangeResult SetUpgradePowerCost(int cost)
        {
            var result = _activationController.TrySetPowerCost(cost);
            if (result != PowerCostChangeResult.InsufficientPower) return result;
            RequestSystemActivation(false);
            return _activationController.TrySetPowerCost(cost);
        }

        public bool ApplyDamage(int damage)
        {
            if (!HasStateAuthority) return false;
            if (IsLocked) return false;
            if (!_runtimeState.ApplyDamage(damage))
            {
                return false;
            }

            if (CurrentHealth > 0)
            {
                FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);
                return true;
            }

            bool wasActivated = IsActivated;
            bool wasOperational = IsOperational;
            _isResolvingDestruction = true;
            try
            {
                CancelInitialActivation();
                _runtimeState.MarkDestroyed();
                float returnPercent = _configuredPowerSource is FieldTurretController controller
                    ? controller.DestructionPowerReturnPercent
                    : FieldTurretController.DefaultDestructionPowerReturnPercent;
                _activationController?.HandleDestruction(returnPercent);
                if (wasActivated) OnActivationChanged(false);
                OnDestroyed();
                if (wasActivated) FieldTurretInstanceRegistry.NotifyActivationChanged(this, false);
                if (wasOperational) FieldTurretInstanceRegistry.NotifyOperationalStateChanged(this, false);
                FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);
                FieldTurretInstanceRegistry.NotifyDestroyed(this);
            }
            finally
            {
                _isResolvingDestruction = false;
            }
            return true;
        }

        /// <summary>
        /// Call once per repair interval while the caller's weapon/input/range conditions hold.
        /// Rates are HP per second; stopping calls stops repair. Does not revive destroyed turrets.
        /// </summary>
        public FieldTurretRepairResult Repair(float healthPerSecond, float deltaTime)
        {
            if (!HasStateAuthority) return FieldTurretRepairResult.Unauthorized;
            if (float.IsNaN(healthPerSecond) || float.IsInfinity(healthPerSecond) || healthPerSecond <= 0f)
                return FieldTurretRepairResult.InvalidRepairRate;
            if (float.IsNaN(deltaTime) || float.IsInfinity(deltaTime) || deltaTime <= 0f)
                return FieldTurretRepairResult.InvalidDeltaTime;
            // A held input can call every frame; report rejection without spamming the Console.
            if (IsManualOperationBlocked) return FieldTurretRepairResult.AutoActivationInProgress;
            if (!IsInitialized) return FieldTurretRepairResult.NotInitialized;
            if (!isActiveAndEnabled) return FieldTurretRepairResult.Inactive;
            if (IsLocked) return FieldTurretRepairResult.Locked;
            if (IsDestroyed || CurrentHealth <= 0) return FieldTurretRepairResult.Destroyed;
            if (CurrentHealth >= MaxHealth) return FieldTurretRepairResult.FullHealth;

            int healed = _runtimeState.Repair((double)healthPerSecond * deltaTime, MaxHealth);
            if (healed == 0) return FieldTurretRepairResult.Accumulating;

            FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);
            return FieldTurretRepairResult.Repaired;
        }

        /// <summary>살아 있는 터렛을 부분 수리합니다. 활성화·전력 예약·냉각 상태는 변경하지 않습니다.</summary>
        public bool Repair(int amount)
        {
            if (!HasStateAuthority || !IsInitialized || !isActiveAndEnabled || amount <= 0 || IsLocked || IsDestroyed ||
                IsManualOperationBlocked) return false;
            if (!_runtimeState.TryRepair(amount, MaxHealth)) return false;
            FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);
            return true;
        }

        public bool Restore()
        {
            if (_isResolvingDestruction) return false;
            if (!HasStateAuthority) return false;
            if (RejectManualOperation()) return false;
            if (IsLocked) return false;
            if (!_runtimeState.Restore(MaxHealth))
            {
                return false;
            }

            _activationController?.ReleaseAfterRestore();
            _statusFx?.HideFire();
            OnRestored();
            FieldTurretInstanceRegistry.NotifyHealthChanged(this, CurrentHealth, MaxHealth);
            FieldTurretInstanceRegistry.NotifyRestored(this);
            return true;
        }
    }

}
