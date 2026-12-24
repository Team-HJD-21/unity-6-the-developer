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
    private (string Speaker, string Text, Transform Subject, float Size)[] _lines;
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
        ("조종사", "닷새 동안 고치신 지도, 시뮬레이터에 올렸습니다.\n후보지가 세 군데 남았네요.", _controlUnit, 14f),
        ("개발자", "산사태에 관측기 세 대가 묻혔는데도 저 제어장치엔 전부 정상으로 떠요.", _controlUnit, 9f),
        ("개발자", "내일 내리면 대피소부터 연결하죠.\n세 사람이 난방을 줄여 가며 버티고 있어요.", _player, 8f),
        ("조종사", "특전사 출신이시니까 이동은 건너뛸까요?", _player, 6f),
        ("개발자", "전역한 지가 오래돼서요. 이동 조작도 가물가물합니다. 처음부터 하죠.", _player, 4.5f));

    internal void PlayBomb() => Play(
        ("개발자", "아휴. 개발이나 하고 싶었는데. 이거 뭐부터였더라?", _player, 5f),
        ("호위병", "시한폭탄을 Q나 E에 장착하세요.\n세 마리가 모이면 한가운데에 하나만 놓는 겁니다.", _player, 9f));

    internal void PlayTurret(Transform turret) => Play(
        ("호위병", "선발대가 설치해 둔 포탑입니다. 산사태 때 전력이 끊겼어요.", turret, 8f),
        ("개발자", "전력부터 연결하죠. 나머지는… 스패너 하나면 되겠는데요?", turret, 5.5f));

    internal void PlayCapture(Transform turret) => Play(
        ("개발자", "제어장치에서 포탑까지 입자를 보내 볼게요.\n확보한 칸의 상하좌우가 비면 자동으로 퍼집니다.", _controlUnit, 13f),
        ("호위병", "적이 2초 동안 버티면 점유가 멈춰요.\n적을 몰아내면 멈춘 지점부터 다시 차오릅니다.", turret, 14f),
        ("조종사", $"실전에서는 한 칸에 30초, 이번 훈련은 {PlayerTutorialCapture.HoldSeconds}초예요.\n슬라임이 세 차례 몰려옵니다. 포탑까지 연결해 보세요.", turret, 14f));

    internal void PlayEnding() => Play(
        ("개발자", "포탑까지 연결됐네요. 훈련 끝난 거죠?\n아휴, 장갑 안이 땀으로 다 젖었네.", _player, 6f),
        ("조종사", "대피소에서 다섯 번째 풍향계 사진이 왔습니다.\n오늘도 해가 지니까 바람이 바뀌네요.", _controlUnit, 12f),
        ("개발자", "내일은 사진 안 보내셔도 된다고 전해 주세요.", _player, 7f),
        ("개발자", "여섯 번째는 제가 거기서 보겠습니다.", _player, 4.5f));

    private void Play(params (string Speaker, string Text, Transform Subject, float Size)[] lines)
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
        _dialogue.Show(line.Speaker, line.Text, _index, _lines.Length);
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
