using UnityEngine;

/// <summary>Stage 1 트렌트의 돌진 경로와 지면 균열을 필드 시각에 맞춰 그린다. 판정은 능력에 남긴다.</summary>
internal sealed class BossAttackWarningVisual
{
    // 실행 중 참조와 상태
    private readonly BossChargeAbility _charge;
    private readonly LineRenderer _strip;
    private readonly float _z;
    private readonly LineRenderer[] _edges;
    private readonly SpriteRenderer[] _arrows;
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
    /// <summary>돌진 경로와 지면 균열에 사용할 렌더러와 프리팹을 연결한다.</summary>
    internal BossAttackWarningVisual(BossChargeAbility charge, LineRenderer strip, float z,
        Sprite[] fissureFrames, SpriteRenderer fissurePrefab, SpriteRenderer looseEarthPrefab)
    {
        _charge = charge;
        _strip = strip;
        _z = z;
        _fissureFrames = fissureFrames;
        _edges = strip.transform.Find("Edges").GetComponentsInChildren<LineRenderer>(true);
        _arrows = strip.GetComponentsInChildren<SpriteRenderer>(true);
        _fissurePrefab = fissurePrefab;
        _looseEarthPrefab = looseEarthPrefab;
    }

    // 돌진 경로 예고
    /// <summary>실제 돌진 판정에서 구한 폭과 길이에 맞춰 이동 경로를 표시한다.</summary>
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
        Vector2 halfWidth = Vector2.Perpendicular(path.normalized) * (_width * .5f);
        for (int i = 0; i < _edges.Length; i++)
        {
            Vector2 offset = i == 0 ? halfWidth : -halfWidth;
            _edges[i].enabled = true;
            _edges[i].SetPosition(0, AtDepth(_start + offset));
            _edges[i].SetPosition(1, AtDepth(_end + offset));
        }
        float angle = Mathf.Atan2(path.y, path.x) * Mathf.Rad2Deg;
        for (int i = 0; i < _arrows.Length; i++)
        {
            _arrows[i].transform.rotation = Quaternion.Euler(0f, 0f, angle);
            _arrows[i].enabled = true;
        }
        DrawCharge(0f);
    }

    /// <summary>돌진 범위와 양쪽 경계선, 진행 방향 표시를 숨긴다.</summary>
    internal void HideCharge()
    {
        _strip.enabled = false;
        foreach (var edge in _edges) edge.enabled = false;
        foreach (var arrow in _arrows) arrow.enabled = false;
    }

    /// <summary>돌진 준비 시간에 맞춰 경로 위의 방향 표시를 갱신한다.</summary>
    private void DrawCharge(float progress)
    {
        float flash = Mathf.SmoothStep(0f, 1f, (progress - .72f) / .28f);
        _strip.startColor = _strip.endColor = Color.Lerp(new Color32(124, 37, 21, 64), new Color32(226, 62, 23, 94), flash);
        Color edgeColor = Color.Lerp(new Color32(227, 84, 42, 204), new Color32(255, 223, 135, 255), flash);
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

    /// <summary>가시가 솟기까지 남은 시간에 맞는 균열 프레임을 구한다.</summary>
    private int GroundFrame(float progress, out bool lifting, out float phase)
    {
        // 짧은 후속 예고에서도 마지막 두 프레임은 파열 직전 0.15초에 배정한다.
        float liftStart = 1f - Mathf.Min(.5f, .15f / _groundDuration);
        lifting = progress >= liftStart;
        phase = lifting ? Mathf.InverseLerp(liftStart, 1f, progress) : progress / liftStart;
        int liftFrame = Mathf.Max(0, _fissureFrames.Length - 2);
        int frame = lifting ? liftFrame + Mathf.FloorToInt(phase * 2f) : Mathf.FloorToInt(phase * liftFrame);
        return Mathf.Min(frame, _fissureFrames.Length - 1);
    }

    /// <summary>예고한 위치마다 균열과 돌 조각을 표시하고 직전 가시의 남은 연출을 이어간다.</summary>
    private void DrawGround(double now)
    {
        // 겹치는 구간에는 앞 가시의 마지막 들썩임도 원래 좌표와 시각에 맞춘다.
        if (_previousImpactAt > now)
        {
            float previousProgress = Mathf.Clamp01(1f - (float)(_previousImpactAt - now) / _groundDuration);
            _previousCrack ??= Create(_fissurePrefab, "Root Fissure");
            _previousCrack.enabled = true;
            _previousCrack.sprite = _fissureFrames[GroundFrame(previousProgress, out _, out _)];
            _previousCrack.transform.position = AtDepth(_previousCenter);
            Scale(_previousCrack, 2f * _radius);
        }
        else if (_previousCrack != null) _previousCrack.enabled = false;

        float progress = Mathf.Clamp01((float)(now - _groundStart) / _groundDuration);
        int frame = GroundFrame(progress, out bool lifting, out float phase);
        int perStrike = _count == 1 ? 8 : 4;
        for (int i = 0; i < _count; i++)
        {
            _cracks[i].transform.position = AtDepth(_centers[i]);
            if (_cracks[i].sprite != _fissureFrames[frame]) _cracks[i].sprite = _fissureFrames[frame];
            Scale(_cracks[i], 2f * _radius);
            for (int j = 0; j < perStrike; j++)
            {
                int index = i * perStrike + j;
                var chip = _stones[index] ??= Create(_looseEarthPrefab, "Loose Earth");
                float delay = (j * 3 % 8) * .05f;
                float t = lifting ? (phase - delay) / (1f - delay) : (phase - .15f - delay) / .42f;
                chip.enabled = t > 0f && t < 1f;
                if (!chip.enabled) continue;
                float angle = index * 2.4f + .7f;
                Vector2 direction = new(Mathf.Cos(angle), Mathf.Sin(angle));
                int root = (j * (8 / perStrike) + i) % RootContacts.Length;
                Vector2 origin = (Vector2)RootContacts[root] * (_radius / 48f);
                Vector2 offset = lifting ? origin + direction * (_radius * .11f * t)
                    : direction * (_radius * (.85f + .13f * t));
                offset.y += _radius * (lifting ? .92f : .48f) * t * (1f - t);
                chip.transform.position = AtDepth(_centers[i] + offset);
                chip.transform.rotation = Quaternion.Euler(0f, 0f, angle * 50f + t * 160f);
                Scale(chip, _radius * (lifting ? .082f : .06f) * (1f - t * .45f));
            }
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
