using System;
using TeamHJD.Game.Bootstrap;
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;

/// <summary>첫 필드 암전, 안내, HUD 스캔을 이어서 재생합니다. 보스는 안내와 스캔을 재사용합니다.</summary>
[DefaultExecutionOrder(900)]
public sealed class CombatHudIntro : MonoBehaviour
{
    public CanvasGroup Group;
    public Mask RevealMask;
    public Image MaskGraphic, ScanGraphic;
    public Material MaterialTemplate;
    public PlayerSkillHud SkillHud;
    public InitialStagePlayerHUD Stage;
    public FieldEntryAnnouncement AnnouncementPrefab;
    [Min(0)] public float MessageFadeSeconds = .22f;
    [Min(0)] public float MessageHoldSeconds = 3f;
    [Min(.1f)] public float MessageEraseSeconds = .45f;
    [Min(0)] public float BlackHoldSeconds = .08f;
    [Min(.01f)] public float BlackRevealSeconds = .42f;
    [Min(.1f)] public float Duration = .6f;
    public bool Completed { get; private set; }
    public float Progress { get; private set; }
    private Material _maskMaterial, _scanMaterial;
    private AppRoot _app;
    private float _elapsed;
    private bool _started;
    private bool _battleReplay;
    private float _replayStartedAt;
    private sealed class Entry
    {
        public int Users;
        public float Start = -1;
        public bool CoveredByApp;
    }
    private static readonly Dictionary<int, Entry> Entries = new();
    private Entry _entry;
    private int _scene;
    private FieldEntryAnnouncement _announcement;
    private IDisposable _backdropInput;
    public float AnnouncementSeconds => MessageFadeSeconds + MessageHoldSeconds + MessageEraseSeconds;
    /// <summary>Core가 이미 잠근 보스전 준비 중에도 동일한 문구·스캔 순서를 명시 재생합니다.</summary>
    public void ReplayForBattle(string message)
    {
        ClearBackdrop();
        _battleReplay = true; _replayStartedAt = Time.unscaledTime;
        _started = true; _elapsed = 0; Completed = false;
        Group.alpha = 0; Group.blocksRaycasts = Group.interactable = false;
        MaskGraphic.enabled = RevealMask.enabled = true; ScanGraphic.enabled = false; SetProgress(0);
        if (_announcement != null) { _announcement.SetMessage(message); _announcement.Render(0, MessageFadeSeconds, MessageHoldSeconds, MessageEraseSeconds); }
    }
    public void CancelBattleReplay()
    {
        if (!_battleReplay) return;
        CompleteEntry();
    }

    /// <summary>별도 도입 연출이 있는 씬에서는 전장 진입 문구와 스캔을 생략합니다.</summary>
    internal void CompleteEntry()
    {
        ClearBackdrop();
        _battleReplay = false; Completed = true; SetProgress(1);
        Group.alpha = 1; Group.blocksRaycasts = Group.interactable = true;
        RevealMask.enabled = MaskGraphic.enabled = ScanGraphic.enabled = false;
        if (_announcement != null) _announcement.HideMessage();
    }
    private void Awake()
    {
        _scene = gameObject.scene.handle;
        if (!Entries.TryGetValue(_scene, out _entry)) Entries.Add(_scene, _entry = new Entry());
        _entry.Users++;
        _app = FindFirstObjectByType<AppRoot>();
        if (_app?.IsSceneCoverVisible == true) _entry.CoveredByApp = true;
        if (AnnouncementPrefab != null)
        {
            _announcement = Instantiate(AnnouncementPrefab);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_announcement.gameObject, gameObject.scene);
        }
        _maskMaterial = new Material(MaterialTemplate); _scanMaterial = new Material(MaterialTemplate);
        _maskMaterial.SetFloat("_ScanOnly", 0); _scanMaterial.SetFloat("_ScanOnly", 1);
        MaskGraphic.material = _maskMaterial; ScanGraphic.material = _scanMaterial;
        Group.alpha = 0; Group.blocksRaycasts = Group.interactable = false;
        MaskGraphic.enabled = RevealMask.enabled = true; ScanGraphic.enabled = false;
        SetProgress(0);
    }
    private void LateUpdate()
    {
        if (Completed) return;
        if (_app == null) _app = FindFirstObjectByType<AppRoot>();
        // 공용 화면에서 넘어온 첫 진입은 문구와 HUD 스캔만 이어서 재생합니다.
        if (!_started && _app?.IsSceneCoverVisible == true) _entry.CoveredByApp = true;
        bool field = SkillHud != null ? SkillHud.IsFieldVisible : Stage != null && Stage.HasFieldActor;
        bool ready = field && (_battleReplay || _app == null || (_app.IsInitialized && !_app.LocalInput.IsBlocked));
        if (!field)
        {
            // 안내 Canvas는 HUD 밖에 있다. 첫 출격 전 대기는 유지하고, 도중 귀환한 안내는 소비한다.
            if (_started && !_battleReplay)
            {
                CompleteEntry();
                return;
            }
            ClearBackdrop();
            if (_announcement != null) _announcement.HideMessage();
            _elapsed = 0; _started = false; Group.alpha = 0; ScanGraphic.enabled = false; SetProgress(0); return;
        }
        if (!_started)
        {
            if (!ready)
            {
                _announcement?.SetBackdropOpacity(!_entry.CoveredByApp && _app?.GameFlow?.IsTransitioning == true ? 1 : 0);
                return;
            }
            _started = true;
            if (_entry.Start < 0) _entry.Start = Time.unscaledTime;
        }
        _elapsed = Mathf.Max(0, Time.unscaledTime - (_battleReplay ? _replayStartedAt : _entry.Start));
        if (_announcement != null)
        {
            if (!_battleReplay && !_entry.CoveredByApp)
            {
                float alpha = 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01((_elapsed - BlackHoldSeconds) / BlackRevealSeconds));
                if (_announcement.Backdrop != null && alpha > .001f)
                {
                    _announcement.SetBackdropOpacity(alpha);
                    if (_backdropInput == null && _app != null && _app.IsInitialized)
                        _backdropInput = _app.LocalInput.Acquire("FieldEntryBackdrop");
                }
                else ClearBackdrop();
            }
            _announcement.Render(_elapsed, MessageFadeSeconds, MessageHoldSeconds, MessageEraseSeconds);
        }
        if (_elapsed < AnnouncementSeconds) { Group.alpha = 0; return; }
        ScanGraphic.enabled = true;
        SetProgress(Mathf.Clamp01((_elapsed - AnnouncementSeconds) / Duration));
        Group.alpha = Mathf.Lerp(.45f, 1, CombatHudMotion.Sigmoid(Progress));
        if (Progress < 1) return;
        Completed = true; _battleReplay = false; Group.alpha = 1; Group.blocksRaycasts = Group.interactable = true;
        RevealMask.enabled = MaskGraphic.enabled = ScanGraphic.enabled = false;
    }
    private void ClearBackdrop()
    {
        if (_announcement != null) _announcement.SetBackdropOpacity(0);
        _backdropInput?.Dispose();
        _backdropInput = null;
    }

    private void OnDisable()
    {
        if (_started && !Completed && !_battleReplay && Group != null && RevealMask != null && MaskGraphic != null &&
            ScanGraphic != null && _maskMaterial != null && _scanMaterial != null)
        {
            CompleteEntry();
            return;
        }
        ClearBackdrop();
        if (_announcement != null) _announcement.HideMessage();
    }

    private void SetProgress(float progress)
    {
        Progress = progress;
        _maskMaterial.SetFloat("_Reveal", progress); _scanMaterial.SetFloat("_Reveal", progress);
        if (MaskGraphic.enabled && MaskGraphic.materialForRendering != null) MaskGraphic.materialForRendering.SetFloat("_Reveal", progress);
        if (ScanGraphic.enabled && ScanGraphic.materialForRendering != null)
        { ScanGraphic.materialForRendering.SetFloat("_Reveal", progress); ScanGraphic.materialForRendering.SetFloat("_ScanOnly", 1); }
    }
    private void OnDestroy()
    {
        ClearBackdrop();
        if (_entry != null && --_entry.Users == 0) Entries.Remove(_scene);
        if (_announcement != null) Destroy(_announcement.gameObject);
        if (_maskMaterial != null) Destroy(_maskMaterial);
        if (_scanMaterial != null) Destroy(_scanMaterial);
    }
}
