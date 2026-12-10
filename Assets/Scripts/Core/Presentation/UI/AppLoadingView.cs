using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>로딩 프리팹의 실제 진행 표시입니다. 알 수 없는 진행은 움직이는 구간으로 구분합니다.</summary>
    public sealed class AppLoadingView : MonoBehaviour
    {
        public RectTransform ProgressFill;
        public TMP_Text ProgressLabel;
        private MissionMeter _meter;

        private void Awake()
        {
            if (ProgressFill == null || ProgressFill.parent is not RectTransform track) return;
            track.sizeDelta = new Vector2(track.sizeDelta.x, Mathf.Max(12, track.sizeDelta.y));
            if (ProgressFill.TryGetComponent<Image>(out var fill)) fill.enabled = false;
            if (track.TryGetComponent<Image>(out var backing)) MissionUiArt.UseSprite(backing, MissionUiArt.Well, Color.white);
            _meter = MissionMeter.Mount(track);
        }

        public void ShowProgress(float value)
        {
            if (float.IsFinite(value))
            {
                value = Mathf.Clamp01(value);
                ProgressFill.anchorMin = Vector2.zero; ProgressFill.anchorMax = new Vector2(value, 1);
                ProgressLabel.text = $"{Mathf.RoundToInt(value * 100)}%";
                if (_meter != null) _meter.Set(value, MissionUiArt.Return, 20);
            }
            else
            {
                float position = Mathf.PingPong((float)(Time.realtimeSinceStartupAsDouble % 3) / 2, .75f);
                ProgressFill.anchorMin = new Vector2(position, 0); ProgressFill.anchorMax = new Vector2(position + .25f, 1);
                ProgressLabel.text = "";
                if (_meter != null) _meter.SetRange(position, position + .25f, MissionUiArt.Return, 20);
            }
            ProgressFill.offsetMin = ProgressFill.offsetMax = Vector2.zero;
        }
    }
}
