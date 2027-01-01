// 개발용 실제 Guest 입력 한 번을 보낸다. 발사 성공은 입력 횟수 대신 두 프로세스 전투 기록으로 검증한다.
#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Linq;
using System.Threading.Tasks;
using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

internal static class LocalFieldShotProbe
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void CheckGuestShot()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (!Application.isBatchMode || !args.Contains("--core-guest-shot") ||
            !LocalFieldPair.TryRead(args, out bool host, out _) || host) return;
        Mouse mouse = null;
        var token = Application.exitCancellationToken;
        try
        {
            var binding = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
            while (binding != null && !binding.FieldPartner.HasValue)
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            if (binding == null) throw new InvalidOperationException("Stage_1 Guest binding missing.");
            await Task.Delay(5000, token);
            mouse = InputSystem.AddDevice<Mouse>();
            var state = new MouseState { position = new Vector2(Screen.width * .65f, Screen.height * .5f) };
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
            await Task.Yield();
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left, false));
            await Task.Yield();
            Debug.Log("CORE_PAIR_GUEST_SHOT_INPUT");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { Debug.LogException(error); Application.Quit(1); }
        finally { if (mouse != null) InputSystem.RemoveDevice(mouse); }
    }
}
#endif
