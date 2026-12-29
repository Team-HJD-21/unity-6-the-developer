using NUnit.Framework;
using TeamHJD.Game.Content;
using TeamHJD.Game.FieldTurrets;
using UnityEditor;

public sealed class FieldTurretSharedStatusTests
{
    [TestCase("Canon", 3, 3)]
    [TestCase("Missile", 3, 3)]
    [TestCase("Laser", 1, 1)]
    public void StageVariantsShareStatusAndApplyPromotionOnlyToTheirLevel(string kind, int stageCount, int levelCount)
    {
        var baseline = LoadDefinition(kind, 1, 1);
        Assert.That(baseline.SharedStatus, Is.Not.Null);
        var status = new SerializedObject(baseline.SharedStatus);
        int damagePerPromotion = status.FindProperty("_damagePerPromotion").intValue;
        int powerPerPromotion = status.FindProperty("_powerPerPromotion").intValue;
        float rangePerPromotion = status.FindProperty("_rangePerPromotion").floatValue;
        float healthPercentPerPromotion = status.FindProperty("_healthPercentPerPromotion").floatValue;

        for (int stage = 1; stage <= stageCount; stage++)
        for (int level = 1; level <= levelCount; level++)
        {
            var definition = LoadDefinition(kind, stage, level);
            int promotions = level - 1;
            Assert.That(definition.SharedStatus, Is.SameAs(baseline.SharedStatus));
            Assert.That(definition.Level, Is.EqualTo(level));
            Assert.That(definition.Damage, Is.EqualTo(baseline.Damage + damagePerPromotion * promotions));
            Assert.That(definition.Power, Is.EqualTo(baseline.Power + powerPerPromotion * promotions));
            Assert.That(definition.Range, Is.EqualTo(baseline.Range + rangePerPromotion * promotions));
            Assert.That(definition.MaxHealth, Is.EqualTo(baseline.MaxHealth + System.Math.Ceiling(
                baseline.MaxHealth * (double)healthPercentPerPromotion * promotions / 100d)));
            Assert.That(definition.FireRate, Is.EqualTo(baseline.FireRate));
            Assert.That(definition.CoolTime, Is.EqualTo(baseline.CoolTime));
        }
    }

    [TestCase("Canon", 1, "")]
    [TestCase("Canon", 2, "(Blue)")]
    [TestCase("Canon", 3, "(Red)")]
    [TestCase("Missile", 1, "")]
    [TestCase("Missile", 2, "(Blue)")]
    [TestCase("Missile", 3, "(Red)")]
    public void PromotionCatalogSelectsTheSameStagePrefab(string kind, int stage, string color)
    {
        var catalog = AssetDatabase.LoadAssetAtPath<FieldTurretLevelUpgradeCatalog>(
            "Assets/Data/FieldTurrets/FieldTurretLevelUpgrade_Stage1.asset");
        var definition = LoadDefinition(kind, stage, 1);
        for (int level = 2; level <= 3; level++)
        {
            Assert.That(catalog.TryGetNext(definition, out var replacement), Is.True);
            Assert.That(replacement.Definition, Is.SameAs(LoadDefinition(kind, stage, level)));
            Assert.That(replacement.Definition.SharedStatus, Is.SameAs(definition.SharedStatus));
            Assert.That(replacement.Definition.Power, Is.GreaterThan(definition.Power));
            Assert.That(AssetDatabase.GetAssetPath(replacement), Does.EndWith($"LV{level}{color}.prefab"));
            definition = replacement.Definition;
        }
    }

    private static FieldTurretDefinition LoadDefinition(string kind, int stage, int level)
    {
        string path = $"Assets/Data/FieldTurrets/{kind}Definition/{kind}_Stage{stage}_LV{level}.asset";
        var definition = AssetDatabase.LoadAssetAtPath<FieldTurretDefinition>(path);
        Assert.That(definition, Is.Not.Null, path);
        return definition;
    }
}
