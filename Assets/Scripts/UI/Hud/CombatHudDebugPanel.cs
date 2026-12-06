// 개인 메뉴가 열릴 때만 우측 디버그를 표시합니다. Auto는 해당 메뉴만 닫은 뒤 기존 HUD 명령 Port로 요청합니다.
// 다른 생존/전환 잠금과 Host 검증을 제거하지 않으며, 전장의 pause 정책을 바꾸지 않습니다.
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Application;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class CombatHudDebugPanel : MonoBehaviour
{
    public CombatHudStyle Style;
    public InitialStagePlayerHUD Stage;
    public CanvasGroup Panel, Toast;
    public RectTransform PanelRect;
    public Button Reset, Advance, Auto;
    public TMP_Text ToastLabel;
    private AppRoot _app;
    private WeatherDebugHud _weather;
    private MatchDayNightCycle _dayNightCycle;
    private readonly CombatHudTransition _panel = new();
    private float _nextSearch;
    private Coroutine _autoRequest;
    private AppPanelView _menuView;
    private readonly Vector3[] _menuCorners = new Vector3[4];

    private void OnEnable()
    {
        Reset.onClick.AddListener(ResetWeather); Advance.onClick.AddListener(AdvanceWeather); Auto.onClick.AddListener(Activate);
        Stage.AutoActivationFeedback += ShowToast;
        // 기존 제작 참조는 보존하되 별도 토스트는 더 이상 출력하지 않습니다.
        if (ToastLabel != null) ToastLabel.text = "";
        if (Toast != null) { Toast.alpha = 0; Toast.blocksRaycasts = Toast.interactable = false; }
    }
    private void LateUpdate()
    {
        if (Time.unscaledTime >= _nextSearch && (_app == null || (_weather == null && _dayNightCycle == null)))
        {
            _nextSearch = Time.unscaledTime + .5f;
            if (_app == null) _app = FindFirstObjectByType<AppRoot>();
            if (_weather == null)
                foreach (var source in FindObjectsByType<WeatherDebugHud>(FindObjectsSortMode.None))
                    if (source.gameObject.scene == gameObject.scene) { _weather = source; break; }
            // Stage_1은 기존 날씨 HUD 없이 공용 낮밤 컴포넌트만 제공합니다.
            if (_weather == null && _dayNightCycle == null)
                foreach (var cycle in FindObjectsByType<MatchDayNightCycle>(FindObjectsSortMode.None))
                    if (cycle.gameObject.scene == gameObject.scene) { _dayNightCycle = cycle; break; }
        }
        if (_weather != null) _weather.SuppressLegacyControls();
        bool appReady = _app != null && _app.IsInitialized;
        bool menu = !HudPresentationVisibility.IsSuppressed && Stage.HasFieldActor && appReady && _app.Screens.Top?.Kind == ScreenKind.Menu;
        bool covered = HudPresentationVisibility.IsSuppressed || !appReady || (_app.Screens.Top != null && _app.Screens.Top.Kind != ScreenKind.Menu);
        if (!Stage.HasFieldActor || covered) _panel.Snap(0);
        _panel.Set(menu ? 1 : 0, Style.SlideSeconds);
        float amount = _panel.Tick(Time.unscaledDeltaTime);
        Panel.alpha = amount; Panel.blocksRaycasts = Panel.interactable = menu;
        float outside = ((RectTransform)PanelRect.parent).rect.width * .5f + PanelRect.rect.width * .5f;
        float dock = menu || amount > .001f ? MenuSidePosition() : 492;
        PanelRect.anchoredPosition = new Vector2(Mathf.Lerp(outside, dock, amount), 0);
        Reset.interactable = Advance.interactable = _weather != null
            ? _weather.CanChangePhase
            : _dayNightCycle != null && _dayNightCycle.CanRestartCurrentPhase;
        Auto.interactable = menu && Stage.isActiveAndEnabled;
        if (Toast != null) Toast.alpha = 0;
    }
    private float MenuSidePosition()
    {
        if (_menuView == null)
            foreach (var view in FindObjectsByType<AppPanelView>(FindObjectsSortMode.None))
                if (view is not AppSettingsView && view.Panel != null) { _menuView = view; break; }
        if (_menuView == null) return 492;
        var parent = (RectTransform)PanelRect.parent;
        _menuView.Panel.GetWorldCorners(_menuCorners);
        float right = float.NegativeInfinity;
        foreach (var corner in _menuCorners) right = Mathf.Max(right, parent.InverseTransformPoint(corner).x);
        var canvas = GetComponentInParent<Canvas>();
        float gap = 12 / Mathf.Max(.001f, canvas != null ? canvas.rootCanvas.scaleFactor : 1);
        float half = PanelRect.rect.width * PanelRect.localScale.x * .5f;
        return Mathf.Min(right + gap + half, parent.rect.xMax - gap - half);
    }
    private void ResetWeather()
    {
        if (_weather != null)
        {
            if (!_weather.CanChangePhase) return;
            _weather.ResetTimerAndWeather();
        }
        else
        {
            if (_dayNightCycle == null || !_dayNightCycle.TryRestartCurrentPhase()) return;
            _dayNightCycle.GetComponent<Map.WeatherManager>()?.ChangeWeather();
        }
        GameAlerts.Show("구간 시간과 날씨를 초기화했습니다.", AlertTone.Success);
    }
    private void AdvanceWeather()
    {
        if (_weather != null)
        {
            if (!_weather.CanChangePhase) return;
            _weather.AdvanceDayNight();
        }
        else if (_dayNightCycle == null || !_dayNightCycle.TryAdvancePhase()) return;
        GameAlerts.Show("낮밤 전환을 요청했습니다.", AlertTone.Info);
    }
    private void Activate()
    {
        var menu = _app != null && _app.IsInitialized ? _app.Screens.Top : null;
        if (menu == null || menu.Kind != ScreenKind.Menu || !_app.Screens.Close(menu.Id)) return;
        if (_autoRequest != null) StopCoroutine(_autoRequest);
        _autoRequest = StartCoroutine(RequestAfterMenuClose());
    }
    private System.Collections.IEnumerator RequestAfterMenuClose()
    {
        // 입력 lease 해제의 로컬 actor 투영도 한 프레임 진행한 뒤 기존 검사를 그대로 통과시킵니다.
        yield return null;
        _autoRequest = null;
        if (Stage != null && Stage.HasFieldActor && _app != null && _app.IsInitialized && _app.Screens.Top == null) Stage.TryRequestAutoActivation();
    }
    private void ShowToast(string text)
    {
        // CU View가 이미 송출하는 최종 응답/실패와 대기 안내를 여기서 다시 복제하지 않습니다.
        if (text == "자동 활성화가 시작되었습니다." || text == "자동 활성화 요청이 거절되었습니다." ||
            text == "요청을 보낼 수 없거나 이미 처리 중입니다." || text == "자동 활성화를 요청했습니다.") return;
        GameAlerts.Show(text, key: "cu/auto/preflight");
    }
    private void OnDisable()
    {
        if (_autoRequest != null) { StopCoroutine(_autoRequest); _autoRequest = null; }
        if (Reset != null) Reset.onClick.RemoveListener(ResetWeather);
        if (Advance != null) Advance.onClick.RemoveListener(AdvanceWeather);
        if (Auto != null) Auto.onClick.RemoveListener(Activate);
        if (Stage != null) Stage.AutoActivationFeedback -= ShowToast;
        _panel.Snap(0);
        if (Panel != null) { Panel.alpha = 0; Panel.blocksRaycasts = false; }
        if (Toast != null) Toast.alpha = 0;
    }
}
