using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class FieldTurretCampaignSaveTests
{
    private Scene _scene;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        _scene = SceneManager.CreateScene("Turret campaign save test");
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_scene.IsValid()) yield return SceneManager.UnloadSceneAsync(_scene);
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator HostCampaignRestoresStageNodeRanksSharedTokensAndPower()
    {
        string directory = Path.Combine(Application.temporaryCachePath, "TurretCampaignTests", Guid.NewGuid().ToString("N"));
        using var store = new BinaryCheckpointStore(directory, deleteOnDispose: true);
        using var input = new InputLockService();
        PlayerId host = new("turret-save-host");
        var author = SpawnPlayer(host, input);
        var skills = author.GetComponent<PlayerSkillResearch>();
        int remaining;
        using (var save = OpenGrowth(store, host, author))
        {
            Assert.That(author.GetComponent<PlayerExperience>().AddExperience(3900), Is.True);
            Assert.That(author.GetComponent<PlayerBaseStats>().TryClaimAllRewards(), Is.True);
            int earned = skills.Tokens;
            Assert.That(earned, Is.GreaterThanOrEqualTo(5));
            var campaign = Campaign(skills, "first", save);
            Assert.That(campaign.TryPurchase("CU_C1"), Is.True);
            Assert.That(skills.Tokens, Is.EqualTo(earned - 2));
            Assert.That(campaign.TryAdvanceStage(2, 0), Is.True);
            Assert.That(campaign.TryPurchase("CU_E1"), Is.True);
            Assert.That(skills.TryUpgrade(PlayerSkillId.Bomb), Is.True);
            Assert.That(campaign.Tokens, Is.EqualTo(earned - 5));
            remaining = skills.Tokens;
            save.Flush();
        }
        author.SetActive(false);

        var reader = SpawnPlayer(host, input);
        using var restoredSave = OpenGrowth(store, host, reader);
        var restoredSkills = reader.GetComponent<PlayerSkillResearch>();
        var restored = Campaign(restoredSkills, "first", restoredSave);
        var otherCampaign = Campaign(restoredSkills, "second", restoredSave);
        Assert.That(restored.UnlockedStage, Is.EqualTo(2));
        Assert.That(restored.Progress.GetRank("CU_C1"), Is.EqualTo(1));
        Assert.That(restored.Progress.GetRank("CU_E1"), Is.EqualTo(1));
        Assert.That(restored.Tokens, Is.EqualTo(remaining));
        Assert.That(restoredSkills.Level(PlayerSkillId.Bomb), Is.EqualTo(2));
        Assert.That(otherCampaign.UnlockedStage, Is.EqualTo(1));
        Assert.That(otherCampaign.Progress.GetRank("CU_C1"), Is.Zero);
        Assert.That(otherCampaign.Tokens, Is.EqualTo(remaining));

        var anotherHost = new PlayerId("other-host");
        var otherActor = SpawnPlayer(anotherHost, input);
        using var otherSave = OpenGrowth(store, anotherHost, otherActor);
        var otherHostCampaign = Campaign(otherActor.GetComponent<PlayerSkillResearch>(), "first", otherSave);
        Assert.That(otherHostCampaign.UnlockedStage, Is.EqualTo(1));
        Assert.That(otherHostCampaign.Progress.GetRank("CU_C1"), Is.Zero);
        Assert.That(otherHostCampaign.Tokens, Is.Zero);

        var field = new GameObject("Restored research field");
        SceneManager.MoveGameObjectToScene(field, _scene);
        var controller = field.AddComponent<FieldTurretController>();
        Assert.That(controller.TrySetMaximumPower(500), Is.True);
        Assert.That(restored.TryApplyToField(controller, null), Is.True);
        Assert.That(controller.MaximumPower, Is.EqualTo(550));
        yield return null;
        Assert.That(restoredSkills.Tokens, Is.EqualTo(remaining));
    }

    private GameObject SpawnPlayer(PlayerId id, InputLockService input)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var actor = Object.Instantiate(prefab, new Vector3(60000, 60000), Quaternion.identity);
        SceneManager.MoveGameObjectToScene(actor, _scene);
        actor.GetComponent<PlayerInputHandler>().enabled = false;
        actor.GetComponent<PlayerMovement>().enabled = false;
        actor.GetComponent<Rigidbody2D>().simulated = false;
        (actor.GetComponent<PlayerActorIdentity>() ?? actor.AddComponent<PlayerActorIdentity>()).Bind(id, 0);
        actor.GetComponent<PlayerControlState>().BindHub(input);
        return actor;
    }

    private static GrowthSaveService OpenGrowth(ICheckpointStore store, PlayerId owner, GameObject actor)
    {
        var config = new MatchConfig(new MatchId("turret-save-test"), MatchMode.Story, new StageId("stage-1"),
            new DefinitionId("normal"), "test", 1, new[] { new PlayerLoadoutSnapshot(owner, null) });
        var context = new CheckpointCaptureContext(config, 0, Guid.NewGuid());
        var sources = actor.GetComponentsInChildren<MonoBehaviour>(true).OfType<IGrowthCheckpointParticipant>();
        var save = new GrowthSaveService(store, new BinaryCheckpointPayloadCodec(),
            GrowthSaveService.SlotForOwner("player/" + owner.Value), () => context, sources);
        try { save.Load(); return save; }
        catch { save.Dispose(); throw; }
    }

    private static FieldTurretResearchSession Campaign(IFieldTurretCampaignResearchOwner owner, string campaign, GrowthSaveService save) =>
        new(owner.ReadCampaignResearch(campaign), () => true, () => true,
            research => owner.TryCommitCampaignResearch(campaign, research, save.Flush), () => owner.ResearchTokens);
}
