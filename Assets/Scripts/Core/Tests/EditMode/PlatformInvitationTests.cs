using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class PlatformInvitationTests
    {
        [TestCase("1", "a", false, true)]
        [TestCase("1", "a", true, false)]
        [TestCase("2", "a", false, false)]
        [TestCase("1", "b", false, false)]
        public void CancelActsOnlyOnDisplayedParty(string id, string owner, bool joined, bool allowed)
        {
            var displayed = new PlatformLobby("1", "a", new[] { "a" });
            var current = new PlatformLobby(id, owner, joined ? new[] { owner, "b" } : new[] { owner });
            var service = new Lobby { CurrentLobby = current };
            Assert.That(PlatformInvitation.TryLeave(service, displayed), Is.EqualTo(allowed));
            Assert.That(service.Left, Is.EqualTo(allowed ? 1 : 0));
        }

        [Test]
        public void BothMembersMustStillMatchWhenLeavingAFullParty()
        {
            var displayed = new PlatformLobby("1", "a", new[] { "a", "b" });
            var service = new Lobby { CurrentLobby = new PlatformLobby("1", "a", new[] { "a", "c" }) };
            Assert.That(PlatformInvitation.TryLeave(service, displayed), Is.False);
            service.CurrentLobby = displayed;
            Assert.That(PlatformInvitation.TryLeave(service, displayed), Is.True);
            Assert.That(PlatformInvitation.TryLeave(service, displayed), Is.False);
            Assert.That(service.Left, Is.EqualTo(1));
        }

        private sealed class Lobby : IPlatformLobbyService
        {
            public PlatformLobby CurrentLobby { get; set; }
            public Action BeforeOpen;
            public Action AfterCreate;
            public int Opened;
            public int Left;
            public event Action<string> JoinRequested { add { } remove { } }

            public Task<PlatformLobby> CreateLobbyAsync(CancellationToken cancellation)
            {
                Assert.That(CurrentLobby, Is.Null);
                var lobby = CurrentLobby = new PlatformLobby("1", "a", new[] { "a" });
                AfterCreate?.Invoke();
                return Task.FromResult(lobby);
            }

            public Task<PlatformLobby> JoinLobbyAsync(string id, CancellationToken cancellation) =>
                throw new NotSupportedException();

            public void OpenInviteOverlay()
            {
                BeforeOpen?.Invoke();
                Opened++;
            }

            public void LeaveLobby()
            {
                Left++;
                CurrentLobby = null;
            }
        }

        [Test]
        public async Task FailedOverlayReleasesOnlyNewSoloLobbyAndAllowsRetry()
        {
            var service = new Lobby { BeforeOpen = () => throw new InvalidOperationException("overlay") };
            var failure = Assert.ThrowsAsync<InvalidOperationException>(() =>
                PlatformInvitation.OpenAsync(service, CancellationToken.None));
            Assert.That(failure.Message, Is.EqualTo("overlay"));
            Assert.That(service.CurrentLobby, Is.Null);
            service.BeforeOpen = null;
            await PlatformInvitation.OpenAsync(service, CancellationToken.None);
            Assert.That(service.Left, Is.EqualTo(1));
            Assert.That(service.Opened, Is.EqualTo(1));
            Assert.That(service.CurrentLobby, Is.Not.Null);
        }

        [Test]
        public void CancellationAfterCreationReleasesNewSoloLobby()
        {
            using var cancellation = new CancellationTokenSource();
            var service = new Lobby { AfterCreate = cancellation.Cancel };
            Assert.CatchAsync<OperationCanceledException>(() => PlatformInvitation.OpenAsync(service, cancellation.Token));
            Assert.That(service.Left, Is.EqualTo(1));
            Assert.That(service.Opened, Is.Zero);
        }

        [TestCase(true, "1", "a", false)]
        [TestCase(false, "1", "a", true)]
        [TestCase(false, "1", "b", false)]
        [TestCase(false, "2", "a", false)]
        public void FailurePreservesExistingPartyOrChangedLobby(bool existing, string id, string owner, bool joined)
        {
            var saved = new PlatformLobby(id, owner, joined ? new[] { owner, "b" } : new[] { owner });
            var service = new Lobby { CurrentLobby = existing ? saved : null };
            service.AfterCreate = () => service.CurrentLobby = saved;
            service.BeforeOpen = () => throw new InvalidOperationException("overlay");
            Assert.ThrowsAsync<InvalidOperationException>(() => PlatformInvitation.OpenAsync(service, CancellationToken.None));
            Assert.That(service.Left, Is.Zero);
            Assert.That(service.CurrentLobby, Is.SameAs(saved));
        }
    }
}
