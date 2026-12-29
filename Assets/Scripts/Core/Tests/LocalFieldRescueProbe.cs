// 개발 빌드 두 프로세스에서 실제 Player 사망, F 입력, Host 구조 판정과 양쪽 HP 반영을 검사한다.
#if DEVELOPMENT_BUILD && !UNITY_EDITOR
using System;
using System.Linq;
using System.Threading.Tasks;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

internal static class LocalFieldRescueProbe
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static async void Verify()
    {
        string[] args = Environment.GetCommandLineArgs();
        if (!Application.isBatchMode || !args.Contains("--core-play-rescue") ||
            !LocalFieldPair.TryRead(args, out bool host, out _)) return;

        var stage = UnityEngine.Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var network = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
        var token = Application.exitCancellationToken;
        Keyboard keyboard = null;
        try
        {
            async Task Until(Func<bool> ready, string step)
            {
                double limit = Time.realtimeSinceStartupAsDouble + 22;
                while (!ready())
                {
                    token.ThrowIfCancellationRequested();
                    if (Time.realtimeSinceStartupAsDouble > limit)
                        throw new TimeoutException("Rescue check failed at " + step);
                    await Task.Yield();
                }
            }

            await Until(() => network != null && network.FieldPartner.HasValue, "field");
            var self = stage.LocalPlayerActors.Values.Single().GetComponent<PlayerInfo>();
            var partner = network.FieldPartner.Value.Player;
            var guest = host ? UnityEngine.Object.FindObjectsByType<PlayerMatchPresence>(FindObjectsSortMode.None)
                .Single(p => p.gameObject.scene == stage.gameObject.scene && p.PlayerId == partner &&
                    p.MatchId == network.Matches.Descriptor.Config.MatchId).GetComponent<PlayerInfo>() : self;
            keyboard = InputSystem.AddDevice<Keyboard>();
            await Task.Delay(5000, token);
            if (host)
            {
                // 두 출발점이 구조 거리 경계에 있어 충돌로 밀릴 수 있다. 두 사람을 범위 안에 고정해 시작한다.
                var position = self.transform.position + Vector3.right * 1.6f;
                guest.transform.position = position;
                if (guest.TryGetComponent<Rigidbody2D>(out var body)) body.position = position;
                await Task.Delay(500, token);
                self.TakeDamage(100000);
            }

            int HostHp() => host ? self.CurrentHealth : network.FieldPartner.Value.Health;
            await Until(() => HostHp() == 0, "host down");
            if (!host)
            {
                await Until(() => self.HasRescueTarget, "guest prompt");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F));
            }
            await Until(() => HostHp() > 0, "guest rescues host");
            // 양쪽 프로세스가 각각 본 최대 체력으로 복귀 규칙을 검증한다.
            int restored = HostHp();
            int hostMax = host ? self.MaxHealth : network.FieldPartner.Value.MaxHealth;
            if (restored != (int)Math.Ceiling(hostMax * 0.3d))
                throw new InvalidOperationException($"Host rescue HP {restored}/{hostMax}.");
            if (host)
            {
                if (stage.Recovery.Ledger.SafetyUses != 0) throw new InvalidOperationException("Unexpected safety use.");
                await Task.Delay(1200, token);
                guest.TakeDamage(100000);
            }
            else InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            await Until(() => guest.CurrentHealth == 0, "guest down");
            if (host)
            {
                await Until(() => self.HasRescueTarget, "host prompt");
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.F));
            }
            await Until(() => guest.CurrentHealth > 0, "host rescues guest");
            if (guest.CurrentHealth != (int)Math.Ceiling(guest.MaxHealth * 0.3d))
                throw new InvalidOperationException($"Guest rescue HP {guest.CurrentHealth}/{guest.MaxHealth}.");
            if (host && (stage.Recovery.Ledger.SafetyUses != 0 || stage.Recovery.Ledger.RescueSeconds >= 60))
                throw new InvalidOperationException("Unexpected shared rescue budget.");
            if (!(network.SharedRescueSeconds is double seconds && seconds > 0 && seconds < 60))
                throw new InvalidOperationException("Missing shared budget.");
            Debug.Log($"CORE_PAIR_RESCUED host={restored} guest={guest.CurrentHealth} seconds={seconds:F1}");
            await Task.Delay(host ? 3000 : 1200, token);
            Application.Quit(0);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            Debug.LogException(error);
            Application.Quit(1);
        }
        finally { if (keyboard != null) InputSystem.RemoveDevice(keyboard); }
    }
}
#endif
