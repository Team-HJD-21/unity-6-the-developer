using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>터렛과 CU의 공통 피격 상태를 Enemy 타깃 정보로 전달한다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(TargetableComponent))]
public sealed class DamageableTargetAdapter : MonoBehaviour
{
    // Inspector 설정과 제작 참조
    [FormerlySerializedAs("_turret")]
    [SerializeField] private MonoBehaviour _damageableSource;

    // 실행 중 참조와 상태
    private TargetableComponent _targetable;
    private IDamageableTarget _damageable;
    private FieldTurretBase _weaponTurret;
    private int _instanceId;

    /// <summary>현재 연결된 대상의 공격 방식을 반환합니다.</summary>
    public TargetAttackType AttackType
    {
        get
        {
            if (_damageableSource == null)
                return TargetAttackType.Unknown;
            if (_damageableSource is ControlUnitHealth)
                return TargetAttackType.None;
            if (_weaponTurret == null)
                return TargetAttackType.Unknown;

            return GetAttackType(_weaponTurret.Kind);
        }
    }

    /// <summary>시설 자체의 공격 유형과 지원 화력을 집계할 때 같은 분류를 사용합니다.</summary>
    /// <param name="kind">공격하는 필드 터렛의 종류입니다.</param>
    /// <returns>단일 또는 광역 공격 유형입니다. 아직 분류하지 않은 터렛은 총 화력에만 반영합니다.</returns>
    internal static TargetAttackType GetAttackType(FieldTurretKind kind) => kind switch
    {
        FieldTurretKind.Canon => TargetAttackType.SingleTarget,
        FieldTurretKind.Missile => TargetAttackType.Area,
        _ => TargetAttackType.Unknown
    };

    // Unity 생명주기

    /// <summary>피해 수신 원본을 찾고 시설의 현재 상태를 타깃 정보에 반영한다.</summary>
    private void Awake()
    {
        _targetable = GetComponent<TargetableComponent>();
        _targetable.SetTargetType(TargetType.Turret);
        ResolveDamageable();
        Synchronize();
    }

    /// <summary>터렛 상태 변경을 구독하고 활성화 직후 상태를 동기화한다.</summary>
    private void OnEnable()
    {
        FieldTurretInstanceRegistry.SnapshotChanged += OnSnapshotChanged;
        Synchronize();
    }

    /// <summary>다른 컴포넌트 초기화가 끝난 뒤 시설 상태를 다시 읽는다.</summary>
    private void Start() => Synchronize();

    /// <summary>이벤트 외 경로로 바뀐 시설 상태도 타깃 정보에 반영한다.</summary>
    private void LateUpdate() => Synchronize();

    /// <summary>터렛 상태 구독을 해제하고 타깃 후보에서 제외한다.</summary>
    private void OnDisable()
    {
        FieldTurretInstanceRegistry.SnapshotChanged -= OnSnapshotChanged;
        if (_targetable != null)
        {
            _targetable.enabled = false;
        }
    }

    // 내부 처리

    /// <summary>
    /// 연결된 터렛의 상태가 바뀐 경우에만 Enemy 타깃 정보를 갱신한다.
    /// </summary>
    private void OnSnapshotChanged(int instanceId)
    {
        if (_weaponTurret == null)
        {
            return;
        }

        if (_instanceId == 0)
        {
            _instanceId = _weaponTurret.InstanceId;
        }

        if (instanceId == _instanceId)
        {
            Synchronize();
        }
    }

    /// <summary>
    /// 제작 참조 또는 부모 계층에서 공통 피해 수신자를 찾고 터렛 정보를 연결한다.
    /// </summary>
    private void ResolveDamageable()
    {
        if (_damageableSource is IDamageableTarget configured)
        {
            _damageable = configured;
        }
        else
        {
            MonoBehaviour[] candidates = GetComponentsInParent<MonoBehaviour>(true);
            for (int i = 0; i < candidates.Length; i++)
            {
                if (candidates[i] is not IDamageableTarget candidate)
                {
                    continue;
                }

                _damageableSource = candidates[i];
                _damageable = candidate;
                break;
            }
        }

        _weaponTurret = _damageableSource as FieldTurretBase;
        if (_weaponTurret != null)
        {
            _instanceId = _weaponTurret.InstanceId;
        }
    }

    /// <summary>
    /// 실제 체력·파괴·활성 상태를 타깃 정보에 반영하고 공격 가능한 상태에서만 후보를 활성화한다.
    /// </summary>
    private void Synchronize()
    {
        if (_targetable == null)
        {
            return;
        }

        if (_damageable == null ||
            _damageableSource is Object sourceObject && sourceObject == null)
        {
            ResolveDamageable();
        }

        bool hasTarget = _damageable != null && !_damageable.IsDestroyed && _damageable.CurrentHealth > 0;
        _targetable.SetHealth(
            hasTarget ? _damageable.CurrentHealth : 0,
            _damageable != null ? _damageable.MaxHealth : 0);
        _targetable.SetFirepowerEfficiency(_weaponTurret != null ? _weaponTurret.DpsPerPower : 0f);

        bool unlockAllowsTargeting = _weaponTurret == null || (!_weaponTurret.IsLocked && _weaponTurret.HasEverActivated);
        _targetable.enabled = isActiveAndEnabled && hasTarget && unlockAllowsTargeting;
    }
}
