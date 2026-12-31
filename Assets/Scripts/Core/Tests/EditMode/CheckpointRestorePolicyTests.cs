// 동일한 저장 항목을 일반 이어하기와 안전장치 복귀에 각각 전달해 날씨만 다르게 처리하는지 확인합니다.
// 기존 분류별 판단과 재화 선택이 복원 목적을 추가한 뒤에도 유지되는지 함께 검증합니다.
using System;
using NUnit.Framework;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class CheckpointRestorePolicyTests
    {
        /// <summary>기본 호출은 저장된 날씨를 적용하고, 안전장치 복귀는 날씨의 정확한 키만 제외해야 합니다.</summary>
        [TestCase("world/weather", false)]
        [TestCase("world/time-of-day", true)]
        [TestCase("world/field-time", true)]
        [TestCase("world/encounter", true)]
        [TestCase("world/weather-effects", true)]
        public void WorldSections_OnlyWeatherIsSkippedDuringSafetyRecovery(string key, bool restoreOnSafety)
        {
            Assert.That(CheckpointRestorePolicy.Default.ShouldRestore(CheckpointSectionKind.World, key), Is.True);
            Assert.That(CheckpointRestorePolicy.SafetyRecovery.ShouldRestore(CheckpointSectionKind.World, key),
                Is.EqualTo(restoreOnSafety));
        }

        /// <summary>기존 재화 인자만 전달해도 일반 이어하기로 동작하고 재화 복원 선택을 유지해야 합니다.</summary>
        [Test]
        public void CurrencyOnlyConstructor_PreservesResumeBehavior()
        {
            var policy = new CheckpointRestorePolicy(CurrencyRestorePolicy.RestoreCheckpoint);

            Assert.That(policy.Mode, Is.EqualTo(CheckpointRestoreMode.Resume));
            Assert.That(policy.ShouldRestore(CheckpointSectionKind.World, "world/weather"), Is.True);
            Assert.That(policy.ShouldRestore(CheckpointSectionKind.Currency), Is.True);
            Assert.That(policy.ShouldRestore(CheckpointSectionKind.Progression), Is.False);
        }

        /// <summary>두 복원 목적 모두 성장은 유지하고 재화는 명시적으로 요청한 경우에만 되돌려야 합니다.</summary>
        [TestCase(CheckpointRestoreMode.Resume)]
        [TestCase(CheckpointRestoreMode.SafetyRecovery)]
        public void RestoreMode_PreservesGrowthAndHonorsCurrencyPolicy(CheckpointRestoreMode mode)
        {
            var preserve = new CheckpointRestorePolicy(mode: mode);
            var restore = new CheckpointRestorePolicy(CurrencyRestorePolicy.RestoreCheckpoint, mode);

            Assert.That(preserve.ShouldRestore(CheckpointSectionKind.Currency, "currency"), Is.False);
            Assert.That(restore.ShouldRestore(CheckpointSectionKind.Currency, "currency"), Is.True);
            Assert.That(preserve.ShouldRestore(CheckpointSectionKind.Progression, "progression"), Is.False);
            Assert.That(restore.ShouldRestore(CheckpointSectionKind.Progression, "progression"), Is.False);
            Assert.That(restore.ShouldRestore(CheckpointSectionKind.World, "world/weather"),
                Is.EqualTo(mode == CheckpointRestoreMode.Resume));
        }

        /// <summary>잘못된 목적이나 분류, 누락된 키를 정상적인 날씨 제외 요청으로 처리하지 않아야 합니다.</summary>
        [Test]
        public void InvalidInputs_AreRejectedBeforeFiltering()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new CheckpointRestorePolicy(mode: (CheckpointRestoreMode)(-1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CheckpointRestorePolicy((CurrencyRestorePolicy)(-1)));
            var policy = CheckpointRestorePolicy.SafetyRecovery;
            Assert.Throws<ArgumentOutOfRangeException>(() => policy.ShouldRestore((CheckpointSectionKind)(-1), "world/weather"));
            Assert.Throws<ArgumentException>(() => policy.ShouldRestore(CheckpointSectionKind.World, " "));
        }
    }
}
