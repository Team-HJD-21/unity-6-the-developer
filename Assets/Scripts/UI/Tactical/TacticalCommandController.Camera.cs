using UnityEngine;

public sealed partial class TacticalCommandController
{
    private Vector2 _cameraFrom, _cameraGoal;
    private float _cameraMoveAt, _zoomGoal, _zoomRemaining;
    private Vector2? _zoomPivot;
    private bool _axisPanning;

    /// <summary>Scene에 명시 연결한 marker만 읽습니다. 지역 점유/명령 권한의 geometry는 바꾸지 않습니다.</summary>
    public bool TryGetAuthoredCameraBounds(out Rect bounds)
    {
        bounds = default;
        return CameraLeftTop != null && CameraRightBottom != null &&
            CameraLeftTop.gameObject.scene == gameObject.scene && CameraRightBottom.gameObject.scene == gameObject.scene &&
            TacticalMapMath.TryBounds(CameraLeftTop.position, CameraRightBottom.position, out bounds);
    }

    private void ResetCameraMotion()
    {
        _cameraFrom = _cameraGoal = CameraPosition;
        _zoomGoal = _size;
        _zoomRemaining = 0;
        _zoomPivot = null;
        _cameraMoveAt = Time.unscaledTime - Style.CameraMoveSeconds;
        _axisPanning = false;
    }

    private Vector2 ClampCameraGoal(Vector2 position)
    {
        var frame = TacticalMapMath.FrameCamera(WorldBounds, _zoomGoal, FullAspect, _defaultViewport);
        return TacticalMapMath.ClampViewCenter(position, WorldBounds, frame.Size, frame.Aspect);
    }

    private void BeginCameraPan()
    {
        _zoomPivot = null;
        _cameraFrom = _cameraGoal = CameraPosition;
        _cameraMoveAt = Time.unscaledTime;
    }

    private void MoveCameraTo(Vector2 position)
    {
        _zoomPivot = null;
        _cameraFrom = CameraPosition; _cameraGoal = ClampCameraGoal(position);
        _cameraMoveAt = Time.unscaledTime; _axisPanning = false;
    }

    // 코드로 요청한 줌과 전체도의 휠은 주 지도 중심을 유지한다. 전체도는 별도의 고정 축척이다.
    public void Zoom(float wheel) => RequestZoom(wheel, Vector2.zero);

    internal void ZoomAt(float ticks, Vector2 screen, bool overview)
    {
        if (overview) { Zoom(ticks); return; }
        if (!IsOpen || IsTransitioning || !IsInMapViewport(screen)) return;
        // FrameCamera는 남는 영역을 양쪽으로 똑같이 잘라낸다. 월드 오프셋은 잘리기 전 배율에 비례한다.
        Vector2 viewportSize = Vector2.Scale(_defaultViewport.size, new Vector2(Screen.width, Screen.height));
        Vector2 center = Vector2.Scale(_defaultViewport.center, new Vector2(Screen.width, Screen.height));
        RequestZoom(ticks, (screen - center) * (2f / viewportSize.y));
    }

    private void RequestZoom(float ticks, Vector2 pivot)
    {
        if (!IsOpen || IsTransitioning || !float.IsFinite(ticks) || ticks == 0) return;
        float minimum = _baseSize * Style.MinimumZoom;
        float ceiling = UsesSharedFieldSight ? FullMapSize : _baseSize * Style.MaximumZoom;
        // 무한 휠로 한 프레임에 쌓인 입력은 한 눈금까지만 반영한다. 반전하면 진행 중인 목표를 즉시 놓는다.
        float start = ticks * (_zoomGoal - _size) > 0 ? _size : _zoomGoal;
        float size = start / Mathf.Pow(Style.ZoomStep, Mathf.Clamp(ticks, -1, 1));
        float target = TacticalMapMath.ClampViewSize(Mathf.Clamp(size, minimum, ceiling), WorldBounds, FullAspect, minimum);
        if (Mathf.Approximately(target, _zoomGoal)) return;

        _zoomGoal = target;
        _zoomRemaining = Style.CameraZoomSeconds;
        _zoomPivot = pivot;
    }

    private float AdvanceZoom()
    {
        if (_zoomRemaining <= Time.unscaledDeltaTime)
        {
            _zoomRemaining = 0;
            return _zoomGoal;
        }
        // 남은 거리의 일부를 매 프레임 소진한다. 연속 입력 중에도 첫 프레임부터 진행하고 정지 중에도 끝난다.
        float fraction = 1 - Time.unscaledDeltaTime / _zoomRemaining;
        _zoomRemaining -= Time.unscaledDeltaTime;
        return Mathf.Lerp(_zoomGoal, _size, fraction * fraction * fraction);
    }

    private void ApplyZoomBounds()
    {
        UpdateBounds();
        float minimum = _baseSize * Style.MinimumZoom;
        float previous = _size;
        _zoomGoal = TacticalMapMath.ClampViewSize(_zoomGoal, WorldBounds, FullAspect, minimum);
        _size = TacticalMapMath.ClampViewSize(AdvanceZoom(), WorldBounds, FullAspect, minimum);
        var frame = Frame;
        _viewAspect = frame.Aspect;
        if (_zoomPivot is Vector2 pivot)
        {
            // 커서 아래 지점의 투영 위치를 보간 도중에도 유지한다. 맵 끝에서는 실제 보이는 범위를 우선한다.
            Vector2 center = CameraPosition + pivot * (previous - _size);
            _cameraFrom = _cameraGoal = TacticalMapMath.ClampViewCenter(center, WorldBounds, frame.Size, frame.Aspect);
            _rig.position = _cameraGoal;
            if (_zoomRemaining <= 0) _zoomPivot = null;
        }
        else
        {
            _cameraGoal = ClampCameraGoal(_cameraGoal);
            Vector2 position = Vector2.Lerp(_cameraFrom, _cameraGoal,
                TacticalMapMath.SmoothProgress(Time.unscaledTime - _cameraMoveAt, Style.CameraMoveSeconds));
            _rig.position = TacticalMapMath.ClampViewCenter(position, WorldBounds, frame.Size, frame.Aspect);
        }
        _camera.TrySetViewSize(_rig, frame.Size);
        _camera.TrySetViewViewport(_rig, frame.Viewport);
    }
}
