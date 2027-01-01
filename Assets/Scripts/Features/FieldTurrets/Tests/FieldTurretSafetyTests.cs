using NUnit.Framework;
using EntityId = TeamHJD.Game.Domain.EntityId;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets.Tests
{
    public sealed class FieldTurretSafetyTests
    {
        [TestCase(35, true, false)]
        [TestCase(50, false, true)]
        [TestCase(0, false, false)]
        [TestCase(200, false, false)]
        public void RecoveryHealsWithoutChangingPowerOrUnlocks(int health, bool active, bool locked)
        {
            var runtime = new FieldTurretRuntimeState.State("turret", 200, health, health == 0,
                active, locked, active, 3, health > 0 && health < 200 ? .5 : 0, !locked);
            var saved = new FieldTurretActorState(new EntityId("turret-1"), runtime,
                new CheckpointTransformState(Vector3.zero, Quaternion.identity, Vector3.one), true,
                Quaternion.identity, .5f, 2, 3, .75f, false, active ? 10 : 0);

            var recovered = saved.ForSafetyRecovery();

            Assert.AreEqual(200, recovered.Runtime.CurrentHealth);
            Assert.IsFalse(recovered.Runtime.IsDestroyed);
            Assert.IsFalse(recovered.Runtime.IsTemporarilySuspended);
            Assert.AreEqual(0, recovered.Runtime.PendingRepairHealth);
            Assert.AreEqual(active, recovered.Runtime.IsActivated);
            Assert.AreEqual(locked, recovered.Runtime.IsLocked);
            Assert.AreEqual(runtime.HasEverActivated, recovered.Runtime.HasEverActivated);
            Assert.AreEqual(3, recovered.Runtime.DamageBonus);
            Assert.AreEqual(saved.ReservedPower, recovered.ReservedPower);
            Assert.AreEqual(0, recovered.FireElapsed);
            Assert.AreEqual(0, recovered.CoolingRemaining);
            Assert.AreEqual(0, recovered.CoolingDuration);
            Assert.AreEqual(0, recovered.CoolingInitialHeatRatio);
            Assert.AreEqual(health, saved.Runtime.CurrentHealth); // 일반 이어하기와 롤백에 사용할 원본은 보존한다.
        }
    }
}
