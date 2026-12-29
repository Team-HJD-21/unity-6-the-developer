using UnityEngine;

/// <summary>동기화된 공격 자세에 맞춰 메이지 지팡이의 발사 직전 효과를 그린다.</summary>
[System.Serializable]
internal sealed class GoblinMageCastVisual
{
    // 상수와 공통 식별자
    private static readonly int SingleShot = Animator.StringToHash("SingleShot");
    private static readonly int Attack = Animator.StringToHash("Attack");
    private static readonly int Idle = Animator.StringToHash("Idle");
    private static readonly int MoveX = Animator.StringToHash("MoveX");
    private static readonly int MoveY = Animator.StringToHash("MoveY");

    // 실행 중 참조와 상태
    private readonly Animator _animator;
    private readonly Transform _staff;
    private readonly Transform _staffFlash;
    private readonly SpriteRenderer[] _sparks;

    internal bool IsInitialized => _staff != null;

    // 생성자
    /// <summary>지팡이 충전 효과를 생성하고 공격 모션을 읽을 Animator를 연결한다.</summary>
    internal GoblinMageCastVisual(Animator animator, Transform prefab)
    {
        _animator = animator;
        _staff = Object.Instantiate(prefab, animator.transform, false);
        _staff.name = "Mage Staff Charge";
        _staffFlash = _staff.Find("Arcane Flash");
        _sparks = _staff.GetComponentsInChildren<SpriteRenderer>(true);
        Hide();
    }

    // 외부 호출과 상태 변경
    /// <summary>지팡이 충전 효과를 숨긴다.</summary>
    internal void Hide()
    {
        if (_staff != null) _staff.gameObject.SetActive(false);
    }

    /// <summary>마력 폭풍의 공중 자세와 지팡이 위치에 맞춰 충전 효과를 그린다.</summary>
    internal void DrawStorm(GoblinMageStormVisual pose)
    {
        float time = pose.Time;
        if (pose.Departure != null || time < .18f || time > 4.14f)
        {
            Hide();
            return;
        }
        _staff.gameObject.SetActive(true);
        _staff.localPosition = pose.Staff;
        float focus = Mathf.InverseLerp(.18f, 1.2f, time);
        float peak = Mathf.InverseLerp(3.2f, 3.8f, time);
        float flash = pose.Resting ? .24f * (1f - Mathf.InverseLerp(4f, 4.14f, time))
            : (.08f + .024f * Mathf.Sin(time * 11f)) * focus + .11f * peak;
        _staffFlash.localScale = Vector3.one * flash;
        for (int i = 0; i < _sparks.Length; i++)
        {
            var spark = _sparks[i];
            spark.enabled = time < 1.23f || time is > 3.12f and < 3.9f;
            if (!spark.enabled) continue;
            float t = Mathf.Repeat(time * 1.55f + i * .618f, 1f);
            float radius = (.12f + .035f * (i % 4)) * (1f - t);
            float angle = i * 2.4f + t * 2.2f;
            spark.transform.localPosition = new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius * .7f);
            spark.transform.localScale = Vector3.one * (.2f + .1f * (i % 2)) * Mathf.Sin(t * Mathf.PI);
        }
    }

    /// <summary>현재 공격 모션과 발사 시점에 맞춰 지팡이 끝의 빛을 조절한다.</summary>
    internal void DrawStaff(bool enraged = false, float fieldTime = 0f, Vector3 offset = default)
    {
        if (!_animator.isActiveAndEnabled || !_animator.isInitialized)
        {
            _staff.gameObject.SetActive(false);
            return;
        }

        var state = _animator.GetCurrentAnimatorStateInfo(0);
        bool single = state.shortNameHash == SingleShot;
        // 클립 시간으로 비교해 필드 정지와 Animator 재생 배율에 맞춘다.
        float time = state.normalizedTime * state.length;
        float release = single ? .315f : .54f;
        bool casting = single || state.shortNameHash == Attack;
        if (casting ? time >= release : !enraged || state.shortNameHash != Idle)
        {
            _staff.gameObject.SetActive(false);
            return;
        }

        _staff.gameObject.SetActive(true);
        float x = _animator.GetFloat(MoveX);
        float y = _animator.GetFloat(MoveY);
        _staff.localPosition = offset + (Vector3)(casting ? ChargeTip(x, y) : IdleTip(x, y));
        float progress = casting ? time / release : 0f;
        float flash = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(single ? .36f : .65f, .9f, progress));
        float pulse = enraged ? .036f + .013f * Mathf.Sin(fieldTime * 9f) : 0f;
        _staffFlash.localScale = Vector3.one * (pulse + (single ? .12f : .18f) * flash);
        for (int i = 0; i < _sparks.Length; i++)
        {
            var spark = _sparks[i];
            float t = (progress - (i % 3) * .09f) / .79f;
            spark.enabled = !single && t > 0f && t < 1f;
            if (!spark.enabled) continue;
            float angle = i * 2.4f + t * .9f;
            float distance = (.16f + .025f * (i % 3)) * (1f - t * t);
            spark.transform.localPosition = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
            spark.transform.localScale = Vector3.one * (.19f + .11f * (i % 2)) * Mathf.Sin(t * Mathf.PI);
        }
    }

    // 내부 처리
    /// <summary>대기 자세에서 바라보는 방향에 맞는 보석 위치를 구한다.</summary>
    private static Vector2 IdleTip(float x, float y)
    {
        // 대기 중에는 지팡이를 세운다. 이동 중 휘두르는 지팡이에는 고정된 빛을 표시하지 않는다.
        if (Mathf.Abs(x) > Mathf.Abs(y)) return new Vector2(Mathf.Sign(x) * .075f, .28f);
        return y > 0f ? new Vector2(.075f, .32f) : new Vector2(-.045f, .28f);
    }

    /// <summary>지팡이를 내밀기 전 충전 프레임에서 보석의 중심을 구한다.</summary>
    private static Vector2 ChargeTip(float x, float y)
    {
        if (Mathf.Abs(x) > Mathf.Abs(y)) return new Vector2(Mathf.Sign(x) * .135f, .205f);
        return y > 0f ? new Vector2(.06f, .325f) : new Vector2(-.05f, .055f);
    }
}
