using UnityEngine;
using UnityEngine.UI;

/// <summary>레이캐스트하지 않는 별도 로컬 커서 Canvas입니다. HUD 마스크와 배율에 종속되지 않습니다.</summary>
public sealed class CombatCursorView : MonoBehaviour
{
    public RectTransform Reticle;
    public RawImage Art;
    public Color IdleColor = new(.933f, .918f, .859f, 1);
    public Color ShotColor = new(.839f, .749f, .486f, 1);
    [Min(.01f)] public float PulseSeconds = .16f;
    private const float ScopeKickSeconds = .04f;
    private const float ScopeRecoilSeconds = .2f;
    private const float ScopeOpenSeconds = .32f;
    private float _shotAt = float.NegativeInfinity;
    private float _scopeShotAt = float.NegativeInfinity;
    private float _scopeOpenedAt;
    private bool _finishingShot;
    private Canvas _canvas;
    private CombatPrecisionScope _scopeMask;
    private RawImage _scope;
    private Texture2D _ring;
    private readonly Image[] _rounds = new Image[PlayerPrecisionShotSkill.ShotLimit];
    public float Pulse { get; private set; }
    public void Shot(int precisionRounds = 0)
    {
        _shotAt = Time.unscaledTime;
        _finishingShot = precisionRounds == 1;
        if (precisionRounds > 0) _scopeShotAt = _shotAt;
    }

    public void Present(Vector2 screen, bool visible, int precisionRounds = 0, float precisionDiameter = 64f,
        float scopeDiameter = 0f, bool allowFinishingPulse = false)
    {
        float now = Time.unscaledTime;
        float scopeShotAge = now - _scopeShotAt;
        bool finishing = allowFinishingPulse && _finishingShot && scopeShotAge < ScopeRecoilSeconds;
        bool scoped = precisionRounds > 0 || finishing;
        if (!scoped)
        {
            _finishingShot = false;
            _scopeShotAt = float.NegativeInfinity;
        }
        gameObject.SetActive(visible || scoped);
        Reticle.gameObject.SetActive(visible);
        if (scoped && _scopeMask == null) BuildScope();
        if (_scopeMask != null)
        {
            if (scoped && !_scopeMask.gameObject.activeSelf) _scopeOpenedAt = now;
            _scopeMask.gameObject.SetActive(scoped);
            _scope.gameObject.SetActive(scoped);
        }
        if (!visible && !scoped) { _shotAt = float.NegativeInfinity; Pulse = 0; return; }

        if (_canvas == null) _canvas = GetComponent<Canvas>();
        Camera camera = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
        RectTransform root = (RectTransform)transform;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, camera, out var local))
            Reticle.position = root.TransformPoint(local);

        Pulse = 1 - Mathf.SmoothStep(0, 1, (now - _shotAt) / PulseSeconds);
        Reticle.localScale = Vector3.one * (1 + .22f * Pulse);
        Art.color = Color.Lerp(IdleColor, ShotColor, Pulse);
        if (!scoped) return;

        float kick = Mathf.SmoothStep(0f, 1f, scopeShotAge / ScopeKickSeconds);
        float settle = Mathf.SmoothStep(0f, 1f, (scopeShotAge - ScopeKickSeconds) / (ScopeRecoilSeconds - ScopeKickSeconds));
        float opening = Mathf.Clamp01((now - _scopeOpenedAt) / ScopeOpenSeconds);
        _scopeMask.Present(_scopeMask.rectTransform.InverseTransformPoint(Reticle.position),
            scopeDiameter, kick * (1f - settle), opening);
        float fade = finishing ? 1f - settle : 1f;
        _scopeMask.color = new Color(0f, 0f, 0f, CombatPrecisionScope.OutsideOpacity * fade);
        _scope.rectTransform.sizeDelta = Vector2.one * precisionDiameter;
        float hudFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.64f, 1f, opening)) * fade;
        Color ring = Color.Lerp(new Color(.58f, .83f, .84f, .78f), ShotColor, Pulse);
        ring.a *= hudFade;
        _scope.color = ring;
        for (int i = 0; i < _rounds.Length; i++)
            _rounds[i].color = i < precisionRounds ? ring : new Color(.12f, .21f, .25f, .85f * hudFade);
    }

    private void BuildScope()
    {
        _scopeMask = new GameObject("Precision scope mask", typeof(RectTransform), typeof(CombatPrecisionScope)).GetComponent<CombatPrecisionScope>();
        var maskRect = _scopeMask.rectTransform;
        maskRect.SetParent(transform, false);
        maskRect.SetAsFirstSibling();
        maskRect.anchorMin = Vector2.zero;
        maskRect.anchorMax = Vector2.one;
        maskRect.offsetMin = maskRect.offsetMax = Vector2.zero;
        _scopeMask.raycastTarget = false;
        _scopeMask.gameObject.SetActive(false);

        const int size = 64;
        _ring = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "Precision aim ring" };
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float distance = new Vector2(x + .5f - size * .5f, y + .5f - size * .5f).magnitude;
            byte alpha = (byte)(255 * Mathf.Clamp01(1.55f - Mathf.Abs(distance - 30f)));
            pixels[y * size + x] = new Color32(255, 255, 255, alpha);
        }
        _ring.SetPixels32(pixels);
        _ring.Apply(false, true);
        _scope = new GameObject("Precision aim ring", typeof(RectTransform), typeof(RawImage)).GetComponent<RawImage>();
        _scope.rectTransform.SetParent(Reticle, false);
        _scope.raycastTarget = false;
        _scope.texture = _ring;
        for (int i = 0; i < _rounds.Length; i++)
        {
            var pip = new GameObject("Precision round", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var rect = pip.rectTransform;
            rect.SetParent(_scope.rectTransform, false);
            rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0f);
            rect.sizeDelta = new Vector2(7, 4);
            rect.anchoredPosition = new Vector2((i - 1) * 10, -7);
            pip.raycastTarget = false;
            _rounds[i] = pip;
        }
    }

    private void OnDestroy()
    {
        if (_ring != null) Destroy(_ring);
    }
}
