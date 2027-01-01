// 설치된 폭탄의 실제 지연·피해·제거를 같은 필드 시간으로 처리합니다.
using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>폭탄의 지연 폭발과 단일 대상 중복 피해 방지, 폭발 연출의 수명을 관리합니다.</summary>
[DisallowMultipleComponent]
public sealed partial class PlayerBombExplosion : MonoBehaviour
{
    [FormerlySerializedAs("bomb")]
    [SerializeField] private GameObject _bombVisual;
    [FormerlySerializedAs("bombDamage")]
    [SerializeField, Min(0f)] private float _damage = 50f;
    [FormerlySerializedAs("explosionRange")]
    [SerializeField, Min(.01f)] private float _radius = 7.6f;
    [SerializeField, Min(0f)] private float _fuseSeconds = 2.1f;
    [SerializeField, Min(.01f)] private float _effectSeconds = .8f;
    [FormerlySerializedAs("animator")]
    [SerializeField] private Animator _animator;
    [Header("Body Collision")]
    [SerializeField] private Collider2D _bodyCollider;
    [SerializeField] private PlayerDeviceBodyCollision _bodyCollision;
    [SerializeField] private PlayerDeviceSortingOrder _depth;
    private static readonly int ExplosionHash = Animator.StringToHash("isboom");
    private readonly PlayerBombAreaDamage _areaDamage = new();
    private float _elapsed;
    private bool _exploded;
    private bool _hasExplosionParameter;
    private bool _applyingExplosion;
    private PlayerTimeBombVisual _presentation;
    private PlayerSkillResearch _research;
    internal event Action<PlayerBombExplosion, EnemyHealth> EnemyDefeated;
    public float Damage => DamageAtLevel(_research?.Level(PlayerSkillId.Bomb) ?? 1);

    // 시한폭탄은 스킬 레벨마다 기본 폭발 피해를 한 번씩 적용합니다.
    internal float DamageAtLevel(int level) => _damage * Mathf.Clamp(level, 1, PlayerSkillResearch.MaximumLevel);

    internal void PresentReplica(PlayerBomb owner, Vector3 point)
    {
        if (TryGetComponent(out PlayerTimeBombVisual art))
            art.CreateReplica(owner, point, _fuseSeconds, _radius, _effectSeconds);
    }

    public void BindOwner(Transform owner) { _depth?.Bind(owner); _research = owner != null ? owner.GetComponent<PlayerSkillResearch>() : null; }

    private void Awake()
    {
        TeamHJD.Game.Presentation.Scene.CheckpointActorFactory.EnsureIdentity(gameObject);
        _presentation = GetComponent<PlayerTimeBombVisual>();
        if (_animator == null) _animator = GetComponent<Animator>();
        if (_animator != null && _animator.runtimeAnimatorController != null)
            foreach (var parameter in _animator.parameters)
                if (parameter.nameHash == ExplosionHash && parameter.type == AnimatorControllerParameterType.Bool)
                    _hasExplosionParameter = true;
    }

    private void OnEnable()
    {
        _elapsed = 0f;
        _exploded = false;
        if (_depth != null) _depth.enabled = true;
        _areaDamage.Reset();
        if (_hasExplosionParameter) _animator.SetBool(ExplosionHash, false);
        if (_bombVisual != null && _bombVisual != gameObject) _bombVisual.SetActive(true);
        if (_presentation != null) _presentation.BeginFuse(_fuseSeconds, _radius);
        if (_bodyCollider != null) _bodyCollider.enabled = true;
        if (_bodyCollision != null)
        {
            _bodyCollision.enabled = true;
            _bodyCollision.AllowInitialExit();
        }
    }

    private void Update()
    {
        if (!FieldSimulationTime.CanAdvance(this)) return;
        _elapsed += FieldSimulationTime.DeltaTime(this);
        if (!_exploded)
        {
            if (_presentation != null) _presentation.UpdateFuse(_elapsed, _fuseSeconds, _radius);
            if (_elapsed >= _fuseSeconds) Explode();
            return;
        }

        if (_presentation != null) _presentation.UpdateShockwave(_elapsed - _fuseSeconds);
        if (_elapsed >= _fuseSeconds + _effectSeconds) Destroy(gameObject);
    }

    public bool Explode()
    {
        if (!FieldSimulationTime.CanAdvance(this) || _exploded || !isActiveAndEnabled) return false;
        _exploded = true;
        _elapsed = Mathf.Max(_elapsed, _fuseSeconds);
        // 접지 Collider를 끄면 bounds가 비므로 폭발 연출은 마지막 표시 순서를 유지합니다.
        if (_depth != null) { _depth.Refresh(); _depth.enabled = false; }
        // 연출이 끝날 때까지 보이지 않는 본체가 길을 막지 않도록 즉시 해제합니다.
        if (_bodyCollision != null) _bodyCollision.enabled = false;
        if (_bodyCollider != null) _bodyCollider.enabled = false;
        if (_hasExplosionParameter) _animator.SetBool(ExplosionHash, true);
        if (_presentation != null) _presentation.PlayExplosion(_radius, _effectSeconds);
        _applyingExplosion = true;
        try
        {
            var defeated = EnemyDefeated;
            int damaged = _areaDamage.Apply(this, transform.position, _radius, Damage,
                defeated == null ? null : enemy => defeated(this, enemy));
            if (damaged >= PlayerSkillResearch.ChainDetonationTargets && _research != null)
            {
                int seconds = PlayerSkillResearch.ChainDetonationSeconds(_research.PassiveRank(PlayerPassiveSkill.ChainDetonation));
                if (seconds > 0) _research.GetComponent<PlayerBomb>()?.AccelerateNextCharge(seconds);
            }
        }
        finally { _applyingExplosion = false; }
        return true;
    }
}
