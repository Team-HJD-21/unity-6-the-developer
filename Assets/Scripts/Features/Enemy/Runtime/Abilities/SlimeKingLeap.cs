using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

/// <summary>킹의 도약은 서버가 지면 좌표를 이동시키고, 각 화면은 같은 필드 시각으로 높이만 그린다.</summary>
[DisallowMultipleComponent]
public sealed class SlimeKingLeap : NetworkBehaviour
{
    // 상수와 공통 식별자
    private const float Takeoff = .3f;
    private const float Impact = 1f;
    private const float Finish = 1.2f;

    // Inspector 설정과 제작 참조
    [Header("도약")]
    [SerializeField, Min(.1f)] private float shortLeapDistance = 6.5f;
    [SerializeField, Min(.1f)] private float shortLeapRadius = 2.2f;
    [SerializeField] private float minimumDistance = 5f;
    [SerializeField] private float cooldown = 6f;
    [SerializeField] private float radius = 3.2f;
    [SerializeField] private float height = 3.5f;
    [Header("착지 충격파")]
    [SerializeField, Min(.1f)] private float maxWaveRadius = 14f;
    [SerializeField, Min(.01f)] private float waveDuration = .45f;

    [Header("도약 연출 및 판정")]
    [SerializeField] private Sprite[] moveFrames;
    [SerializeField] private Transform shadow;
    [SerializeField] private Collider2D foot;
    [SerializeField] private EnemyContactDamage contact;

    /// <summary>도약의 시작점과 착지점, 시작 시각과 짧은 도약 여부를 공유한다.</summary>
    private struct Leap : INetworkSerializeByMemcpy
    {
        public Vector2 Origin, Landing;
        public double Start;
        public bool Short;
    }

    // 실행 중 참조와 상태
    private readonly NetworkVariable<Leap> _replicated = new();
    private Leap _local;
    private EnemyMovement _movement;
    private Rigidbody2D _body;
    private SpriteRenderer _renderer;
    private BossSkillNetworkView _view;
    private Sprite _originalSprite;
    private Sprite _leapSprite;
    private Vector3 _shadowScale;
    private bool _restoreFoot, _restoreContact, _landed, _showing;
    private double _readyAt;

    private Leap Current => IsSpawned ? _replicated.Value : _local;
    internal bool Active => Current.Origin != Current.Landing;
    internal float ShortLeapDistance => shortLeapDistance;
    internal float MaxWaveRadius => Mathf.Max(radius, maxWaveRadius);
    internal float Radius => Current.Short ? shortLeapRadius : radius;
    private float LiftHeight => Current.Short ? height * .55f : height;
    internal double RemainingCooldown => System.Math.Max(0d, _readyAt - FieldSimulationTime.Seconds(this));
    internal Transform Shadow => shadow;

    /// <summary>착지 후 경과 시간에 따라 퍼져 나가는 충격파 반경을 구한다.</summary>
    private float WaveRadius(float time) => Mathf.Lerp(radius, MaxWaveRadius, (time - Impact) / waveDuration);
    private float Elapsed => (float)(FieldSimulationTime.Seconds(this) - Current.Start) * (Current.Short ? 1.5f : 1f);

    // Unity 생명주기
    /// <summary>도약 중 이동과 본체 표시, 착지 예고에 사용할 참조를 찾는다.</summary>
    private void Awake()
    {
        _movement = GetComponent<EnemyMovement>();
        _body = GetComponent<Rigidbody2D>();
        _renderer = GetComponent<SpriteRenderer>();
        _view = GetComponent<BossSkillNetworkView>();
    }

    // 외부 호출과 상태 변경
    /// <summary>남은 대기시간을 기준으로 다음 도약 가능 시각을 복원한다.</summary>
    internal void RestoreCooldown(double remaining) => _readyAt = FieldSimulationTime.Seconds(this) + remaining;

    /// <summary>예측 지점과 현재 대상 방향에서 이동 가능한 착지점을 찾는다.</summary>
    internal bool TryGetLanding(Vector2 player, Vector2 lead, float range, out Vector2 landing)
    {
        landing = default;
        if (!isActiveAndEnabled || moveFrames is not { Length: 24 } || _movement == null ||
            !_movement.CanHandMovementToPhysics(_body) ||
            (_body.constraints & RigidbodyConstraints2D.FreezePosition) != 0 ||
            (player - _body.position).sqrMagnitude < minimumDistance * minimumDistance) return false;

        var filter = _movement.GetNavigationFilter(gameObject.scene);
        if (!NavMesh.SamplePosition(_body.position, out var start, .35f, filter)) return false;

        // 예측 지점이 벽 너머이거나 너무 가까우면 원래 플레이어 방향으로 다시 확인한다.
        Vector2 offset = player - _body.position;
        Vector2 predicted = Vector2.ClampMagnitude(offset + lead, range);
        Vector2 direct = Vector2.ClampMagnitude(offset, range);
        return TrySample(predicted, out landing) || (direct != predicted && TrySample(direct, out landing));

        bool TrySample(Vector2 direction, out Vector2 point)
        {
            point = default;
            if (!NavMesh.SamplePosition(_body.position + direction, out var end, 1.2f, filter) ||
                NavMesh.Raycast(start.position, end.position, out _, filter)) return false;
            point = end.position;
            float distanceSquared = (point - _body.position).sqrMagnitude;
            return distanceSquared >= minimumDistance * minimumDistance && distanceSquared <= range * range + .001f;
        }
    }

    /// <summary>도약의 출발점과 착지점을 고정하고 착지 범위를 예고한다.</summary>
    internal void Begin(Vector2 landing, bool shortLeap)
    {
        double now = FieldSimulationTime.Seconds(this);
        _local = new Leap { Origin = _body.position, Landing = landing, Start = now, Short = shortLeap };
        if (IsSpawned) _replicated.Value = _local;
        _readyAt = now + cooldown;
        _landed = false;
        _movement.BeginPhysicsMovement(_body, RigidbodyType2D.Kinematic);
        _view.ShowWarning(landing, Radius, count: 0);
    }

    /// <summary>도약의 지면 위치를 갱신하고 착지 시점부터 피해와 충격파를 처리한다.</summary>
    internal void Advance(SlimeKingSpikeAbility attack)
    {
        // SlimeKingSpikeAbility가 권한과 필드 진행을 확인하고 호출한다.
        float time = Elapsed;
        if (time < Takeoff) return;
        if (!_landed)
        {
            SetAirborne();
            var position = Vector2.Lerp(Current.Origin, Current.Landing, (time - Takeoff) / (Impact - Takeoff));
            _body.position = position;
            // 같은 스텝에 렌더링과 NetworkTransform도 물리 위치를 읽도록 맞춘다.
            transform.position = new Vector3(position.x, position.y, transform.position.z);
            if (time < Impact) return;
            _landed = true;
            _view.HideWarning();
            RestoreCollisions();
            attack.HitLanding(Current.Landing);
        }
        if (!Active) return;
        if (!Current.Short) attack.AdvanceShockwave(Current.Landing, WaveRadius(time));
        if (time >= (Current.Short ? Finish : Impact + waveDuration)) Cancel();
    }

    // 공중 충돌 처리
    /// <summary>공중에 있는 동안 지상 충돌과 접촉 피해를 중단한다.</summary>
    private void SetAirborne()
    {
        if (foot.enabled)
        {
            _restoreFoot = true;
            foot.enabled = false;
        }
        if (contact.enabled)
        {
            _restoreContact = true;
            contact.enabled = false;
        }
    }

    /// <summary>도약 전에 사용하던 충돌과 접촉 피해 설정을 복구한다.</summary>
    private void RestoreCollisions()
    {
        if (_restoreFoot) foot.enabled = true;
        if (_restoreContact) contact.enabled = true;
        _restoreFoot = _restoreContact = false;
    }

    // 도약 취소와 정리
    /// <summary>도약을 취소하고 이동과 충돌, 본체 자세를 복구한다.</summary>
    internal void Cancel()
    {
        if (_local.Origin != _local.Landing)
        {
            _local = default;
            if (IsSpawned && IsServer) _replicated.Value = default;
            _view.HideWarning();
            _view.DrawShockwave(default, 0f);
            _movement.EndPhysicsMovement();
        }
        RestoreCollisions();
        ResetPose();
    }

    /// <summary>네트워크에서 제거될 때 진행 중인 도약을 정리한다.</summary>
    public override void OnNetworkDespawn()
    {
        Cancel();
        base.OnNetworkDespawn();
    }

    // 도약 연출
    /// <summary>이륙부터 착지까지 현재 높이가 최대 높이에서 차지하는 비율을 구한다.</summary>
    private static float HeightFraction(float time)
    {
        if (time < Takeoff || time >= Impact) return 0f;
        float t = (time - Takeoff) / (Impact - Takeoff);
        return 4f * t * (1f - t);
    }

    /// <summary>도약 높이에 맞춰 본체 프레임과 그림자를 조절한다.</summary>
    internal bool DrawPose(EnemyHitDeathVisual body)
    {
        if (_view != null)
            _view.DrawShockwave(Current.Landing, Active && !Current.Short && Elapsed >= Impact &&
                Elapsed < Impact + waveDuration ? WaveRadius(Elapsed) : 0f);
        if (!Active)
        {
            if (IsSpawned && !IsServer) RestoreCollisions();
            ResetPose();
            return false;
        }
        if (!_showing)
        {
            _showing = true;
            _shadowScale = shadow.localScale;
            _originalSprite = _renderer.sprite;
        }

        float time = Elapsed;
        if (IsSpawned && !IsServer)
        {
            if (time >= Takeoff && time < Impact) SetAirborne();
            else RestoreCollisions();
        }
        Vector2 direction = Current.Landing - Current.Origin;
        int row = Mathf.Abs(direction.x) > Mathf.Abs(direction.y)
            ? (direction.x > 0f ? 2 : 1) : (direction.y > 0f ? 3 : 0);
        // Pack 57 Move 시트의 4방향 6프레임을 압축 → 신장 → 공중 → 착지 순으로 재생한다.
        int frame = time switch
        {
            < .1f => 3, < .23f => 4, < Takeoff => 5, < .37f => 0, < .5f => 1,
            < .85f => 2, < Impact => 1, < 1.1f => 4, < 1.16f => 5, _ => 3
        };
        _leapSprite = moveFrames[row * 6 + frame];
        _renderer.sprite = _leapSprite;
        float lift = HeightFraction(time);
        shadow.localScale = _shadowScale * (1f - lift * .42f);
        float compression = time < Takeoff ? Mathf.Sin(Mathf.PI * time / Takeoff) * .12f :
            time >= Impact ? .22f * Mathf.InverseLerp(Finish, Impact, time) : 0f;
        body.SetAttackBodyPose(new Vector2(compression, -compression), 0f, Vector2.up * (LiftHeight * lift));
        return true;
    }

    /// <summary>도약으로 변경한 본체와 그림자를 원래 상태로 되돌린다.</summary>
    private void ResetPose()
    {
        if (!_showing) return;
        _showing = false;
        shadow.localScale = _shadowScale;
        if (_renderer.sprite == _leapSprite) _renderer.sprite = _originalSprite;
        GetComponent<EnemyHitDeathVisual>().SetAttackBodyPose(Vector2.zero, 0f);
    }
}
