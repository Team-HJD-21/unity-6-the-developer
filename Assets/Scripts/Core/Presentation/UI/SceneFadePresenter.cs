// 같은 CanvasGroup이 출발 화면을 가리고, 목적지가 준비될 때까지 이동 화면을 유지합니다.
using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace TeamHJD.Game.Presentation
{
    public sealed class SceneFadePresenter : IDisposable
    {
        public const double PhaseSeconds = .3;
        private readonly GameObject _overlay;
        private readonly CanvasGroup _group;
        private readonly AppLoadingView _loadingPrefab;
        private readonly Func<float> _readLoadingProgress;
        private AppLoadingView _loading;
        private bool _moveCompleted;
        private bool _disposed;
        public bool IsVisible { get; private set; }

        /// <summary>제품 경로는 편집 가능한 App Canvas 프리팹의 암전 참조를 사용합니다.</summary>
        public SceneFadePresenter(CanvasGroup authored, AppLoadingView loadingPrefab = null, Func<float> readLoadingProgress = null)
        {
            _group = authored != null ? authored : throw new ArgumentNullException(nameof(authored));
            _overlay = authored.gameObject; _group.alpha = 0; _overlay.SetActive(false);
            _loadingPrefab = loadingPrefab;
            _readLoadingProgress = readLoadingProgress;
        }

        /// <summary>Core 이동 조율자가 호출합니다. 이동 함수는 화면이 완전히 검어졌을 때만 실행합니다.</summary>
        public async Task RunAsync(Func<Task> move, CancellationToken cancellation)
            => await RunAsync(move, cancellation, PhaseSeconds);

        public async Task RunAsync(Func<Task> move, CancellationToken cancellation, double phaseSeconds, bool showLoading = false)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(SceneFadePresenter));
            if (move == null) throw new ArgumentNullException(nameof(move));
            if (phaseSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(phaseSeconds));
            if (IsVisible) throw new InvalidOperationException("A Scene fade is already running.");
            cancellation.ThrowIfCancellationRequested();
            IsVisible = true;
            try
            {
                _moveCompleted = false;
                if (showLoading)
                {
                    if (_loadingPrefab == null) throw new InvalidOperationException("Assign the authored loading view.");
                    if (_loading == null)
                    {
                        _loading = UnityEngine.Object.Instantiate(_loadingPrefab, _overlay.transform, false);
                        _loading.name = "Travel Loading";
                    }
                    _loading.gameObject.SetActive(true);
                }
                _overlay.SetActive(true);
                Render();
                await BlendAsync(0, 1, phaseSeconds, cancellation);
                double coveredUntil = Time.realtimeSinceStartupAsDouble + phaseSeconds;
                try
                {
                    await move();
                    _moveCompleted = true;
                }
                finally
                {
                    while (Time.realtimeSinceStartupAsDouble < coveredUntil)
                        await Awaitable.NextFrameAsync(cancellation);
                    // 도착 Camera의 LateUpdate/렌더 준비도 완전 암전 안에서 끝냅니다.
                    await Awaitable.NextFrameAsync(cancellation);
                    await BlendAsync(1, 0, phaseSeconds, cancellation);
                }
            }
            finally
            {
                IsVisible = false;
                if (!_disposed && _group != null && _overlay != null)
                {
                    _group.alpha = 0;
                    _overlay.SetActive(false);
                    if (_loading != null) _loading.gameObject.SetActive(false);
                }
            }
        }

        public void Render()
        {
            if (_disposed || !IsVisible) return;
            _overlay.transform.SetAsLastSibling();
            if (_loading != null && _loading.gameObject.activeInHierarchy)
            {
                float progress = _readLoadingProgress?.Invoke() ?? float.NaN;
                // 파일 로드 후 Actor와 카메라가 준비되는 동안에도 로딩 화면을 유지합니다.
                _loading.ShowProgress(_moveCompleted ? 1 : progress < 1 ? progress : float.NaN);
            }
        }

        private async Task BlendAsync(float from, float to, double duration, CancellationToken cancellation)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            _group.alpha = from;
            while (Time.realtimeSinceStartupAsDouble - start < duration)
            {
                cancellation.ThrowIfCancellationRequested();
                _group.alpha = Mathf.Lerp(from, to, (float)((Time.realtimeSinceStartupAsDouble - start) / duration));
                await Awaitable.NextFrameAsync(cancellation);
            }
            _group.alpha = to;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            UnityEngine.Object.Destroy(_overlay);
        }
    }
}
