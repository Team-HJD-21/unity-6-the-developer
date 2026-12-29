using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

/// <summary>공유할 보스 모션을 포효와 땅 구르기로 구분한다.</summary>
public enum BossSkill : byte { Roar, Stomp }

/// <summary>서버가 정한 보스 특수 모션과 원형 예고를 전달한다. 피해 판정은 능력이 담당한다.</summary>
[RequireComponent(typeof(Animator))]
public sealed class BossSkillNetworkView : NetworkBehaviour
{
    // 상수와 공통 식별자
    private static readonly int RoarHash = Animator.StringToHash("Roar");
    private static readonly int StompHash = Animator.StringToHash("Stomp");
    private static readonly int MoveXHash = Animator.StringToHash("MoveX");
    private static readonly int MoveYHash = Animator.StringToHash("MoveY");
    private const int CirclePoints = 64;
    private static readonly Vector2[] CircleDirections = BuildCircleDirections();
    private readonly Vector3[] _circlePositions = new Vector3[CirclePoints];
    // Layout.w를 나눈 몫은 배치 시드, 나머지는 가시 수다. 가시 수는 WarningSeedStride보다 작아야 한다.
    private const int WarningSeedStride = 8;
    private LineRenderer _shockwave;

    // Inspector 설정과 제작 참조
    [SerializeField] private Animator animator;
    [SerializeField] private LineRenderer warningCircle;
    [SerializeField] private MeshRenderer warningFill;
    [SerializeField] private Color warningFillColor = new(1f, 0f, 0f, 0.22f);
    [SerializeField] private Color warningOutlineColor = Color.red;
    [SerializeField] private SpriteRenderer warningSprite;
    [SerializeField] private Sprite[] warningSpriteFrames;
    [SerializeField, Min(0.01f)] private float warningSpriteFrameInterval = 0.18f;
    [SerializeField] private float warningZ;
    [SerializeField] private LineRenderer chargeWarning;
    [SerializeField] private LineRenderer landingWavePrefab;
    [SerializeField] private BossGroundRuptureVisual groundRupture;

    // 실행 중 참조와 상태
    private static readonly int ColorHash = Shader.PropertyToID("_Color");
    private MaterialPropertyBlock _fillProperties;
    private Vector4 _visibleWarning;

    /// <summary>추가 예고 원의 외곽선과 채움, 월드 중심과 반경을 보관한다.</summary>
    private struct AdditionalWarning
    {
        public LineRenderer Outline;
        public MeshRenderer Fill;
        public Vector3 Disk; // 월드 중심 XY와 반경
    }

    private readonly AdditionalWarning[] _additionalWarnings = new AdditionalWarning[4];
    private double _warningStartedAt;
    private NetworkList<Vector3> _followUpWarnings;
    private System.Collections.Generic.List<Vector3> _offlineWarnings;
    private readonly LineRenderer[] _followUpCircles = new LineRenderer[3];

    /// <summary>중심과 반경, 가시 배치와 예고 시작 시각을 함께 전달한다.</summary>
    internal struct GroundWarning : INetworkSerializeByMemcpy
    {
        // X와 Y는 중심, Z는 반경, W는 배치 시드와 가시 수다. 반경이 0이면 예고를 숨긴다.
        public Vector4 Layout;
        public double StartedAt;
    }

    private readonly NetworkVariable<GroundWarning> _warning = new();
    // 시작 XY와 도착 XY를 전달한다. 원점에서 길이 0인 값은 숨김이다.
    private readonly NetworkVariable<Vector4> _chargeWarning = new();

    public bool IsConfigured => warningCircle != null && warningCircle.sharedMaterial != null &&
                                warningFill != null && warningFill.sharedMaterial != null;
    public bool IsChargeConfigured => chargeWarning != null && chargeWarning.sharedMaterial != null;

    // Unity 생명주기
    /// <summary>보스 모션과 지면 예고에 사용할 렌더러와 동기화 목록을 준비한다.</summary>
    private void Awake()
    {
        _followUpWarnings = new NetworkList<Vector3>();
        if (animator == null) animator = GetComponent<Animator>();
        if (warningCircle == null) return;
        // 추가·후속 원도 이 렌더러를 복제한다. 지면 예고는 플레이어(Entities)보다 아래에 둔다.
        warningCircle.sortingLayerName = "Default";
        warningCircle.useWorldSpace = true;
        warningCircle.loop = true;
        warningCircle.positionCount = CirclePoints;
        warningCircle.startColor = warningOutlineColor;
        warningCircle.endColor = warningOutlineColor;
        warningCircle.enabled = false;
        if (warningSprite != null)
        {
            warningSprite.sortingLayerID = warningCircle.sortingLayerID;
            warningSprite.enabled = false;
        }
        if (chargeWarning != null)
        {
            chargeWarning.useWorldSpace = true;
            chargeWarning.positionCount = 2;
            chargeWarning.enabled = false;
        }
        if (warningFill != null)
        {
            warningFill.sortingLayerID = warningCircle.sortingLayerID;
            _fillProperties = new MaterialPropertyBlock();
            _fillProperties.SetColor(ColorHash, warningFillColor);
            warningFill.SetPropertyBlock(_fillProperties);
            warningFill.enabled = false;
        }
    }

    // 네트워크 상태 반영과 정리
    /// <summary>보스가 밀려도 채움 원은 예고한 월드 위치와 반경을 유지한다.</summary>
    private void LateUpdate()
    {
        if (warningFill != null && warningFill.enabled && _visibleWarning.z > 0f)
        {
            UpdateFillTransform(warningFill, _visibleWarning);
            foreach (var warning in _additionalWarnings)
                if (warning.Fill != null && warning.Fill.enabled)
                    UpdateFillTransform(warning.Fill, warning.Disk);
        }

        if (warningSprite == null || !warningSprite.enabled) return;
        double elapsed = FieldSimulationTime.Seconds(this) - _warningStartedAt;
        int frame = Mathf.Clamp((int)(elapsed / warningSpriteFrameInterval), 0, warningSpriteFrames.Length - 1);
        if (warningSprite.sprite != warningSpriteFrames[frame])
            warningSprite.sprite = warningSpriteFrames[frame];
    }

    /// <summary>보스가 생성되면 예고 변경을 구독하고 이미 진행 중인 공격을 표시한다.</summary>
    public override void OnNetworkSpawn()
    {
        _followUpWarnings.OnListChanged += OnFollowUpChanged;
        DrawFollowUpWarnings();
        _warning.OnValueChanged += OnWarningChanged;
        _chargeWarning.OnValueChanged += OnChargeWarningChanged;
        DrawWarning(_warning.Value);
        DrawChargeWarning(_chargeWarning.Value);
    }

    /// <summary>네트워크에서 제거될 때 변경 알림과 공격 표시를 정리한다.</summary>
    public override void OnNetworkDespawn()
    {
        _followUpWarnings.OnListChanged -= OnFollowUpChanged;
        foreach (var circle in _followUpCircles)
            if (circle != null) circle.enabled = false;
        _warning.OnValueChanged -= OnWarningChanged;
        _chargeWarning.OnValueChanged -= OnChargeWarningChanged;
        DrawWarning(default);
        DrawShockwave(default, 0f);
        if (chargeWarning != null) chargeWarning.enabled = false;
        if (groundRupture != null) groundRupture.Clear();
        base.OnNetworkDespawn();
    }

    /// <summary>서버에서 한 번 재생한 뒤 다른 클라이언트에 동일 모션과 방향을 전달한다.</summary>
    public void PlaySkill(BossSkill skill)
    {
        if (!IsSpawned || !IsServer) return;
        float x = animator.GetFloat(MoveXHash);
        float y = animator.GetFloat(MoveYHash);
        ApplySkill(skill, x, y);
        PlaySkillRpc(skill, x, y);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlaySkillRpc(BossSkill skill, float moveX, float moveY)
    {
        if (!IsServer) ApplySkill(skill, moveX, moveY);
    }

    private void ApplySkill(BossSkill skill, float moveX, float moveY)
    {
        animator.SetFloat(MoveXHash, moveX);
        animator.SetFloat(MoveYHash, moveY);
        animator.SetTrigger(skill == BossSkill.Roar ? RoarHash : StompHash);
    }

    // 지면 공격 예고와 파열
    /// <summary>현재 필드 시각부터 지정한 위치에 공격 범위를 표시한다.</summary>
    public void ShowWarning(Vector2 center, float radius, int count = 1, int seed = 0)
    {
        var warning = new GroundWarning
        {
            Layout = new Vector4(center.x, center.y, radius, seed * WarningSeedStride + count),
            StartedAt = FieldSimulationTime.Seconds(this)
        };
        if (IsSpawned && IsServer) _warning.Value = warning;
        else if (!IsSpawned && NetworkManager?.IsListening != true) DrawWarning(warning);
    }

    /// <summary>진행 중인 지면 공격 예고를 숨긴다.</summary>
    public void HideWarning()
    {
        if (IsSpawned && IsServer) _warning.Value = default;
        else if (!IsSpawned && NetworkManager?.IsListening != true) DrawWarning(default);
    }

    /// <summary>타격 위치만 전달하며 피해는 서버의 능력에서 한 번 처리한다.</summary>
    public void PlayGroundRupture(Vector2 center, float radius, int count = 1, int seed = 0)
    {
        if (!IsSpawned && NetworkManager?.IsListening != true)
        {
            PlayGroundRuptures(center, radius, count, seed);
            return;
        }
        if (!IsSpawned || !IsServer) return;
        PlayGroundRuptureRpc(center, radius, count, seed);
    }

    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayGroundRuptureRpc(Vector2 center, float radius, int count, int seed)
    {
        PlayGroundRuptures(center, radius, count, seed);
    }

    /// <summary>같은 파동에 속한 가시가 예고했던 위치에서 솟도록 배치한다.</summary>
    private void PlayGroundRuptures(Vector2 center, float radius, int count, int seed)
    {
        if (groundRupture == null) return;
        groundRupture.EnsureCapacity(count);
        for (int i = 0; i < count; i++)
        {
            Vector2 point = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, count, seed, i);
            groundRupture.Play(point, radius);
        }
    }

    // 후속 가시 예고
    /// <summary>다음 타격까지 유지할 후속 가시 예고를 추가한다.</summary>
    internal void AddFollowUpWarning(Vector2 center, float radius)
    {
        var warning = new Vector3(center.x, center.y, radius);
        if (IsSpawned && IsServer) _followUpWarnings.Add(warning);
        else if (!IsSpawned && NetworkManager?.IsListening != true)
        {
            (_offlineWarnings ??= new(3)).Add(warning);
            DrawFollowUpWarnings();
        }
    }

    /// <summary>타격을 마친 위치의 후속 예고를 제거한다.</summary>
    internal void RemoveFollowUpWarning()
    {
        if (IsSpawned && IsServer && _followUpWarnings.Count > 0) _followUpWarnings.RemoveAt(0);
        else if (!IsSpawned && _offlineWarnings is { Count: > 0 })
        {
            _offlineWarnings.RemoveAt(0);
            DrawFollowUpWarnings();
        }
    }

    /// <summary>남아 있는 후속 가시 예고를 모두 지운다.</summary>
    internal void ClearFollowUpWarnings()
    {
        if (IsSpawned && IsServer && _followUpWarnings.Count > 0) _followUpWarnings.Clear();
        if (_offlineWarnings is { Count: > 0 })
        {
            _offlineWarnings.Clear();
            DrawFollowUpWarnings();
        }
    }

    /// <summary>후속 가시 목록이 바뀌면 화면의 예고 원을 갱신한다.</summary>
    private void OnFollowUpChanged(NetworkListEvent<Vector3> change) => DrawFollowUpWarnings();

    /// <summary>남은 후속 가시마다 원을 표시하고 사용하지 않는 원은 숨긴다.</summary>
    private void DrawFollowUpWarnings()
    {
        if (warningCircle == null) return;
        int count = IsSpawned ? _followUpWarnings.Count : _offlineWarnings?.Count ?? 0;
        for (int i = 0; i < _followUpCircles.Length; i++)
        {
            if (i >= count)
            {
                if (_followUpCircles[i] != null) _followUpCircles[i].enabled = false;
                continue;
            }
            if (_followUpCircles[i] == null)
                _followUpCircles[i] = Instantiate(warningCircle, warningCircle.transform.parent);
            Vector3 warning = IsSpawned ? _followUpWarnings[i] : _offlineWarnings[i];
            DrawCircle(_followUpCircles[i], warning, warning.z);
            _followUpCircles[i].enabled = true;
        }
    }

    /// <summary>서버가 갱신한 지면 예고를 화면에 반영한다.</summary>
    private void OnWarningChanged(GroundWarning previous, GroundWarning current) => DrawWarning(current);

    public void ShowChargeWarning(Vector2 start, Vector2 end)
    {
        if (IsSpawned && IsServer) _chargeWarning.Value = new Vector4(start.x, start.y, end.x, end.y);
    }

    public void HideChargeWarning()
    {
        if (IsSpawned && IsServer) _chargeWarning.Value = Vector4.zero;
    }

    private void OnChargeWarningChanged(Vector4 previous, Vector4 current) => DrawChargeWarning(current);

    private void DrawChargeWarning(Vector4 value)
    {
        if (chargeWarning == null) return;
        chargeWarning.enabled = value != Vector4.zero;
        if (!chargeWarning.enabled) return;
        chargeWarning.SetPosition(0, new Vector3(value.x, value.y, warningZ));
        chargeWarning.SetPosition(1, new Vector3(value.z, value.w, warningZ));
    }

    /// <summary>예고가 시작될 때 경계와 첫 프레임을 배치한다.</summary>
    private void DrawWarning(GroundWarning warning)
    {
        Vector4 state = warning.Layout;
        int layout = Mathf.RoundToInt(state.w);
        int seed = layout / WarningSeedStride;
        int count = layout % WarningSeedStride;
        Vector2 center = new(state.x, state.y);
        Vector2 firstStrike = GroundStrikeLayout.GetGroundStrikeCenter(center, state.z, count, seed, 0);
        state.x = firstStrike.x;
        state.y = firstStrike.y;
        _visibleWarning = state;
        if (state.z > 0f) _warningStartedAt = warning.StartedAt;
        if (warningCircle == null) return;
        warningCircle.enabled = state.z > 0f;
        // 가시 수가 0인 도약은 착지 원만 표시한다.
        bool useSprite = count > 0 && warningSprite != null && warningSpriteFrames is { Length: > 0 };
        if (warningSprite != null)
        {
            warningSprite.enabled = warningCircle.enabled && useSprite;
            if (warningSprite.enabled)
            {
                warningSprite.sprite = warningSpriteFrames[0];
            }
        }
        if (warningFill != null)
        {
            warningFill.enabled = warningCircle.enabled && !useSprite;
            if (warningCircle.enabled) UpdateFillTransform(warningFill, state);
        }
        for (int i = 0; i < _additionalWarnings.Length; i++)
        {
            ref var extra = ref _additionalWarnings[i];
            if (!warningCircle.enabled || i + 1 >= count)
            {
                if (extra.Outline != null) extra.Outline.enabled = false;
                if (extra.Fill != null) extra.Fill.enabled = false;
                continue;
            }

            if (extra.Outline == null)
            {
                extra.Outline = Instantiate(warningCircle, warningCircle.transform.parent);
                extra.Fill = extra.Outline.GetComponentInChildren<MeshRenderer>(true);
            }
            Vector2 point = GroundStrikeLayout.GetGroundStrikeCenter(center, state.z, count, seed, i + 1);
            DrawCircle(extra.Outline, point, state.z);
            extra.Outline.enabled = true;
            if (extra.Fill == null) continue;
            extra.Fill.enabled = !useSprite;
            extra.Fill.SetPropertyBlock(_fillProperties);
            extra.Disk = new Vector3(point.x, point.y, state.z);
            UpdateFillTransform(extra.Fill, extra.Disk);
        }
        if (warningCircle.enabled)
            DrawCircle(warningCircle, firstStrike, state.z);
    }

    /// <summary>예고 원과 충격파에서 공통으로 사용할 원둘레 방향을 미리 구한다.</summary>
    private static Vector2[] BuildCircleDirections()
    {
        var directions = new Vector2[CirclePoints];
        for (int i = 0; i < CirclePoints; i++)
        {
            float angle = i * Mathf.PI * 2f / CirclePoints;
            directions[i] = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        }
        return directions;
    }

    /// <summary>원의 중심과 반경에 맞춰 외곽선의 각 점을 배치한다.</summary>
    private void DrawCircle(LineRenderer circle, Vector2 center, float radius)
    {
        for (int i = 0; i < CirclePoints; i++)
        {
            Vector2 point = center + CircleDirections[i] * radius;
            _circlePositions[i] = new Vector3(point.x, point.y, warningZ);
        }
        circle.SetPositions(_circlePositions);
    }

    // 착지와 충격파
    /// <summary>현재 충격파 반경에 맞춰 고리를 그리고 반경이 없으면 숨긴다.</summary>
    internal void DrawShockwave(Vector2 center, float radius)
    {
        if (radius <= 0f)
        {
            if (_shockwave != null) _shockwave.enabled = false;
            return;
        }
        if (_shockwave == null)
        {
            _shockwave = Instantiate(landingWavePrefab, transform, false);
            _shockwave.name = "Landing Wave";
            _shockwave.sortingOrder = warningCircle.sortingOrder;
        }
        _shockwave.enabled = true;
        DrawCircle(_shockwave, center, radius);
    }

    /// <summary>킹의 착지 위치와 반경, 충격파 여부를 각 화면에 전달한다.</summary>
    internal void PlayLanding(Vector2 center, float radius, bool shockwave)
    {
        if (IsSpawned && IsServer) PlayLandingRpc(center, radius, shockwave);
        else if (!IsSpawned) GetComponent<SlimeMidbossVisual>().SplashOnLanding(center, radius, shockwave);
    }

    /// <summary>서버가 전달한 착지 위치에서 점액 파편을 튀긴다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayLandingRpc(Vector2 center, float radius, bool shockwave) =>
        GetComponent<SlimeMidbossVisual>().SplashOnLanding(center, radius, shockwave);

    /// <summary>반경 1의 공유 원판을 피해 반경으로 확대하고 부모 프리팹 스케일을 상쇄한다.</summary>
    private void UpdateFillTransform(MeshRenderer renderer, Vector3 state)
    {
        Transform fill = renderer.transform;
        fill.SetPositionAndRotation(new Vector3(state.x, state.y, warningZ), Quaternion.identity);
        Vector3 parentScale = fill.parent != null ? fill.parent.lossyScale : Vector3.one;
        fill.localScale = new Vector3(
            state.z / Mathf.Max(0.0001f, Mathf.Abs(parentScale.x)),
            state.z / Mathf.Max(0.0001f, Mathf.Abs(parentScale.y)),
            1f / Mathf.Max(0.0001f, Mathf.Abs(parentScale.z)));
    }
}
