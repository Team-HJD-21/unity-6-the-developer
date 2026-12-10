using System.Collections;
using Map;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>기존 HUD의 Field Debug 명령을 공용 설정창에 제공합니다.</summary>
public sealed class CombatHudDebugPanel : MonoBehaviour, IFieldSettingsDebugActions
{
    // 기존 HUD 제작 참조는 유지하며, 설정창이 유일한 런타임 조작 진입점입니다.
    public CombatHudStyle Style;
    public InitialStagePlayerHUD Stage;
    public CanvasGroup Panel, Toast;
    public RectTransform PanelRect;
    public Button Reset, Advance, Auto;
    public TMP_Text ToastLabel;
    private AppRoot _app;
    private WeatherDebugHud _weather;
    private MatchDayNightCycle _dayNight;
    private float _nextSearch;
    private Coroutine _autoRequest;

    public bool IsAvailable => isActiveAndEnabled && Stage != null && Stage.HasFieldActor && _app != null && _app.IsInitialized;
    public bool CanChangeWeather => IsAvailable && (_weather != null
        ? _weather.CanChangePhase
        : _dayNight != null && _dayNight.CanRestartCurrentPhase);

    private void OnEnable()
    {
        if (Panel != null) { Panel.alpha = 0; Panel.blocksRaycasts = Panel.interactable = false; }
        if (Toast != null) { Toast.alpha = 0; Toast.blocksRaycasts = Toast.interactable = false; }
        if (Stage != null) Stage.AutoActivationFeedback += ShowFeedback;
    }

    private void Update()
    {
        if ((_app == null || (_dayNight == null && _weather == null)) && Time.unscaledTime >= _nextSearch)
        {
            _nextSearch = Time.unscaledTime + .5f;
            if (_app == null) _app = FindFirstObjectByType<AppRoot>();
            if (_weather == null)
                foreach (var source in FindObjectsByType<WeatherDebugHud>(FindObjectsSortMode.None))
                    if (source.gameObject.scene == gameObject.scene) { _weather = source; break; }
            if (_weather == null && _dayNight == null)
                foreach (var source in FindObjectsByType<MatchDayNightCycle>(FindObjectsSortMode.None))
                {
                    if (source.gameObject.scene != gameObject.scene) continue;
                    _dayNight = source;
                    break;
                }
        }
        if (_weather != null) _weather.SuppressLegacyControls();
    }

    public void ResetWeather()
    {
        if (!CanChangeWeather) return;
        if (_weather != null)
        {
            _weather.ResetTimerAndWeather();
        }
        else
        {
            // 낮밤 시계만 있는 씬도 구간을 초기화할 수 있습니다.
            if (!_dayNight.TryRestartCurrentPhase()) return;
            if (!_dayNight.TryGetComponent<WeatherManager>(out var weather))
            {
                GameAlerts.Show("구간 시간을 초기화했습니다.", AlertTone.Success);
                return;
            }
            weather.ChangeWeather();
        }
        GameAlerts.Show("구간 시간과 날씨를 초기화했습니다.", AlertTone.Success);
    }

    public void AdvanceWeather()
    {
        if (!CanChangeWeather) return;
        if (_weather != null) _weather.AdvanceDayNight();
        else if (!_dayNight.TryAdvancePhase()) return;
        GameAlerts.Show("낮밤 전환을 요청했습니다.", AlertTone.Info);
    }

    public void RequestAutoActivation()
    {
        if (!IsAvailable || _autoRequest != null) return;
        var match = Stage.BoundMatchId;
        var actor = Stage.LocalPlayer;
        var screens = _app.Screens;
        var settings = screens.Top;
        if (settings?.Kind != ScreenKind.Settings || !screens.Close(settings.Id)) return;
        var menu = screens.Top;
        if (menu?.Kind == ScreenKind.Menu && !screens.Close(menu.Id)) return;
        _autoRequest = StartCoroutine(RequestAfterSettingsClose(match, actor));
    }

    private IEnumerator RequestAfterSettingsClose(MatchId match, PlayerInfo actor)
    {
        // 설정과 개인 메뉴의 기존 lease가 반환된 뒤 현재 actor와 Match에서만 요청합니다.
        yield return null;
        _autoRequest = null;
        if (IsAvailable && Stage.BoundMatchId == match && Stage.LocalPlayer == actor && _app.Screens.Top == null)
            Stage.TryRequestAutoActivation();
    }

    private static void ShowFeedback(string text)
    {
        if (text == "자동 활성화가 시작되었습니다." || text == "자동 활성화 요청이 거절되었습니다." ||
            text == "요청을 보낼 수 없거나 이미 처리 중입니다." || text == "자동 활성화를 요청했습니다.") return;
        GameAlerts.Show(text, key: "cu/auto/preflight");
    }

    private void OnDisable()
    {
        if (_autoRequest != null) { StopCoroutine(_autoRequest); _autoRequest = null; }
        if (Stage != null) Stage.AutoActivationFeedback -= ShowFeedback;
    }
}
