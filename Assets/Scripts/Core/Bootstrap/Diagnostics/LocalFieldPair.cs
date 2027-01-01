// Stage_1 개발 빌드를 사람이 직접 조작하는 2인 실행 경로입니다.
// 자동 검사처럼 이동·터렛·시간을 조작하지 않고 출격 후에는 게임의 입력을 그대로 사용합니다.
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using App = UnityEngine.Application;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public static class LocalFieldPair
    {
        private const string Option = "--core-play-pair";

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
        // 비교용 두 창에서만 두 번째 출격 지점을 임시로 옮깁니다. 원본 Scene과 일반 출격에는 적용하지 않습니다.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void EnablePairedStart()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (TryRead(args, out _, out _) && Array.IndexOf(args, "--core-play-together") >= 0)
                SceneManager.sceneLoaded += PositionGuestStart;
        }

        private static void PositionGuestStart(Scene scene, LoadSceneMode mode)
        {
            if (scene.path != AppRoot.DefaultStage1Scene) return;
            PlayerStart leader = null, guest = null;
            foreach (var start in UnityEngine.Object.FindObjectsByType<PlayerStart>(FindObjectsSortMode.None))
            {
                if (start.gameObject.scene != scene || !start.isActiveAndEnabled) continue;
                if (start.SlotIndex == 0) leader = start;
                if (start.SlotIndex == 1) guest = start;
            }
            if (leader == null || guest == null) throw new InvalidOperationException("Both PlayerStart slots are required.");
            guest.transform.position = leader.Position + Vector3.right * 3f;
            Debug.Log($"CORE_PAIR_START host={leader.Position} guest={guest.Position}");
        }
#endif

        /// <summary>개발용 로컬 두 창과 자동 검사, Steam 출격을 한 실행에서 섞지 않습니다.</summary>
        public static bool TryRead(string[] args, out bool host, out ushort port)
        {
            host = false;
            port = 0;
            int i = Array.IndexOf(args, Option);
            if (i < 0 || i + 2 >= args.Length || Array.LastIndexOf(args, Option) != i ||
                Array.IndexOf(args, "--core-network-role") >= 0 || Array.IndexOf(args, "-teamhjd-steam") >= 0 ||
                Array.IndexOf(args, "-teamhjd-invite") >= 0) return false;
            if (args[i + 1] != "host" && args[i + 1] != "client") return false;
            if (!ushort.TryParse(args[i + 2], NumberStyles.None, CultureInfo.InvariantCulture, out port) ||
                port == 0) return false;
            host = args[i + 1] == "host";
            return true;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static async void Launch()
        {
            string[] args = Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, Option) < 0) return;
            try
            {
                var binding = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
                if (binding == null || binding.gameObject.scene.name != "Stage_1" ||
                    !TryRead(args, out bool host, out ushort port))
                    throw new InvalidOperationException("Use the Stage_1 development build with --core-play-pair host|client PORT.");
                binding.ConfigureEntry(InitialStageNetworkEntry.Manual);
                App.runInBackground = true;
                // Stage를 직접 시작했을 때도 귀환과 재출격은 Startup과 같은 GameFlow를 사용합니다.
                var app = UnityEngine.Object.FindAnyObjectByType<AppRoot>();
                if (app == null) throw new InvalidOperationException("Missing AppRoot for the local pair.");
                app.ConfigureGameFlow(new Domain.GameFlowRoutes("Assets/Scenes/Bootstrap/Startup.unity", AppRoot.DefaultHubScene));
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(app.destroyCancellationToken, App.exitCancellationToken);
                deadline.CancelAfter(TimeSpan.FromSeconds(90));
                await ConnectAsync(binding, host, port, deadline.Token);

                var descriptor = binding.Matches.Descriptor;
                Debug.Log($"CORE_PAIR_READY match={descriptor.Config.MatchId.Value} participants={descriptor.Participants.Count} " +
                    $"partner={binding.FieldPartner.Value.Player.Value} build={App.buildGUID}");
                // 무인 실행만 종료한다. 창을 띄운 경우 매치 수명은 게임에 맡긴다.
                bool capture = Array.IndexOf(args, "--core-play-capture") >= 0;
                if (App.isBatchMode && Array.IndexOf(args, "--core-play-rescue") >= 0)
                {
                    // 구조 입력 검사는 실제 Player가 있는 개발 빌드 전용 관찰자가 담당한다.
                    await Task.Delay(60000, deadline.Token);
                    throw new TimeoutException("Rescue verification did not complete.");
                }
                if (App.isBatchMode && Array.IndexOf(args, "--core-play-roundtrip") >= 0)
                {
                    await LocalFieldRoundTrip.Run(app, host, deadline.Token);
                    App.Quit(0);
                    return;
                }
                if (App.isBatchMode || capture)
                {
                    await Task.Delay(capture ? 9000 : 3500, deadline.Token);
                    if (binding.Matches?.Descriptor != descriptor || !binding.FieldPartner.HasValue)
                        throw new InvalidOperationException("Partner disappeared during the initial field sync.");
                    if (capture)
                    {
                        Debug.Log($"CORE_PAIR_FRAME cameras={Camera.allCamerasCount} frames={Time.frameCount} " +
                            $"size={Screen.width}x{Screen.height} health={binding.FieldPartner.Value.Health}");
                        CaptureField(Path.ChangeExtension(App.consoleLogPath, ".png"));
                    }
                    await Task.Delay(host ? 4500 : 2500, deadline.Token);
                    App.Quit(0);
                }
            }
            catch (Exception error)
            {
                if (App.exitCancellationToken.IsCancellationRequested) return;
                Debug.LogError($"CORE_PAIR_FAILED {error}");
                if (!App.isEditor) App.Quit(1);
            }
        }

        // 숨겨진 Windows Player의 화면 버퍼는 검게 남을 수 있어 실제 카메라와 HUD를 한 프레임만 별도 출력합니다.
        internal static void CaptureField(string path, int width = 0, int height = 0)
        {
            Camera camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("No field camera.");
            var previous = camera.targetTexture;
            var active = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width > 0 ? width : Screen.width, height > 0 ? height : Screen.height,
                24, RenderTextureFormat.ARGB32);
            var pixels = path == null ? null : new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            var overlays = new System.Collections.Generic.List<(Canvas canvas, Camera camera, float distance, float scale)>();
            var sorting = new System.Collections.Generic.List<(Canvas canvas, int layer, int order)>();
            // Overlay를 카메라에 붙이면 기본 레이어의 월드 스프라이트가 HUD 위에 그려질 수 있습니다.
            // 캡처 중에만 HUD 사이의 기존 순서를 유지하면서 맨 위 정렬 레이어에 올립니다.
            var layers = SortingLayer.layers;
            var top = layers[0];
            foreach (var layer in layers)
                if (layer.value > top.value) top = layer;
            try
            {
                camera.targetTexture = target;
                foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                {
                    if (!canvas.isRootCanvas || canvas.renderMode != RenderMode.ScreenSpaceOverlay) continue;
                    overlays.Add((canvas, canvas.worldCamera, canvas.planeDistance, canvas.scaleFactor));
                    foreach (var child in canvas.GetComponentsInChildren<Canvas>(true))
                        if (child == canvas || child.overrideSorting)
                            sorting.Add((child, child.sortingLayerID, child.sortingOrder));
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = camera;
                    canvas.planeDistance = Mathf.Max(1f, camera.nearClipPlane + .1f);
                    // 일괄 검사에서 Game View가 작아도 지정한 폭에 맞춰 같은 기준 좌표를 렌더링합니다.
                    if (width > 0) canvas.scaleFactor *= (float)width / Screen.width;
                }
                foreach (var item in sorting)
                {
                    item.canvas.sortingLayerID = top.id;
                    item.canvas.sortingOrder = item.order;
                }
                Canvas.ForceUpdateCanvases();
                camera.Render();
                if (path == null) return;
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            }
            finally
            {
                foreach (var overlay in overlays)
                {
                    overlay.canvas.planeDistance = overlay.distance;
                    overlay.canvas.worldCamera = overlay.camera;
                    overlay.canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    overlay.canvas.scaleFactor = overlay.scale;
                }
                foreach (var item in sorting)
                {
                    item.canvas.sortingLayerID = item.layer;
                    item.canvas.sortingOrder = item.order;
                }
                camera.targetTexture = previous;
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(pixels);
            }
        }

        private static async Task ConnectAsync(InitialStageNetworkBinding binding, bool host, ushort port,
            CancellationToken cancellation)
        {
            while (binding.Connection == null)
            {
                cancellation.ThrowIfCancellationRequested();
                await Task.Yield();
            }
            var session = (NgoNetworkSession)binding.Connection;
            var transport = session.Manager.NetworkConfig.NetworkTransport as UnityTransport;
            if (transport == null || UnityEngine.Object.FindAnyObjectByType<AppRoot>()?.Platform is SteamPlatformService)
                throw new InvalidOperationException("Local pair requires offline UTP.");
            transport.SetConnectionData("127.0.0.1", port, "127.0.0.1");
            if (!(host ? binding.TryStartHost() : binding.TryStartClient()))
                throw new InvalidOperationException("Local connection rejected.");
            if (host) Debug.Log("CORE_PAIR_LISTENING");

            // NGO 연결 수만 보고 출격하면 한 명짜리 판이 먼저 열릴 수 있다.
            if (host)
            {
                while (session.ConnectedClientCount != 2 || session.ConnectedPeerIds.Count != 2)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (!session.IsListening) throw new InvalidOperationException("Host closed.");
                    await Task.Yield();
                }
                await binding.StartAfterSceneTravelAsync(cancellation);
            }
            while (binding.Matches?.IsGameplayRunning != true || !binding.FieldPartner.HasValue)
            {
                cancellation.ThrowIfCancellationRequested();
                if (!session.IsListening || !string.IsNullOrEmpty(binding.LastFailure))
                    throw new InvalidOperationException("Local match failed. " + binding.LastFailure);
                await Task.Yield();
            }
        }
    }
}
#endif
