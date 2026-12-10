using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class PlayerPrimaryInputTests
{
    [UnityTest]
    public IEnumerator UiClosingClickAndConsumedPlacementCannotLeakIntoAttack()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        Mouse mouse = null;
        GameObject owner = null;
        GameObject ui = null;
        GameObject events = null;
        var previousSettings = InputSystem.settings;
        var pointers = InputSystem.devices.OfType<Mouse>().Where(device => device.enabled).ToArray();
        var testSettings = Object.Instantiate(previousSettings);
        // 숨은 Game View에서도 테스트가 만든 장치 이벤트를 실제 입력 로직에 전달합니다.
        testSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        testSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        testSettings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
        try
        {
            InputSystem.settings = testSettings;
            foreach (var pointer in pointers) InputSystem.DisableDevice(pointer);
            mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            owner = new GameObject("Primary input test owner", typeof(PlayerInputHandler));
            var input = owner.GetComponent<PlayerInputHandler>();
            if (EventSystem.current == null) events = new GameObject("Input test events", typeof(EventSystem));
            ui = new GameObject("Blocking UI", typeof(Canvas), typeof(GraphicRaycaster));
            ui.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            var image = new GameObject("Raycast target", typeof(RectTransform), typeof(Image));
            image.transform.SetParent(ui.transform, false);
            var rect = image.GetComponent<RectTransform>();
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            yield return null;
            Canvas.ForceUpdateCanvases();

            var pointerPosition = new Vector2(Screen.width * .5f, Screen.height * .5f);
            void SendButton(bool pressed)
            {
                mouse.MakeCurrent();
                var state = new MouseState { position = pointerPosition };
                InputSystem.QueueStateEvent(mouse, pressed ? state.WithButton(MouseButton.Left) : state);
                InputSystem.Update();
                Assert.That(GameInput.PrimaryPointerIsPressed, Is.EqualTo(pressed));
            }

            SendButton(true);
            Assert.That(GameInput.PointerPosition, Is.EqualTo(pointerPosition), "The fixture mouse must reach GameInput.");
            Assert.That(GameInput.IsPointerOverUi(), Is.True);
            // Input samples the UI before an onClick handler hides it later in Update.
            typeof(PlayerInputHandler).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(input, null);
            ui.SetActive(false);
            Assert.That(GameInput.PrimaryPointerWasConsumed, Is.True);
            Assert.That(input.ResolvePrimaryAttack(true), Is.False);
            int uiClickFrame = Time.frameCount;
            yield return new WaitUntil(() => Time.frameCount > uiClickFrame);
            Assert.That(input.ResolvePrimaryAttack(true), Is.False, "Holding a UI click after closing must not fire.");

            SendButton(false);
            input.ResolvePrimaryAttack(true);
            yield return null;
            SendButton(true);
            Assert.That(GameInput.IsPointerOverUi(), Is.False, "The blocking canvas is already closed.");
            GameInput.ReservePrimaryPointerForPlacement();
            Assert.That(GameInput.TryConsumePrimaryPointerPress(), Is.True);
            Assert.That(GameInput.TryConsumePrimaryPointerPress(), Is.False, "Only one consumer can confirm a click.");
            Assert.That(input.ResolvePrimaryAttack(true), Is.False);
            int placementFrame = Time.frameCount;
            yield return new WaitUntil(() => Time.frameCount > placementFrame);
            Assert.That(input.ResolvePrimaryAttack(true), Is.False, "A finished or failed placement must not start held fire.");

            SendButton(false);
            input.ResolvePrimaryAttack(true);
            yield return null;
            SendButton(true);
            Assert.That(GameInput.PrimaryPointerWasPressedThisFrame, Is.True, "The fresh press reached this input update.");
            Assert.That(input.ResolvePrimaryAttack(true), Is.True, "A new world click can attack.");
            Assert.That(input.ResolvePrimaryAttack(false), Is.False, "Control/selection locks stop an existing attack.");
            InputSystem.Update();
            yield return null;
            Assert.That(input.ResolvePrimaryAttack(true), Is.False, "Unlocking while held must not resume it.");
            input.enabled = false;
            Assert.That(input.IsAttackPressed, Is.False);
        }
        finally
        {
            if (ui != null) Object.DestroyImmediate(ui);
            if (events != null) Object.DestroyImmediate(events);
            if (owner != null) Object.DestroyImmediate(owner);
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            foreach (var pointer in pointers) if (pointer.added) InputSystem.EnableDevice(pointer);
            InputSystem.settings = previousSettings;
            Object.DestroyImmediate(testSettings);
        }
        yield return new ExitPlayMode();
    }
}
