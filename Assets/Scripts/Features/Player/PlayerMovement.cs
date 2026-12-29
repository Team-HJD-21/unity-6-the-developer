// Player의 이동/대시 속도를 적용하고 입력·생존·필드 정지 경계를 반영합니다.
// 허브 이동은 필드 행동과 분리하며 Rigidbody 속도는 이 컴포넌트만 변경합니다.
using UnityEngine;
using UnityEngine.Tilemaps;
using TeamHJD.Game.Presentation.Scene;

/// <summary>일반 이동과 대시의 물리 속도를 한 곳에서 적용하고 조작 차단 시 즉시 정지합니다.</summary>
[RequireComponent(typeof(Rigidbody2D))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Movement Settings")]
    [Tooltip("캐릭터 이동 속도")]
    [SerializeField, Min(0)] private float moveSpeed = 12f;

    [Header("References")]
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private PlayerInputHandler inputHandler;
    private PlayerControlState _controls;
    private PlayerDash _dash;
    private PlayerSlowEffects _slowEffects;
    private PlayerBaseStats _baseStats;
    private PlayerDirectionalColliders _colliders;
    private PlayerPrecisionShotSkill _precision;
    private PlayerSkillController _skills;
    private Tilemap _fieldGround;
    private int _groundScene = -1;
    private float _nextGroundSearch;
    private bool _hasSafeGroundPosition;
    private Vector2 _safeGroundPosition;
    private bool _followsAuthority;

    internal Vector2 RequestedMovement => _precision != null && _precision.IsAiming
        ? Vector2.zero : inputHandler.MoveInput;

    internal void FollowAuthorityPosition()
    {
        _followsAuthority = true;
        StopImmediately();
        rb.bodyType = RigidbodyType2D.Kinematic;
    }

    internal void ApplyAuthorityPosition(Vector2 position)
    {
        rb.position = position;
        transform.position = new Vector3(position.x, position.y, transform.position.z);
    }

    public float BaseMoveSpeed => float.IsNaN(moveSpeed) || float.IsInfinity(moveSpeed) ? 0 : Mathf.Max(0, moveSpeed);
    public float MoveSpeed => BaseMoveSpeed * (_baseStats != null ? _baseStats.MovementMultiplier : 1);
    public bool CanAcceptInput => isActiveAndEnabled && CanMove && Time.timeScale > 0 && rb != null &&
        inputHandler != null && inputHandler.isActiveAndEnabled &&
        (_controls == null || _controls.CanMove);

    // 포털 이동은 CanAcceptInput을 사용합니다. 속박은 걷기와 대시 입력에만 적용합니다.
    internal bool CanDriveMovement => CanAcceptInput && _slowEffects?.IsRooted != true;

    // 대화 중이거나 사망 시 외부(매니저, UI, 컷씬 등)에서 이동을 멈출 수 있는 스위치
    public bool CanMove { get; set; } = true;

    // 인스펙터에서 컴포넌트를 붙이거나 추가할 때 자동 연결해 주는 편의 기능
    private void Reset()
    {
        rb = GetComponent<Rigidbody2D>();
        inputHandler = GetComponent<PlayerInputHandler>();
    }

    private void Awake()
    {
        _controls = GetComponent<PlayerControlState>();
        _dash = GetComponent<PlayerDash>();
        _baseStats = GetComponent<PlayerBaseStats>();
        _colliders = GetComponent<PlayerDirectionalColliders>();
        _precision = GetComponent<PlayerPrecisionShotSkill>();
        _skills = GetComponent<PlayerSkillController>();
        // 기존 제작 prefab도 같은 감속 수신/저장 원본을 빠짐없이 갖게 합니다.
        _slowEffects = GetComponent<PlayerSlowEffects>() ?? gameObject.AddComponent<PlayerSlowEffects>();
        // 인스펙터 할당을 깜빡했을 때를 대비한 널 세이프 방어 코드
        if (rb == null)
            rb = GetComponent<Rigidbody2D>();
        if (inputHandler == null)
            inputHandler = GetComponent<PlayerInputHandler>();

        // 물리 연산 시 Z축 회전(캐릭터가 벽에 부딪혀 팽이처럼 도는 현상) 방지
        if (rb != null)
        {
            rb.freezeRotation = true;
        }
    }

    // 일시정지 중에는 FixedUpdate가 멈추므로 Update에서도 중단 상태를 정리합니다.
    private void Update()
    {
        if (_slowEffects.IsRooted)
            StopImmediately();
        else if (!CanAcceptInput)
            HoldOrStop();
    }

    // 일반 이동과 대시가 서로 속도를 덮어쓰지 않도록 한 곳에서만 적용합니다.
    private void FixedUpdate()
    {
        if (_followsAuthority)
        {
            // Client의 대시 표시는 기존 타이머를 사용합니다. 실제 이동은 Host가 계산합니다.
            if (_dash != null && CanDriveMovement)
                _dash.TryGetVelocity(FieldSimulationTime.FixedDeltaTime(this), out _);
            return;
        }

        ConstrainPhysicalPosition();
        if (_slowEffects.IsRooted)
        {
            StopImmediately();
            return;
        }
        if (!CanAcceptInput)
        {
            HoldOrStop();
            return;
        }
        if ((_precision != null && _precision.IsAiming) || (_skills != null && _skills.IsCryoCharging))
        {
            rb.linearVelocity = Vector2.zero;
            return;
        }
        float step = Time.fixedDeltaTime;
        var presence = GetComponent<PlayerMatchPresence>();
        if (presence != null && presence.Location == TeamHJD.Game.Domain.MatchPlayerLocation.Field)
            step = FieldSimulationTime.FixedDeltaTime(this);
        Vector2 velocity = _dash != null && step > 0 && _dash.TryGetVelocity(step, out var dashVelocity)
            ? dashVelocity : inputHandler.MoveInput * MoveSpeed;
        velocity *= _slowEffects.SpeedMultiplier * (Time.fixedDeltaTime > 0 ? step / Time.fixedDeltaTime : 0f);
        Tilemap ground = FindFieldGround();
        if (ground != null)
        {
            velocity = PlayerGroundMovement.ConstrainVelocity(ground, GroundBounds, velocity, Time.fixedDeltaTime);
        }
        rb.linearVelocity = velocity;
    }

    // 충돌 해소/외력은 FixedUpdate에서 정한 속도와 별개로 몸을 밀 수 있습니다.
    // 다음 물리 스텝 전과 렌더링 전에 검사하며, 입력 잠금 중에도 해안 제한을 유지합니다.
    private void LateUpdate()
    {
        if (!_followsAuthority) ConstrainPhysicalPosition();
    }

    private Bounds GroundBounds => _colliders != null && _colliders.isActiveAndEnabled
        ? _colliders.GroundBounds : new Bounds(transform.position, Vector3.zero);

    private Tilemap FindFieldGround()
    {
        if (_controls != null && _controls.IsInSpaceship)
        {
            _hasSafeGroundPosition = false;
            return null;
        }
        if (_groundScene != gameObject.scene.handle)
        {
            _groundScene = gameObject.scene.handle;
            _fieldGround = null;
            _hasSafeGroundPosition = false;
            _nextGroundSearch = 0;
        }
        if (_fieldGround == null && Time.unscaledTime >= _nextGroundSearch)
        {
            _fieldGround = PlayerTurretPlacementRules.FindGround(gameObject.scene);
            _hasSafeGroundPosition = false;
            _nextGroundSearch = Time.unscaledTime + .5f;
        }
        return _fieldGround;
    }

    private void ConstrainPhysicalPosition()
    {
        if (rb == null) return;
        Tilemap ground = FindFieldGround();
        if (ground == null || !ground.isActiveAndEnabled)
        {
            _hasSafeGroundPosition = false;
            return;
        }
        Bounds feet = GroundBounds;
        if (PlayerTurretPlacementRules.IsOnGround(ground, feet))
        {
            // 포털/체크포인트의 유효한 도착점도 그대로 새 기준으로 삼습니다.
            _safeGroundPosition = rb.position;
            _hasSafeGroundPosition = true;
            return;
        }
        if (!_hasSafeGroundPosition) return; // 잘못된 초기 배치를 임의의 육지로 강제 이동시키지 않습니다.
        Vector2 displacement = rb.position - _safeGroundPosition;
        Bounds startFeet = feet;
        startFeet.center -= (Vector3)displacement;
        if (!PlayerTurretPlacementRules.IsOnGround(ground, startFeet))
        {
            _hasSafeGroundPosition = false;
            return;
        }
        Vector2 travel = PlayerGroundMovement.ConstrainVelocity(ground, startFeet, displacement, 1f);
        Vector2 position = _safeGroundPosition + travel;
        feet.center += (Vector3)(position - rb.position);
        rb.position = position;
        transform.position = new Vector3(position.x, position.y, transform.position.z);
        rb.linearVelocity = PlayerGroundMovement.ConstrainVelocity(ground, feet, rb.linearVelocity, Time.fixedDeltaTime);
        _safeGroundPosition = position;
    }

    private void HoldOrStop()
    {
        // 필드 정지는 대시의 남은 상태를 지우지 않습니다. 사망/메뉴/외부 이동 잠금은 기존 중단을 유지합니다.
        if (CanMove && _controls != null && _controls.IsFieldPaused && !_controls.IsBlocked)
        {
            if (rb != null)
                rb.linearVelocity = Vector2.zero;
            return;
        }
        StopImmediately();
    }

    /// <summary>
    /// 피격, 기절, 넉백 등 즉시 이동을 멈춰야 할 때 외부에서 호출
    /// </summary>
    public void StopImmediately()
    {
        if (_dash != null)
            _dash.CancelDash();
        if (rb != null)
        {
            rb.linearVelocity = Vector2.zero;
        }
    }

    private void OnDisable()
    {
        _hasSafeGroundPosition = false;
        StopImmediately();
    }
}
