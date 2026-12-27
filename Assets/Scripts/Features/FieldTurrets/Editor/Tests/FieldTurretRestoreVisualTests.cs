// 실제 터렛 생성·월드/성장 복원 후 OFF 표시와 과열 표현의 일치를 검사합니다.
// 저장소 파일은 쓰지 않고 실제 제작 프리팹과 Feature writer를 메모리에서 왕복합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Content;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

public sealed class FieldTurretRestoreVisualTests
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;

    [Test]
    public void ResearchCatalogLoadsAllNodesWithStageRanksAndValidPrerequisites()
    {
        var nodes = FieldTurretResearchCatalog.Default.Nodes;
        Assert.That(nodes.Count, Is.EqualTo(26));
        Assert.That(nodes.All(node => node != null && !string.IsNullOrWhiteSpace(node.Id)), Is.True);
        Assert.That(nodes.Select(node => node.Id), Is.Unique);

        var stages = new int[7];
        int totalTokens = 0;
        foreach (var node in nodes)
        {
            Assert.That(FieldTurretResearchCatalog.Default.Find(node.Id), Is.SameAs(node));
            Assert.That(node.MaxRank, Is.InRange(1, 3));
            int previousStage = 1;
            for (int rank = 1; rank <= node.MaxRank; rank++)
            {
                var definition = node.GetRank(rank);
                Assert.That(definition.UnlockStage, Is.InRange(previousStage, 7), node.Id);
                Assert.That(definition.TokenCost, Is.Positive, node.Id);
                stages[definition.UnlockStage - 1]++;
                totalTokens += definition.TokenCost;
                previousStage = definition.UnlockStage;
            }

            if (node.Prerequisite == null) continue;
            Assert.That(nodes.Contains(node.Prerequisite), Is.True, node.Id);
            Assert.That(node.PrerequisiteRank, Is.InRange(1, node.Prerequisite.MaxRank), node.Id);
            Assert.That(node.Prerequisite.GetRank(node.PrerequisiteRank).UnlockStage,
                Is.LessThanOrEqualTo(node.GetRank(1).UnlockStage), node.Id);
        }

        Assert.That(stages, Is.EqualTo(new[] { 6, 9, 9, 6, 9, 9, 10 }));
        Assert.That(totalTokens, Is.EqualTo(108));
    }

    [UnityTest]
    public IEnumerator FieldTurretTestStageButtonUnlocksAndAppliesEveryAvailableResearch()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Tests/FieldTurretTest.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();
        yield return null;
        var tester = Object.FindFirstObjectByType<TeamHJD.Game.Debugging.FieldTurretTestController>();
        Assert.That(tester, Is.Not.Null);
        var controller = FieldTurretController.FindForScene(tester.gameObject.scene);
        Assert.That(controller, Is.Not.Null);
        var session = tester.ResearchSession;
        var panel = tester.GetComponent<FieldTurretResearchPanel>();
        panel.Open(session);
        yield return null;
        Assert.That(panel.IsOpen, Is.True);
        var catalog = FieldTurretResearchCatalog.Default;
        for (int expected = 1; expected <= 8; expected++)
        {
            Assert.That(session.UnlockedStage, Is.EqualTo(expected));
            foreach (var node in catalog.Nodes)
            {
                if (!FieldTurretResearchProgress.CanApplyEffect(node.Id)) continue;
                while ((controller.Research?.GetRank(node.Id) ?? 0) < node.GetRankLimit(expected))
                {
                    int before = controller.Research?.GetRank(node.Id) ?? 0;
                    Assert.That(session.TryPurchase(node.Id), Is.True, node.Id);
                    Assert.That(controller.Research?.GetRank(node.Id), Is.EqualTo(before + 1), node.Id);
                }
            }
            if (expected < 8) tester.CompleteResearchStage();
        }
        tester.CompleteResearchStage();
        Assert.That(session.UnlockedStage, Is.EqualTo(8));
        Assert.That(session.Tokens, Is.EqualTo(19));
        Assert.That(controller.Research.GetPurchaseStatus("TES_D", 8, 19),
            Is.EqualTo(FieldTurretResearchPurchaseResult.EffectUnavailable));
        Assert.That(controller.MaximumPower, Is.EqualTo((int)Math.Ceiling(controller.BaseMaximumPower * 1.3d)));
        var laser = Object.FindFirstObjectByType<FieldLaserTurret>();
        Assert.That(laser, Is.Not.Null);
        Assert.That(laser.EffectiveDamage, Is.EqualTo((int)Math.Ceiling(laser.Definition.Damage * 1.3d)));
        Assert.That(laser.EffectiveRange, Is.EqualTo(laser.Definition.Range * 1.1f).Within(.01f));
        var cannon = Object.FindFirstObjectByType<DefaultFieldCanonTurret>();
        var missile = Object.FindFirstObjectByType<DefaultFieldMissileTurret>();
        Assert.That(cannon, Is.Not.Null);
        Assert.That(missile, Is.Not.Null);
        Assert.That(cannon.EffectiveFireRate, Is.EqualTo(cannon.Definition.FireRate * 1.15f).Within(.01f));
        Assert.That(missile.EffectiveFireRate, Is.EqualTo(missile.Definition.FireRate * 1.15f).Within(.01f));
        Assert.That(cannon.EffectivePower, Is.EqualTo((int)Math.Ceiling(cannon.Definition.Power * .85d)));
        Assert.That(typeof(DefaultFieldCanonTurret).GetProperty("OverHeatTime", Fields).GetValue(cannon),
            Is.EqualTo(cannon.Definition.OverHeatTime * 1.3f).Within(.01f));
        Assert.That(typeof(DefaultFieldCanonTurret).GetProperty("CoolTime", Fields).GetValue(cannon),
            Is.EqualTo(cannon.Definition.CoolTime * .9f).Within(.01f));
        Assert.That(typeof(DefaultFieldMissileTurret).GetProperty("OverHeatMissileCount", Fields).GetValue(missile),
            Is.EqualTo(missile.Definition.OverHeatMissileCount + 3));
        Assert.That(typeof(DefaultFieldMissileTurret).GetProperty("CoolTime", Fields).GetValue(missile),
            Is.EqualTo(missile.Definition.CoolTime * .9f).Within(.01f));
        var unit = Object.FindFirstObjectByType<ControlUnitHealth>();
        Assert.That(unit, Is.Not.Null);
        var restored = new FieldTurretResearchSession(session.Capture(), () => false, () => false, _ => false);
        Assert.That(restored.TryApplyToField(controller, unit), Is.False);
        var host = new FieldTurretResearchSession(session.Capture(), () => true, () => false, _ => false);
        Assert.That(host.TryApplyToField(controller, unit), Is.True);
        Assert.That(controller.Research, Is.SameAs(host.Progress));
        Assert.That(unit.MaxHealth, Is.EqualTo((int)Math.Ceiling(unit.Definition.MaxHealth * 1.5d)));
        Assert.That(controller.Research.LaserFocusTime, Is.EqualTo(1.05f).Within(.01f));
        Assert.That(controller.Research.LaserMaxFocusBonus, Is.EqualTo(25f));
        Assert.That(controller.Research.LaserFocusGrace, Is.EqualTo(.3f).Within(.01f));
        yield return new ExitPlayMode();
    }

    [Test]
    public void ResearchHonorsStageRankLimitTokenCostAndCapacitorPrerequisite()
    {
        var empty = FieldTurretResearchProgress.Empty;
        Assert.That(empty.TryPurchase("CU_E1", 1, 6, out _, out _),
            Is.EqualTo(FieldTurretResearchPurchaseResult.StageLocked));
        Assert.That(empty.TryPurchase("CU_E1", 2, 6, out _, out _),
            Is.EqualTo(FieldTurretResearchPurchaseResult.MissingPrerequisite));
        Assert.That(empty.TryPurchase("CU_C1", 2, 1, out var unchanged, out int unchangedTokens),
            Is.EqualTo(FieldTurretResearchPurchaseResult.InsufficientTokens));
        Assert.That(unchanged, Is.SameAs(empty));
        Assert.That(unchangedTokens, Is.EqualTo(1));
        Assert.That(empty.TryPurchase("CU_C1", 1, 6, out var withCapacitor, out int tokens),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(tokens, Is.EqualTo(4));
        Assert.That(withCapacitor.TryPurchase("CU_E1", 2, tokens, out var withRectifier, out tokens),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(tokens, Is.EqualTo(2));
        Assert.That(withRectifier.IsEligibleForStage(1), Is.False);
        Assert.That(empty.TryPurchase("ALL_H", 1, tokens, out var firstRank, out tokens),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(firstRank.TryPurchase("ALL_H", 1, tokens, out _, out _),
            Is.EqualTo(FieldTurretResearchPurchaseResult.RankLimit));
        Assert.That(firstRank.TryPurchase("ALL_H", 2, tokens, out var secondRank, out tokens),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(secondRank.GetRank("ALL_H"), Is.EqualTo(2));
        Assert.That(tokens, Is.Zero);

        const string frame = "ALL_H";
        Assert.That(secondRank.GetPurchaseStatus(frame, 2, 1), Is.EqualTo(FieldTurretResearchPurchaseResult.RankLimit));
        Assert.That(FieldTurretResearchProgress.GetRankLimit(frame, 3), Is.EqualTo(3));
        Assert.That(secondRank.TryPurchase(frame, 3, 1, out var thirdRank, out int remaining),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(remaining, Is.Zero);
        Assert.That(thirdRank.GetRank(frame), Is.EqualTo(3));
        Assert.That(thirdRank.IsEligibleForStage(2), Is.False);
        Assert.That(thirdRank.IsEligibleForStage(3), Is.True);
        Assert.That(thirdRank.IsEligibleForStage(8), Is.True);
    }

    [UnityTest]
    public IEnumerator ResearchReconcilesActivePowerAndKeepsLatestModifiersAcrossRestore()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture(baseCapacity: 500);
        var actors = fixture.CreateActors(false);
        var cannon = actors.Single(a => a.Definition.Id.StartsWith("canon_"));
        cannon.SetDamageBonus(17);
        foreach (var actor in actors) Assert.That(actor.RequestActivation(true), Is.EqualTo(
            TeamHJD.Game.FieldTurrets.Contracts.FieldTurretActivationResult.Activated));
        yield return null;

        var codec = new BinaryCheckpointPayloadCodec();
        var growth = fixture.Controller.CreateGrowthParticipant();
        ICheckpointParticipant world = fixture.Controller;
        var oldGrowth = growth.Capture(fixture.Context, codec);
        var oldWorld = world.Capture(fixture.Context, codec);
        var controlUnit = fixture.CreateControlUnit();
        int baseHealth = controlUnit.MaxHealth;
        int damage = baseHealth / 2;
        Assert.That(controlUnit.ApplyDamage(damage), Is.True);
        var rotation = typeof(FieldTurretBase).GetProperty("RotationSpeed", Fields);
        var missile = actors.Single(a => a.Definition.Id.StartsWith("missile_"));
        var research = new FieldTurretResearchProgress(new Dictionary<string, int>
        {
            ["CU_H1"] = 1,
            ["CAN_R"] = 2,
            ["MIS_R"] = 1,
            ["CU_C1"] = 1,
            ["CU_E1"] = 1,
            ["ALL_D"] = 1,
            ["ALL_H"] = 2
        });
        Assert.That(fixture.Controller.TryApplyResearch(research, controlUnit), Is.True);
        int expectedUnitHealth = (int)Math.Ceiling(baseHealth * 110d / 100d);
        int expectedCurrentHealth = Mathf.RoundToInt((baseHealth - damage) / (float)baseHealth * expectedUnitHealth);
        Assert.That(controlUnit.MaxHealth, Is.EqualTo(expectedUnitHealth));
        Assert.That(controlUnit.CurrentHealth, Is.EqualTo(expectedCurrentHealth));
        Assert.That((float)rotation.GetValue(cannon), Is.EqualTo(600f).Within(0.01f));
        Assert.That((float)rotation.GetValue(missile), Is.EqualTo(275f).Within(0.01f));
        Assert.That(fixture.Controller.BaseMaximumPower, Is.EqualTo(500));
        Assert.That(fixture.Controller.MaximumPower, Is.EqualTo(550));
        Assert.That(cannon.MaxHealth, Is.EqualTo(600));
        Assert.That(cannon.CurrentHealth, Is.EqualTo(600));
        Assert.That(cannon.EffectiveDamage, Is.EqualTo(24));
        Assert.That(cannon.ReservedPower, Is.EqualTo(19));
        int expectedReservedPower = actors.Sum(actor => (int)Math.Ceiling(actor.Definition.Power * .95d));
        Assert.That(fixture.Controller.Budget.ReservedPower, Is.EqualTo(expectedReservedPower));

        var researchedWorld = world.Capture(fixture.Context, codec);
        var researchedGrowth = growth.Capture(fixture.Context, codec);
        Assert.That(fixture.Controller.TrySetMaximumPower(600), Is.True);
        Assert.That(fixture.Controller.MaximumPower, Is.EqualTo(660));

        foreach (var section in new[] { oldGrowth, researchedGrowth })
        {
            using var step = growth.PrepareRestore(fixture.Restore(section), section, codec);
            step.Apply();
            Assert.That(fixture.Controller.MaximumPower, Is.EqualTo(550));
        }

        foreach (var section in new[] { oldWorld, researchedWorld })
        {
            using var step = world.PrepareRestore(fixture.Restore(section), section, codec);
            step.Apply();
            ((ICheckpointReferenceRestoreStep)step).ResolveReferences();
            cannon = fixture.Actors.Single(a => a.Definition.Id.StartsWith("canon_"));
            Assert.That(cannon.CurrentHealth, Is.EqualTo(600));
            Assert.That(cannon.EffectiveDamage, Is.EqualTo(24));
            Assert.That(cannon.ReservedPower, Is.EqualTo(19));
            Assert.That(fixture.Controller.Budget.ReservedPower, Is.EqualTo(expectedReservedPower));
            yield return null;
        }
    }

    [UnityTest]
    public IEnumerator LegacyGrowthRestoresBaseCapacity()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        fixture.CreateActors(false);
        yield return null;
        var codec = new BinaryCheckpointPayloadCodec();
        var growth = fixture.Controller.CreateGrowthParticipant();
        var section = growth.Capture(fixture.Context, codec);
        foreach (int capacity in new[] { 100, 1000 })
        {
            var old = WithLegacyCapacity(section, capacity);
            using var step = growth.PrepareRestore(fixture.Restore(old), old, codec);
            step.Apply();
            Assert.That(fixture.Controller.MaximumPower, Is.EqualTo(capacity));
        }
    }

    [UnityTest]
    public IEnumerator StageOneLegacyGrowthKeepsLevelAndIgnoresRetiredBranch()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture(baseCapacity: 500, stageId: "initial-stage");
        var cannon = fixture.CreateActors(false).Single(actor => actor.Definition.Id == "canon_stage1_lv1");
        string cannonId = cannon.CaptureActorState().EntityId.Value;
        var catalog = AssetDatabase.LoadAssetAtPath<FieldTurretLevelUpgradeCatalog>(
            "Assets/Data/FieldTurrets/FieldTurretLevelUpgrade_Stage1.asset");
        fixture.Controller.ConfigureCheckpointContent(catalog);
        yield return null;

        var codec = new BinaryCheckpointPayloadCodec();
        var growth = fixture.Controller.CreateGrowthParticipant();
        var capacitor = new FieldTurretResearchProgress(new Dictionary<string, int>
        {
            ["CU_C1"] = 1
        });

        foreach (int oldCapacity in new[] { 100, 1000 })
        {
            var legacy = codec.Write(growth.Key, 1, growth.Kind, writer =>
            {
                writer.Write(oldCapacity);
                writer.Write(1);
                codec.WriteText(writer, cannonId);
                codec.WriteText(writer, "canon_stage1_lv2");
                codec.WriteText(writer, "canon_high_firepower");
                writer.Write(1);
                writer.Write(17);
            });
            foreach (var research in new[] { null, capacitor })
            {
                Assert.That(fixture.Controller.TryApplyResearch(research), Is.True);
                Assert.That(fixture.Controller.TrySetMaximumPower(600), Is.True);
                using var step = growth.PrepareRestore(fixture.Restore(legacy), legacy, codec);
                step.Apply();

                Assert.That(fixture.Controller.BaseMaximumPower, Is.EqualTo(500));
                Assert.That(fixture.Controller.MaximumPower, Is.EqualTo(research == null ? 500 : 550));
                var restored = fixture.Actors.Single(actor => actor.Definition.Id == "canon_stage1_lv2");
                Assert.That(restored.EffectiveDamage, Is.EqualTo(restored.Definition.Damage + 17));
                Assert.That(restored.EffectivePower, Is.EqualTo(restored.Definition.Power));
                Assert.That(restored.EffectiveRange, Is.EqualTo(restored.Definition.Range));
                var runtime = restored.CaptureActorState().Runtime;
                Assert.That(runtime.DamageBonus, Is.EqualTo(17));
                var recaptured = growth.Capture(fixture.Context, codec);
                Assert.That(codec.Read(recaptured, 1, reader =>
                {
                    int basePower = reader.ReadInt32();
                    reader.BaseStream.Position = reader.BaseStream.Length;
                    return basePower;
                }), Is.EqualTo(500));
                yield return null;
            }
        }
    }

    private static CheckpointSection WithLegacyCapacity(CheckpointSection section, int capacity, int? reserved = null)
    {
        byte[] payload = section.CopyPayload();
        using var stream = new System.IO.MemoryStream(payload, writable: true);
        using var writer = new System.IO.BinaryWriter(stream);
        writer.Write(capacity);
        if (reserved.HasValue) writer.Write(capacity - reserved.Value);
        writer.Flush();
        return new CheckpointSection(section.Key, section.Version, section.Kind, payload);
    }

    [UnityTest]
    public IEnumerator ChangedAuthoring_PreservesKnownGrowthAndRetainsRemovedIds()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var original = fixture.CreateActors(false);
        original[0].SetDamageBonus(17);
        original[1].SetDamageBonus(23);
        yield return null;
        var codec = new BinaryCheckpointPayloadCodec();
        var growth = fixture.Controller.CreateGrowthParticipant();
        var saved = growth.Capture(fixture.Context, codec);
        string removedId = original[1].CaptureActorState().EntityId.Value;
        string keptId = original[0].CaptureActorState().EntityId.Value;
        Object.DestroyImmediate(original[1].gameObject);
        original[0].SetDamageBonus(0);
        fixture.CreateActors(false);
        using (var step = growth.PrepareRestore(fixture.Restore(saved), saved, codec)) step.Apply();
        var restored = fixture.Actors.Single(actor => actor.CaptureActorState().EntityId.Value == keptId);
        Assert.That(restored.EffectiveDamage, Is.EqualTo(restored.Definition.Damage + 17));
        Assert.That(fixture.Controller.GrowthRestoreWarnings.Count, Is.GreaterThan(0));
        var roundTrip = growth.Capture(fixture.Context, codec);
        var records = codec.Read(roundTrip, 1, reader =>
        {
            _ = reader.ReadInt32(); int count = reader.ReadInt32();
            var result = new System.Collections.Generic.Dictionary<string, int>();
            for (int i = 0; i < count; i++)
            {
                string id = codec.ReadText(reader); _ = codec.ReadText(reader); _ = codec.ReadText(reader);
                _ = reader.ReadInt32(); result.Add(id, reader.ReadInt32());
            }
            return result;
        });
        Assert.That(records[removedId], Is.EqualTo(23), "사라진 제작 ID도 저장에서 유실되면 안 됩니다.");
        Assert.That(records.Count, Is.EqualTo(fixture.Actors.Length + 1));
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator GrowthRestoresSavedLevelUsingTheAuthoredStageVariant()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture(baseCapacity: 250, stageId: "stage-2");
        var prefab = fixture.Controller.ResolveCheckpointPrefab("canon_stage2_lv1");
        var turret = FieldTurretFactory.Create(prefab, FieldTurretInitializationData.CreateDefault(prefab.Definition),
            fixture.Controller, Vector3.zero, Quaternion.identity);
        CheckpointActorFactory.EnsureIdentity(turret.gameObject);
        Assert.That(turret.TryGetEntityId(out var id), Is.True);
        turret.RequestActivation(true);
        Assert.That(turret.IsActivated, Is.True);

        var codec = new BinaryCheckpointPayloadCodec();
        var growth = fixture.Controller.CreateGrowthParticipant();
        var old = codec.Write(growth.Key, growth.Version, growth.Kind, writer =>
        {
            writer.Write(250);
            writer.Write(1);
            codec.WriteText(writer, id.Value);
            codec.WriteText(writer, "canon_stage1_lv2");
            codec.WriteText(writer, "");
            writer.Write(0);
            writer.Write(17);
        });

        using var restore = growth.PrepareRestore(fixture.Restore(old), old, codec);
        restore.Apply();
        var restored = fixture.Actors.Single();
        Assert.That(restored.TryGetEntityId(out var restoredId), Is.True);
        Assert.That(restoredId, Is.EqualTo(id));
        Assert.That(restored.Definition.Id, Is.EqualTo("canon_stage2_lv2"));
        Assert.That(restored.EffectiveDamage, Is.EqualTo(restored.Definition.Damage + 17));
        Assert.That(restored.ReservedPower, Is.EqualTo(25));
    }

    [UnityTest]
    public IEnumerator HistoricalPromotedCannonRestoresWithTheSharedStatusHealthRatio()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var prefab = fixture.Controller.ResolveCheckpointPrefab("canon_stage1_lv2");
        var turret = FieldTurretFactory.Create(prefab, FieldTurretInitializationData.CreateDefault(prefab.Definition),
            fixture.Controller, Vector3.zero, Quaternion.identity);
        CheckpointActorFactory.EnsureIdentity(turret.gameObject);
        turret.RequestActivation(true);
        Assert.That(turret.IsActivated, Is.True);

        var codec = new BinaryCheckpointPayloadCodec();
        ICheckpointParticipant world = fixture.Controller;
        var current = world.Capture(fixture.Context, codec);
        byte[] payload = current.CopyPayload();
        using (var stream = new System.IO.MemoryStream(payload, writable: true))
        using (var reader = new System.IO.BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        using (var writer = new System.IO.BinaryWriter(stream))
        {
            stream.Position = sizeof(int) * 3 + sizeof(double) * 2 + sizeof(bool);
            Assert.That(reader.ReadInt32(), Is.Zero, "Expected an empty auto-activation queue.");
            Assert.That(reader.ReadInt32(), Is.EqualTo(1));
            codec.ReadText(reader);
            Assert.That(codec.ReadText(reader), Is.EqualTo("canon_stage1_lv2"));
            writer.Write(500);
            writer.Write(250);
        }

        var historical = new CheckpointSection(current.Key, current.Version, current.Kind, payload);
        using var restore = world.PrepareRestore(fixture.Restore(historical), historical, codec);
        restore.Apply();
        ((ICheckpointReferenceRestoreStep)restore).ResolveReferences();

        var restored = fixture.Actors.Single();
        Assert.That(restored.Definition.Id, Is.EqualTo("canon_stage1_lv2"));
        Assert.That(restored.MaxHealth, Is.EqualTo(525));
        Assert.That(restored.CurrentHealth, Is.EqualTo(263));
        Assert.That(restored.IsActivated, Is.True);
        Assert.That(restored.ReservedPower, Is.EqualTo(restored.EffectivePower));
    }

    [UnityTest]
    public IEnumerator WorldAndGrowthRestoreKeepColdOffGunsUntintedAndLocksUnchanged()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        fixture.CreateActors(locked: true);
        fixture.CreateActors(locked: false);
        yield return null; // 실제 Start의 기존 OFF 회색부터 확인한다.
        AssertColdOff(fixture);

        var codec = new BinaryCheckpointPayloadCodec();
        ICheckpointParticipant world = fixture.Controller;
        var worldSection = world.Capture(fixture.Context, codec);
        var growth = fixture.Controller.CreateGrowthParticipant();
        var growthSection = growth.Capture(fixture.Context, codec);
        using (var step = growth.PrepareRestore(fixture.Restore(growthSection), growthSection, codec))
        {
            step.Apply();
            AssertColdOff(fixture); // Start 전에도 실제 생성 경로가 올바른 표시를 복원해야 한다.
            yield return null;
            AssertColdOff(fixture);
        }
        using (var step = world.PrepareRestore(fixture.Restore(worldSection), worldSection, codec))
        {
            step.Apply();
            ((ICheckpointReferenceRestoreStep)step).ResolveReferences();
            AssertColdOff(fixture);
            yield return null;
            AssertColdOff(fixture);
        }
    }

    [UnityTest]
    public IEnumerator CombatRestoreKeepsActiveAndCoolingOffHeatInTheSharedVisualPath()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var active = fixture.CreateActors(locked: false);
        var inactive = fixture.CreateActors(locked: false);
        yield return null;
        foreach (var actor in active)
        {
            actor.RequestActivation(true);
            Assert.That(actor.IsActivated, Is.True);
        }
        foreach (var actor in active.Concat(inactive))
            typeof(FieldTurretBase).GetMethod("BeginCooling", Fields).Invoke(actor, new object[] { 10f, .5f });
        // Field 시계는 고정한다. 냉각 완료를 기다리지 않고 실제 공통/무기 상태를 왕복한다.
        var codec = new BinaryCheckpointPayloadCodec();
        ICheckpointParticipant world = fixture.Controller;
        var section = world.Capture(fixture.Context, codec);
        using var step = world.PrepareRestore(fixture.Restore(section), section, codec);
        step.Apply();
        ((ICheckpointReferenceRestoreStep)step).ResolveReferences();
        var actors = fixture.Actors;
        Assert.That(actors.Count(a => a.IsActivated), Is.EqualTo(2));
        foreach (var actor in actors)
        {
            Assert.That(actor.IsCoolingDown, Is.True);
            Assert.That(Gun(actor).color, Is.EqualTo(Color.white));
            Assert.That((float)typeof(FieldTurretBase).GetField("_gunHeatStrength", Fields).GetValue(actor), Is.EqualTo(.5f));
        }
        yield return null; // 기존 LateUpdate가 복원된 열 비율로 실제 Heat Wave를 그리는지 확인한다.
        foreach (var actor in fixture.Actors)
        {
            var wave = (SpriteRenderer)typeof(FieldTurretBase).GetField("_gunHeatWave", Fields).GetValue(actor);
            Assert.That(wave, Is.Not.Null);
            Assert.That(wave.enabled, Is.True);
            Assert.That(wave.color.a, Is.EqualTo(.5f));
            Assert.That(wave.sortingLayerID, Is.EqualTo(Gun(actor).sortingLayerID));
            Assert.That(wave.sortingOrder, Is.GreaterThan(Gun(actor).sortingOrder));
            var led = Gun(actor).GetComponentInChildren<FieldTurretLedIndicator>().GetComponent<SpriteRenderer>();
            Assert.That(wave.sortingOrder, Is.GreaterThan(led.sortingOrder));
            var glow = Gun(actor).transform.Find("Turret Overheat").GetComponent<SpriteRenderer>();
            Assert.That(wave.sprite, Is.SameAs(glow.sprite));
            Assert.That(wave.sharedMaterial.GetTexture("_HeatWaveTex"), Is.SameAs(glow.sprite.texture));
            Assert.That(wave.sharedMaterial.GetFloat("_HeatWaveLocalized"), Is.EqualTo(1f));
            Assert.That(Gun(actor).color.a, Is.EqualTo(1f));
        }
    }


    [UnityTest]
    public IEnumerator HeatWaveSwitchesToGlowWhileTheGunKeepsTheSameSprite()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var actors = fixture.CreateActors(locked: false);
        yield return null;
        var beginCooling = typeof(FieldTurretBase).GetMethod("BeginCooling", Fields);
        foreach (var actor in actors)
        {
            actor.RequestActivation(true);
            Assert.That(actor.IsActivated, Is.True);
            Assert.That(actor.ApplyDamage((actor.MaxHealth + 3) / 4), Is.True);
            actor.SendMessage("LateUpdate"); // 연기로 상태 효과를 초기화하고 Field 시각을 그대로 둔다.

            beginCooling.Invoke(actor, new object[] { 10f, .5f });
            actor.SendMessage("LateUpdate");
            var gun = Gun(actor);
            var sprite = gun.sprite;
            var wave = gun.transform.Find("Heat Wave").GetComponent<SpriteRenderer>();
            Assert.That(wave.enabled, Is.True);
            Assert.That(wave.sprite, Is.SameAs(sprite));
            Assert.That(gun.transform.Find("Turret Overheat"), Is.Null);
            Assert.That(wave.sharedMaterial.GetFloat("_HeatWaveLocalized"), Is.Zero);

            fixture.Clock.ElapsedSeconds += .25d;
            actor.SendMessage("LateUpdate");
            var glow = gun.transform.Find("Turret Overheat").GetComponent<SpriteRenderer>();
            Assert.That(glow.sprite, Is.SameAs(sprite));
            Assert.That(wave.sprite, Is.SameAs(sprite));
            Assert.That(wave.sharedMaterial.GetFloat("_HeatWaveLocalized"), Is.EqualTo(1f));
        }
    }

    [UnityTest]
    public IEnumerator TurretStatusEffectsFollowHeatDamageDestructionAndRestore()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var actors = fixture.CreateActors(locked: false);
        yield return null;
        foreach (var actor in actors)
        {
            actor.RequestActivation(true);
            Assert.That(actor.IsActivated, Is.True);
            var setHeat = typeof(FieldTurretBase).GetMethod("SetGunHeatVisual", Fields);
            setHeat.Invoke(actor, new object[] { .25f });
            actor.SendMessage("LateUpdate");
            var gun = Gun(actor);
            var wave = gun.transform.Find("Heat Wave").GetComponent<SpriteRenderer>();
            Assert.That(actor.IsCoolingDown, Is.False);
            Assert.That(wave.enabled, Is.True);
            Assert.That(wave.color.a, Is.EqualTo(.25f).Within(.001f));

            fixture.Clock.ElapsedSeconds += .25d;
            setHeat.Invoke(actor, new object[] { .6f });
            actor.SendMessage("LateUpdate");
            Assert.That(wave.color.a, Is.EqualTo(.6f).Within(.001f));

            typeof(FieldTurretBase).GetMethod("BeginCooling", Fields).Invoke(actor, new object[] { 10f, 1f });
            actor.SendMessage("LateUpdate");
            var glow = gun.transform.Find("Turret Overheat").GetComponent<SpriteRenderer>();
            Assert.That(gun.transform.Find("Turret Status Smoke"), Is.Null);
            Assert.That(glow.sprite, Is.SameAs(gun.sprite));
            Assert.That(glow.sharedMaterial.shader.name, Is.EqualTo("FieldTurrets/HeatEmission"));
            Assert.That(glow.sharedMaterial.GetTexture("_EmissionTex"), Is.SameAs(glow.sprite.texture));
            Assert.That(gun.color, Is.EqualTo(Color.white));
            Assert.That(wave.sortingOrder, Is.GreaterThan(glow.sortingOrder));

            for (int step = 1; step <= 3; step++)
            {
                int threshold = actor.MaxHealth * (4 - step) / 4;
                Assert.That(actor.ApplyDamage(actor.CurrentHealth - threshold), Is.True);
                actor.SendMessage("LateUpdate");
                Assert.That(gun.GetComponentsInChildren<SpriteRenderer>().Count(renderer =>
                    renderer.enabled && renderer.name.StartsWith("Turret Status Smoke")), Is.EqualTo(step));
            }
            var smoke = gun.transform.Find("Turret Status Smoke").GetComponent<SpriteRenderer>();
            Assert.That(smoke.sprite.name, Is.EqualTo("damaged_0"));
            Assert.That(smoke.sharedMaterial.GetTexture("_LedTexture"), Is.SameAs(smoke.sprite.texture));

            Assert.That(actor.ApplyDamage(actor.CurrentHealth), Is.True);
            actor.SendMessage("LateUpdate");
            var flame = gun.transform.Find("Turret Status Flame").GetComponent<SpriteRenderer>();
            Assert.That(smoke.sprite.name, Is.EqualTo("wreckSmoke_0"));
            Assert.That(flame.sprite.name, Is.EqualTo("wreckFlame_0"));
            Assert.That(glow.enabled, Is.False);
            Assert.That(wave.enabled, Is.False);
            var wreck = gun.GetComponentsInChildren<SpriteRenderer>().Where(renderer => renderer.enabled &&
                (renderer.name.StartsWith("Turret Status Smoke") || renderer.name.StartsWith("Turret Status Flame"))).ToArray();
            Assert.That(wreck.Count(renderer => renderer.sprite.name.StartsWith("wreckSmoke_")), Is.EqualTo(4));
            Assert.That(wreck.Count(renderer => renderer.sprite.name.StartsWith("wreckFlame_")), Is.EqualTo(2));
            Assert.That(wreck.Select(renderer => renderer.transform.localPosition).Distinct().Count(), Is.EqualTo(6));

            Vector3 smokeOrigin = smoke.transform.localPosition;
            Vector3 flameOrigin = flame.transform.localPosition;
            Assert.That(smoke.transform.parent, Is.SameAs(gun.transform));
            Assert.That(flame.transform.parent, Is.SameAs(gun.transform));
            Assert.That(Vector3.Distance(smokeOrigin, flameOrigin), Is.GreaterThanOrEqualTo(.4f));
            Vector3 smokePosition = smoke.transform.position;
            gun.transform.Rotate(0f, 0f, 90f, Space.Self);
            actor.SendMessage("LateUpdate");
            Assert.That(smoke.transform.localPosition, Is.EqualTo(smokeOrigin));
            Assert.That(flame.transform.localPosition, Is.EqualTo(flameOrigin));
            Assert.That(Vector3.Distance(smoke.transform.position, smokePosition),
                Is.EqualTo(Mathf.Sqrt(2f) * Vector3.Distance(smokePosition, gun.transform.position)).Within(.001f));

            Assert.That(actor.Restore(), Is.True);
            Assert.That(flame.enabled, Is.False);
            actor.SendMessage("LateUpdate");
            Assert.That(smoke.enabled, Is.True);
            Assert.That(smoke.sprite.name, Is.EqualTo("recovery0_0"));
            Assert.That(smoke.transform.localPosition, Is.EqualTo(smokeOrigin));
            Assert.That(wreck.Count(renderer => renderer.enabled && renderer.sprite.name.StartsWith("recovery")), Is.EqualTo(4));
            Assert.That(wreck.Count(renderer => renderer.enabled && renderer.sprite.name.StartsWith("wreckFlame_")), Is.Zero);
        }

        fixture.Clock.ElapsedSeconds += 1.2d;
        foreach (var actor in actors)
        {
            actor.SendMessage("LateUpdate");
            var smoke = Gun(actor).transform.Find("Turret Status Smoke").GetComponent<SpriteRenderer>();
            Assert.That(smoke.enabled, Is.False);
        }
    }

    [UnityTest]
    public IEnumerator LaserAnimatorReturnsToItsOffPoseAfterFiring()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/FieldTurrets/FieldTurrets/FieldLaserTurret/Stage1/FieldLaserTurret(Green).prefab")
            .GetComponent<FieldLaserTurret>();
        var laser = (FieldLaserTurret)FieldTurretFactory.Create(prefab,
            FieldTurretInitializationData.CreateDefault(prefab.Definition, false),
            fixture.Controller, Vector3.zero, Quaternion.identity);
        yield return null;

        var gun = Gun(laser);
        var animator = gun.GetComponent<Animator>();
        var offSprite = Gun(prefab).sprite;
        animator.Update(.5f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash("Off")));
        Assert.That(gun.sprite, Is.EqualTo(offSprite));

        laser.ActivateTurret();
        Assert.That(laser.IsActivated, Is.True);
        animator.Update(.1f);
        animator.Update(.1f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash("Active")));

        typeof(FieldLaserTurret).GetMethod("Shoot", Fields).Invoke(laser, null);
        animator.Update(.1f);
        animator.Update(.1f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash("Firing")));
        Assert.That(gun.sprite, Is.Not.EqualTo(offSprite));

        laser.DeactivateTurret();
        Assert.That(laser.IsActivated, Is.False);
        animator.Update(.1f);
        animator.Update(.5f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).shortNameHash, Is.EqualTo(Animator.StringToHash("Off")));
        Assert.That(gun.sprite, Is.EqualTo(offSprite));
    }

    [UnityTest]
    public IEnumerator LedLightFollowsLockedActivatedAndDestroyedStates()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        using var fixture = new Fixture();
        var actors = fixture.CreateActors(true);
        yield return null;

        var indicators = actors.Select(actor => actor.GetComponentInChildren<FieldTurretLedIndicator>()).ToArray();
        var lights = indicators.Select(indicator => indicator.GetComponentInChildren<Light2D>(true)).ToArray();
        Assert.That(lights, Is.Not.Empty);
        foreach (var indicator in indicators)
            Assert.That(indicator.GetComponent<SpriteRenderer>().sprite.name, Does.Contain("Black"));
        foreach (var light in lights) Assert.That(light.enabled, Is.False);

        foreach (var actor in actors) Assert.That(actor.SetLocked(false), Is.True);
        yield return null;
        var offColors = lights.Select(light => light.color).ToArray();
        foreach (var indicator in indicators)
            Assert.That(indicator.GetComponent<SpriteRenderer>().sprite.name, Does.Contain("RED"));
        foreach (var light in lights)
        {
            Assert.That(light.isActiveAndEnabled, Is.True);
            Assert.That(light.color.r, Is.GreaterThan(light.color.g));
        }

        foreach (var actor in actors) Assert.That(actor.RequestActivation(true), Is.EqualTo(
            TeamHJD.Game.FieldTurrets.Contracts.FieldTurretActivationResult.Activated));
        yield return null;
        foreach (var light in lights)
        {
            Assert.That(light.isActiveAndEnabled, Is.True);
            Assert.That(light.color.g, Is.GreaterThan(light.color.r));
        }

        foreach (var actor in actors) actor.RequestActivation(false);
        yield return null;
        for (int i = 0; i < lights.Length; i++)
        {
            Assert.That(lights[i].isActiveAndEnabled, Is.True);
            Assert.That(lights[i].color, Is.EqualTo(offColors[i]));
        }

        foreach (var actor in actors) Assert.That(actor.SetLocked(true), Is.True);
        yield return null;
        foreach (var light in lights) Assert.That(light.enabled, Is.False);

        foreach (var actor in actors)
        {
            Assert.That(actor.SetLocked(false), Is.True);
            Assert.That(actor.RequestActivation(true), Is.EqualTo(
                TeamHJD.Game.FieldTurrets.Contracts.FieldTurretActivationResult.Activated));
            Assert.That(actor.ApplyDamage(actor.MaxHealth), Is.True);
        }
        yield return null;
        foreach (var light in lights) Assert.That(light.enabled, Is.False);
    }

    private static SpriteRenderer Gun(FieldTurretBase actor)
        => (SpriteRenderer)typeof(FieldTurretBase).GetField("gunRenderer", Fields).GetValue(actor);

    private static void AssertColdOff(Fixture fixture)
    {
        var actors = fixture.Actors;
        Assert.That(actors.Length, Is.EqualTo(4));
        Assert.That(actors.Count(a => a.IsLocked), Is.EqualTo(2));
        foreach (var actor in actors)
        {
            Assert.That(actor.IsActivated, Is.False);
            Assert.That(Gun(actor).color, Is.EqualTo(Color.white), actor.GetType().Name);
            Assert.That((float)typeof(FieldTurretBase).GetField("_gunHeatStrength", Fields).GetValue(actor), Is.Zero);
        }
    }

    private sealed class Fixture : IDisposable
    {
        public readonly FieldTurretController Controller;
        public readonly CheckpointCaptureContext Context;
        public readonly FieldClock Clock;
        private readonly MatchId _match = new MatchId("restore-visual-" + Guid.NewGuid().ToString("N"));
        private readonly IDisposable _scope, _simulation;
        public FieldTurretBase[] Actors => FieldTurretInstanceRegistry.GetAll().Where(Controller.OwnsTurret).ToArray();

        public Fixture(int baseCapacity = 250, string stageId = "visual-test")
        {
            var owner = new GameObject("Turret restore visual owner");
            owner.SetActive(false);
            Controller = owner.AddComponent<FieldTurretController>();
            typeof(FieldTurretController).GetField("maximumPower", Fields).SetValue(Controller, baseCapacity);
            owner.SetActive(true);
            _scope = Controller.BindMatchScope(_match, () => true);
            Controller.ConfigureCheckpointContent(AssetDatabase.LoadAssetAtPath<FieldTurretLevelUpgradeCatalog>(
                "Assets/Data/FieldTurrets/FieldTurretLevelUpgrade_Stage1.asset"));
            Clock = new FieldClock(_match);
            _simulation = Controller.BindFieldSimulation(Clock, default);
            var config = new MatchConfig(_match, MatchMode.Story, new StageId(stageId), new DefinitionId("test"),
                "test", 1, Array.Empty<PlayerLoadoutSnapshot>());
            Context = new CheckpointCaptureContext(config, 0, Guid.NewGuid());
        }

        public ControlUnitHealth CreateControlUnit()
        {
            var obj = new GameObject("Research test CU");
            obj.transform.SetParent(Controller.transform);
            obj.SetActive(false);
            var unit = obj.AddComponent<ControlUnitHealth>();
            typeof(ControlUnitHealth).GetField("_definition", Fields).SetValue(unit,
                AssetDatabase.LoadAssetAtPath<FieldTurretDefinition>("Assets/Data/FieldTurrets/ControlUnit.asset"));
            obj.SetActive(true);
            return unit;
        }

        public FieldTurretBase[] CreateActors(bool locked)
        {
            string[] paths = {
                "Assets/Prefabs/FieldTurrets/FieldTurrets/FieldCanonTurret/stage1/FieldCanonTurret LV1.prefab",
                "Assets/Prefabs/FieldTurrets/FieldTurrets/FieldMissileTurret/Stage1/FieldMissileTurret LV1.prefab"
            };
            return paths.Select(path =>
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponent<FieldTurretBase>();
                var actor = FieldTurretFactory.Create(prefab, FieldTurretInitializationData.CreateDefault(prefab.Definition, locked),
                    Controller, new Vector3(Actors.Length * 10, 0, 0), Quaternion.identity);
                CheckpointActorFactory.EnsureIdentity(actor.gameObject);
                return actor;
            }).ToArray();
        }

        public CheckpointRestoreContext Restore(CheckpointSection section)
        {
            var config = Context.Config;
            var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, _match, config.StageId,
                config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, 0, 1, new[] { section });
            return new CheckpointRestoreContext(Context, data, CheckpointRestorePolicy.Default);
        }

        public void Dispose() { _simulation.Dispose(); _scope.Dispose(); }
    }

    private sealed class FieldClock : IMatchTime
    {
        private readonly MatchId _match;
        private readonly Guid _epoch = Guid.NewGuid();
        public FieldClock(MatchId match) => _match = match;
        public bool IsAvailable => true;
        public double ElapsedSeconds { get; set; } = 1000d;
        public MatchTimeSnapshot Snapshot => new(_match, _epoch, 0, ElapsedSeconds, 0, 1, false, true);
    }
}
