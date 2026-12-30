using UnityEngine;

/// <summary>광폭화와 마력 폭풍 동안 본체 그림만 교체하고 루트와 충돌 위치를 유지한다.</summary>
internal sealed class GoblinMageEnrageVisual
{
    private static readonly int HitFlash = Shader.PropertyToID("_HitFlash");

    // 실행 중 참조와 상태
    private readonly SpriteRenderer _body;
    private readonly SpriteRenderer _liftedBody;
    private readonly SpriteRenderer _departure;
    private readonly Transform _shadow;
    private readonly Vector3 _shadowScale;
    private readonly MaterialPropertyBlock _properties = new();
    private readonly SpriteRenderer[] _sparks;
    private readonly Transform _root;
    private Vector3 _lastPosition;
    private Vector3 _blinkOrigin;
    private float _blinkTime = float.NegativeInfinity;
    private static readonly Color Violet = new Color32(156, 55, 255, 255);
    private static readonly Color Lilac = new Color32(245, 191, 255, 255);

    // 생성자
    /// <summary>광폭화와 순간이동 연출에 사용할 본체와 잔상, 불씨를 준비한다.</summary>
    internal GoblinMageEnrageVisual(SpriteRenderer body, Transform prefab)
    {
        _body = body;
        _lastPosition = body.transform.position;
        _root = Object.Instantiate(prefab, body.transform, false);
        _root.name = "Mage Enrage";
        _liftedBody = _root.Find("Mage Lift").GetComponent<SpriteRenderer>();
        _departure = _root.Find("Mage Blink Departure").GetComponent<SpriteRenderer>();
        _sparks = _root.Find("Embers").GetComponentsInChildren<SpriteRenderer>(true);
        _shadow = body.transform.Find("Shadow");
        if (_shadow != null) _shadowScale = _shadow.localScale;
    }

    // 광폭화와 마력 폭풍 표시
    /// <summary>광폭화 연출을 숨기고 본체 표시를 복구한다.</summary>
    internal void Hide()
    {
        if (_root == null || !_root.gameObject.activeSelf) return;
        ReleaseBody();
        _blinkTime = float.NegativeInfinity;
        _root.gameObject.SetActive(false);
    }

    /// <summary>공중 자세를 해제하고 기존 본체와 그림자를 되돌린다.</summary>
    private void ReleaseBody()
    {
        if (!_liftedBody.enabled) return;
        _body.forceRenderingOff = false;
        _liftedBody.enabled = false;
        _departure.enabled = false;
        if (_shadow != null) _shadow.localScale = _shadowScale;
    }

    /// <summary>광폭화 전환과 순간이동, 마력 폭풍의 진행도에 맞춰 본체와 불씨를 표시한다.</summary>
    internal Vector3 Draw(float elapsed, float now, GoblinMageStormVisual pose)
    {
        if (!_body.enabled || _body.sprite == null)
        {
            Hide();
            return Vector3.zero;
        }
        Vector3 positionNow = _body.transform.position;
        if (!_root.gameObject.activeSelf)
            _root.gameObject.SetActive(true);
        else if (elapsed >= (float)GoblinMageBossAbility.TransitionDuration &&
                 (positionNow - _lastPosition).sqrMagnitude > 9f)
        {
            // 동기화된 순간이동 전후 위치에 기존 불씨를 나눠 뿌린다.
            _blinkOrigin = _lastPosition;
            _blinkTime = now;
        }
        _lastPosition = positionNow;
        float blink = Mathf.Clamp01((now - _blinkTime) / .3f);
        const float burst = (float)GoblinMageBossAbility.BurstTime;
        float charge = Mathf.Clamp01(elapsed / burst);
        float wave = Mathf.Clamp01((elapsed - burst) / .42f);
        Vector3 offset = Vector3.zero;
        if (wave < 1f || pose.Body != null)
        {
            offset.x = Mathf.Sin(elapsed * 95f) * .005f * charge * (1f - wave);
            offset.y = .029f * Mathf.Sin(Mathf.PI * wave);
            _liftedBody.transform.localPosition = offset;
            _liftedBody.sprite = pose.Body != null ? pose.Body : _body.sprite;
            _liftedBody.sortingOrder = _body.sortingOrder;
            _liftedBody.flipX = pose.Body == null && _body.flipX;
            _liftedBody.flipY = pose.Body == null && _body.flipY;
            _body.GetPropertyBlock(_properties);
            float flash = Mathf.Clamp01(1f - Mathf.Abs(elapsed - burst) / .095f);
            _properties.SetFloat(HitFlash, Mathf.Max(_properties.GetFloat(HitFlash), flash * .34f));
            _liftedBody.SetPropertyBlock(_properties);
            _liftedBody.color = Color.Lerp(_body.color, Violet, flash * .7f);
            _liftedBody.enabled = true;
            _body.forceRenderingOff = true;
            if (_shadow != null) _shadow.localScale = _shadowScale * (1f - .21f * pose.Lift);
            _departure.enabled = pose.Departure != null;
            if (_departure.enabled)
            {
                _departure.sprite = pose.Departure;
                _departure.sortingOrder = _body.sortingOrder;
                _departure.transform.position = pose.Origin;
            }
        }
        else ReleaseBody();

        for (int i = 0; i < _sparks.Length; i++)
        {
            var mote = _sparks[i];
            float angle = i * 2.4f;
            float size;
            Vector3 position;
            if (wave < 1f)
            {
                float radius = elapsed < burst
                    ? (.21f + .025f * (i % 4)) * (1f - charge * charge)
                    : (.24f + .031f * (i % 4)) * (1f - Mathf.Pow(1f - wave, 3f));
                angle += charge * 1.4f + wave * .35f + .23f * Mathf.Sin(i * 8f);
                position = new Vector3(Mathf.Cos(angle) * radius, .14f + Mathf.Sin(angle) * radius * .8f);
                size = Mathf.Min(1f, charge * 4f) * (1f - wave) * (elapsed < burst ? .27f : .52f);
                mote.color = Color.Lerp(Violet, Color.white, charge * (1f - wave));
            }
            else if (blink < 1f)
            {
                Vector3 origin = i % 2 == 0 ? _blinkOrigin : positionNow;
                float radius = .16f * (1f - (1f - blink) * (1f - blink));
                position = _root.InverseTransformPoint(origin) +
                    new Vector3(Mathf.Cos(angle) * radius, .14f + Mathf.Sin(angle) * radius);
                size = .4f * (1f - blink);
                mote.color = Color.Lerp(Lilac, Violet, blink);
            }
            else if (pose.Resting)
            {
                float t = pose.Impact;
                float distance = (.12f + i % 5 * .05f) * t;
                position = (Vector3)pose.Staff + new Vector3(Mathf.Cos(angle) * distance,
                    Mathf.Sin(angle) * distance * .35f + Mathf.Sin(t * Mathf.PI) * (.05f + .04f * (i % 4)));
                size = .38f * (1f - t);
                mote.color = Color.Lerp(Color.white, Violet, t);
            }
            else
            {
                // 각 입자의 위상을 필드 시각에서 계산해 일시 정지 중에도 형태를 유지한다.
                float t = Mathf.Repeat(now * (1.6f + i % 3 * .28f) + i * .618f, 1f);
                float side = i % 2 == 0 ? -1f : 1f;
                position = new Vector3(side * (.09f + .035f * Mathf.Sin(angle + t * 4f)), .02f + t * .27f);
                size = (.19f + i % 3 * .06f) * Mathf.Sin(Mathf.PI * t);
                mote.color = Color.Lerp(Lilac, Violet, t * t);
            }
            mote.sortingOrder = _body.sortingOrder + (i % 3 == 0 ? -1 : 2);
            mote.transform.localPosition = position;
            mote.transform.localScale = Vector3.one * size;
        }
        return offset;
    }
}
