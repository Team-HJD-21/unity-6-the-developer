// 분대 프리셋을 편집할 때 기존 직렬화 키를 유지하면서 Inspector에 분대 ID를 표시합니다.
using UnityEditor;
using UnityEngine;

/// <summary>분대 ID의 표시명을 지정하고 나머지는 기본 Inspector로 그립니다.</summary>
[CustomEditor(typeof(EnemySquadPreset)), CanEditMultipleObjects]
internal sealed class EnemySquadPresetEditor : Editor
{
    /// <summary>Inspector에서 변경한 분대 정보를 Unity의 직렬화 및 실행 취소 처리에 전달합니다.</summary>
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true))
            EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));

        var id = serializedObject.FindProperty("_squadOrder");
        EditorGUILayout.PropertyField(id, new GUIContent("Squad ID", id.tooltip));
        DrawPropertiesExcluding(serializedObject, "m_Script", id.propertyPath);
        serializedObject.ApplyModifiedProperties();
    }
}
