using NUnit.Framework;
using TeamHJD.Game.Infrastructure;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class SteamDemoLaunchTests
    {
        [Test]
        public void DemoUsesOnlyTheSevenReleaseScenesStartingWithStartup()
        {
            var scenes = TeamHJD.Game.Editor.DemoCandidateBuild.GetDemoScenes();
            Assert.That(scenes[0], Is.EqualTo("Assets/Scenes/Bootstrap/Startup.unity"));
            Assert.That(scenes, Is.EquivalentTo(new[]
            {
                "Assets/Scenes/Bootstrap/Startup.unity",
                "Assets/Scenes/Gameplay/Stage_1.unity",
                "Assets/Scenes/Gameplay/BossRoom/Stage_1_BossRoom.unity",
                "Assets/Scenes/Spaceship/Spaceship.unity",
                "Assets/Scenes/Spaceship/LeftRoom.unity",
                "Assets/Scenes/Spaceship/RightRoom.unity",
                "Assets/Scenes/Presentation/Credits.unity"
            }));
        }

        [Test]
        public void OnlyExplicitSteamOrColdLobbyInviteRequiresTheSdk()
        {
            Assert.That(SteamAppSettings.RequestsSteam(new[] { "game", "-teamhjd-steam" }), Is.True);
            Assert.That(SteamAppSettings.RequestsSteam(new[] { "game", "+connect_lobby", "109775243000000001" }), Is.True);
            Assert.That(SteamAppSettings.RequestsSteam(new[] { "game", "--core-play-pair", "host" }), Is.False);
            Assert.That(SteamAppSettings.RequestsSteam(new[] { "game", "+connect_lobby" }), Is.False);
            foreach (string id in new[] { "0", "-1", "", "18446744073709551616", "other" })
                Assert.That(SteamAppSettings.RequestsSteam(new[] { "+connect_lobby", id }), Is.False);
        }

        [Test]
        public void DifferentMissingAndEmptyBuildIdentitiesAreRejected()
        {
            var id = System.Guid.NewGuid();
            Assert.That(SteamAppSettings.SameBuild(id.ToString("N"), id.ToString()), Is.True);
            Assert.That(SteamAppSettings.SameBuild(id.ToString(), System.Guid.NewGuid().ToString()), Is.False);
            Assert.That(SteamAppSettings.SameBuild(id.ToString(), null), Is.False);
            Assert.That(SteamAppSettings.SameBuild("unknown", "unknown"), Is.False);
            Assert.That(SteamAppSettings.SameBuild(System.Guid.Empty.ToString(), System.Guid.Empty.ToString()), Is.False);
        }
    }
}
