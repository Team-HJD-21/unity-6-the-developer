using UnityEngine;

/// <summary>
/// BossSkillNetworkView가 전달한 경로와 필드 시각으로 Stage 1 트렌트의 돌진과 지면 균열을 표시합니다.
/// 각 화면에서 같은 시각의 프레임을 선택하며 실제 피해 범위는 능력에서 결정합니다.
/// </summary>
internal sealed class BossAttackWarningVisual
{
    // 실행 중 참조와 상태
    private readonly BossChargeAbility _charge;
    private readonly LineRenderer _strip;
    private readonly float _z;
    private readonly LineRenderer[] _edges;
    private readonly SpriteRenderer[] _arrows;
    // 돌진마다 새 렌더러를 만들지 않고 첫 방향 표시를 전체 경로의 균열로 사용합니다.
    private readonly Sprite[] _chargeFrames;
    private readonly SpriteRenderer[] _cracks = new SpriteRenderer[4];
    private SpriteRenderer _previousCrack;
    private Vector2 _previousCenter;
    private double _previousImpactAt;
    private readonly Sprite[] _fissureFrames;
    // 96px 균열 프레임의 중심 기준 밑동 위치. Unity의 위쪽이 +Y다.
    private static readonly Vector2Int[] RootContacts =
    {
        new(0,18), new(27,12), new(36,-12), new(25,-34),
        new(0,-44), new(-25,-34), new(-36,-12), new(-27,12)
    };

    private readonly SpriteRenderer[] _stones = new SpriteRenderer[16];
    private readonly Vector2[] _centers = new Vector2[4];
    private readonly SpriteRenderer _fissurePrefab;
    private readonly SpriteRenderer _looseEarthPrefab;
    private Vector2 _start, _end;
    private float _width, _radius;
    private double _chargeStart, _groundStart;
    private float _chargeDuration, _groundDuration;
    private int _count;
    internal bool Active => _count > 0 || _strip.enabled;

    // 생성자
    /// <summary>돌진 경로와 지면 균열에 사용할 렌더러를 연결하고 예고 프레임의 누락 여부를 한 번 검사합니다.</summary>
    /// <param name="charge">각 방향의 실제 공격 범위를 계산하는 능력입니다.</param>
    /// <param name="strip">지면에 표시할 돌진 경로와 자식 렌더러의 기준입니다.</param>
    /// <param name="z">지면 예고의 월드 깊이입니다.</param>
    /// <param name="fissureFrames">땅구르기 예고에 사용할 균열 프레임입니다.</param>
    /// <param name="fissurePrefab">균열 표시용 프리팹입니다.</param>
    /// <param name="looseEarthPrefab">들썩이는 흙 파편 프리팹입니다.</param>
    /// <param name="chargeFrames">돌진 예고의 전체 프레임입니다. 누락 시 기존 경계선과 화살표로 범위를 표시합니다.</param>
    internal BossAttackWarningVisual(BossChargeAbility charge, LineRenderer strip, float z,
        Sprite[] fissureFrames, SpriteRenderer fissurePrefab, SpriteRenderer looseEarthPrefab, Sprite[] chargeFrames)
    {
        _charge = charge;
        _strip = strip;
        _z = z;
        _fissureFrames = fissureFrames;
        _edges = strip.transform.Find("Edges").GetComponentsInChildren<LineRenderer>(true);
        _arrows = strip.GetComponentsInChildren<SpriteRenderer>(true);
        if (_arrows.Length > 0 && chargeFrames is { Length: > 0 } && System.Array.TrueForAll(chargeFrames, frame => frame != null))
            _chargeFrames = chargeFrames;
        _fissurePrefab = fissurePrefab;
        _looseEarthPrefab = looseEarthPrefab;
    }

    // [돌진 경로 예고]
    /// <summary>예고가 시작되면 판정에서 받은 폭과 앞쪽 끝을 고정하고 그 안에 균열을 펼칩니다.</summary>
    /// <param name="motion">서버가 확정한 출발점과 진행 벡터, 준비 시작 시각과 지속 시간입니다.</param>
    internal void ShowCharge(BossSkillNetworkView.ChargeMotion motion)
    {
        _chargeStart = motion.StartedAt;
        _chargeDuration = Mathf.Max(.001f, motion.Duration);
        _charge.GetWarningStrip(motion.Origin, motion.Travel, out _start, out _end, out _width);
        _strip.enabled = true;
        _strip.startWidth = _strip.endWidth = _width;
        _strip.SetPosition(0, AtDepth(_start));
        _strip.SetPosition(1, AtDepth(_end));
        Vector2 path = _end - _start;
        Quaternion rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(path.y, path.x) * Mathf.Rad2Deg);
        if (_chargeFrames != null)
        {
            // 불투명 픽셀의 경계 대신 원본 프레임 전체를 맞춰 균열이 자라도 예고 폭이 흔들리지 않게 합니다.
            Sprite frame = _chargeFrames[0];
            Vector2 size = frame.rect.size / frame.pixelsPerUnit;
            var trail = _arrows[0];
            Vector3 scale = trail.transform.parent.lossyScale;
            trail.transform.rotation = rotation;
            trail.transform.localScale = new Vector3(path.magnitude / (size.x * scale.x), _width / (size.y * scale.y), 1f);
            trail.color = Color.white;
            trail.enabled = true;
            DrawCharge(0f);
            return;
        }

        Vector2 halfWidth = Vector2.Perpendicular(path.normalized) * (_width * .5f);
        for (int i = 0; i < _edges.Length; i++)
        {
            Vector2 offset = i == 0 ? halfWidth : -halfWidth;
            _edges[i].enabled = true;
            _edges[i].SetPosition(0, AtDepth(_start + offset));
            _edges[i].SetPosition(1, AtDepth(_end + offset));
        }
        for (int i = 0; i < _arrows.Length; i++)
        {
            _arrows[i].transform.rotation = rotation;
            _arrows[i].enabled = true;
        }
        DrawCharge(0f);
    }

    /// <summary>돌진이 시작되거나 취소되면 경로의 바탕과 균열, 대체 표시를 모두 숨깁니다.</summary>
    internal void HideCharge()
    {
        _strip.enabled = false;
        foreach (var edge in _edges) edge.enabled = false;
        foreach (var arrow in _arrows) arrow.enabled = false;
    }

    /// <summary>준비 시간을 프레임 수로 균등하게 나누고 마지막 프레임은 돌진이 시작될 때까지 유지합니다.</summary>
    /// <param name="progress">필드 시각으로 계산한 0부터 1까지의 준비 진행률입니다.</param>
    private void DrawCharge(float progress)
    {
        float flash = Mathf.SmoothStep(0f, 1f, (progress - .72f) / .28f);
        if (_chargeFrames != null)
        {
            // 보스의 위치 보간과 무관하게 균열은 서버가 정한 지면 좌표에 유지합니다.
            var trail = _arrows[0];
            trail.transform.position = AtDepth((_start + _end) * .5f);
            int frame = Mathf.Min((int)(progress * _chargeFrames.Length), _chargeFrames.Length - 1);
            if (trail.sprite != _chargeFrames[frame]) trail.sprite = _chargeFrames[frame];
            _strip.startColor = _strip.endColor = Color.Lerp(new Color32(63, 34, 26, 30), new Color32(111, 54, 29, 44), flash);
            return;
        }

        _strip.startColor = _strip.endColor = Color.Lerp(new Color32(88, 43, 26, 74), new Color32(153, 65, 29, 94), flash);
        Color edgeColor = Color.Lerp(new Color32(177, 91, 45, 206), new Color32(235, 171, 82, 255), flash);
        foreach (var edge in _edges) edge.startColor = edge.endColor = edgeColor;
        for (int i = 0; i < _arrows.Length; i++)
        {
            float t = Mathf.Repeat((i + progress * 2f) / _arrows.Length, 1f);
            var arrow = _arrows[i];
            arrow.transform.position = AtDepth(Vector2.Lerp(_start, _end, t));
            Scale(arrow, Mathf.Min(2.8f, _width * .63f));
            arrow.color = new Color(1f, .72f + .23f * flash, .48f + .27f * flash,
                Mathf.Clamp01(Mathf.Min(t, 1f - t) * 9f) * (.65f + .35f * flash));
        }
    }

    // 지면 균열 예고
    /// <summary>가시가 솟을 위치와 시각을 받아 균열을 표시할 수 있는지 반환한다.</summary>
    internal bool ShowGround(Vector2 center, float radius, int count, int seed, BossSkillNetworkView.GroundWarning warning)
    {
        _groundStart = warning.StartedAt;
        _groundDuration = warning.Duration;
        _previousCenter = warning.PreviousCenter;
        _previousImpactAt = warning.PreviousImpactAt;
        _radius = radius;
        _count = radius > 0f && _groundDuration > 0f && _fissureFrames is { Length: > 0 }
            ? Mathf.Min(count, _centers.Length) : 0;
        for (int i = 0; i < _centers.Length; i++)
        {
            if (i < _count)
            {
                _centers[i] = GroundStrikeLayout.GetGroundStrikeCenter(center, radius, count, seed, i);
                _cracks[i] ??= Create(_fissurePrefab, "Root Fissure");
                _cracks[i].transform.rotation = Quaternion.identity;
            }
            if (_cracks[i] != null) _cracks[i].enabled = i < _count;
        }
        foreach (var stone in _stones) if (stone != null) stone.enabled = false;
        if (_previousCrack != null) _previousCrack.enabled = false;
        if (_count > 0) DrawGround(_groundStart);
        return _count > 0;
    }

    /// <summary>필드 시각에 맞춰 돌진 경로와 균열의 진행 상태를 갱신한다.</summary>
    internal void Tick(double now)
    {
        if (_strip.enabled) DrawCharge(Mathf.Clamp01((float)(now - _chargeStart) / _chargeDuration));
        if (_count > 0) DrawGround(now);
    }

    /// <summary>균열이 번지는 구간과 흙이 들리는 구간을 구분해 남은 시간에 맞는 프레임을 고릅니다.</summary>
    /// <param name="progress">예고 시작부터 타격까지의 진행률입니다.</param>
    /// <param name="lifting">타격 직전에 흙이 들리는 구간이면 true입니다.</param>
    /// <param name="phase">현재 구간 안에서의 진행률입니다.</param>
    /// <returns>예고 시트에서 사용할 프레임의 인덱스입니다.</returns>
    private int GroundFrame(float progress, out bool lifting, out float phase)
    {
        // 짧은 후속 예고에서도 마지막 두 프레임은 파열 직전 0.15초에 배정합니다.
        float liftStart = 1f - Mathf.Min(.5f, .15f / _groundDuration);
        lifting = progress >= liftStart;
        phase = lifting ? Mathf.InverseLerp(liftStart, 1f, progress) : progress / liftStart;
        int liftFrame = Mathf.Max(0, _fissureFrames.Length - 2);
        int frame = lifting ? liftFrame + Mathf.FloorToInt(phase * 2f) : Mathf.FloorToInt(phase * liftFrame);
        return Mathf.Min(frame, _fissureFrames.Length - 1);
    }

    /// <summary>같은 시각에 솟는 가시는 예고 색과 프레임을 공유합니다. 앞선 추적 가시는 원래 위치와 타격 시각을 유지합니다.</summary>
    /// <param name="now">각 예고의 진행률을 계산할 현재 필드 시각입니다. 단위는 초입니다.</param>
    private void DrawGround(double now)
    {
        // 추적 예고가 겹치는 동안에는 먼저 터질 균열에서 흙이 들리도록 같은 조각을 이어 씁니다.
        bool previousVisible = _previousImpactAt > now;
        if (previousVisible)
        {
            float previousProgress = Mathf.Clamp01(1f - (float)(_previousImpactAt - now) / _groundDuration);
            _previousCrack ??= Create(_fissurePrefab, "Root Fissure");
            _previousCrack.enabled = true;
            int previousFrame = GroundFrame(previousProgress, out bool previousLift, out float previousPhase);
            DrawCrack(_previousCrack, _previousCenter, previousFrame, GroundTint(previousLift, previousPhase));
            DrawLooseEarth(_previousCenter, 0, 8, previousLift, previousPhase);
        }
        else if (_previousCrack != null) _previousCrack.enabled = false;

        float progress = Mathf.Clamp01((float)(now - _groundStart) / _groundDuration);
        int frame = GroundFrame(progress, out bool lifting, out float phase);
        Color tint = GroundTint(lifting, phase);
        for (int i = 0; i < _count; i++)
        {
            DrawCrack(_cracks[i], _centers[i], frame, tint);
            if (!previousVisible) DrawLooseEarth(_centers[i], i, _count == 1 ? 8 : 4, lifting, phase);
        }
    }

    /// <summary>흙이 들리기 전에 균열을 검붉게 물들였다가, 타격 직전 한 번만 원래 밝기로 돌려놓습니다.</summary>
    /// <param name="lifting">타격 직전의 들썩임이 시작되면 true입니다.</param>
    /// <param name="phase">균열이 번지거나 흙이 들리는 구간 안의 진행률입니다.</param>
    /// <returns>예고의 투명도를 유지하는 스프라이트 색상입니다.</returns>
    private static Color GroundTint(bool lifting, float phase)
    {
        float tension = lifting ? 1f - Mathf.SmoothStep(0f, 1f, phase * 1.5f)
            : Mathf.SmoothStep(0f, 1f, (phase - .55f) / .45f);
        return Color.Lerp(Color.white, new Color32(201, 121, 92, 255), tension);
    }

    /// <summary>예고 색이 바뀌어도 균열 외곽은 판정 중심과 지름에 고정합니다.</summary>
    /// <param name="crack">현재 또는 직전 예고를 표시할 렌더러입니다.</param>
    /// <param name="center">피해를 적용할 월드 중심입니다.</param>
    /// <param name="frame">해당 예고의 시각에 맞는 균열 프레임 번호입니다.</param>
    /// <param name="tint">현재 균열이 솟기까지 남은 시간에 따른 색상입니다.</param>
    private void DrawCrack(SpriteRenderer crack, Vector2 center, int frame, Color tint)
    {
        crack.transform.position = AtDepth(center);
        if (crack.sprite != _fissureFrames[frame]) crack.sprite = _fissureFrames[frame];
        crack.color = tint;
        Scale(crack, 2f * _radius);
    }

    /// <summary>흙 조각을 밑동에서부터 두 차례 튀깁니다. 타격 직전에는 더 큰 조각이 높이 솟았다가 사라집니다.</summary>
    /// <param name="center">예고한 가시의 월드 중심입니다.</param>
    /// <param name="strike">동시에 표시하는 가시 중 이번 가시의 순서입니다.</param>
    /// <param name="perStrike">한 곳은 8개, 여러 곳은 각 4개로 제한해 기존 렌더러 16개를 공유합니다.</param>
    /// <param name="lifting">타격 직전의 두 번째 들썩임이면 true입니다.</param>
    /// <param name="phase">해당 구간의 진행률입니다. 필드 시간이 멈추면 같은 자세를 유지합니다.</param>
    private void DrawLooseEarth(Vector2 center, int strike, int perStrike, bool lifting, float phase)
    {
        for (int j = 0; j < perStrike; j++)
        {
            int index = strike * perStrike + j;
            var chip = _stones[index] ??= Create(_looseEarthPrefab, "Loose Earth");
            float delay = ((j * 3 + strike) % 8) * .05f;
            float t = lifting ? (phase - delay) / (1f - delay) : (phase - .15f - delay) / .42f;
            chip.enabled = t > 0f && t < 1f;
            if (!chip.enabled) continue;

            // 밑동 위치와 같은 방향으로만 튀겨 파편이 위험 반경보다 멀리 나가지 않게 합니다.
            int root = (j * (8 / perStrike) + strike) % RootContacts.Length;
            Vector2 offset = (Vector2)RootContacts[root] * (_radius / 48f * (.76f + .2f * t));
            offset.y += _radius * (lifting ? 1.24f : .48f) * t * (1f - t);
            chip.transform.position = AtDepth(center + offset);
            float spin = (index & 1) == 0 ? t : -t;
            chip.transform.rotation = Quaternion.Euler(0f, 0f, root * 45f + spin * 160f);
            Scale(chip, _radius * (lifting ? .14f : .09f) * (1f - t * .35f));
        }
    }

    // 내부 처리
    /// <summary>지면 좌표에 예고 표시용 깊이를 적용한다.</summary>
    private Vector3 AtDepth(Vector2 point) => new(point.x, point.y, _z);

    /// <summary>돌진 경로와 지면 표시에 사용할 렌더러를 프리팹에서 생성한다.</summary>
    private SpriteRenderer Create(SpriteRenderer prefab, string label)
    {
        var renderer = Object.Instantiate(prefab, _charge.transform, false);
        renderer.name = label;
        return renderer;
    }

    /// <summary>부모의 배율을 상쇄해 지정한 월드 지름에 맞춘다.</summary>
    private void Scale(SpriteRenderer renderer, float diameter)
    {
        Vector3 scale = _charge.transform.lossyScale;
        renderer.transform.localScale = new Vector3(diameter / scale.x, diameter / scale.y, 1f);
    }
}
