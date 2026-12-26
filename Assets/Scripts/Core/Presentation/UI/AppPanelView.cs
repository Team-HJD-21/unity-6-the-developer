using TMPro;
using TeamHJD.Game.Application;
using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>메뉴/결과/설정 프리팹의 표시와 중단 가능한 전환만 담당합니다.</summary>
    public class AppPanelView : MonoBehaviour
    {
        public CanvasGroup Group;
        public RectTransform Panel;
        public TMP_Text Title, Body, Status;
        public Button Primary, Secondary, Settings, MainMenu;
        public TMP_Text SafetyCount;
        public Image OutcomeAccent;
        public Color DefeatColor = new(.831f, .482f, .408f, 1);
        public Color VictoryColor = new(.839f, .749f, .486f, 1);
        public void SetSafetyUses(int remaining)
        {
            if (SafetyCount != null) SafetyCount.text = $"남은 안전장치  {remaining} / 3";
        }
        [Min(.01f)] public float TransitionSeconds = .18f;
        [Min(0)] public float SecondaryRowHeight;
        [Min(0)] public float MinimumScreenScale = .8f;
        [Min(0)] public float ScreenPadding = 24;
        private Vector2 _home;
        private Vector3 _authoredScale;
        private Canvas _canvas;
        private Vector2 _fullSize, _statusHome, _mainHome;
        private float _value, _from, _target, _elapsed;
        private bool _initialized, _closing, _covered;
        private bool _secondarySet, _secondaryVisible;
        public bool IsConfigured => Group != null && Panel != null && Title != null && Primary != null;
        protected virtual void Awake() => EnsureInitialized();

        internal void ApplyMissionLayout(ScreenKind kind, Sprite illustration = null)
        {
            bool menu = kind == ScreenKind.Menu;
            bool confirmation = kind is ScreenKind.DepartureConfirmation or ScreenKind.PlatformFailure;
            Panel.sizeDelta = new Vector2(1584, 660);
            if (TryGetComponent<Image>(out var scrim)) scrim.color = new Color(.045f, .065f, .067f, .78f);
            foreach (string decoration in new[] { "Surface", "Edge", "Opaque Interior", "Rule" })
                if (Panel.Find(decoration) is Transform part) part.gameObject.SetActive(false);
            if (OutcomeAccent != null) OutcomeAccent.gameObject.SetActive(false);

            if (kind == ScreenKind.MainMenuConfirmation)
            {
                Panel.anchorMin = Panel.anchorMax = Panel.pivot = Vector2.one * .5f;
                Panel.anchoredPosition = Vector2.zero;
                Panel.sizeDelta = new Vector2(560, 198);
                if (scrim != null) scrim.color = new Color(.025f, .042f, .048f, .60f);
                if (Panel.Find("Surface") is Transform face && face.TryGetComponent<Image>(out var surface))
                {
                    MissionUiArt.UseSprite(surface, MissionUiArt.Shell, Color.white);
                    face.gameObject.SetActive(true);
                }
                Title.fontSize = 34;
                Title.color = MissionUiArt.Paper;
                Title.alignment = TextAlignmentOptions.Center;
                Place(Title.rectTransform, 26, 26, 508, 66);
                Body.gameObject.SetActive(false);
                MissionUiArt.SkinButton(Secondary);
                MissionUiArt.SkinButton(Primary, MissionUiArt.KeyFace.Brass);
                PlaceButton(Secondary, 28, 111, 240);
                PlaceButton(Primary, 292, 111, 240);
                _initialized = false;
                EnsureInitialized();
                return;
            }

            float titleY = menu ? 180 : 272;
            Title.fontSize = menu ? 64 : 68;
            Title.color = MissionUiArt.Paper;
            Title.alignment = TextAlignmentOptions.MidlineLeft;
            Place(Title.rectTransform, 28, titleY, 760, 84);
            PlaceLabel(Body, 28, titleY + 91, 670, SafetyCount != null ? 68 : 96);
            PlaceLabel(Status, 28, menu ? 545 : 561, 710, 65);
            PlaceLabel(SafetyCount, 28, titleY + 161, 650, 34);

            float buttonY = menu ? 275 : 472;
            MissionUiArt.SkinButton(Primary, MissionUiArt.KeyFace.Brass);
            MissionUiArt.SkinButton(Secondary);
            MissionUiArt.SkinButton(Settings);
            MissionUiArt.SkinButton(MainMenu);
            const float actionWidth = 214, secondAction = 254;
            PlaceButton(Primary, confirmation ? secondAction : 28, buttonY, actionWidth);
            PlaceButton(Secondary, menu || confirmation ? 28 : secondAction, menu ? 399 : buttonY, actionWidth);
            PlaceButton(Settings, 28, 337, actionWidth);
            PlaceButton(MainMenu, 28, 461, actionWidth);
            if (menu) SecondaryRowHeight = 62;

            if (illustration != null)
            {
                var art = new GameObject("Control unit illustration", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)art.transform;
                rect.SetParent(Panel, false);
                rect.SetAsFirstSibling();
                rect.anchorMin = rect.anchorMax = new Vector2(.8f, .5f);
                rect.sizeDelta = new Vector2(475, 475);
                var image = art.GetComponent<Image>();
                image.sprite = illustration; image.preserveAspect = true; image.raycastTarget = false;
                image.color = new Color(.77f, .83f, .82f);
            }
            if (confirmation || kind is ScreenKind.MatchResult or ScreenKind.MissionRecovery)
                MissionFocusGradient.Mount(Panel, new Color(.62f, .57f, .39f, .24f));
            _initialized = false;
            EnsureInitialized();

            static void PlaceButton(Button button, float x, float y, float width)
            {
                if (button != null) Place((RectTransform)button.transform, x, y, width, 55);
            }
            static void PlaceLabel(TMP_Text text, float x, float y, float width, float height)
            {
                if (text == null) return;
                text.alignment = TextAlignmentOptions.MidlineLeft;
                Place(text.rectTransform, x, y, width, height);
            }
            static void Place(RectTransform rect, float x, float y, float width, float height)
            {
                rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
                rect.anchoredPosition = new Vector2(x, -y);
                rect.sizeDelta = new Vector2(width, height);
            }
        }

        private void EnsureInitialized()
        {
            if (_initialized) return;
            _home = Panel.anchoredPosition; _fullSize = Panel.sizeDelta;
            _authoredScale = Panel.localScale; _canvas = GetComponentInParent<Canvas>();
            if (Status != null) _statusHome = Status.rectTransform.anchoredPosition;
            if (MainMenu != null) _mainHome = ((RectTransform)MainMenu.transform).anchoredPosition;
            _initialized = true;
        }
        public void SetSecondaryVisible(bool visible)
        {
            EnsureInitialized();
            if (_secondarySet && _secondaryVisible == visible) return;
            _secondarySet = true; _secondaryVisible = visible;
            Secondary.gameObject.SetActive(visible);
            float removed = visible ? 0 : SecondaryRowHeight;
            Panel.sizeDelta = _fullSize - Vector2.up * removed;
            if (Status != null) Status.rectTransform.anchoredPosition = _statusHome + Vector2.up * removed;
            if (Settings != null)
            {
                var primary = Primary.navigation; primary.selectOnUp = MainMenu != null ? MainMenu : visible ? Secondary : Settings; Primary.navigation = primary;
                var settings = Settings.navigation; settings.selectOnDown = visible ? Secondary : MainMenu != null ? MainMenu : Primary; Settings.navigation = settings;
                if (MainMenu != null)
                {
                    var main = MainMenu.navigation; main.selectOnUp = visible ? Secondary : Settings; MainMenu.navigation = main;
                    var rect = (RectTransform)MainMenu.transform;
                    rect.anchoredPosition = _mainHome + Vector2.up * removed;
                }
            }
        }
        public void SetFocused(bool focused)
        {
            if (_closing) return;
            Group.blocksRaycasts = Group.interactable = focused;
            gameObject.SetActive(focused);
            if (!focused) return;
            if (_covered)
            {
                _covered = false;
                return;
            }
            EnsureInitialized();
            _from = _value = 0; _target = 1; _elapsed = 0;
            Group.alpha = 0;
        }
        internal void ShowCovered()
        {
            if (_closing) return;
            EnsureInitialized();
            _covered = true;
            Group.blocksRaycasts = Group.interactable = false;
            _from = _target = _value = Group.alpha = 1;
            _elapsed = TransitionSeconds;
            Panel.anchoredPosition = _home;
            gameObject.SetActive(true);
        }
        public void CloseAndDestroy()
        {
            if (_closing) return;
            _closing = true;
            Group.blocksRaycasts = Group.interactable = false;
            if (!gameObject.activeInHierarchy) { Destroy(gameObject); return; }
            _from = _value; _target = 0; _elapsed = 0;
        }
        private void Update()
        {
            RefreshReadableScale();
            _elapsed = Mathf.Min(TransitionSeconds, _elapsed + Time.unscaledDeltaTime);
            _value = Mathf.LerpUnclamped(_from, _target, UiMotion.Sigmoid(_elapsed / Mathf.Max(.001f, TransitionSeconds)));
            Group.alpha = _value;
            Panel.anchoredPosition = _home + Vector2.down * (12 * (1 - _value));
            if (_closing && _elapsed >= TransitionSeconds) Destroy(gameObject);
        }
        /// <summary>작은 창에서도 본문 크기를 확보하되 버튼과 패널 전체를 화면 여백 안에 유지합니다.</summary>
        public void RefreshReadableScale()
        {
            EnsureInitialized();
            if (_canvas == null) _canvas = GetComponentInParent<Canvas>();
            if (_canvas == null) return;
            var canvas = _canvas.rootCanvas;
            float factor = Mathf.Max(.001f, canvas.scaleFactor);
            Vector2 viewport = canvas.pixelRect.size;
            if (viewport.x <= 0 || viewport.y <= 0) return;
            Vector2 size = Vector2.Scale(Panel.rect.size, new Vector2(Mathf.Abs(_authoredScale.x), Mathf.Abs(_authoredScale.y))) * factor;
            float desired = Mathf.Max(1, MinimumScreenScale * Mathf.Min(1, viewport.x / 800) / factor);
            float fit = Mathf.Min(Mathf.Max(1, viewport.x - ScreenPadding * 2) / Mathf.Max(1, size.x),
                Mathf.Max(1, viewport.y - ScreenPadding * 2) / Mathf.Max(1, size.y));
            Panel.localScale = _authoredScale * Mathf.Min(desired, fit);
        }
    }
}
