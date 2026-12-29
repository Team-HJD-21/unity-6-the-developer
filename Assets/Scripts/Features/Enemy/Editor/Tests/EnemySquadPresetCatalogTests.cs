// Unity EditMode에서 카탈로그가 원본 목록을 보존하고 유효한 ID마다 처음 등록한 분대만 제공하는지 확인합니다.
// 중복과 앞뒤 공백은 임시 에셋에서만 재현하며, 게임에서 로드하는 카탈로그는 수정하지 않고 검사합니다.
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.TestTools;

/// <summary>잘못 등록한 분대를 진단하고 최초 프리셋을 그대로 조회할 수 있는지 확인합니다.</summary>
public sealed class EnemySquadPresetCatalogTests
{
    private readonly List<ScriptableObject> _temporaryAssets = new();

    /// <summary>실제 Resources 에셋은 유지하고 테스트에서 생성한 임시 카탈로그와 프리셋만 해제합니다.</summary>
    [TearDown]
    public void TearDown()
    {
        foreach (var asset in _temporaryAssets) Object.DestroyImmediate(asset);
        _temporaryAssets.Clear();
    }

    /// <summary>실제 카탈로그에 ID 중복이나 앞뒤 공백이 있으면 수정할 에셋 이름과 목록 위치를 실패 메시지에 표시합니다.</summary>
    [Test]
    public void ResourcesCatalog_HasUniqueSquadOrders()
    {
        var catalog = EnemySquadPresetCatalog.Load();
        Assert.That(catalog, Is.Not.Null);
        Assert.That(catalog.Presets, Is.Not.Empty);
        Assert.That(catalog.ValidateSquadOrders(out string error), Is.True, error);
    }

    /// <summary>테스트가 임시로 구성한 중복 목록은 실제 게임 카탈로그의 편집 오류나 빌드 실패를 일으키지 않아야 합니다.</summary>
    /// <returns>에디터가 편집 검사를 실행할 수 있도록 두 번의 갱신을 기다립니다.</returns>
    [UnityTest]
    public IEnumerator TemporaryCatalog_DoesNotBlockGameCatalog()
    {
        var temporary = CreateCatalog(CreatePreset("Original", "DuplicateTest"), CreatePreset("Copy", "DuplicateTest"));
        Assert.That(temporary.ValidateSquadOrders(out _), Is.False);
        yield return null;
        yield return null;
        LogAssert.NoUnexpectedReceived();
        Assert.DoesNotThrow(() => new EnemySquadCatalogValidator().OnPreprocessBuild(null));
    }

    /// <summary>빌드 검사는 조회용 목록에서 걸러진 중복도 찾아야 하며 ID를 수정하면 다음 시도는 통과합니다.</summary>
    [Test]
    public void ValidatePlayerBuild_RejectsDuplicateIdUntilCorrected()
    {
        var second = CreatePreset("Copy", "Normal");
        var catalog = CreateCatalog(CreatePreset("Original", "Normal"), second);
        Assert.That(catalog.Presets, Has.Count.EqualTo(1));
        var failure = Assert.Throws<BuildFailedException>(() => EnemySquadCatalogValidator.ValidatePlayerBuild(catalog));
        Assert.That(failure.Message, Does.Contain("Normal").And.Contain("[0] Original").And.Contain("[1] Copy"));

        SetSquadOrder(second, "Patrol");
        Assert.DoesNotThrow(() => EnemySquadCatalogValidator.ValidatePlayerBuild(catalog));
    }

    /// <summary>
    /// 지정 요청에서 공백을 제거하면 다른 분대를 가리킬 수 있으므로 앞뒤에 공백이 있는 ID는 편성과 조회에서 제외합니다.
    /// 원본 ID를 유지한 채 빌드를 차단하고, 작성자가 단어 사이에만 공백이 있는 ID로 고치면 다시 허용하는지 확인합니다.
    /// </summary>
    /// <param name="invalidId">기존 ID와 충돌하는 앞뒤 공백, 다른 ID의 탭 또는 공백만 있는 입력입니다.</param>
    [TestCase("Normal ")]
    [TestCase(" Normal")]
    [TestCase("\tPatrol")]
    [TestCase("  ")]
    public void ValidatePlayerBuild_RejectsSurroundingWhitespaceUntilCorrected(string invalidId)
    {
        var original = CreatePreset("Original", "Normal");
        var edited = CreatePreset("Edited", invalidId);
        var catalog = CreateCatalog(original, edited);

        Assert.That(catalog.Presets, Is.EqualTo(new[] { original }));
        Assert.That(catalog.TryGetPreset(invalidId, out _), Is.False);
        Assert.That(catalog.TryGetPreset("Normal", out var selected), Is.True);
        Assert.That(selected, Is.SameAs(original));
        var failure = Assert.Throws<BuildFailedException>(() => EnemySquadCatalogValidator.ValidatePlayerBuild(catalog));
        Assert.That(failure.Message, Does.Contain("공백").And.Contain("[1] Edited"));
        Assert.That(edited.SquadOrder, Is.EqualTo(invalidId));

        SetSquadOrder(edited, "Heavy Patrol");
        Assert.DoesNotThrow(() => EnemySquadCatalogValidator.ValidatePlayerBuild(catalog));
        Assert.That(catalog.Presets, Is.EqualTo(new[] { original, edited }));
        Assert.That(catalog.TryGetPreset("Heavy Patrol", out selected), Is.True);
        Assert.That(selected, Is.SameAs(edited));
    }

    /// <summary>프리셋 전용 Inspector가 기존 직렬화 키를 통해 게임에서 사용하는 ID를 그대로 읽는지 확인합니다.</summary>
    [Test]
    public void PresetInspector_UsesExistingSerializedSquadOrder()
    {
        var preset = CreatePreset("Patrol", "Normal");
        var editor = Editor.CreateEditor(preset);
        try
        {
            Assert.That(editor, Is.TypeOf<EnemySquadPresetEditor>());
            Assert.That(editor.serializedObject.FindProperty("_squadOrder").stringValue, Is.EqualTo(preset.SquadOrder));
        }
        finally
        {
            Object.DestroyImmediate(editor);
        }
    }

    /// <summary>중복된 에셋과 ID는 조회 결과에서 제외하되 오류와 Inspector에는 원래 등록 위치를 유지하는지 확인합니다.</summary>
    [Test]
    public void ValidateSquadOrders_ReportsEachDuplicateWithoutChangingRegistrationOrLookup()
    {
        var first = CreatePreset("Original", "Normal");
        var duplicate = CreatePreset("Copy", "Normal");
        var other = CreatePreset("Other", "Assault");
        var registered = new[] { first, first, duplicate, other };
        var catalog = CreateCatalog(registered);

        Assert.That(catalog.Presets, Is.EqualTo(new[] { first, other }));
        Assert.That(catalog.TryGetPreset("Normal", out var selected), Is.True);
        Assert.That(selected, Is.SameAs(first));
        Assert.That(catalog.ValidateSquadOrders(out string error), Is.False);
        Assert.That(error, Does.Contain("Normal").And.Contain("[0] Original").And.Contain("[1] Original")
            .And.Contain("[2] Copy"));

        using var data = new SerializedObject(catalog);
        var entries = data.FindProperty("squadPresets");
        Assert.That(entries.arraySize, Is.EqualTo(registered.Length));
        for (int index = 0; index < registered.Length; index++)
            Assert.That(entries.GetArrayElementAtIndex(index).objectReferenceValue, Is.SameAs(registered[index]));
    }

    /// <summary>같은 ID의 두 프리셋을 맞바꾸면 목록 길이와 ID가 그대로여도 새 첫 항목을 두 조회 경로에 반영합니다.</summary>
    [Test]
    public void PresetsAndLookup_UseNewFirstPresetAfterReorderingDuplicates()
    {
        var first = CreatePreset("First", "Normal");
        var second = CreatePreset("Second", "Normal");
        var catalog = CreateCatalog(first, second);
        Assert.That(catalog.Presets, Is.EqualTo(new[] { first }));

        using var data = new SerializedObject(catalog);
        data.FindProperty("squadPresets").MoveArrayElement(1, 0);
        data.ApplyModifiedPropertiesWithoutUndo();

        Assert.That(catalog.TryGetPreset("Normal", out var selected), Is.True);
        Assert.That(selected, Is.SameAs(second));
        Assert.That(catalog.Presets, Is.EqualTo(new[] { second }));
    }

    /// <summary>빈 슬롯과 빈 ID는 오류 없이 건너뛰며 공백만 있는 ID로 조회해도 분대를 반환하지 않습니다.</summary>
    [Test]
    public void PresetsAndLookup_SkipMissingPresetsAndBlankOrders()
    {
        var valid = CreatePreset("Patrol", "Normal");
        var catalog = CreateCatalog(null, CreatePreset("Empty", ""), valid);
        Assert.That(catalog.ValidateSquadOrders(out string error), Is.True, error);
        Assert.That(catalog.Presets, Is.EqualTo(new[] { valid }));
        foreach (string invalidOrder in new[] { null, "", "  " })
        {
            Assert.That(catalog.TryGetPreset(invalidOrder, out var preset), Is.False);
            Assert.That(preset, Is.Null);
        }
    }

    /// <summary>개별 프리셋의 ID만 바꿔도 별도 검증 호출 없이 대소문자를 구분해 중복 발생과 해소를 반영하는지 확인합니다.</summary>
    [Test]
    public void ValidateSquadOrders_RechecksEditedIdsUsingCaseSensitiveLookup()
    {
        var first = CreatePreset("First", "Normal");
        var second = CreatePreset("Second", "normal");
        var catalog = CreateCatalog(first, second);
        Assert.That(catalog.Presets, Is.EqualTo(new[] { first, second }));
        Assert.That(catalog.TryGetPreset("normal", out var selected), Is.True);
        Assert.That(selected, Is.SameAs(second));
        Assert.That(catalog.ValidateSquadOrders(out string error), Is.True);
        Assert.That(error, Is.Empty);

        SetSquadOrder(second, "Normal");
        Assert.That(catalog.TryGetPreset("normal", out _), Is.False);
        Assert.That(catalog.TryGetPreset("Normal", out selected), Is.True);
        Assert.That(selected, Is.SameAs(first));
        Assert.That(catalog.Presets, Is.EqualTo(new[] { first }));
        Assert.That(catalog.ValidateSquadOrders(out _), Is.False);

        SetSquadOrder(second, "Patrol");
        Assert.That(catalog.Presets, Is.EqualTo(new[] { first, second }));
        Assert.That(catalog.TryGetPreset("Patrol", out selected), Is.True);
        Assert.That(selected, Is.SameAs(second));
        Assert.That(catalog.ValidateSquadOrders(out error), Is.True);
        Assert.That(error, Is.Empty);
    }

    private EnemySquadPreset CreatePreset(string assetName, string squadOrder)
    {
        var preset = ScriptableObject.CreateInstance<EnemySquadPreset>();
        _temporaryAssets.Add(preset);
        preset.name = assetName;
        SetSquadOrder(preset, squadOrder);
        return preset;
    }

    private static void SetSquadOrder(EnemySquadPreset preset, string squadOrder)
    {
        using var data = new SerializedObject(preset);
        data.FindProperty("_squadOrder").stringValue = squadOrder;
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private EnemySquadPresetCatalog CreateCatalog(params EnemySquadPreset[] presets)
    {
        var catalog = ScriptableObject.CreateInstance<EnemySquadPresetCatalog>();
        _temporaryAssets.Add(catalog);
        using var data = new SerializedObject(catalog);
        var entries = data.FindProperty("squadPresets");
        entries.arraySize = presets.Length;
        for (int index = 0; index < presets.Length; index++)
            entries.GetArrayElementAtIndex(index).objectReferenceValue = presets[index];
        data.ApplyModifiedPropertiesWithoutUndo();
        return catalog;
    }
}
