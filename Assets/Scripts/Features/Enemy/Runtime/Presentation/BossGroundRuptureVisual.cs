using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 보스 네트워크 뷰가 타격을 알리면 예고한 지점에서 가시를 재생합니다.
/// 트렌트는 타격 순간 본체의 파편을 한 번 내보내고 뿌리 자국을 남깁니다. 슬라임 킹은 전용 점액을 사용합니다.
/// 피해와 충돌은 각 능력이 판정하며, 연출은 필드 시각에 맞춰 진행합니다.
/// </summary>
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
    // 가시별로 타격 시점의 가로·세로 배율을 보관해 후속 가시가 앞선 파동의 높이를 바꾸지 않게 합니다.
    private Vector2[] _scales;
    private int _next;
    private SlimeMidbossVisual _slimeVisual;
    private Stage1BossController _treant;
    private SpriteRenderer[] _groundScars;

    public bool IsConfigured => frames != null && frames.Length > 0 && renderers != null && renderers.Length > 0;

    // Unity 생명주기
    /// <summary>보스별 파편 연출을 연결하고 가시별 재생 시각과 위치, 크기를 기록할 공간을 준비합니다.</summary>
    private void Awake()
    {
        TryGetComponent(out _slimeVisual);
        TryGetComponent(out _treant);
        int count = renderers != null ? renderers.Length : 0;
        _startedAt = new double[count];
        _centers = new Vector3[count];
        _scales = new Vector2[count];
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
    /// <summary>예고가 끝난 위치에서 한 번만 파편을 뿌리고, 파동이 겹쳐도 이전 가시가 남도록 렌더러를 순환 사용합니다.</summary>
    /// <param name="center">피해 판정에 사용한 월드 중심입니다.</param>
    /// <param name="radius">예고와 같은 월드 반경입니다.</param>
    /// <param name="playImpact">가시가 솟는 순간에 파편 또는 점액을 함께 재생할지 정합니다.</param>
    /// <param name="raiseSpike">2페이즈 후속 파동에서 가시를 높이고 파편을 더 흩뿌릴지 정합니다.</param>
    public void Play(Vector2 center, float radius, bool playImpact = true, bool raiseSpike = false)
    {
        if (!IsConfigured || _startedAt == null) return;
        int slot = _next++ % renderers.Length;
        if (renderers[slot] == null) return;
        _startedAt[slot] = FieldSimulationTime.Seconds(this);
        _centers[slot] = new Vector3(center.x, center.y, transform.position.z);
        float scale = radius * 2f / spriteDiameter;
        _scales[slot] = Vector2.one * scale;
        if (_groundScars[slot] != null)
        {
            // 가시의 자식인 원형 자국은 부모의 세로 확대를 상쇄합니다. 같은 렌더러가 일반 가시로 돌아올 때도 복원합니다.
            float height = raiseSpike ? 1.18f : 1f;
            _scales[slot].y *= height;
            Transform scar = _groundScars[slot].transform;
            Vector3 size = scar.localScale;
            scar.localScale = new Vector3(size.x, size.x / height, size.z);
            DrawTreantSpike(slot, 0f);
        }
        else
        {
            renderers[slot].sprite = frames[0];
            renderers[slot].enabled = true;
        }
        Place(slot);
        if (!playImpact) return;
        // 트렌트는 가시마다 별도 파티클 시스템을 만들지 않고 본체의 월드 공간 파편을 공유합니다.
        if (_treant != null)
        {
            _treant.EmitSpikeDebris(center, raiseSpike);
            return;
        }
        if (impactParticles == null) return;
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

    /// <summary>타격 직후 뿌리 아래를 어둡게 눌러 솟는 가시를 드러내고, 흙먼지가 가라앉을 때 자국을 지웁니다.</summary>
    /// <param name="slot">같은 위치에 배치한 가시와 뿌리 자국의 공통 인덱스입니다.</param>
    /// <param name="elapsed">타격부터 흐른 필드 시간입니다. 단위는 초입니다.</param>
    private void DrawTreantSpike(int slot, float elapsed)
    {
        // 배열은 시트 02번부터 시작합니다. 05~13번은 20ms 간격이며 14~15번에서 흙먼지가 퍼집니다.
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
        // 예고 마지막 장의 밝은 색을 그대로 남기면 다음 파동의 위험 지점과 혼동할 수 있습니다.
        // 외곽선과 피벗은 그대로 두고 타격 순간의 짙은 그림자를 흙빛으로 풀어 줍니다.
        Color soil = Color.Lerp(new Color32(109, 76, 59, 255), new Color32(206, 173, 139, 153),
            Mathf.SmoothStep(0f, 1f, elapsed / .14f));
        soil.a *= 1f - Mathf.SmoothStep(0f, 1f, (elapsed - retract) / (cleared - retract));
        scar.color = soil;
    }

    /// <summary>보스의 이동과 확대를 상쇄하고 타격 시점의 가시 높이와 예고 중심을 유지합니다.</summary>
    /// <param name="slot">현재 가시의 월드 중심과 표시 배율을 보관한 인덱스입니다.</param>
    private void Place(int slot)
    {
        Transform visual = renderers[slot].transform;
        visual.SetPositionAndRotation(_centers[slot], Quaternion.identity);
        Vector3 parent = visual.parent != null ? visual.parent.lossyScale : Vector3.one;
        visual.localScale = new Vector3(_scales[slot].x / Mathf.Max(.0001f, Mathf.Abs(parent.x)),
            _scales[slot].y / Mathf.Max(.0001f, Mathf.Abs(parent.y)), 1f / Mathf.Max(.0001f, Mathf.Abs(parent.z)));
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
