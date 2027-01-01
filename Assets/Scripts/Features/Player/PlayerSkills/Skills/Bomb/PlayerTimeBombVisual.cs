using System.Collections;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;

/// <summary>시한폭탄의 타이머와 점멸을 표시하고 기존 폭발 애니메이션을 재생합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerTimeBombVisual : MonoBehaviour
{
    private const float ShockwaveSeconds = .18f;
    private static readonly Color ShockwaveColor = new(1f, .83f, .48f, .9f);

    [SerializeField] private SpriteRenderer _body;
    [SerializeField] private Animator _explosionAnimator;
    [Tooltip("기존 폭발 클립 전체의 보이는 최대 외곽 지름. 투명 여백을 제외한 스케일 1 기준입니다.")]
    [SerializeField, Min(.01f)] private float _explosionDiameterAtScaleOne = 11.521f;
    [Tooltip("피해 지름을 기준으로 한 화염 스프라이트의 크기 배율입니다.")]
    [SerializeField, Min(.01f)] private float _explosionSpriteScale = 1f;
    [SerializeField] private TMP_FontAsset _displayFont;
    [SerializeField] private Vector2 _displayOffset = new Vector2(0, .06f);
    [SerializeField] private Transform _displayAnchor;
    private TextMeshPro _countdown;
    private LineRenderer _shockwave;
    private Material _shockwaveMaterial;
    private bool _detonated;
    private static readonly int EffectState = Animator.StringToHash("Base Layer.effect");

    private void OnDestroy() => Destroy(_shockwaveMaterial);

    // 게스트에는 표시만 복사합니다. 폭발 판정, 물리 충돌, 체크포인트 등록은 호스트에서만 실행합니다.
    internal void CreateReplica(PlayerBomb owner, Vector3 point, float fuse, float radius, float duration)
    {
        if (_body == null || _explosionAnimator == null || _explosionAnimator.transform.parent != transform) return;
        var root = new GameObject("Confirmed bomb");
        FieldSimulationTime.BindSpawned(root, owner);
        root.transform.position = point;
        root.transform.localScale = transform.localScale;
        var art = root.AddComponent<PlayerTimeBombVisual>();
        art._body = root.AddComponent<SpriteRenderer>();
        art._body.sprite = _body.sprite;
        art._body.sharedMaterial = _body.sharedMaterial;
        art._body.sortingLayerID = _body.sortingLayerID;
        art._body.sortingOrder = _body.sortingOrder;
        art._explosionAnimator = Instantiate(_explosionAnimator, root.transform, false);
        art._explosionDiameterAtScaleOne = _explosionDiameterAtScaleOne;
        art._explosionSpriteScale = _explosionSpriteScale;
        art._displayFont = _displayFont;
        art._displayOffset = _displayOffset;
        art.StartCoroutine(art.PlayReplica(fuse, radius, duration));
    }

    private IEnumerator PlayReplica(float fuse, float radius, float duration)
    {
        double start = FieldSimulationTime.Seconds(this);
        BeginFuse(fuse, radius);
        while (FieldSimulationTime.Seconds(this) - start < fuse)
        {
            UpdateFuse((float)(FieldSimulationTime.Seconds(this) - start), fuse, radius);
            yield return null;
        }
        PlayExplosion(radius, duration);
        while (FieldSimulationTime.Seconds(this) - start < fuse + duration)
        {
            UpdateShockwave((float)(FieldSimulationTime.Seconds(this) - start) - fuse);
            yield return null;
        }
        Destroy(gameObject);
    }

    private void EnsureVisuals()
    {
        if (_body == null) _body = GetComponent<SpriteRenderer>();
        if (_countdown == null && _displayFont != null)
        {
            _countdown = new GameObject("Live Timer").AddComponent<TextMeshPro>();
            _countdown.transform.SetParent(_displayAnchor != null ? _displayAnchor : transform, false);
            _countdown.transform.localPosition = _displayOffset;
            _countdown.font = _displayFont;
            _countdown.rectTransform.sizeDelta = new Vector2(.27f, .13f);
            _countdown.enableAutoSizing = true;
            _countdown.fontSizeMin = .5f;
            _countdown.fontSizeMax = 2f;
            _countdown.alignment = TextAlignmentOptions.Center;
            _countdown.renderer.sortingOrder = 111;
        }
    }

    public void BeginFuse(float seconds, float radius)
    {
        EnsureVisuals();
        _detonated = false;
        if (_body != null) { _body.enabled = true; _body.color = Color.white; }
        if (_countdown != null) _countdown.gameObject.SetActive(true);
        if (_shockwave != null) _shockwave.enabled = false;
        if (_explosionAnimator != null && _explosionAnimator.gameObject != gameObject)
            _explosionAnimator.gameObject.SetActive(false);
        UpdateFuse(0, seconds, radius);
    }

    public void UpdateFuse(float elapsed, float seconds, float radius)
    {
        if (_detonated) return;
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(.01f, seconds));
        float wave = .5f + .5f * Mathf.Sin(elapsed * 2 * Mathf.PI * (2 + 6 * progress));
        Color warning = Color.Lerp(new Color(1, .65f, .15f), new Color(1, .2f, .08f), progress);
        if (_body != null) _body.color = Color.Lerp(Color.white, new Color(1, .55f, .45f), wave * progress * .65f);
        if (_countdown != null)
        {
            _countdown.SetText("{0:1}", Mathf.Max(0, seconds - elapsed));
            _countdown.color = Color.Lerp(warning * .65f, warning, wave);
        }
    }

    public void PlayExplosion(float radius, float seconds, bool showShockwave = true)
    {
        if (_detonated) return;
        EnsureVisuals();
        _detonated = true;
        if (_body != null) _body.enabled = false;
        if (_countdown != null) _countdown.gameObject.SetActive(false);
        if (_explosionAnimator == null || _explosionAnimator.runtimeAnimatorController == null) return;
        _explosionAnimator.gameObject.SetActive(true);
        _explosionAnimator.enabled = true;
        if (!_explosionAnimator.HasState(0, EffectState)) return;
        // 기존 폭발 클립만 재생해 대기 상태의 옛 폭탄 그림이 노출되지 않도록 합니다.
        _explosionAnimator.speed = 1;
        _explosionAnimator.Play(EffectState, 0, 0);
        _explosionAnimator.Update(0);
        ScaleExplosionSprite(radius);
        if (showShockwave) StartShockwave(radius);
        float clipSeconds = _explosionAnimator.GetCurrentAnimatorStateInfo(0).length;
        _explosionAnimator.speed = Mathf.Max(.01f, clipSeconds) / Mathf.Max(.01f, seconds);
    }

    private void StartShockwave(float radius)
    {
        if (_shockwave == null)
        {
            if (!_explosionAnimator.TryGetComponent(out SpriteRenderer sprite)) return;
            // 야간 조명에서도 피해 범위가 읽히도록 설치물의 발광 효과와 같은 셰이더를 사용합니다.
            var shader = Shader.Find("Sprites/Default");
            if (shader != null) _shockwaveMaterial = new Material(shader);
            _shockwave = PlayerFieldLineFactory.Line("Explosion Shockwave",
                _shockwaveMaterial != null ? _shockwaveMaterial : sprite.sharedMaterial, 1f, ShockwaveColor, transform);
            _shockwave.alignment = LineAlignment.TransformZ;
            _shockwave.sortingLayerID = sprite.sortingLayerID;
            _shockwave.sortingOrder = sprite.sortingOrder - 1;
        }

        // 첫 섬광이 작을 때도 피해가 적용되는 순간에 전체 반경을 표시합니다.
        PlayerFieldLineFactory.Circle(_shockwave, transform.position, Mathf.Max(.01f, radius), 64);
        UpdateShockwave(0f);
    }

    internal void UpdateShockwave(float elapsed)
    {
        if (_shockwave == null) return;
        float remaining = 1f - Mathf.Clamp01(elapsed / ShockwaveSeconds);
        _shockwave.enabled = remaining > 0f;
        Color color = ShockwaveColor;
        color.a *= remaining * remaining;
        _shockwave.startColor = _shockwave.endColor = color;
        _shockwave.widthMultiplier = Mathf.Lerp(.08f, .28f, remaining);
    }

    private void ScaleExplosionSprite(float radius)
    {
        Transform effect = _explosionAnimator.transform;
        Vector3 parentScale = effect.parent != null ? effect.parent.lossyScale : Vector3.one;
        float diameter = Mathf.Max(.01f, radius) * 2f * _explosionSpriteScale;
        float referenceDiameter = Mathf.Max(.01f, _explosionDiameterAtScaleOne);

        // 제작한 월드 기준 화염 크기를 유지하도록 폭탄 본체의 스케일을 상쇄합니다.
        effect.localScale = new Vector3(
            diameter / (referenceDiameter * Mathf.Max(.0001f, Mathf.Abs(parentScale.x))),
            diameter / (referenceDiameter * Mathf.Max(.0001f, Mathf.Abs(parentScale.y))),
            effect.localScale.z);
    }
}
