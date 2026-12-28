using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>예고가 끝난 월드 위치에서 가시 프레임을 재생한다. 피해와 충돌은 처리하지 않는다.</summary>
public sealed class BossGroundRuptureVisual : MonoBehaviour
{
    // Inspector 설정과 제작 참조
    [Header("가시 연출")]
    [SerializeField] private Sprite[] frames;
    [SerializeField] private SpriteRenderer[] renderers;
    [SerializeField] private SpriteRenderer extraSpikePrefab;
    [SerializeField] private ParticleSystem impactParticles;
    [SerializeField, Min(1f)] private float framesPerSecond = 24f;
    [Tooltip("스프라이트 원본에서 가장 넓은 가시 영역의 지름이다. 투명 여백은 제외한다.")]
    [SerializeField, Min(.01f)] private float spriteDiameter = 1.73f;

    // 실행 중 참조와 상태
    private double[] _startedAt;
    private Vector3[] _centers;
    private float[] _scales;
    private int _next;
    private SlimeMidbossVisual _slimeVisual;
    private SpriteRenderer[] _groundScars;

    public bool IsConfigured => frames != null && frames.Length > 0 && renderers != null && renderers.Length > 0;

    // Unity 생명주기
    /// <summary>가시 렌더러마다 재생 시각과 위치, 크기를 기록할 공간을 준비한다.</summary>
    private void Awake()
    {
        TryGetComponent(out _slimeVisual);
        int count = renderers != null ? renderers.Length : 0;
        _startedAt = new double[count];
        _centers = new Vector3[count];
        _scales = new float[count];
        _groundScars = new SpriteRenderer[count];
        for (int i = 0; i < count; i++)
            _groundScars[i] = FindGroundScar(renderers[i]);
        Clear();
    }

    /// <summary>가시 아래에 남길 뿌리 자국의 렌더러를 찾는다.</summary>
    private static SpriteRenderer FindGroundScar(SpriteRenderer spike)
    {
        var scar = spike != null ? spike.transform.Find("Root Scar") : null;
        return scar != null ? scar.GetComponent<SpriteRenderer>() : null;
    }

    // 외부 호출과 상태 변경
    /// <summary>연속 원이 겹쳐도 이전 가시를 유지하도록 연결된 렌더러를 순환 사용한다.</summary>
    public void Play(Vector2 center, float radius, bool playImpact = true)
    {
        if (!IsConfigured || _startedAt == null) return;
        int slot = _next++ % renderers.Length;
        if (renderers[slot] == null) return;
        _startedAt[slot] = FieldSimulationTime.Seconds(this);
        _centers[slot] = new Vector3(center.x, center.y, transform.position.z);
        _scales[slot] = radius * 2f / spriteDiameter;
        if (_groundScars[slot] != null)
        {
            DrawTreantSpike(slot, 0f);
        }
        else
        {
            renderers[slot].sprite = frames[0];
            renderers[slot].enabled = true;
        }
        Place(slot);
        if (!playImpact || impactParticles == null) return;
        if (_slimeVisual != null)
            _slimeVisual.SplashOnRupture(impactParticles, _centers[slot], radius);
        else
            impactParticles.Play();
    }

    // 가시 배치와 재생
    /// <summary>동시에 솟을 가시 수에 맞춰 부족한 렌더러와 재생 공간을 늘린다.</summary>
    public void EnsureCapacity(int count)
    {
        if (!IsConfigured || _startedAt == null || count <= renderers.Length ||
            renderers[0] == null || extraSpikePrefab == null)
            return;

        var parent = renderers[0].transform.parent;
        int previousCount = renderers.Length;
        Array.Resize(ref renderers, count);
        Array.Resize(ref _startedAt, count);
        Array.Resize(ref _centers, count);
        Array.Resize(ref _scales, count);
        Array.Resize(ref _groundScars, count);
        for (int i = previousCount; i < count; i++)
        {
            var spike = Instantiate(extraSpikePrefab, parent, false);
            spike.name = "Ground Spike";
            renderers[i] = spike;
            _groundScars[i] = FindGroundScar(spike);
        }
        _next = 0;
    }

    /// <summary>각 가시의 경과 시간에 따라 파열 프레임과 위치를 갱신한다.</summary>
    private void LateUpdate()
    {
        if (_startedAt == null || !FieldSimulationTime.CanAdvance(this)) return;
        double now = FieldSimulationTime.Seconds(this);
        for (int i = 0; i < renderers.Length; i++)
        {
            var visual = renderers[i];
            if (visual == null) continue;
            if (_groundScars[i] != null)
            {
                if (!_groundScars[i].enabled) continue;
                DrawTreantSpike(i, Mathf.Max(0f, (float)(now - _startedAt[i])));
                Place(i);
                continue;
            }
            if (!visual.enabled) continue;
            int frame = Mathf.Max(0, (int)((now - _startedAt[i]) * framesPerSecond));
            if (frame >= frames.Length) { visual.enabled = false; continue; }
            visual.sprite = frames[frame];
            Place(i);
        }
    }

    /// <summary>트렌트 가시가 솟고 흙먼지가 가라앉는 구간에 맞춰 프레임을 선택한다.</summary>
    private void DrawTreantSpike(int slot, float elapsed)
    {
        // 배열은 시트 02번부터 시작한다. 05~13번은 20ms 간격, 14~15번은 흙먼지가 퍼지는 구간이다.
        const float peak = .18f, retract = .26f, buried = .50f, cleared = .72f;
        var spike = renderers[slot];
        spike.enabled = elapsed < buried;
        if (spike.enabled)
        {
            float frame = elapsed < peak ? 3f + elapsed * 50f
                : elapsed < retract ? 12f + (elapsed - peak) * 25f
                : Mathf.Lerp(14f, 21f, (elapsed - retract) / (buried - retract));
            spike.sprite = frames[Mathf.Min(Mathf.FloorToInt(frame), frames.Length - 1)];
        }
        var scar = _groundScars[slot];
        scar.enabled = elapsed < cleared;
        float opacity = Mathf.SmoothStep(1f, .6f, elapsed / .14f);
        opacity *= 1f - Mathf.SmoothStep(0f, 1f, (elapsed - retract) / (cleared - retract));
        scar.color = new Color(1f, 1f, 1f, opacity);
    }

    /// <summary>보스의 이동·확대와 분리해 예고한 위치와 지름을 유지한다.</summary>
    private void Place(int slot)
    {
        Transform visual = renderers[slot].transform;
        visual.SetPositionAndRotation(_centers[slot], Quaternion.identity);
        Vector3 parent = visual.parent != null ? visual.parent.lossyScale : Vector3.one;
        visual.localScale = new Vector3(_scales[slot] / Mathf.Max(.0001f, Mathf.Abs(parent.x)),
            _scales[slot] / Mathf.Max(.0001f, Mathf.Abs(parent.y)), 1f / Mathf.Max(.0001f, Mathf.Abs(parent.z)));
    }

    // 파열 연출 정리
    /// <summary>진행 중인 가시와 뿌리 자국을 모두 지운다.</summary>
    public void Clear()
    {
        if (impactParticles != null)
            impactParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        if (renderers == null) return;
        foreach (var visual in renderers)
            if (visual != null) visual.enabled = false;
        if (_groundScars != null)
            foreach (var scar in _groundScars)
                if (scar != null) scar.enabled = false;
        _next = 0;
    }

    /// <summary>비활성화할 때 남은 파열 연출을 정리한다.</summary>
    private void OnDisable() => Clear();
}
