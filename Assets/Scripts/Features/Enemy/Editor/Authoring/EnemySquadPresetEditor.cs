// 분대 프리셋을 편집할 때 기존 직렬화 키를 유지하면서 Inspector에 분대 ID와 최소 점유율의 단위를 표시합니다.
using UnityEditor;
using UnityEngine;

/// <summary>하나 이상의 프리셋을 편집할 때 분대 ID와 최소 점유율의 표시명을 지정하고 나머지는 기본 Inspector로 그립니다.</summary>
[CustomEditor(typeof(EnemySquadPreset)), CanEditMultipleObjects]
internal sealed class EnemySquadPresetEditor : Editor
{
    /// <summary>기존 필드의 도움말과 점유율 슬라이더 범위를 유지하고 편집한 값을 Unity의 직렬화 및 실행 취소 처리에 전달합니다.</summary>
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

        var id = serializedObject.FindProperty("_squadOrder");
        var minimumCapturePercent = serializedObject.FindProperty("minimumCapturePercent");
        EditorGUILayout.PropertyField(id, new GUIContent("Squad ID", id.tooltip));
        DrawPropertiesExcluding(serializedObject, "m_Script", id.propertyPath, minimumCapturePercent.propertyPath);
        EditorGUILayout.PropertyField(minimumCapturePercent,
            new GUIContent("Minimum Capture Percent (%)", minimumCapturePercent.tooltip));
        serializedObject.ApplyModifiedProperties();
    }
}
