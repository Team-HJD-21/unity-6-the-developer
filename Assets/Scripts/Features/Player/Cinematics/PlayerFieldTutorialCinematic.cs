using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;

/// <summary>우주선 시뮬레이터에서 실습 사이의 대화와 카메라 이동을 함께 진행합니다.</summary>
internal sealed class PlayerFieldTutorialCinematic : IDisposable
{
    private readonly CameraManager _camera;
    private readonly Rect _mapBounds;
    private float _aspect;
    private readonly IInputBlocker _input;
    private readonly Transform _player, _controlUnit, _focus;
    private readonly PlayerTutorialDialogueView _dialogue;
    private (string Id, Transform Subject, float Size)[] _lines;
    private IDisposable _view, _inputLock, _hud;
    private int _index, _startFrame;
    private float _elapsed;

    internal bool IsPlaying => _lines != null;

    internal PlayerFieldTutorialCinematic(Transform parent, TMP_FontAsset font, CameraManager camera,
        IInputBlocker input, Transform player, Transform controlUnit, Rect mapBounds)
    {
        _camera = camera;
        _mapBounds = mapBounds;
        _input = input;
        _player = player;
        _controlUnit = controlUnit;
        // 포신과 캐릭터의 회전은 카메라에 전달하지 않습니다.
        _focus = new GameObject("Tutorial Camera Focus").transform;
        _focus.SetParent(parent, true);
        _dialogue = new PlayerTutorialDialogueView(parent, font);
    }

    // 스토리 3~4장. 착륙 전이므로 훈련을 마쳐도 실제 대피소가 복구되지는 않습니다.
    internal void PlayOpening() => Play(
        ("dialogue.opening.1", _controlUnit, 14f),
        ("dialogue.opening.2", _controlUnit, 9f),
        ("dialogue.opening.3", _player, 8f),
        ("dialogue.opening.4", _player, 6f),
        ("dialogue.opening.5", _player, 4.5f));

    internal void PlayBomb() => Play(
        ("dialogue.bomb.1", _player, 5f),
        ("dialogue.bomb.2", _player, 9f));

    internal void PlayTurret(Transform turret) => Play(
        ("dialogue.turret.1", turret, 8f),
        ("dialogue.turret.2", turret, 5.5f));

    internal void PlayCapture(Transform turret) => Play(
        ("dialogue.capture.1", _controlUnit, 13f),
        ("dialogue.capture.2", turret, 14f),
        ("dialogue.capture.3", turret, 14f));

    internal void PlayEnding() => Play(
        ("dialogue.ending.1", _player, 6f),
        ("dialogue.ending.2", _controlUnit, 12f),
        ("dialogue.ending.3", _player, 7f),
        ("dialogue.ending.4", _player, 4.5f));

    private void Play(params (string Id, Transform Subject, float Size)[] lines)
    {
        if (IsPlaying || _camera == null || _camera != CameraManager.Current || _camera.HasOverride) return;
        _lines = lines;
        _index = 0;
        _startFrame = Time.frameCount;
        _inputLock = _input.Acquire(nameof(PlayerFieldTutorialCinematic));
        _hud = HudPresentationVisibility.Suppress();
        ShowLine();
    }

    private void ShowLine()
    {
        var line = _lines[_index];
        _elapsed = 0;
        float size = FrameSubject();
        float distance = Vector2.Distance(_camera.transform.position, _focus.position);
        float duration = Mathf.Clamp(distance / 24f, .65f, 1.25f);
        // 새 시점을 먼저 올려 두면 이전 시점을 해제할 때 플레이어로 잠깐 돌아가지 않습니다.
        var previous = _view;
        _view = _camera.PushView(_focus, duration, size);
        previous?.Dispose();
        var dialogue = PlayerTutorialText.Dialogue(line.Id);
        _dialogue.Show(dialogue.Speaker, dialogue.Text, _index, _lines.Length);
    }

    // 대화 중에만 훈련장의 지도 경계를 적용합니다. 제어장치 오른쪽과 아래에 빈 공간이 보이지 않게 합니다.
    private float FrameSubject()
    {
        var line = _lines[_index];
        _aspect = _camera.OutputCamera.aspect;
        bool bounded = _mapBounds.width > 0 && _mapBounds.height > 0;
        float size = bounded
            ? Mathf.Min(line.Size, .5f * Mathf.Min(_mapBounds.height, _mapBounds.width / _aspect))
            : line.Size;
        Vector2 center = (Vector2)line.Subject.position + Vector2.down * (.13f * size);
        _focus.position = bounded ? TacticalMapMath.ClampViewCenter(center, _mapBounds, size, _aspect) : center;
        return size;
    }

    internal void Tick()
    {
        if (_camera == null || _camera != CameraManager.Current || _player == null ||
            (_view != null && _camera.ActiveTarget != _focus))
        {
            Stop();
            return;
        }

        _elapsed += Time.unscaledDeltaTime;
        bool click = GameInput.TryConsumePrimaryPointerPress();
        bool skip = UIEscapeInput.TryConsume();
        if (_view == null)
        {
            // 마지막 클릭을 누른 채로 사격이 시작되거나, 복귀 도중 목표 표시가 튀지 않게 합니다.
            _dialogue.FadeOut(_elapsed);
            if (!_camera.IsBlending && !GameInput.PrimaryPointerIsPressed) Stop();
            return;
        }

        if (!Mathf.Approximately(_aspect, _camera.OutputCamera.aspect))
            _camera.TrySetViewSize(_focus, FrameSubject());
        _dialogue.Reveal(_elapsed, _index == 0);
        if (Time.frameCount == _startFrame) return;
        if (!skip && !click && !GameInput.WasPressedThisFrame(GameKey.Return)) return;
        if (!skip && ++_index < _lines.Length)
        {
            ShowLine();
            return;
        }
        _view.Dispose();
        _view = null;
        _elapsed = 0;
    }

    internal void Stop()
    {
        _lines = null;
        _view?.Dispose();
        _view = null;
        _inputLock?.Dispose();
        _inputLock = null;
        _hud?.Dispose();
        _hud = null;
        _dialogue.Hide();
    }

    public void Dispose()
    {
        Stop();
        if (_focus != null) UnityEngine.Object.Destroy(_focus.gameObject);
        _dialogue.Dispose();
    }
}
