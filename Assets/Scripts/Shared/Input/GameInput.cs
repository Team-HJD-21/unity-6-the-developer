using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public enum GameKey
{
    Escape,
    Space,
    E,
    F1,
    W,
    A,
    S,
    D,
    Q,
    LeftShift,
    RightShift,
    UpArrow,
    DownArrow,
    LeftArrow,
    RightArrow,
    F,
    Tab,
    Digit1,
    Digit2,
    Digit3,
    Digit4,
    Numpad1,
    Numpad2,
    Numpad3,
    Numpad4,
    PageUp,
    PageDown,
    R,
    I,
    M,
    G,
    U,
    Return,
    Home
}

public static class GameInput
{
    private static readonly List<RaycastResult> UiHits = new();
    private static int _consumedPrimaryFrame = -1;
    private static int _placementFrame = -1;
    private static int _consumedSkillSlotsFrame = -1;
    private static int _consumedScrollFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetInputState()
    {
        _consumedPrimaryFrame = -1;
        _placementFrame = -1;
        _consumedSkillSlotsFrame = -1;
        _consumedScrollFrame = -1;
        UiHits.Clear();
    }

    public static Vector2 PointerPosition =>
        Mouse.current?.position.ReadValue() ?? Vector2.zero;

    public static bool TeamPingModifierPressed =>
        Keyboard.current is { } keyboard && (keyboard.leftAltKey.isPressed || keyboard.rightAltKey.isPressed);

    public static bool PrimaryPointerWasPressedThisFrame =>
        Mouse.current?.leftButton.wasPressedThisFrame ?? false;

    public static bool PrimaryPointerIsPressed => Mouse.current?.leftButton.isPressed ?? false;
    public static bool PrimaryPointerWasConsumed => _consumedPrimaryFrame == Time.frameCount;
    public static bool PrimaryPointerReservedForPlacement => _placementFrame == Time.frameCount;

    /// <summary>UI 또는 월드 상호작용이 처리한 클릭은 같은 프레임에 다시 사용하지 않습니다.</summary>
    public static bool TryConsumePrimaryPointerPress()
    {
        if (!PrimaryPointerWasPressedThisFrame || PrimaryPointerWasConsumed) return false;
        _consumedPrimaryFrame = Time.frameCount;
        return true;
    }

    /// <summary>설치 시작·확정·취소 프레임도 일반 포탑 선택과 공격에서 제외합니다.</summary>
    public static void ReservePrimaryPointerForPlacement() => _placementFrame = Time.frameCount;

    public static bool IsPointerOverUi(Transform subtree = null)
    {
        var eventSystem = EventSystem.current;
        if (eventSystem == null) return false;
        UiHits.Clear();
        var pointer = new PointerEventData(eventSystem) { position = PointerPosition };
        eventSystem.RaycastAll(pointer, UiHits);
        bool overUi = false;
        foreach (var hit in UiHits)
        {
            if (hit.module is not GraphicRaycaster) continue;
            overUi = subtree == null || hit.gameObject.transform.IsChildOf(subtree);
            break;
        }
        UiHits.Clear();
        return overUi;
    }

    public static bool SecondaryPointerWasPressedThisFrame =>
        Mouse.current?.rightButton.wasPressedThisFrame ?? false;

    public static float ScrollY
    {
        get
        {
            if (_consumedScrollFrame == Time.frameCount) return 0f;
            float scroll = Mouse.current?.scroll.ReadValue().y ?? 0f;
            return Mathf.Approximately(scroll, 0f) ? 0f : Mathf.Sign(scroll);
        }
    }

    /// <summary>앞서 갱신되는 UI가 휠을 처리하면 같은 입력으로 무기나 월드 조작을 바꾸지 않습니다.</summary>
    public static int ConsumeScrollStep()
    {
        int step = (int)ScrollY;
        if (step != 0) _consumedScrollFrame = Time.frameCount;
        return step;
    }

    public static Vector2 Move
    {
        get
        {
            Vector2 keyboardMove = Vector2.zero;

            if (IsPressed(GameKey.W) || IsPressed(GameKey.UpArrow)) keyboardMove.y += 1f;
            if (IsPressed(GameKey.S) || IsPressed(GameKey.DownArrow)) keyboardMove.y -= 1f;
            if (IsPressed(GameKey.A) || IsPressed(GameKey.LeftArrow)) keyboardMove.x -= 1f;
            if (IsPressed(GameKey.D) || IsPressed(GameKey.RightArrow)) keyboardMove.x += 1f;

            keyboardMove = Vector2.ClampMagnitude(keyboardMove, 1f);
            Vector2 gamepadMove = Gamepad.current?.leftStick.ReadValue() ?? Vector2.zero;

            return gamepadMove.sqrMagnitude > keyboardMove.sqrMagnitude
                ? gamepadMove
                : keyboardMove;
        }
    }

    public static bool IsPressed(GameKey key)
    {
        var control = GetControl(key);
        return control?.isPressed ?? false;
    }

    public static bool WasPressedThisFrame(GameKey key)
    {
        if (key == GameKey.Escape) return TeamHJD.Game.Presentation.UIEscapeInput.WasPressedThisFrame;
        if ((key == GameKey.Q || key == GameKey.E) && SkillSlotPressesWereConsumed) return false;
        var control = GetControl(key);
        return control?.wasPressedThisFrame ?? false;
    }

    public static bool SkillSlotPressesWereConsumed => _consumedSkillSlotsFrame == Time.frameCount;

    /// <summary>스킬 장착에 사용한 Q/E를 같은 프레임의 시전 입력에서 제외합니다.</summary>
    public static void ConsumeSkillSlotPresses() => _consumedSkillSlotsFrame = Time.frameCount;

    private static UnityEngine.InputSystem.Controls.KeyControl GetControl(GameKey key)
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
        {
            return null;
        }

        return key switch
        {
            GameKey.Escape => keyboard.escapeKey,
            GameKey.Space => keyboard.spaceKey,
            GameKey.E => keyboard.eKey,
            GameKey.F1 => keyboard.f1Key,
            GameKey.F => keyboard.fKey,
            GameKey.R => keyboard.rKey,
            GameKey.I => keyboard.iKey,
            GameKey.M => keyboard.mKey,
            GameKey.G => keyboard.gKey,
            GameKey.U => keyboard.uKey,
            GameKey.Return => keyboard.enterKey,
            GameKey.Home => keyboard.homeKey,
            GameKey.Tab => keyboard.tabKey,
            GameKey.Digit1 => keyboard.digit1Key,
            GameKey.Digit2 => keyboard.digit2Key,
            GameKey.Digit3 => keyboard.digit3Key,
            GameKey.Digit4 => keyboard.digit4Key,
            GameKey.Numpad1 => keyboard.numpad1Key,
            GameKey.Numpad2 => keyboard.numpad2Key,
            GameKey.Numpad3 => keyboard.numpad3Key,
            GameKey.Numpad4 => keyboard.numpad4Key,
            GameKey.PageUp => keyboard.pageUpKey,
            GameKey.PageDown => keyboard.pageDownKey,
            GameKey.W => keyboard.wKey,
            GameKey.A => keyboard.aKey,
            GameKey.S => keyboard.sKey,
            GameKey.D => keyboard.dKey,
            GameKey.Q => keyboard.qKey,
            GameKey.LeftShift => keyboard.leftShiftKey,
            GameKey.RightShift => keyboard.rightShiftKey,
            GameKey.UpArrow => keyboard.upArrowKey,
            GameKey.DownArrow => keyboard.downArrowKey,
            GameKey.LeftArrow => keyboard.leftArrowKey,
            GameKey.RightArrow => keyboard.rightArrowKey,
            _ => null
        };
    }
}
