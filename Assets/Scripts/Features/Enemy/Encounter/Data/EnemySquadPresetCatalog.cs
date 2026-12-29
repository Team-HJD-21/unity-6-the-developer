// [분대 프리셋 등록 및 ID 검증]
// 1. 에디터에서 등록 목록이나 개별 분대가 바뀌면 ID 중복과 앞뒤 공백을 검사하고 수정할 위치를 알립니다.
// 2. 목록이나 개별 프리셋의 ID가 바뀌면 다음 조회에서 ID별 최초 등록 위치와 편성 후보 목록을 함께 갱신합니다.
// 3. 자동 편성에는 등록 순서대로 고유한 분대를 제공하고, 고정 편성과 이벤트에는 같은 기준으로 지정한 분대를 반환합니다.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// 분대 ID로 프리셋을 조회하고 SpawnCompositionPlanner에 카탈로그 등록 순서대로 편성 후보를 제공합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "EnemySquadPresetCatalog",
    menuName = "The Developer/Enemy/Squad Preset Catalog")]
public sealed class EnemySquadPresetCatalog : ScriptableObject
{
    /// <summary>기본 카탈로그를 찾을 Resources 기준 경로입니다.</summary>
    public const string ResourcesPath = "Spawning/EnemySquadPresetCatalog";

    [Tooltip("Squad ID가 중복되거나 앞뒤에 공백이 있으면 재생과 플레이어 빌드를 시작할 수 없습니다.")]
    [SerializeField] private List<EnemySquadPreset> squadPresets = new();

    // Inspector의 원본 목록과 마지막 조회 시점의 에셋 참조 및 ID를 비교해 교체, 순서 변경, ID 변경을 감지합니다.
    [NonSerialized] private (EnemySquadPreset Preset, string Order)[] _indexedEntries = Array.Empty<(EnemySquadPreset, string)>();
    private readonly Dictionary<string, int> _firstIndexByOrder = new(StringComparer.Ordinal);
    private IReadOnlyList<EnemySquadPreset> _uniquePresets = Array.Empty<EnemySquadPreset>();

    /// <summary>빈 슬롯, 빈 ID와 앞뒤에 공백이 있는 ID를 제외하고, 각 ID의 첫 프리셋만 등록 순서대로 제공합니다.</summary>
    public IReadOnlyList<EnemySquadPreset> Presets
    {
        get
        {
            RefreshIndexIfNeeded();
            return _uniquePresets;
        }
    }

    /// <summary>게임과 에디터 검증 도구가 사용하는 동일한 Resources 카탈로그를 불러옵니다.</summary>
    /// <returns>에셋이 없으면 null입니다. 플레이어에서 중복 데이터를 만나도 최초 등록 분대로 편성을 계속합니다.</returns>
    public static EnemySquadPresetCatalog Load()
    {
        var catalog = Resources.Load<EnemySquadPresetCatalog>(ResourcesPath);
#if !UNITY_EDITOR
        if (catalog != null && !catalog.ValidateSquadOrders(out string error))
            Debug.LogWarning(error, catalog);
#endif
        return catalog;
    }

#if UNITY_EDITOR
    // 에셋을 불러오는 스레드에서는 검사 요청만 남기고, 에디터 메인 스레드에서만 카탈로그를 읽습니다.
    private static volatile bool _idValidationRequested;

    /// <summary>스크립트를 불러올 때 한 번만 갱신 콜백을 등록하고 첫 에디터 갱신에서 게임 카탈로그를 검사합니다.</summary>
    [UnityEditor.InitializeOnLoadMethod]
    private static void InitializeIdValidation()
    {
        UnityEditor.EditorApplication.update += ReportSquadIdErrors;
        ScheduleIdValidation();
    }

    /// <summary>카탈로그에서 프리셋을 추가하거나 순서를 바꾸면 게임 데이터의 ID 검사를 요청합니다.</summary>
    private void OnValidate() => ScheduleIdValidation();

    /// <summary>여러 에셋의 변경을 모아 다음 에디터 갱신에서 한 번만 검사합니다.</summary>
    internal static void ScheduleIdValidation() => _idValidationRequested = true;

    /// <summary>실제 게임 카탈로그의 ID 오류만 표시합니다. 테스트에서 만든 임시 목록은 검사하지 않습니다.</summary>
    private static void ReportSquadIdErrors()
    {
        if (!_idValidationRequested) return;

        var catalog = Load();
        // 처음 로드한 프리셋의 OnValidate 요청까지 이번 검사에 포함하고, 검사 중 새로 들어온 요청은 다음 갱신에 처리합니다.
        _idValidationRequested = false;
        if (catalog != null && !catalog.ValidateSquadOrders(out string error))
            Debug.LogError(error, catalog);
    }
#endif

    /// <summary>지정 편성 요청은 앞뒤 공백을 제거하므로 자동 편성과 다른 분대를 가리킬 수 있는 ID를 구분합니다.</summary>
    /// <param name="order">프리셋에 입력한 비어 있지 않은 ID입니다. 단어 사이의 공백은 허용합니다.</param>
    /// <returns>첫 글자나 마지막 글자가 공백 문자이면 true입니다.</returns>
    private static bool HasSurroundingWhitespace(string order)
        => char.IsWhiteSpace(order[0]) || char.IsWhiteSpace(order[order.Length - 1]);

    /// <summary>개별 프리셋의 ID만 편집하면 카탈로그의 OnValidate가 호출되지 않으므로 조회 시 등록 내용도 확인합니다.</summary>
    /// <returns>모든 슬롯의 에셋 참조와 분대 ID가 마지막 조회와 같으면 true입니다.</returns>
    private bool IsIndexCurrent()
    {
        if (_indexedEntries.Length != squadPresets.Count) return false;
        for (int index = 0; index < squadPresets.Count; index++)
        {
            EnemySquadPreset preset = squadPresets[index];
            var entry = _indexedEntries[index];
            if (entry.Preset != preset || entry.Order != (preset == null ? null : preset.SquadOrder))
                return false;
        }
        return true;
    }

    /// <summary>
    /// 등록 내용이 달라졌을 때만 직접 조회용 인덱스와 편성 후보 목록을 다시 만듭니다.
    /// 첫 분대가 잠기거나 예산을 초과해도 같은 ID로 등록한 다른 분대가 대신 선택되지 않도록 여기서 등록 순서를 확정합니다.
    /// </summary>
    private void RefreshIndexIfNeeded()
    {
        if (IsIndexCurrent()) return;

        _firstIndexByOrder.Clear();
        _indexedEntries = new (EnemySquadPreset, string)[squadPresets.Count];
        var presets = new List<EnemySquadPreset>(squadPresets.Count);
        for (int index = 0; index < squadPresets.Count; index++)
        {
            EnemySquadPreset preset = squadPresets[index];
            string order = preset == null ? null : preset.SquadOrder;
            _indexedEntries[index] = (preset, order);
            // 원본은 오류 위치를 알리는 데 사용합니다. 잘못된 ID를 임의로 잘라 정상 분대의 자리를 차지하지 않게 합니다.
            if (!string.IsNullOrEmpty(order) && !HasSurroundingWhitespace(order) && _firstIndexByOrder.TryAdd(order, index))
                presets.Add(preset);
        }
        _uniquePresets = presets.AsReadOnly();
    }

    /// <summary>조회 후보에서 제외된 항목까지 원본 목록에서 검사해 ID 중복과 앞뒤 공백을 함께 알립니다.</summary>
    /// <param name="error">오류의 원인과 수정할 프리셋의 이름 및 등록 위치입니다. 오류가 없으면 빈 문자열입니다.</param>
    /// <returns>앞뒤에 공백이 있는 ID와 중복 ID가 없으면 true입니다. 빈 슬롯과 빈 문자열은 건너뜁니다.</returns>
    public bool ValidateSquadOrders(out string error)
    {
        RefreshIndexIfNeeded();
        StringBuilder errors = null;
        for (int index = 0; index < _indexedEntries.Length; index++)
        {
            var (preset, order) = _indexedEntries[index];
            if (string.IsNullOrEmpty(order)) continue;
            bool hasWhitespace = HasSurroundingWhitespace(order);
            if (!hasWhitespace && _firstIndexByOrder[order] == index) continue;

            errors ??= new StringBuilder("[EnemySquadPresetCatalog] 다음 프리셋의 Squad ID를 수정해 주세요.");
            if (hasWhitespace)
            {
                errors.Append($"\n[{index}] {preset.name} — ID 앞뒤의 공백을 제거해 주세요.");
                continue;
            }

            int firstIndex = _firstIndexByOrder[order];
            errors.Append($"\n{order} — 최초 [{firstIndex}] {squadPresets[firstIndex].name}, 중복 [{index}] {preset.name}");
        }

        error = errors?.ToString() ?? string.Empty;
        return errors == null;
    }

    /// <summary>고정 편성과 이벤트 요청에 지정된 ID로 처음 등록한 프리셋을 조회합니다.</summary>
    /// <param name="squadOrder">대소문자를 구분하는 분대 ID입니다.</param>
    /// <param name="preset">조회한 첫 프리셋입니다. 일치하는 항목이 없으면 null입니다.</param>
    /// <returns>일치하는 프리셋을 찾으면 true입니다.</returns>
    public bool TryGetPreset(string squadOrder, out EnemySquadPreset preset)
    {
        preset = null;
        if (string.IsNullOrWhiteSpace(squadOrder)) return false;
        RefreshIndexIfNeeded();
        if (!_firstIndexByOrder.TryGetValue(squadOrder, out int index)) return false;
        preset = squadPresets[index];
        return true;
    }
}
