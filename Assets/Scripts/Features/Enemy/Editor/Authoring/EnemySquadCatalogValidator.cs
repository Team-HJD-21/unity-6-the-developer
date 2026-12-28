// [게임 카탈로그의 재생 및 빌드 검사]
// Unity가 편집 모드를 떠나거나 플레이어 빌드를 시작할 때 실제 게임에서 사용할 카탈로그를 다시 검사합니다.
// ID 중복과 앞뒤 공백 판정은 카탈로그에 맡기고, 오류가 있으면 해당 작업만 중단합니다. 수정 후에는 즉시 다시 시도할 수 있습니다.
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>게임에 등록된 분대 ID가 중복되거나 앞뒤에 공백이 있으면 재생과 플레이어 빌드를 차단합니다.</summary>
[InitializeOnLoad]
internal sealed class EnemySquadCatalogValidator : IPreprocessBuildWithReport
{
    static EnemySquadCatalogValidator()
    {
        EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
    }

    /// <summary>편집 모드 종료 요청이 들어오면 대기 중인 Inspector 검사와 별개로 현재 ID를 검사하고 오류가 있으면 재생을 취소합니다.</summary>
    /// <param name="state">에디터의 재생 모드 전환 단계입니다.</param>
    private static void OnPlayModeStateChanged(PlayModeStateChange state)
    {
        if (state != PlayModeStateChange.ExitingEditMode) return;

        var catalog = EnemySquadPresetCatalog.Load();
        if (catalog == null || catalog.ValidateSquadOrders(out string error)) return;

        EditorApplication.ExitPlaymode();
        Debug.LogError($"분대 설정 오류로 재생을 취소했습니다. {error}", catalog);
    }

    /// <summary>Unity의 기본 빌드 전처리 순서를 사용합니다.</summary>
    public int callbackOrder => 0;

    /// <summary>에디터와 자동 빌드 모두에서 게임 카탈로그의 분대 ID를 검사합니다.</summary>
    /// <param name="report">Unity가 제공하는 현재 플레이어 빌드 정보입니다.</param>
    /// <exception cref="BuildFailedException">Squad ID가 중복되거나 앞뒤에 공백이 있으면 빌드를 중단합니다.</exception>
    public void OnPreprocessBuild(BuildReport report) => ValidatePlayerBuild(EnemySquadPresetCatalog.Load());

    /// <summary>빌드 직전의 원본 목록에서 ID 오류를 확인하고, 수정할 항목을 빌드 결과에 남깁니다.</summary>
    /// <param name="catalog">플레이어가 사용할 분대 카탈로그입니다. 카탈로그가 없는 경우 기존 로드 정책을 유지합니다.</param>
    /// <exception cref="BuildFailedException">ID가 중복되거나 앞뒤에 공백이 있으면 빌드를 취소합니다.</exception>
    internal static void ValidatePlayerBuild(EnemySquadPresetCatalog catalog)
    {
        if (catalog != null && !catalog.ValidateSquadOrders(out string error))
            throw new BuildFailedException($"분대 설정 오류로 빌드를 중단했습니다. {error}");
    }
}
