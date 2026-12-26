using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class LocalFieldPairTests
    {
        [TestCase("host", true)]
        [TestCase("client", false)]
        public void ExplicitRoleAndPortOnly(string role, bool expectedHost)
        {
            Assert.That(LocalFieldPair.TryRead(new[] { "game", "--core-play-pair", role, "51234" },
                out var host, out var port), Is.True);
            Assert.That(host, Is.EqualTo(expectedHost));
            Assert.That(port, Is.EqualTo(51234));
        }

        [TestCase("game")]
        [TestCase("game --core-play-pair")]
        [TestCase("game --core-play-pair host")]
        [TestCase("game --core-play-pair unknown 10")]
        [TestCase("game --core-play-pair host 65536")]
        [TestCase("game --core-play-pair client 0")]
        [TestCase("game --core-play-pair host 1 --core-play-pair client 2")]
        [TestCase("game -teamhjd-steam --core-play-pair host 1")]
        [TestCase("game --core-play-pair client 1 -teamhjd-invite")]
        [TestCase("game --core-play-pair host 1 --core-network-role client")]
        public void InvalidOrMixedOptionsDoNotLaunchInteractivePair(string line)
        {
            Assert.That(LocalFieldPair.TryRead(line.Split(' '), out _, out _), Is.False);
        }

        [TestCase("game --core-network-role host", "host")]
        [TestCase("game --core-network-role client", "client")]
        [TestCase("game --core-network-role unknown", null)]
        [TestCase("game --core-network-role", null)]
        [TestCase("game --core-play-pair host 51234", null)]
        public void NetworkProbeAndInteractivePairUseSeparateEntryPoints(string line, string role)
        {
            Assert.That(CoreNetworkBuild.ReadRole(line.Split(' ')), Is.EqualTo(role));
        }
    }
}
