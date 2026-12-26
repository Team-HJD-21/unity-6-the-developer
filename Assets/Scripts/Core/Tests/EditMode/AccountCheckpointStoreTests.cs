using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class AccountCheckpointStoreTests
    {
        private readonly CheckpointSlot _personal = GrowthSaveService.SlotForOwner("player/local-player");
        private readonly CheckpointSlot _field = GrowthSaveService.SlotForOwner("field/local-player/default/stage-1");
        private readonly CheckpointSlot _recovery = GrowthSaveService.SlotForOwner("recovery/local-player/default/stage-1");
        private string _folder;

        [SetUp]
        public void SetUp() => _folder = Path.Combine(UnityEngine.Application.temporaryCachePath, "AccountSaveTests", Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        [TestCase(false, 99)]
        [TestCase(true, 99)]
        [TestCase(true, 12)]
        public void OnlySameSteamAccountCanResumeStorage(bool connectionLost, int returningId)
        {
            // SDK 대신 Pump가 확인한 ID를 주입하고 실제 저장소의 읽기·쓰기를 검사합니다.
            using var steam = new SteamPlatformService(42);
            var type = typeof(SteamPlatformService);
            var initialized = type.GetProperty(nameof(steam.IsInitialized));
            var observe = type.GetMethod("ObserveAccount", BindingFlags.Instance | BindingFlags.NonPublic);
            type.GetProperty(nameof(steam.CurrentUser)).SetValue(steam, new PlatformUser("steam", "12", "alias"));
            using var store = new AccountCheckpointStore(new BinaryCheckpointStore(_folder), steam);
            try
            {
                initialized.SetValue(steam, true);
                void Observe(ulong id) => observe.Invoke(steam, new object[] { id });
                Observe(12);
                var original = Data();
                store.SaveAsync(_personal, original).GetAwaiter().GetResult();
                if (connectionLost)
                {
                    Observe(0);
                    Observe(0);
                    Assert.That(steam.CurrentUser, Is.Null);
                    Assert.That(steam.IsAccountSuspended, Is.True);
                    Assert.That(steam.LastError, Does.Contain("연결을 확인"));
                    Assert.Catch<InvalidOperationException>(() => Read(store, _personal));
                    Assert.Catch<InvalidOperationException>(() => store.SaveAsync(_personal, Data()).GetAwaiter().GetResult());
                }

                Observe((ulong)returningId);
                Assert.That(steam.IsAccountSuspended, Is.False);
                if (returningId == 12)
                {
                    Assert.That(steam.CurrentUser.PlatformId, Is.EqualTo("12"));
                    Assert.That(steam.LastError, Is.Null);
                    Assert.That(Read(store, _personal).CheckpointId, Is.EqualTo(original.CheckpointId));
                    var next = Data();
                    store.SaveAsync(_personal, next).GetAwaiter().GetResult();
                    Assert.That(Read(store, _personal).CheckpointId, Is.EqualTo(next.CheckpointId));
                    return;
                }

                // 다른 ID를 본 뒤 기존 ID로 바꿔도 이전 판의 저장은 계속 차단합니다.
                Observe(12);
                Assert.That(steam.CurrentUser, Is.Null);
                // 취소한 로비 요청이 뒤늦게 실패해도 로그인 문제의 해결 방법은 그대로 노출합니다.
                type.GetProperty(nameof(steam.LastError)).SetValue(steam, "Lobby request failed.");
                Assert.That(steam.LastError, Does.Contain("다시 시작"));
                var retry = Assert.Throws<InvalidOperationException>(() => steam.SignInAsync(default).GetAwaiter().GetResult());
                Assert.That(retry.Message, Is.EqualTo(steam.LastError));
                Assert.Throws<InvalidOperationException>(() => Read(store, _personal));
                Assert.Throws<InvalidOperationException>(() => store.SaveAsync(_personal, Data()).GetAwaiter().GetResult());
            }
            finally { initialized.SetValue(steam, false); }
        }

        [Test]
        public void SameMachineSeparatesOfflineAccountsAndAppIdsAcrossRestarts()
        {
            var original = Data();
            var first = Data();
            var second = Data();
            using (var local = new BinaryCheckpointStore(_folder)) local.SaveAsync(_personal, original).GetAwaiter().GetResult();
            using (var a = Open("12"))
            {
                Assert.That(Read(a, _personal), Is.Null);
                a.SaveAsync(_personal, first).GetAwaiter().GetResult();
                a.SaveAsync(_field, Data()).GetAwaiter().GetResult();
            }
            using (var b = Open("13"))
            {
                Assert.That(Read(b, _personal), Is.Null);
                Assert.That(Read(b, _field), Is.Null);
                b.SaveAsync(_personal, second).GetAwaiter().GetResult();
            }
            using var nextA = Open("12");
            using var nextB = Open("13");
            using var otherApp = Open("12", 43);
            using var offline = new BinaryCheckpointStore(_folder);
            Assert.That(Read(nextA, _personal).CheckpointId, Is.EqualTo(first.CheckpointId));
            Assert.That(Read(nextB, _personal).CheckpointId, Is.EqualTo(second.CheckpointId));
            Assert.That(Read(offline, _personal).CheckpointId, Is.EqualTo(original.CheckpointId));
            Assert.That(Read(otherApp, _personal), Is.Null);
        }

        [Test]
        public void CampaignStageRecoveryAndPersonalSlotsStayIndependent()
        {
            using var account = Open("42");
            var data = Data();
            account.SaveAsync(_field, data).GetAwaiter().GetResult();
            Assert.That(Read(account, _field).CheckpointId, Is.EqualTo(data.CheckpointId));
            Assert.That(Read(account, _recovery), Is.Null);
            Assert.That(Read(account, _personal), Is.Null);
            Assert.That(Read(account, GrowthSaveService.SlotForOwner("field/local-player/second/stage-1")), Is.Null);
            Assert.That(Read(account, GrowthSaveService.SlotForOwner("field/local-player/default/stage-2")), Is.Null);
        }

        [Test]
        public void MissingOrChangedPlatformCannotReadOrOverwriteExistingFiles()
        {
            var runtime = new Platform { IsInitialized = false };
            using var store = new AccountCheckpointStore(new BinaryCheckpointStore(_folder), runtime);
            Assert.Throws<InvalidOperationException>(() => Read(store, _personal));
            runtime.IsInitialized = true;
            Assert.Throws<InvalidOperationException>(() => Read(store, _personal));
            runtime.CurrentUser = new PlatformUser("steam", "12", "alias");
            var original = Data();
            store.SaveAsync(_personal, original).GetAwaiter().GetResult();
            runtime.CurrentUser = new PlatformUser("steam", "12", "renamed");
            Assert.That(Read(store, _personal).CheckpointId, Is.EqualTo(original.CheckpointId));
            runtime.CurrentUser = new PlatformUser("steam", "13", "alias");
            Assert.Throws<InvalidOperationException>(() => store.SaveAsync(_personal, Data()).GetAwaiter().GetResult());
            Assert.Throws<InvalidOperationException>(() => Read(store, _personal));
            using var other = Open("13");
            Assert.That(Read(other, _personal), Is.Null);
        }

        [Test]
        public void InvalidSlotsAndClosedStoreRejectAccess()
        {
            using var account = Open("42");
            Assert.Throws<ArgumentException>(() => Read(account, default));
            account.Dispose();
            Assert.Throws<ObjectDisposedException>(() => Read(account, _personal));
        }

        [Test]
        public void AppUsesAccountStorageAndClientCannotOpenHostWorld()
        {
            var platform = new Platform { IsInitialized = true, CurrentUser = new PlatformUser("steam", "42", "alias") };
            using var app = new AppServices(platform: platform, sceneFlow: new UnitySceneFlow(),
                checkpointStore: new BinaryCheckpointStore(_folder), checkpointPayloads: new BinaryCheckpointPayloadCodec(),
                networkSession: new GuestSession());
            Assert.That(app.CheckpointStore, Is.TypeOf<AccountCheckpointStore>());
            var error = Assert.Throws<InvalidOperationException>(() => app.CreateCheckpointScope(null, null, null));
            Assert.That(error.Message, Does.Contain("Host"));
            app.CheckpointStore.SaveAsync(_personal, Data()).GetAwaiter().GetResult();
            Assert.That(Read(app.CheckpointStore, _personal), Is.Not.Null);
        }

        private sealed class GuestSession : INetworkSession
        {
            public NetworkConnectionState State => NetworkConnectionState.ConnectedClient;
            public bool IsServer => false;
            public ulong LocalConnectionId => 1;
            public event Action<NetworkConnectionState> StateChanged { add { } remove { } }
            public event Action<ulong> PeerConnected { add { } remove { } }
            public event Action<ulong> PeerDisconnected { add { } remove { } }
            public bool TryStartHost() => false;
            public bool TryStartClient() => false;
            public void Shutdown() { }
            public void Dispose() { }
        }

        private AccountCheckpointStore Open(string id, uint app = 42) =>
            new(new BinaryCheckpointStore(_folder), new Platform
            {
                IsInitialized = true, ApplicationId = app, CurrentUser = new PlatformUser("steam", id, "alias")
            });

        private static CheckpointData Read(ICheckpointStore store, CheckpointSlot slot) =>
            store.LoadAsync(slot).GetAwaiter().GetResult();

        private static CheckpointData Data() => new(Guid.NewGuid(), DateTimeOffset.UtcNow, new MatchId("a-match"),
            new StageId("stage-1"), new DefinitionId("normal"), MatchMode.Story, 1, "v1", 0, 1,
            new[] { new CheckpointSection("test", 1, CheckpointSectionKind.Progression, new byte[] { 1 }) });

        internal sealed class Platform : IPlatformRuntime, IPlatformAccountSuspension
        {
            public bool IsAccountSuspended => IsInitialized && CurrentUser == null;
            public string Provider => "steam";
            public uint ApplicationId { get; set; } = 42;
            public bool IsInitialized { get; set; }
            public PlatformUser CurrentUser { get; set; }
            public string LastError => null;
            public void Dispose() { }
            public void Pump() { }
            public Task<PlatformUser> SignInAsync(CancellationToken token) => Task.FromResult(CurrentUser);
        }
    }
}
