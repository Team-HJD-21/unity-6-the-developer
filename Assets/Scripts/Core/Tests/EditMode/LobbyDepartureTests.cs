using System;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Infrastructure;

namespace TeamHJD.Game.Tests
{
    public sealed class LobbyDepartureTests
    {
        private static PlatformLobby Party(string owner, params string[] members) => new PlatformLobby("90", owner, members);

        [Test]
        public void CancelledSignInDoesNotDispatchSteamLaunch()
        {
            using var steam = new SteamPlatformService(1);
            int launches = 0;
            steam.SignedIn += () => launches++;
            // 취소는 네이티브 SDK 호출 전에 처리되어야 한다.
            Assert.Throws<OperationCanceledException>(() => steam.SignInAsync(new CancellationToken(true)));
            Assert.That(launches, Is.Zero);
            Assert.That(steam.CurrentUser, Is.Null);
            Assert.That(steam.IsInitialized, Is.False);
        }

        [TestCase(0)]
        [TestCase(99)]
        public void LosingAccountClearsDepartureAndDoesNotReplayLaunch(int observedId)
        {
            using var steam = new SteamPlatformService(1);
            var type = typeof(SteamPlatformService);
            var lobby = Party("52", "52", "67");
            type.GetProperty(nameof(steam.CurrentUser)).SetValue(steam, new PlatformUser("steam", "52", "Host"));
            type.GetProperty(nameof(steam.CurrentLobby)).SetValue(steam, lobby);
            type.GetProperty(nameof(steam.Departure)).SetValue(steam, new LobbyDeparture(lobby, "52"));
            int launches = 0;
            steam.SignedIn += () => launches++;

            // Steam SDK 호출 없이 계정 관측만 재현합니다. 기존 계정으로 돌아와도 이전 출격은 끝난 상태입니다.
            var observe = type.GetMethod("ObserveAccount", BindingFlags.NonPublic | BindingFlags.Instance);
            observe.Invoke(steam, new object[] { (ulong)observedId });
            Assert.That(steam.CurrentLobby, Is.Null);
            Assert.That(steam.Departure, Is.Null);
            observe.Invoke(steam, new object[] { 52UL });
            Assert.That(steam.CurrentUser != null, Is.EqualTo(observedId == 0));
            Assert.That(steam.Departure, Is.Null);
            Assert.That(launches, Is.Zero);
        }

        [TestCase("52", true, 67)]
        [TestCase("67", false, 52)]
        public void EachAccountPinsOnlyItsPartner(string local, bool host, int other)
        {
            var departure = new LobbyDeparture(Party("52", "67", "52"), local);
            Assert.That(departure.IsHost, Is.EqualTo(host));
            Assert.That(departure.PeerId, Is.EqualTo((ulong)other));
            Assert.That(departure.Matches(Party("52", "52", "67")), Is.True);
            Assert.That(departure.Matches(Party("52", "52", "75")), Is.False);
            Assert.That(departure.Matches(Party("67", "52", "67")), Is.False);
            Assert.That(departure.Matches(Party("52", "52")), Is.False);
            Assert.That(departure.Matches(new PlatformLobby("99", "52", new[] { "52", "67" })), Is.False);
            Assert.That(departure.Matches(null), Is.False);
        }

        [TestCase("52", "52", "52")]
        [TestCase("52", "52", "0")]
        [TestCase("52", "52", "065")]
        [TestCase("52", "52", "-1")]
        [TestCase("52", "52", "18446744073709551616")]
        [TestCase("52", "50", "67")]
        [TestCase("77", "52", "67")]
        public void InvalidOrUnrelatedAccountCannotDepart(string local, string first, string second)
        {
            Assert.Throws<InvalidOperationException>(() => new LobbyDeparture(Party("52", first, second), local));
        }

        [Test]
        public void NoSoloFallbackOrThirdParticipant()
        {
            Assert.Throws<InvalidOperationException>(() => new LobbyDeparture(null, "52"));
            Assert.Throws<InvalidOperationException>(() => new LobbyDeparture(Party("52", "52"), "52"));
            Assert.Throws<InvalidOperationException>(() => new LobbyDeparture(Party("52", "52", "67", "68"), "52"));
        }
    }
}
