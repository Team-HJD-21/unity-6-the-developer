// 개발 빌드의 별도 무인 실행에서만 Client 키 입력과 Host가 본 위치를 대조합니다.
#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Linq;
using System.Threading.Tasks;
using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

internal static class LocalFieldMovementProbe
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Verify()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (!Application.isBatchMode || !args.Contains("--core-play-movement") ||
            !LocalFieldPair.TryRead(args, out bool host, out _)) return;

        var stage = UnityEngine.Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var network = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
        Keyboard keyboard = null;
        var token = Application.exitCancellationToken;
        try
        {
            while (network != null && !network.FieldPartner.HasValue)
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            // 첫 HUD 연출 뒤에만 입력합니다. 두 쪽 모두 Guest의 좌표를 읽고 직접 변경하지 않습니다.
            await Task.Delay(5000, token);
            var guest = host ? null : stage.LocalPlayerActors.Values.Single();
            double GuestX() => host ? network.FieldPartner.Value.Position.X : guest.transform.position.x;
            double start = GuestX();
            if (!host)
            {
                keyboard = InputSystem.AddDevice<Keyboard>();
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
                await Task.Delay(600, token);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            }
            await Task.Delay(host ? 2400 : 1800, token);
            double end = GuestX();
            if (!(end - start > .25)) throw new InvalidOperationException($"Guest did not move right ({start} to {end}).");
            Debug.Log(FormattableString.Invariant($"CORE_PAIR_MOVED start={start:F3} end={end:F3}"));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { Debug.LogException(error); }
        finally { if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard); }
    }
}
#endif
