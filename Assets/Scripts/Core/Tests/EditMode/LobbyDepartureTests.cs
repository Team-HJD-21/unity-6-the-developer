using System;
using NUnit.Framework;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Tests
{
    public sealed class LobbyDepartureTests
    {
        private static PlatformLobby Party(string owner, params string[] members) => new PlatformLobby("90", owner, members);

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
