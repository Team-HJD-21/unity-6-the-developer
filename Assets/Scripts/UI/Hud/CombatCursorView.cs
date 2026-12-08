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
    private CombatHudSymbol _skillPointer;
    private Image _repairIcon;
    private CombatPrecisionScope _scopeMask;
    private RectTransform _scopeReadout;
    private readonly Image[] _rounds = new Image[PlayerPrecisionShotSkill.ShotLimit];
    public float Pulse { get; private set; }
    public void Shot(int precisionRounds = 0)
    {
        _shotAt = Time.unscaledTime;
        _finishingShot = precisionRounds == 1;
        if (precisionRounds > 0) _scopeShotAt = _shotAt;
    }

    public void Present(Vector2 screen, bool visible, int precisionRounds = 0, float scopeDiameter = 0f,
        bool allowFinishingPulse = false, CombatSkillPicker.PointerMode skillHint = CombatSkillPicker.PointerMode.None,
        float wheelPulse = 0, Sprite repairIcon = null, bool reduceMotion = false)
    {
        float now = Time.unscaledTime;
        float scopeShotAge = now - _scopeShotAt;
        bool finishing = allowFinishingPulse && _finishingShot && scopeShotAge < ScopeRecoilSeconds;
        bool scoped = precisionRounds > 0 || finishing;
        bool showSkill = !scoped && skillHint != CombatSkillPicker.PointerMode.None;
        if (!scoped)
        {
            _finishingShot = false;
            _scopeShotAt = float.NegativeInfinity;
        }
        gameObject.SetActive(visible || scoped || showSkill);
        Reticle.gameObject.SetActive(visible && !scoped && !showSkill);
        if (showSkill && _skillPointer == null) BuildSkillPointer();
        if (_skillPointer != null) _skillPointer.gameObject.SetActive(showSkill);
        bool showRepair = visible && !scoped && !showSkill && repairIcon != null;
        if (showRepair && _repairIcon == null)
        {
            _repairIcon = new GameObject("Spanner cursor cue", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            _repairIcon.rectTransform.SetParent(Reticle, false);
            _repairIcon.rectTransform.sizeDelta = new Vector2(24, 20);
            _repairIcon.preserveAspect = true;
            _repairIcon.raycastTarget = false;
        }
        if (_repairIcon != null)
        {
            _repairIcon.gameObject.SetActive(showRepair);
            _repairIcon.sprite = repairIcon;
            _repairIcon.rectTransform.anchoredPosition = new Vector2(screen.x + 35 > Screen.width ? -20 : 20, -12);
        }
        if (scoped && _scopeMask == null) BuildScope();
        if (_scopeMask != null)
        {
            if (scoped && !_scopeMask.gameObject.activeSelf) _scopeOpenedAt = now;
            _scopeMask.gameObject.SetActive(scoped);
        }
        if (!visible && !scoped && !showSkill) { _shotAt = float.NegativeInfinity; Pulse = 0; return; }

        if (_canvas == null) _canvas = GetComponent<Canvas>();
        Camera camera = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay ? _canvas.worldCamera : null;
        RectTransform root = (RectTransform)transform;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, camera, out var local))
        {
            Reticle.position = root.TransformPoint(local);
            if (showSkill) _skillPointer.rectTransform.position = Reticle.position;
        }
        if (showSkill)
        {
            _skillPointer.rectTransform.localScale = new Vector3(screen.x + 34 > Screen.width ? -1 : 1, 1, 1);
            _skillPointer.SetSkillPointer(skillHint, ShotColor, reduceMotion ? 0 : wheelPulse);
            _shotAt = float.NegativeInfinity;
            Pulse = 0;
            return;
        }

        Pulse = 1 - Mathf.SmoothStep(0, 1, (now - _shotAt) / PulseSeconds);
        Reticle.localScale = Vector3.one * (1 + (reduceMotion ? 0 : .22f * Pulse));
        Art.color = Color.Lerp(IdleColor, ShotColor, Pulse);
        if (!scoped) return;

        float kick = Mathf.SmoothStep(0f, 1f, scopeShotAge / ScopeKickSeconds);
        float settle = Mathf.SmoothStep(0f, 1f, (scopeShotAge - ScopeKickSeconds) / (ScopeRecoilSeconds - ScopeKickSeconds));
        float opening = Mathf.Clamp01((now - _scopeOpenedAt) / ScopeOpenSeconds);
        Vector2 center = _scopeMask.rectTransform.InverseTransformPoint(Reticle.position);
        _scopeMask.Present(center, scopeDiameter, kick * (1f - settle), opening, Pulse);
        float fade = finishing ? 1f - settle : 1f;
        _scopeMask.color = new Color(0f, 0f, 0f, CombatPrecisionScope.OutsideOpacity * fade);
        _scopeReadout.localPosition = center + new Vector2(0f, -23f);
        float hudFade = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.64f, 1f, opening)) * fade;
        Color loaded = Color.Lerp(new Color(.58f, .87f, .89f, .95f), ShotColor, Pulse);
        loaded.a *= hudFade;
        for (int i = 0; i < _rounds.Length; i++)
            _rounds[i].color = i < precisionRounds ? loaded : new Color(.18f, .29f, .31f, .78f * hudFade);
    }

    private void BuildSkillPointer()
    {
        _skillPointer = new GameObject("Skill pointer", typeof(RectTransform), typeof(CombatHudSymbol)).GetComponent<CombatHudSymbol>();
        _skillPointer.rectTransform.SetParent(transform, false);
        _skillPointer.rectTransform.pivot = Vector2.up;
        _skillPointer.rectTransform.sizeDelta = new Vector2(34, 30);
        _skillPointer.Symbol = CombatHudSymbol.Shape.SkillPointer;
        _skillPointer.color = IdleColor;
        _skillPointer.raycastTarget = false;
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

        _scopeReadout = new GameObject("Precision rounds", typeof(RectTransform)).GetComponent<RectTransform>();
        _scopeReadout.SetParent(maskRect, false);
        _scopeReadout.sizeDelta = Vector2.zero;
        for (int i = 0; i < _rounds.Length; i++)
        {
            var pip = new GameObject("Precision round", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            var rect = pip.rectTransform;
            rect.SetParent(_scopeReadout, false);
            rect.sizeDelta = new Vector2(6, 3);
            rect.anchoredPosition = new Vector2((i - 1) * 9, 0);
            rect.localRotation = Quaternion.Euler(0f, 0f, 15f);
            pip.raycastTarget = false;
            _rounds[i] = pip;
        }
    }

}
