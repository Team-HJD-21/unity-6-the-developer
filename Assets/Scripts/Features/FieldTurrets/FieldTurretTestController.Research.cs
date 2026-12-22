using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEngine;

namespace TeamHJD.Game.Debugging
{
    public sealed partial class FieldTurretTestController
    {
        private const int StartingResearchTokens = 108;
        private const int LastResearchStage = 8;
        private bool _testCampaignCompleted;
        private ControlUnitHealth _researchUnit;
        private FieldTurretResearchPanel _researchPanel;
        public FieldTurretResearchSession ResearchSession { get; private set; }

        private void InitializeResearch()
        {
            if (_researchPanel == null) _researchPanel = gameObject.AddComponent<FieldTurretResearchPanel>();
            _researchPanel.DrawTestControls = DrawTestControls;
            _researchPanel.TestStat = CurrentResearchStat;
            _researchPanel.TestReadout = ResearchReadout;
            ResearchSession ??= CreateTestSession();
        }

        private FieldTurretResearchSession CreateTestSession() => new(
            FieldTurretResearchSnapshot.Create(1, StartingResearchTokens, FieldTurretResearchProgress.Empty),
            () => isActiveAndEnabled, () => _turretController != null,
            snapshot => snapshot.unlockedStage != ResearchSession.UnlockedStage ||
                (_turretController != null && _turretController.TryApplyResearch(snapshot.RestoreProgress(), FindResearchUnit())));

        private void DrawTestControls()
        {
            string stageButton = _testCampaignCompleted ? "Stage 8 완료됨" : $"Stage {ResearchSession.UnlockedStage} 완료";
            if (_researchPanel.DrawResearchButton(new Rect(22, 61, 186, 31), stageButton,
                    FieldTurretResearchPanel.ResearchCard, !_testCampaignCompleted))
                CompleteResearchStage();
            if (_researchPanel.DrawResearchButton(new Rect(794, 61, 90, 31), "초기화", FieldTurretResearchPanel.ResearchSurface))
                ResetResearch();
        }

        public void CompleteResearchStage()
        {
            if (ResearchSession.UnlockedStage >= LastResearchStage)
            {
                _testCampaignCompleted = true;
                _researchPanel.Feedback = "Stage 8 완료. 연구는 계속 확인할 수 있어.";
                return;
            }
            if (ResearchSession.TryAdvanceStage(ResearchSession.UnlockedStage + 1, 0))
                _researchPanel.Feedback = $"Stage {ResearchSession.UnlockedStage} 진입";
        }

        private void ResetResearch()
        {
            if (_turretController != null && !_turretController.TryApplyResearch(null, FindResearchUnit()))
            {
                _researchPanel.Feedback = "초기화하려면 먼저 활성 터렛을 꺼줘.";
                return;
            }
            _testCampaignCompleted = false;
            ResearchSession = CreateTestSession();
            _researchPanel.Open(ResearchSession);
            _researchPanel.Feedback = "연구와 테스트 토큰을 초기화했어.";
        }

        private string ResearchReadout()
        {
            ControlUnitHealth unit = FindResearchUnit();
            string power = _turretController == null ? "전력 —" :
                $"전력  {_turretController.CurrentPower} / {_turretController.MaximumPower}   ·   기본 {_turretController.BaseMaximumPower}";
            string health = unit == null ? "CU HP —" : $"CU HP  {unit.CurrentHealth} / {unit.MaxHealth}";
            return $"{power}   ·   {health}";
        }

        private ControlUnitHealth FindResearchUnit()
        {
            if (_researchUnit != null) return _researchUnit;
            foreach (var unit in FindObjectsByType<ControlUnitHealth>(FindObjectsSortMode.None))
                if (unit.gameObject.scene == gameObject.scene && unit.Definition != null)
                    return _researchUnit = unit;

            return null;
        }

        private string CurrentResearchStat(string node, int tab)
        {
            var effect = FieldTurretResearchCatalog.Default.Find(node).Effect;
            if (effect == FieldTurretResearchEffect.PowerCapacity)
                return _turretController == null ? "최대 전력 —" : $"최대 전력  {_turretController.BaseMaximumPower} → {_turretController.MaximumPower}";
            if (effect == FieldTurretResearchEffect.ControlUnitHealth)
            {
                ControlUnitHealth unit = FindResearchUnit();
                return unit == null ? "CU 최대 체력 —" : $"CU 최대 체력  {unit.Definition.MaxHealth} → {unit.MaxHealth}";
            }
            if (!FieldTurretResearchProgress.CanApplyEffect(node)) return "테슬라 전투 구현이 연결되면 테스트할 수 있어.";

            var kind = tab switch
            {
                2 => FieldTurretKind.Missile,
                3 => FieldTurretKind.Laser,
                _ => FieldTurretKind.Canon
            };
            FieldTurretBase sample = null;
            foreach (var turret in _turrets)
                if (turret.Kind == kind && turret.Definition != null && (sample == null || turret.Definition.Level < sample.Definition.Level))
                    sample = turret;

            if (sample == null) return "비교할 터렛이 없어.";
            var definition = sample.Definition;
            var research = ResearchSession.Progress;
            return effect switch
            {
                FieldTurretResearchEffect.CanonDrive => $"회전 속도  {definition.RotationSpeed:0.#} → {research.GetCanonRotationSpeed(definition.RotationSpeed):0.#}",
                FieldTurretResearchEffect.MissileTraverse => $"회전 속도  {definition.RotationSpeed:0.#} → {research.GetMissileRotationSpeed(definition.RotationSpeed):0.#}",
                FieldTurretResearchEffect.CommonFirepower or FieldTurretResearchEffect.LaserOutput => $"공격력  {definition.Damage} → {sample.EffectiveDamage}",
                FieldTurretResearchEffect.CommonFrame => $"최대 체력  {definition.MaxHealth} → {sample.MaxHealth}",
                FieldTurretResearchEffect.CommonDetection => $"최대 사거리  {definition.Range:0.##} → {sample.EffectiveRange:0.##}",
                FieldTurretResearchEffect.ActivationCost => $"가동 비용  {definition.Power} → {sample.EffectivePower}",
                FieldTurretResearchEffect.CanonFeed or FieldTurretResearchEffect.MissileFireControl => $"발사 빈도  {definition.FireRate:0.##} → {sample.EffectiveFireRate:0.###}",
                FieldTurretResearchEffect.CanonHeatSink => $"과열 도달  {definition.OverHeatTime:0.##} → {research.CanonOverheatTime(definition.OverHeatTime):0.##}초",
                FieldTurretResearchEffect.CanonCooling => $"냉각 시간  {definition.CoolTime:0.##} → {research.CanonCoolingTime(definition.CoolTime):0.##}초",
                FieldTurretResearchEffect.MissileCooling => $"냉각 시간  {definition.CoolTime:0.##} → {research.MissileCoolingTime(definition.CoolTime):0.##}초",
                FieldTurretResearchEffect.MissileLaunchCapacity => $"과열 기준  {definition.OverHeatMissileCount} → {research.MissileOverheatCount(definition.OverHeatMissileCount)}발",
                FieldTurretResearchEffect.LaserFocusSpeed => $"집중 완료  1.5 → {research.LaserFocusTime:0.##}초",
                FieldTurretResearchEffect.LaserFocusAmplification => $"최대 집중 피해  +10% → +{research.LaserMaxFocusBonus:0.##}%",
                FieldTurretResearchEffect.LaserFocusRetention => $"차폐 중 집중 유지  {research.LaserFocusGrace:0.##}초",
                _ => ""
            };
        }
    }
}
