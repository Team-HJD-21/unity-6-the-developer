using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

namespace TeamHJD.Game.FieldTurrets
{
    public sealed class FieldTurretStageVisuals : ScriptableObject
    {
        [System.Serializable]
        private sealed class Entry
        {
            public FieldTurretKind kind;
            public int level;
            public Sprite sprite;
            public AnimatorOverrideController controller;
        }

        [SerializeField] private Entry[] entries;

        internal static void Apply(string sceneName, FieldTurretKind kind, int level,
            SpriteRenderer gun, Animator animator)
        {
            if (gun == null || animator == null || kind is not (FieldTurretKind.Canon or FieldTurretKind.Missile or FieldTurretKind.Laser))
                return;

            // 출격 씬 이름만 사용한다. 테스트 씬과 튜토리얼은 프리팹 기본 외형을 유지한다.
            if (sceneName == null || sceneName.Length != 7 || !sceneName.StartsWith("Stage_", System.StringComparison.Ordinal)
                || sceneName[6] < '1' || sceneName[6] > '8') return;

            char palette = sceneName[6] == '8' ? '1' : sceneName[6]; // Stage 8 reuses Stage 1 art.
            var visuals = Resources.Load<FieldTurretStageVisuals>("TurretVisuals_Stage" + palette);
            if (visuals != null && visuals.entries != null)
            {
                foreach (var entry in visuals.entries)
                {
                    if (entry == null || entry.kind != kind || entry.level != level) continue;
                    if (entry.sprite == null || entry.controller == null) break;
                    animator.runtimeAnimatorController = null; // 대기 상태의 기본값으로 이전 포신이 복원되지 않도록 바인딩을 해제한다.
                    gun.sprite = entry.sprite;
                    animator.runtimeAnimatorController = entry.controller;
                    if (animator.isActiveAndEnabled) animator.Rebind();
                    return;
                }
            }
            Debug.LogWarning($"Missing turret visuals for {sceneName}, {kind} LV{level}.", gun);
        }
    }
}
