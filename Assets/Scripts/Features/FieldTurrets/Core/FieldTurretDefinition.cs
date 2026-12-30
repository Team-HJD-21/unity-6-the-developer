using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace TeamHJD.Game.Content
{
    // 프리팹별 ID와 레벨은 유지하고, 전투 수치는 종류별 Status에서 가져옵니다.
    // Values that change while the game is running are stored in FieldTurretRuntimeState
    // or in the concrete turret implementation instead of this asset.
    [CreateAssetMenu(fileName = "FieldTurretDefinition", menuName = "The Developer/Field Turret Definition")]
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "TeamHJD.Game.Content", sourceAssembly: "TeamHJD.Game.Turrets", sourceClassName: "TurretDefinition")]
    public sealed class FieldTurretDefinition : ScriptableObject
    {
        [Header("Identity")]
        [SerializeField] private string _id;
        [SerializeField] private string _displayName;
        [SerializeField] private FieldTurretRole _role = FieldTurretRole.Weapon;
        [SerializeField] private FieldTurretStatus _sharedStatus;

        [SerializeField, Min(1)] private int _level = 1;
        [SerializeField, HideInInspector] private int _legacyCheckpointBaseHealth; // 공용 Status 이전 월드 저장의 검증에만 사용합니다.

        [Header("Control Unit")]
        [SerializeField, Min(1)] private int _maxHealth = 100;

        public string Id => _id;
        public string DisplayName => _displayName;
        public FieldTurretRole Role => _role;
        public int Level => _level;
        public FieldTurretStatus SharedStatus => _sharedStatus;
        internal int LegacyCheckpointBaseHealth => _legacyCheckpointBaseHealth;
        private int Promotions => Mathf.Max(0, Level - 1);
        public int Damage => _sharedStatus?.DamageAt(Promotions) ?? 0;
        public float Range => _sharedStatus?.RangeAt(Promotions) ?? 0;
        public float RotationSpeed => _sharedStatus?.RotationSpeed ?? 0;
        public float TargetingAngle => _sharedStatus?.TargetingAngle ?? 0;
        public float FireRate => _sharedStatus?.FireRate ?? 1f;
        public int MaxHealth => _sharedStatus?.MaxHealthAt(Promotions) ?? _maxHealth;
        public int Power => _sharedStatus?.PowerAt(Promotions) ?? 0;
        public float OverHeatTime => _sharedStatus?.OverHeatTime ?? 0;
        public int OverHeatMissileCount => _sharedStatus?.OverHeatMissileCount ?? 0;
        public float CoolTime => _sharedStatus?.CoolTime ?? 0;

#if UNITY_EDITOR
        private void OnValidate()
        {
            EditorApplication.delayCall -= ValidateDefinitionIds;   //이미 예약돼 있으면 제거
            EditorApplication.delayCall += ValidateDefinitionIds;   //한 번 다시 예약
        }

        private static void ValidateDefinitionIds()
        {
            EditorApplication.delayCall -= ValidateDefinitionIds;

            var definitionsById = new Dictionary<string, FieldTurretDefinition>();
            foreach (string guid in AssetDatabase.FindAssets("t:FieldTurretDefinition"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var definition = AssetDatabase.LoadAssetAtPath<FieldTurretDefinition>(path);
                if (definition == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(definition.Id))
                {
                    Debug.LogError($"Field Turret Definition ID is empty: {path}", definition);
                    continue;
                }

                if (definition.Role == FieldTurretRole.Weapon && definition.SharedStatus == null)
                {
                    Debug.LogError($"Field Turret Status is missing: {path}", definition);
                }

                if (definitionsById.TryGetValue(definition.Id, out FieldTurretDefinition duplicate))
                {
                    Debug.LogError(
                        $"Duplicate Field Turret Definition ID '{definition.Id}': " +
                        $"{AssetDatabase.GetAssetPath(duplicate)} and {path}",
                        definition);
                    continue;
                }

                definitionsById.Add(definition.Id, definition);
            }
        }
#endif
    }
}
