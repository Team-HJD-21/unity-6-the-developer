// 터렛 Factory 초기화·전력·상태와 소유 Match 시간 연결을 검증합니다.
// 복원 회귀는 실제 재생성 경로와 새 발사체의 정지·재개를 함께 확인합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Content;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace TeamHJD.Game.FieldTurrets.Tests
{
    public sealed class FieldTurretInitializationTests
    {
        private readonly List<Object> _objects = new();
        private FieldTurretDefinition _definition;

        [SetUp]
        public void SetUp()
        {
            ResetRegistry();
            _definition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(_definition, "_id", "test-canon");
            SetField(_definition, "_maxHealth", 100);
            SetField(_definition, "_power", 20);
            SetField(_definition, "_damage", 40);
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null) Object.DestroyImmediate(_objects[i]);
            _objects.Clear();
            ResetRegistry();
        }

        [Test]
        public void DefaultInputUsesDefinitionWithoutMutatingIt()
        {
            var data = FieldTurretInitializationData.CreateDefault(_definition);
            Assert.That(data.CurrentHealth, Is.EqualTo(100));
            Assert.That(data.ShouldActivate, Is.False);
            Assert.That(data.IsDestroyed, Is.False);
            Assert.That(_definition.MaxHealth, Is.EqualTo(100));
        }

        [Test]
        public void FirstSuccessfulActivationPersistsAfterShutdownAndStateRestore()
        {
            var state = new FieldTurretRuntimeState();
            state.Initialize(FieldTurretInitializationData.CreateDefault(_definition));
            var power = new FakePower { AllowConsume = false };
            var activation = new FieldTurretActivationController(state, power, _definition.Power);

            Assert.That(state.HasEverActivated, Is.False);
            Assert.That(activation.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.InsufficientPower));
            Assert.That(state.HasEverActivated, Is.False);

            power.AllowConsume = true;
            Assert.That(activation.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            Assert.That(activation.RequestActivation(false), Is.EqualTo(FieldTurretActivationResult.Deactivated));
            Assert.That(state.HasEverActivated, Is.True);

            var restored = new FieldTurretRuntimeState();
            restored.RestoreState(state.CaptureState(_definition), _definition, null);
            Assert.That(restored.IsActivated, Is.False);
            Assert.That(restored.HasEverActivated, Is.True);
        }

        [Test]
        public void PartialRepairCapsHealthAndPreservesActivationAndReservation()
        {
            var power = new FakePower();
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 37), power);
            Assert.That(turret.ConfigureForTest(), Is.True);
            turret.gameObject.SetActive(true);
            FieldTurretInstanceRegistry.Register(turret);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            int healthEvents = 0, snapshotEvents = 0;
            Action<FieldTurretBase, int, int> health = (target, current, max) => { if (target == turret) healthEvents++; };
            Action<int> snapshot = id => { if (id == turret.InstanceId) snapshotEvents++; };
            FieldTurretInstanceRegistry.HealthChanged += health;
            FieldTurretInstanceRegistry.SnapshotChanged += snapshot;
            try
            {
                Assert.That(turret.Repair(10), Is.True);
                Assert.That(turret.CurrentHealth, Is.EqualTo(47));
                Assert.That(turret.Repair(int.MaxValue), Is.True);
                Assert.That(turret.CurrentHealth, Is.EqualTo(100));
                Assert.That(turret.Repair(10), Is.False);
                Assert.That(turret.Repair(0), Is.False);
                Assert.That(turret.Repair(-1), Is.False);
                Assert.That(turret.IsActivated, Is.True);
                Assert.That(power.ConsumeCalls, Is.EqualTo(1));
                Assert.That(power.ReleaseCalls, Is.Zero);
                Assert.That(healthEvents, Is.EqualTo(2));
                Assert.That(snapshotEvents, Is.EqualTo(2));
                Assert.That(FieldTurretInstanceRegistry.TryGetSnapshot(turret.InstanceId, out var latest), Is.True);
                Assert.That(latest.CurrentHealth, Is.EqualTo(100));
            }
            finally
            {
                FieldTurretInstanceRegistry.HealthChanged -= health;
                FieldTurretInstanceRegistry.SnapshotChanged -= snapshot;
            }
        }

        [Test]
        public void RepairDoesNotReviveDestroyedOrUnlockLockedTurret()
        {
            var destroyed = new FieldTurretRuntimeState();
            destroyed.Initialize(new FieldTurretInitializationData(_definition, 0));
            Assert.That(destroyed.TryRepair(10, 100), Is.False);
            Assert.That(destroyed.CurrentHealth, Is.Zero);
            Assert.That(destroyed.IsDestroyed, Is.True);
            var dying = new FieldTurretRuntimeState();
            dying.Initialize(new FieldTurretInitializationData(_definition, 30));
            dying.ApplyDamage(30);
            Assert.That(dying.TryRepair(10, 100), Is.False, "Health callbacks must not revive a zero-health target before MarkDestroyed.");
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 30, isLocked: true), new FakePower());
            turret.ConfigureForTest();
            turret.gameObject.SetActive(true);
            Assert.That(turret.Repair(10), Is.False);
            Assert.That(turret.CurrentHealth, Is.EqualTo(30));
            Assert.That(turret.IsLocked, Is.True);
        }

        [TestCase(-1)]
        [TestCase(101)]
        public void InvalidHealthIsRejected(int health) =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new FieldTurretInitializationData(_definition, health));

        [Test]
        public void MissingAndInvalidUpgradeAreRejected()
        {
            Assert.Throws<ArgumentException>(() => new FieldTurretInitializationData(_definition, 60, upgradeLevel: 1));
            var upgrade = MakeUpgrade();
            SetField(upgrade, "_compatibleDefinitionIds", new List<string> { "another-definition" });
            Assert.Throws<ArgumentException>(() => new FieldTurretInitializationData(_definition, 60, upgrade: upgrade, upgradeLevel: 1));
        }

        [TestCase("canon_low_power")]
        [TestCase("canon_high_firepower")]
        [TestCase("missile_low_power")]
        [TestCase("missile_high_firepower")]
        public void WorldCheckpointDropsRetiredBranchBeforeContentLookup(string legacyId)
        {
            var state = new FieldTurretRuntimeState.State(_definition.Id, 100, 37, false, false,
                false, false, 3, legacyId, 5, .5f, .5f, -.5f, 0d);
            state.ValidateFor(_definition, null);
            Assert.That(state.UpgradeId, Is.Empty);
            Assert.That(state.UpgradeLevel, Is.Zero);
            Assert.That(state.DamageModifierRatio, Is.Zero);
            Assert.That(state.PowerModifierRatio, Is.Zero);
            Assert.That(state.RangeModifierRatio, Is.Zero);
            Assert.That(state.DamageBonus, Is.EqualTo(3));
            Assert.That(state.CurrentHealth, Is.EqualTo(37));
        }

        [Test]
        public void OnlyResearchAffectsStatsEvenWhenLegacyUpgradeIsLoaded()
        {
            SetField(_definition, "_range", 40f);
            var upgrade = MakeUpgrade();
            SetField(upgrade, "_rangeModifierRatio", 0.1f);
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 100, false, false, 0, upgrade, 2), new FakePower());
            Assert.That(turret.ConfigureForTest(), Is.True);
            Assert.That(turret.EffectiveRange, Is.EqualTo(40f).Within(.001f));

            Assert.That(turret.EffectiveDamage, Is.EqualTo(40));
            Assert.That(turret.EffectivePower, Is.EqualTo(20));
            Assert.That(upgrade.IsCompatibleWith(_definition.Id), Is.False);
            var ranks = new Dictionary<FieldTurretResearchNode, int> { [FieldTurretResearchNode.CommonFirepower] = 1 };
            turret.ApplyResearch(new FieldTurretResearchProgress(ranks));
            Assert.That(turret.EffectiveRange, Is.EqualTo(40f).Within(.001f));

            Assert.That(turret.EffectiveDamage, Is.EqualTo(42));
            Assert.That(turret.EffectivePower, Is.EqualTo(20));
            ranks[FieldTurretResearchNode.AuxiliaryCapacitor] = 1;
            ranks[FieldTurretResearchNode.PowerRectifier] = 1;
            ranks[FieldTurretResearchNode.CommonDetection] = 1;
            turret.ApplyResearch(new FieldTurretResearchProgress(ranks));
            Assert.That(turret.EffectiveRange, Is.EqualTo(42f).Within(.001f));

            Assert.That(turret.EffectivePower, Is.EqualTo(19));
            turret.ApplyResearch(null);
            Assert.That(turret.EffectivePower, Is.EqualTo(20));
            Assert.That(turret.EffectiveDamage, Is.EqualTo(40));
            Assert.That(turret.EffectiveRange, Is.EqualTo(40f).Within(.001f));
            Assert.That(_definition.Range, Is.EqualTo(40f));
        }

        [Test]
        public void LegacyStatePreservesHealthAndFlatBonusWithoutBranchModifiers()
        {
            var state = new FieldTurretRuntimeState();
            state.Initialize(new FieldTurretInitializationData(_definition, 37, true, true, 3, MakeUpgrade(), 2));
            state.InitializeHealth(100);
            Assert.That(state.CurrentHealth, Is.EqualTo(37));
            Assert.That(state.IsLocked, Is.True);
            Assert.That(state.IsActivated, Is.False);
            Assert.That(state.InstanceId, Is.Zero);
            Assert.That(state.UpgradeLevel, Is.EqualTo(2));
            Assert.That(state.GetEffectiveDamage(40), Is.EqualTo(43));
        }

        [Test]
        public void DestroyedInitialStateIsNotRepairedOrActivated()
        {
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 0, shouldActivate: true), new FakePower());
            Assert.That(turret.ConfigureForTest(), Is.True);
            Assert.That(turret.CurrentHealth, Is.Zero);
            Assert.That(turret.IsDestroyed, Is.True);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Destroyed));
            Assert.That(turret.Restore(), Is.True); // Repair remains a separate explicit action.
            Assert.That(turret.CurrentHealth, Is.EqualTo(100));
            Assert.That(turret.IsActivated, Is.False);
        }

        [Test]
        public void LockedInitialStateRejectsPowerReservation()
        {
            var power = new FakePower();
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 60, true, true), power);
            turret.ConfigureForTest();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Locked));
            Assert.That(power.ConsumeCalls, Is.Zero);
            turret.SetLocked(false);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            Assert.That(power.ConsumeCalls, Is.EqualTo(1));
        }

        [Test]
        public void LockedTurretRejectsLevelChangeAndRetiredBranch()
        {
            var power = new FakePower();
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 100, isLocked: true), power);
            Assert.That(turret.ConfigureForTest(), Is.True);
            int originalPower = turret.EffectivePower;
            Assert.That(turret.ApplyUpgrade(MakeUpgrade()), Is.EqualTo(FieldTurretUpgradeResult.LegacyUpgradeRetired));
            Assert.That(turret.RequestLevelUpgrade(null, out FieldTurretBase replacement),
                Is.EqualTo(FieldTurretLevelUpgradeResult.Locked));
            Assert.That(replacement, Is.Null);
            Assert.That(turret.RuntimeState.UpgradeLevel, Is.Zero);
            Assert.That(turret.EffectivePower, Is.EqualTo(originalPower));
            Assert.That(power.ConsumeCalls, Is.Zero);
        }

        [Test]
        public void LockedDestroyedTurretCannotBeRestoredUntilUnlocked()
        {
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(new FieldTurretInitializationData(_definition, 0, isLocked: true), new FakePower());
            Assert.That(turret.ConfigureForTest(), Is.True);
            Assert.That(turret.Restore(), Is.False);
            Assert.That(turret.IsDestroyed, Is.True);
            Assert.That(turret.SetLocked(false), Is.True);
            Assert.That(turret.Restore(), Is.True);
        }

        [Test]
        public void CellDistanceZonesCoverTheGridWithoutStoredCellIds()
        {
            var grid = new FieldTurretGridConfiguration(Vector2.zero, 8, 8, 8, 8);
            var zones = new FieldTurretUnlockZones(grid, new Vector2(-3f, -3f), 4);
            Assert.That(zones.MaximumCellDistance, Is.EqualTo(12));
            Assert.That(zones.TryGetZone(new Vector2(-3f, -3f), out int nearest), Is.True);
            Assert.That(nearest, Is.EqualTo(1));
            Assert.That(zones.TryGetZone(new Vector2(3f, 3f), out int farthest), Is.True);
            Assert.That(farthest, Is.EqualTo(4));
            Assert.That(zones.TryGetZone(new Vector2(5f, 5f), out _), Is.False);
        }

        [Test]
        public void TurretGridDefaultsMatchTheConfiguredFullMapAndExposeCellDivisions()
        {
            var grid = new FieldTurretGridConfiguration(
                Vector2.zero,
                FieldTurretGridConfiguration.DefaultMapWidth,
                FieldTurretGridConfiguration.DefaultMapHeight,
                FieldTurretGridConfiguration.DefaultCellsX,
                FieldTurretGridConfiguration.DefaultCellsY);

            Assert.That(grid.MapWidth, Is.EqualTo(275f));
            Assert.That(grid.MapHeight, Is.EqualTo(275f));
            Assert.That(grid.CellsX, Is.EqualTo(16));
            Assert.That(grid.CellsY, Is.EqualTo(16));
            Assert.That(grid.TryMapPoint(new Vector2(-137.5f, -137.5f), out int firstX, out int firstY), Is.True);
            Assert.That(firstX, Is.Zero);
            Assert.That(firstY, Is.Zero);
            Assert.That(grid.TryMapPoint(new Vector2(137.5f, 137.5f), out int lastX, out int lastY), Is.True);
            Assert.That(lastX, Is.EqualTo(15));
            Assert.That(lastY, Is.EqualTo(15));
            Assert.That(grid.TryMapPoint(new Vector2(137.51f, 0f), out _, out _), Is.False);
        }

        [Test]
        public void ControllerStartsWithOnlyFirstZoneUnlockedAndProgressesExplicitly()
        {
            var controller = Track(new GameObject("Unlock Controller")).AddComponent<FieldTurretController>();
            var near = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var far = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                new Vector3(6f, 6f), Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();

            Assert.That(controller.ConfigureUnlockZones(
                new FieldTurretGridConfiguration(Vector2.zero, 16, 16, 16, 16), Vector2.zero, 4), Is.True);
            Assert.That(near.IsLocked, Is.False);
            Assert.That(far.IsLocked, Is.True);
            Assert.That(far.SetLocked(false), Is.False);
            Assert.That(far.ApplyDamage(25), Is.False);
            Assert.That(far.CurrentHealth, Is.EqualTo(100));
            var middle = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                new Vector3(6f, 0f), Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            Assert.That(middle.IsLocked, Is.True, "New turrets inherit the current zone policy.");
            Assert.That(controller.UnlockThroughZone(2), Is.True);
            Assert.That(middle.IsLocked, Is.False);
            Assert.That(far.IsLocked, Is.True);
            Assert.That(controller.UnlockThroughZone(4), Is.True);
            Assert.That(far.IsLocked, Is.False);
            Assert.That(far.IsActivated, Is.False);
            Assert.That(controller.GetSnapshot().ReservedPower, Is.Zero);
        }

        [UnityTest]
        public IEnumerator ZoneLockBlocksQueuedInitialActivation()
        {
            var controller = Track(new GameObject("Unlock Controller")).AddComponent<FieldTurretController>();
            Assert.That(controller.ConfigureUnlockZones(
                new FieldTurretGridConfiguration(Vector2.zero, 16, 16, 16, 16), Vector2.zero, 4), Is.True);
            var far = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, shouldActivate: true), controller,
                new Vector3(6f, 6f), Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            yield return null;
            yield return null;
            Assert.That(far.IsLocked, Is.True);
            Assert.That(far.IsActivated, Is.False);
            Assert.That(controller.GetSnapshot().ReservedPower, Is.Zero);
        }

        [Test]
        public void InitializationCannotOverwritePreparedOrLiveState()
        {
            var turret = MakeInactiveTurret();
            var data = new FieldTurretInitializationData(_definition, 60);
            var power = new FakePower();
            turret.PrepareInitialization(data, power);
            Assert.Throws<InvalidOperationException>(() => turret.PrepareInitialization(data, power));
            turret.ConfigureForTest();
            turret.ApplyDamage(10);
            Assert.That(turret.ConfigureForTest(), Is.True);
            Assert.That(turret.CurrentHealth, Is.EqualTo(50));
            Assert.Throws<InvalidOperationException>(() => turret.PrepareInitialization(data, power));
        }

        [Test]
        public void FactoryRejectsMismatchedDefinitionBeforeCreatingAnything()
        {
            var other = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(other, "_id", "other-definition");
            var prefab = MakeInactiveTurret();
            Assert.Throws<ArgumentException>(() => FieldTurretFactory.Create(prefab,
                FieldTurretInitializationData.CreateDefault(other), new FakePower(), Vector3.zero, Quaternion.identity));
            Assert.That(FieldTurretInstanceRegistry.Count, Is.Zero);
        }

        [Test]
        public void ActivationAndShutdownDoNotDoubleReserveOrRelease()
        {
            var power = new FakePower();
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(FieldTurretInitializationData.CreateDefault(_definition), power);
            turret.ConfigureForTest();
            turret.RequestActivation(true);
            turret.RequestActivation(true);
            Assert.That(power.ConsumeCalls, Is.EqualTo(1));
            turret.RequestActivation(false);
            turret.RequestActivation(false);
            Assert.That(power.ReleaseCalls, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DefaultScenePlacementStillUsesSerializedActivationIntent()
        {
            var controller = Track(new GameObject("Test Controller")).AddComponent<FieldTurretController>();
            var turret = MakeInactiveTurret();
            SetField(turret, "_turretController", controller, typeof(FieldTurretBase));
            turret.RuntimeState.SetActivated(true);
            turret.gameObject.SetActive(true);
            Assert.That(turret.IsInitialized, Is.True);
            Assert.That(turret.CurrentHealth, Is.EqualTo(100));
            yield return null;
            yield return null;
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(controller.GetSnapshot().ReservedPower, Is.EqualTo(20));
        }

        [UnityTest]
        public IEnumerator RealBudgetRejectsSecondTurretWhenPowerIsInsufficient()
        {
            var controller = Track(new GameObject("Test Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(30);
            var first = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, shouldActivate: true), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var second = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, shouldActivate: true), controller,
                Vector3.one, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            yield return null;
            yield return null;
            Assert.That(first.IsActivated, Is.True);
            Assert.That(second.IsActivated, Is.False);
            Assert.That(controller.GetSnapshot().ReservedPower, Is.EqualTo(20));
            Assert.That(second.LastInitialActivationResult, Is.EqualTo(FieldTurretActivationResult.InsufficientPower));
        }

        [UnityTest]
        public IEnumerator FactoryPublishesInitializedStateBeforeInitialActivation()
        {
            var power = new FakePower();
            var prefab = MakeInactiveTurret();
            FieldTurretSnapshot registered = default;
            bool didRegister = false;
            FieldTurretInstanceRegistry.Registered += turret =>
            {
                didRegister = FieldTurretInstanceRegistry.TryGetSnapshot(turret.InstanceId, out registered);
            };
            var created = Track(FieldTurretFactory.Create(prefab,
                new FieldTurretInitializationData(_definition, 37, shouldActivate: true, upgrade: MakeUpgrade(), upgradeLevel: 2),
                power, Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            Assert.That(didRegister, Is.True);
            Assert.That(registered.CurrentHealth, Is.EqualTo(37));
            Assert.That(registered.IsActivated, Is.False);
            Assert.That(registered.EffectivePower, Is.EqualTo(20));
            yield return null;
            yield return null;
            Assert.That(created.IsActivated, Is.True);
            Assert.That(power.ConsumeCalls, Is.EqualTo(1));
            Assert.That(created.LastInitialActivationResult, Is.EqualTo(FieldTurretActivationResult.Activated));
        }

        [UnityTest]
        public IEnumerator ManualOffCancelsPendingStartupActivation()
        {
            var power = new FakePower();
            var created = CreateWithActivationIntent(power);
            created.RequestActivation(false);
            yield return null;
            yield return null;
            Assert.That(created.IsActivated, Is.False);
            Assert.That(power.ConsumeCalls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator DisableCancelsPendingStartupActivation()
        {
            var power = new FakePower();
            var created = CreateWithActivationIntent(power);
            created.gameObject.SetActive(false);
            created.gameObject.SetActive(true);
            yield return null;
            yield return null;
            Assert.That(created.IsActivated, Is.False);
            Assert.That(power.ConsumeCalls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator InsufficientPowerKeepsInitialTurretOffAndExposesFailure()
        {
            var power = new FakePower { AllowConsume = false };
            var created = CreateWithActivationIntent(power);
            yield return null;
            yield return null;
            Assert.That(created.IsActivated, Is.False);
            Assert.That(created.LastInitialActivationResult, Is.EqualTo(FieldTurretActivationResult.InsufficientPower));
        }

        [Test]
        public void LevelChangeTransferStillPreservesUpgradeAndHealthRatio()
        {
            var source = new FieldTurretRuntimeState();
            source.Initialize(new FieldTurretInitializationData(_definition, 37, true, false, 3, MakeUpgrade(), 2));
            source.AssignInstanceId(42);
            var target = new FieldTurretRuntimeState();
            source.CopyForLevelChange(target, 100, 200);
            Assert.That(target.InstanceId, Is.EqualTo(42));
            Assert.That(target.CurrentHealth, Is.EqualTo(74));
            Assert.That(target.IsLocked, Is.True);
            Assert.That(target.UpgradeLevel, Is.EqualTo(2));
            Assert.That(target.IsActivated, Is.False);
        }

        [Test]
        public void AutoActivationWaitsForRecoveryAndRejectsRepeatedButton()
        {
            var controller = Track(new GameObject("Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(20);
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            Assert.That(controller.TryStartAutoActivation(), Is.True);
            Assert.That(turret.IsActivated, Is.False);
            Assert.That(controller.IsAutoActivationRunning, Is.True);
            Assert.That(controller.Budget.PendingRecovery, Is.EqualTo(20));
            Assert.That(controller.TryStartAutoActivation(), Is.False);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.AutoActivationInProgress));
            Assert.That(controller.RequestActivation(turret.InstanceId, false), Is.EqualTo(FieldTurretActivationResult.AutoActivationInProgress));
            Assert.That(turret.IsActivated, Is.False);
            controller.Budget.Tick(2.1f);
            typeof(FieldTurretController).GetMethod("AdvanceAutoActivation", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(controller, null);
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.False);
        }

        [UnityTest]
        public IEnumerator ActiveOverheatUsesSharedCoolingAndResumesWithoutReservingPowerAgain()
        {
            var power = new FakePower();
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), power,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));

            turret.BeginCoolingForTest(0.2f);

            Assert.That(turret.IsCoolingDown, Is.True);
            Assert.That(turret.CoolingDownRemaining, Is.GreaterThan(0f));
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(turret.IsOperational, Is.False);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Unchanged));
            Assert.That(power.ReleaseCalls, Is.Zero);

            yield return new WaitForSeconds(0.25f);
            yield return null;

            Assert.That(turret.IsCoolingDown, Is.False);
            Assert.That(turret.CoolingDownRemaining, Is.Zero);
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(turret.IsOperational, Is.True);
            Assert.That(power.ConsumeCalls, Is.EqualTo(1));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ActiveTurretRejectsLegacyBranchWithoutChangingCooldown(bool upgrade, bool overheated)
        {
            SetField(_definition, "_level", 2);
            var specification = MakeUpgrade();
            var power = new FakePower();
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                new FieldTurretInitializationData(_definition, 70, upgrade: specification, upgradeLevel: 1),
                power, Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            if (overheated) turret.BeginCoolingForTest(1f);
            int originalId = turret.InstanceId;

            Assert.That(turret.CanModifyUpgrades, Is.True);
            Assert.That(upgrade ? turret.ApplyUpgrade(specification) : turret.DowngradeUpgrade(specification),
                Is.EqualTo(FieldTurretUpgradeResult.LegacyUpgradeRetired));

            Assert.That(turret.RuntimeState.UpgradeLevel, Is.EqualTo(1));
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(turret.IsCoolingDown, Is.EqualTo(overheated));
            Assert.That(turret.CurrentHealth, Is.EqualTo(70));
            Assert.That(FieldTurretInstanceRegistry.TryGet(originalId, out var registered), Is.True);
            Assert.That(registered, Is.SameAs(turret));
            Assert.That(power.ConsumeCalls, Is.EqualTo(1));
            Assert.That(power.ReleaseCalls, Is.Zero);
        }

        [UnityTest]
        public IEnumerator LevelChangeDuringCoolingKeepsDeadlineAndPowerState()
        {
            SetField(_definition, "_level", 2);
            var specification = MakeUpgrade();
            var power = new FakePower();
            var originalPrefab = MakeInactiveTurret();
            var nextPrefab = MakeLevelPrefab(3);
            var turret = Track(FieldTurretFactory.Create(originalPrefab,
                new FieldTurretInitializationData(_definition, 70, upgrade: specification, upgradeLevel: 1),
                power, Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            turret.SetCooldownAfterDeactivation(1f);
            turret.RequestActivation(true);
            turret.BeginCoolingForTest(1f);
            int originalId = turret.InstanceId;

            float remaining = turret.CoolingDownRemaining;
            Assert.That(turret.RequestLevelUpgrade(nextPrefab, out var upgraded),
                Is.EqualTo(FieldTurretLevelUpgradeResult.Upgraded));
            Track(upgraded.gameObject);
            Assert.That(upgraded.IsActivated, Is.True);
            Assert.That(upgraded.IsOperational, Is.False);
            Assert.That(upgraded.CoolingDownRemaining, Is.EqualTo(remaining).Within(.01f));
            Assert.That(upgraded.RequestLevelDowngrade(originalPrefab, out var downgraded),
                Is.EqualTo(FieldTurretLevelUpgradeResult.Downgraded));
            Track(downgraded.gameObject);
            Assert.That(downgraded.InstanceId, Is.EqualTo(originalId));
            Assert.That(downgraded.CurrentHealth, Is.EqualTo(70));
            Assert.That(downgraded.RuntimeState.UpgradeLevel, Is.EqualTo(1));
            Assert.That(downgraded.IsActivated, Is.True);
            Assert.That(downgraded.HasEverActivated, Is.True);
            Assert.That(downgraded.IsCoolingDown, Is.True);
            Assert.That(power.ConsumeCalls, Is.EqualTo(1), "Level replacement transfers the reservation.");
            Assert.That(power.ReleaseCalls, Is.Zero);
            yield return null;
        }

        [Test]
        public void RetiredBranchCannotChangeReservationOrShutDownTurret()
        {
            var controller = Track(new GameObject("Power budget")).AddComponent<FieldTurretController>();
            Assert.That(controller.TrySetMaximumPower(20), Is.True);
            var upgrade = MakeUpgrade();
            SetField(upgrade, "_powerModifierRatio", .5f);
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller, Vector3.zero,
                Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));

            Assert.That(turret.ApplyUpgrade(upgrade), Is.EqualTo(FieldTurretUpgradeResult.LegacyUpgradeRetired));
            Assert.That(turret.EffectivePower, Is.EqualTo(20));
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(controller.Budget.ReservedPower, Is.EqualTo(20));
            Assert.That(controller.Budget.PendingRecovery, Is.Zero);
        }

        [Test]
        public void AutoActivationRejectsRetiredBranchAndManualMutations()
        {
            SetField(_definition, "_level", 2);
            var controller = Track(new GameObject("Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(20);
            var specification = MakeUpgrade();
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                new FieldTurretInitializationData(_definition, 70, upgrade: specification, upgradeLevel: 1),
                controller, Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var locked = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, isLocked: true), controller,
                Vector3.one, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var destroyed = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                new FieldTurretInitializationData(_definition, 0), controller,
                Vector3.down, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            turret.RequestActivation(true);
            Assert.That(controller.TryStartAutoActivation(), Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.True);
            int originalDamage = turret.EffectiveDamage;
            int originalPower = turret.EffectivePower;
            int pendingPower = controller.Budget.PendingRecovery;

            Assert.That(turret.IsManualOperationBlocked, Is.True);
            Assert.That(turret.CanModifyUpgrades, Is.True);
            Assert.That(turret.ApplyUpgrade(specification), Is.EqualTo(FieldTurretUpgradeResult.LegacyUpgradeRetired));
            Assert.That(turret.DowngradeUpgrade(specification), Is.EqualTo(FieldTurretUpgradeResult.LegacyUpgradeRetired));
            Assert.That(turret.SetLocked(true), Is.False);
            Assert.That(locked.SetLocked(false), Is.False);
            Assert.That(destroyed.Restore(), Is.False);
            turret.SetDamageBonus(100);
            turret.AddDamageBonus(100);
            Assert.That(turret.EffectiveDamage, Is.EqualTo(originalDamage));
            Assert.That(turret.EffectivePower, Is.EqualTo(originalPower));
            Assert.That(turret.RuntimeState.UpgradeLevel, Is.EqualTo(1));
            Assert.That(controller.Budget.PendingRecovery, Is.EqualTo(pendingPower));
            Assert.That(turret.ApplyDamage(10), Is.True, "Enemy damage remains a system operation.");
            Assert.That(turret.CurrentHealth, Is.EqualTo(60));

            controller.Budget.Tick(2.1f);
            typeof(FieldTurretController).GetMethod("AdvanceAutoActivation", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(controller, null);
            Assert.That(turret.IsActivated, Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.False);
            Assert.That(turret.IsManualOperationBlocked, Is.False);
            Assert.That(destroyed.Restore(), Is.True);
        }

        [UnityTest]
        public IEnumerator SwitchingOffDuringCoolingPreservesDeadlineAndDoesNotReactivate()
        {
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), new FakePower(),
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            turret.SetCooldownAfterDeactivation(5f);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            turret.BeginCoolingForTest(0.3f);
            yield return new WaitForSeconds(0.05f);

            float remainingBeforeOff = turret.CoolingDownRemaining;
            Assert.That(turret.RequestActivation(false), Is.EqualTo(FieldTurretActivationResult.Deactivated));
            Assert.That(turret.CoolingDownRemaining, Is.EqualTo(remainingBeforeOff).Within(0.001f));
            Assert.That(turret.IsCoolingDown, Is.True);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.CoolingDown));

            yield return new WaitForSeconds(0.35f);
            yield return null;

            Assert.That(turret.IsCoolingDown, Is.False);
            Assert.That(turret.IsActivated, Is.False);
            Assert.That(turret.IsOperational, Is.False);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
        }

        [Test]
        public void ZeroDurationCoolingDoesNotSuspendAnActiveTurret()
        {
            var turret = MakeInactiveTurret();
            turret.PrepareInitialization(FieldTurretInitializationData.CreateDefault(_definition), new FakePower());
            turret.ConfigureForTest();
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));

            turret.BeginCoolingForTest(0f);

            Assert.That(turret.IsCoolingDown, Is.False);
            Assert.That(turret.CoolingDownRemaining, Is.Zero);
            Assert.That(turret.IsOperational, Is.True);
        }

        [UnityTest]
        public IEnumerator ManualActivationWaitsUntilHeatCooldownCompletes()
        {
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), new FakePower(),
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            turret.SetCooldownAfterDeactivation(0.2f);

            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
            Assert.That(turret.RequestActivation(false), Is.EqualTo(FieldTurretActivationResult.Deactivated));
            Assert.That(turret.IsCoolingDown, Is.True);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.CoolingDown));

            yield return new WaitForSeconds(0.25f);

            Assert.That(turret.IsCoolingDown, Is.False);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
        }

        [UnityTest]
        public IEnumerator AutoActivationWaitsUntilCoolingTurretCanRestart()
        {
            var controller = Track(new GameObject("Cooling Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(20);
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<InitializationProbeFieldTurret>();
            turret.SetCooldownAfterDeactivation(0.2f);
            Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));

            Assert.That(controller.TryStartAutoActivation(), Is.True);
            Assert.That(turret.IsActivated, Is.False);
            Assert.That(turret.IsCoolingDown, Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.True);
            controller.Budget.Tick(2.1f);

            yield return new WaitForSeconds(0.25f);
            yield return null;

            Assert.That(turret.IsActivated, Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.False);
        }

        [Test]
        public void AutoActivationWaitsForHigherPriorityInsteadOfStartingCheaperTurret()
        {
            var controller = Track(new GameObject("Ordered Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(30);
            var first = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var secondDefinition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(secondDefinition, "_id", "second");
            SetField(secondDefinition, "_power", 10);
            var secondPrefab = MakeInactiveTurret();
            SetField(secondPrefab, "_definition", secondDefinition, typeof(FieldTurretBase));
            var second = Track(FieldTurretFactory.Create(secondPrefab,
                FieldTurretInitializationData.CreateDefault(secondDefinition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            first.RequestActivation(true);
            controller.AutoActivationScoreProvider = (candidate, count) => candidate == first ? 100f : 0f;
            Assert.That(controller.TryStartAutoActivation(), Is.True);
            Assert.That(second.IsActivated, Is.False, "Lower priority must wait even with ten power available");
            Assert.That(controller.IsAutoActivationRunning, Is.True);
            controller.Budget.Tick(2.1f);
            InvokeControllerAdvance(controller);
            Assert.That(first.IsActivated, Is.True);
            Assert.That(second.IsActivated, Is.True);
            Assert.That(controller.IsAutoActivationRunning, Is.False);
        }

        private static void InvokeControllerAdvance(FieldTurretController controller) =>
            typeof(FieldTurretController).GetMethod("AdvanceAutoActivation", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(controller, null);

        [Test]
        public void AutoActivationTieUsesButtonTimeDamagePerPower()
        {
            var controller = Track(new GameObject("Efficiency Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(20);
            var first = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var efficientDefinition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(efficientDefinition, "_id", "efficient");
            SetField(efficientDefinition, "_power", 20);
            SetField(efficientDefinition, "_damage", 80);
            var prefab = MakeInactiveTurret();
            SetField(prefab, "_definition", efficientDefinition, typeof(FieldTurretBase));
            var efficient = Track(FieldTurretFactory.Create(prefab,
                FieldTurretInitializationData.CreateDefault(efficientDefinition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            controller.TryStartAutoActivation();
            Assert.That(controller.AutoActivationCandidates[0].InstanceId, Is.EqualTo(efficient.InstanceId));
            Assert.That(efficient.IsActivated, Is.True);
            Assert.That(first.IsActivated, Is.False);
            Assert.That(controller.AutoActivationCandidates[0].FirepowerEfficiency, Is.EqualTo(4f));
        }

        [Test]
        public void AutoActivationSkipsUnaffordableCandidateAndExcludesLockedDestroyed()
        {
            var controller = Track(new GameObject("Auto Controller")).AddComponent<FieldTurretController>();
            controller.TrySetMaximumPower(10);
            var costly = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var cheapDefinition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(cheapDefinition, "_id", "cheap");
            SetField(cheapDefinition, "_power", 5);
            var cheapPrefab = MakeInactiveTurret();
            SetField(cheapPrefab, "_definition", cheapDefinition, typeof(FieldTurretBase));
            var cheap = Track(FieldTurretFactory.Create(cheapPrefab,
                FieldTurretInitializationData.CreateDefault(cheapDefinition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var locked = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, isLocked: true), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var destroyed = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                new FieldTurretInitializationData(_definition, 0), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            controller.AutoActivationScoreProvider = (candidate, count) => candidate == costly ? 100f : 0f;
            Assert.That(controller.TryStartAutoActivation(), Is.True);
            Assert.That(controller.AutoActivationCandidates.Count, Is.EqualTo(2));
            Assert.That(controller.AutoActivationCandidates[0].InstanceId, Is.EqualTo(costly.InstanceId));
            Assert.That(costly.IsActivated, Is.False);
            Assert.That(cheap.IsActivated, Is.True);
            Assert.That(locked.IsActivated, Is.False);
            Assert.That(destroyed.IsActivated, Is.False);
            Assert.That(controller.IsAutoActivationRunning, Is.False);
        }

        [Test]
        public void CoreRegionDynamic_ReleaseDoesNotLockOrDeactivateTurret()
        {
            var controller = Track(new GameObject("Dynamic Region Controller")).AddComponent<FieldTurretController>();
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var definition = new RegionGridDefinition(new BattlefieldGridConfiguration(
                new BattlefieldPoint(0, 0), 0, 16, 16, 16, 16));
            using var runtime = new TeamHJD.Game.Application.RegionRuntime(new MatchId("dynamic"), definition, RegionPolicyMode.Dynamic);
            controller.SetRegionAccessPolicy(new TeamHJD.Game.Application.RegionAccessPolicy(runtime));
            try
            {
                Assert.That(turret.RequestActivation(true), Is.EqualTo(FieldTurretActivationResult.Activated));
                runtime.TryApply(runtime.Snapshot, new[] { 136 }, RegionCaptureUpdateMode.Replace);
                runtime.TryApply(runtime.Snapshot, Array.Empty<int>(), RegionCaptureUpdateMode.Replace);
                Assert.That(runtime.Snapshot.CapturedCellCount, Is.Zero);
                Assert.That(turret.IsLocked, Is.False);
                Assert.That(turret.IsActivated, Is.True);
                Assert.That(controller.GetSnapshot().ReservedPower, Is.EqualTo(20));
            }
            finally { controller.SetRegionAccessPolicy(null); }
        }

        [Test]
        public void CoreRegionStatic_UsesRegionUnlockAndRejectsIndependentLegacyUnlock()
        {
            var controller = Track(new GameObject("Static Region Controller")).AddComponent<FieldTurretController>();
            var turret = Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), controller,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
            var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 16, 16, 16, 16);
            var regions = new int[geometry.TotalCellCount];
            regions[136] = 1;
            using var runtime = new TeamHJD.Game.Application.RegionRuntime(new MatchId("static"),
                new RegionGridDefinition(geometry, regions));
            controller.SetRegionAccessPolicy(new TeamHJD.Game.Application.RegionAccessPolicy(runtime));
            try
            {
                Assert.That(turret.IsLocked, Is.True);
                runtime.TryApply(runtime.Snapshot, new[] { 136 }, RegionCaptureUpdateMode.Replace);
                Assert.That(turret.IsLocked, Is.True, "점유와 사용 해금은 독립적입니다.");
                Assert.That(runtime.TryUnlockThrough(runtime.Snapshot, 1),
                    Is.EqualTo(TeamHJD.Game.Application.RegionUpdateStatus.Applied));
                Assert.That(turret.IsLocked, Is.False);
                Assert.That(turret.IsActivated, Is.False);
                Assert.That(controller.UnlockThroughZone(4), Is.False);
                Assert.Throws<InvalidOperationException>(() => controller.ConfigureUnlockZones(Vector2.zero));
            }
            finally { controller.SetRegionAccessPolicy(null); }
        }

        [Test]
        public void OwnerClock_FactoryCoolingFollowsInjectedTimeAndPause()
        {
            var owner = Track(new GameObject("Clock Owner")).AddComponent<FieldTurretController>();
            var clock = new OwnerClock();
            using var binding = owner.BindFieldSimulation(clock, default);
            var turret = (InitializationProbeFieldTurret)FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition), owner, Vector3.zero, Quaternion.identity);
            Track(turret.gameObject);
            turret.BeginCoolingForTest(5f);
            clock.Advance(2);
            Assert.That(turret.CoolingDownRemaining, Is.EqualTo(3f).Within(.01f));
            clock.Paused = true;
            Assert.That(turret.CanSimulateForTest, Is.False);
            clock.Advance(10);
            Assert.That(turret.CoolingDownRemaining, Is.EqualTo(3f).Within(.01f));
            clock.Paused = false;
            clock.Advance(3);
            Assert.That(turret.IsCoolingDown, Is.False);
        }

        [UnityTest]
        public IEnumerator OwnerClock_CheckpointRecreationKeepsCoolingAndNewProjectileBound()
        {
            var owner = Track(new GameObject("Restored Clock Owner")).AddComponent<FieldTurretController>();
            var clock = new OwnerClock();
            using var binding = owner.BindFieldSimulation(clock, default);
            var prefab = MakeInactiveTurret();
            var original = (InitializationProbeFieldTurret)FieldTurretFactory.Create(prefab,
                FieldTurretInitializationData.CreateDefault(_definition), owner, Vector3.zero, Quaternion.identity);
            Track(original.gameObject);
            original.gameObject.AddComponent<SceneEntityIdentity>().Initialize(new TeamHJD.Game.Domain.EntityId("test/restored-clock-turret"));
            // 저장 원본은 정상 배치된 Scene 터렛처럼 연결해 복원 경로의 누락만 분리해서 검사한다.
            SetField(original, "_turretController", owner, typeof(FieldTurretBase));
            original.BeginCoolingForTest(5f);
            var saved = original.CaptureActorState();
            Assert.That(saved.CoolingRemaining, Is.EqualTo(5d).Within(.01));
            Object.DestroyImmediate(original.gameObject);

            // 실제 복원 Factory를 통과한다. 테스트를 위해 내부 생성 API를 public으로 넓히지 않는다.
            var factory = typeof(FieldTurretFactory).GetMethod("CreateForCheckpoint", BindingFlags.Static | BindingFlags.NonPublic);
            var restored = (InitializationProbeFieldTurret)factory.Invoke(null, new object[] { prefab, saved, owner, null, null });
            Track(restored.gameObject);
            clock.Paused = true;
            double unityStart = Time.timeAsDouble;
            // PlayMode에서는 Unity 시간만 실제로 진행시켜 필드 정지와 구분한다. EditMode도 실행 가능하다.
            do { yield return null; } while (UnityEngine.Application.isPlaying && Time.timeAsDouble < unityStart + .1);
            Assert.That(restored.CoolingDownRemaining, Is.EqualTo(5f).Within(.01f));
            Assert.That(restored.CanSimulateForTest, Is.False);

            var projectile = Track(new GameObject("Restored Turret Projectile"));
            var body = projectile.AddComponent<Rigidbody2D>();
            restored.BindProjectileForTest(projectile);
            var actor = projectile.GetComponent<FieldSimulationActor>();
            Assert.That(actor, Is.Not.Null, "A restored turret must bind newly fired projectiles.");
            Assert.That(actor.TimeSource, Is.SameAs(clock));
            Assert.That(actor.CanAdvance, Is.False);
            Assert.That(body.simulated, Is.False);

            clock.Paused = false;
            clock.Advance(2);
            actor.Synchronize();
            Assert.That(restored.CoolingDownRemaining, Is.EqualTo(3f).Within(.01f));
            Assert.That(actor.CanAdvance, Is.True);
            Assert.That(body.simulated, Is.True);
        }

        private sealed class OwnerClock : IMatchTime
        {
            private readonly Guid _epoch = Guid.NewGuid();
            public double ElapsedSeconds { get; private set; } = 1000;
            public bool Paused;
            public bool IsAvailable => true;
            public MatchTimeSnapshot Snapshot => new(new MatchId("turret-owner-clock"), _epoch, 0,
                ElapsedSeconds, 0, 1, Paused, true);
            public void Advance(double seconds) { if (!Paused) ElapsedSeconds += seconds; }
        }

        private FieldTurretBase CreateWithActivationIntent(FakePower power)
        {
            return Track(FieldTurretFactory.Create(MakeInactiveTurret(),
                FieldTurretInitializationData.CreateDefault(_definition, shouldActivate: true), power,
                Vector3.zero, Quaternion.identity).gameObject).GetComponent<FieldTurretBase>();
        }

        private InitializationProbeFieldTurret MakeInactiveTurret()
        {
            var go = Track(new GameObject("Initialization Test Turret"));
            go.SetActive(false);
            var turret = go.AddComponent<InitializationProbeFieldTurret>();
            SetField(turret, "_definition", _definition, typeof(FieldTurretBase));
            return turret;
        }

        private FieldTurretUpgradeDefinition MakeUpgrade()
        {
            var upgrade = Track(ScriptableObject.CreateInstance<FieldTurretUpgradeDefinition>());
            SetField(upgrade, "_id", "test-upgrade");
            SetField(upgrade, "_damageModifierRatio", 0.1f);
            SetField(upgrade, "_powerModifierRatio", -0.1f);
            return upgrade;
        }

        private InitializationProbeFieldTurret MakeLevelPrefab(int level)
        {
            var definition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
            SetField(definition, "_id", $"test-canon-level-{level}");
            SetField(definition, "_level", level);
            SetField(definition, "_maxHealth", 100);
            SetField(definition, "_power", 20);
            var prefab = MakeInactiveTurret();
            SetField(prefab, "_definition", definition, typeof(FieldTurretBase));
            return prefab;
        }

        private T Track<T>(T value) where T : Object { _objects.Add(value); return value; }
        private static void ResetRegistry() => typeof(FieldTurretInstanceRegistry)
            .GetMethod("ResetStatics", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        private static void SetField(object target, string name, object value, Type owner = null) =>
            (owner ?? target.GetType()).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

        private sealed class FakePower : IFieldTurretPowerSource
        {
            public bool AllowConsume = true;
            public int ConsumeCalls;
            public int ReleaseCalls;
            public int CurrentPower => 100;
            public int MaximumPower => 100;
            public event Action<int, int> PowerChanged { add { } remove { } }
            public bool TryConsumePower(int power) { ConsumeCalls++; return AllowConsume; }
            public bool TryChangeReservation(int previousPower, int newPower) => true;
            public void ReleasePower(int power) { ReleaseCalls++; }
        }
    }
}
