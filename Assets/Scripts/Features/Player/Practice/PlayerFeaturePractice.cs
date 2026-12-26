using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UI;

/// <summary>PlayerTest에서만 스킬과 무기 설정을 열고, 훈련장과 전용 HUD를 초기화합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerFeaturePractice : MonoBehaviour
{
    [SerializeField] private GameObject _player;
    [SerializeField] private MatchCameraFollow _camera;
    [SerializeField] private GameObject _targetPrefab;
    [SerializeField] private Transform[] _targetStarts;
    [SerializeField, Min(.1f)] private float _targetRespawnSeconds = 3f;
    [SerializeField] private PlayerPracticeDummy _dummy;
    [SerializeField] private FieldTurretBase _repairTurret;
    [SerializeField] private Font _typeface;

    private static readonly Color PanelColor = new(.04f, .08f, .11f, .96f);
    private static readonly Color ButtonColor = new(.15f, .26f, .30f);
    private static readonly Color EquippedColor = new(.08f, .42f, .40f);
    private static readonly Color Accent = new(.55f, .87f, .86f);
    private static readonly WeaponType[] Weapons =
        { WeaponType.Spanner, WeaponType.DefaultGun, WeaponType.CryoBlaster, WeaponType.Sniper };
    private EnemyHealth[] _targets;
    private double[] _respawnAt;
    private readonly Dictionary<PlayerSkillId, (TMP_Text Label, Button Q, Button E, Button Down, Button Up)> _activeRows = new();
    private readonly Dictionary<PlayerPassiveSkill, (TMP_Text Label, Button Down, Button Up, Button Max)> _passiveRows = new();
    private readonly Dictionary<WeaponType, TextMeshProUGUI> _weaponLabels = new();
    private PlayerSkillController _skills;
    private PlayerSkillResearch _research;
    private PlayerWeaponSelection _selection;
    private PlayerArmory _armory;
    private PlayerInfo _health;
    private PlayerExperience _experience;
    private PlayerBaseStats _stats;
    private PlayerSkillBase[] _skillComponents;
    private TMP_FontAsset _font;
    private bool _ownsFont;
    private RectTransform _panel, _utilities, _activePage, _passivePage;
    private TMP_Text _activeTab, _passiveTab;
    private InputLockService _practiceInput;
    private RandomService _presentationRandom;
    private TextMeshProUGUI _summary, _toggleText;
    private float _nextRefresh;

    private void Start()
    {
        if (gameObject.scene.path != "Assets/Scenes/Tests/PlayerTest.unity" ||
            _player == null || _player.scene != gameObject.scene ||
            !_player.TryGetComponent(out PlayerControlState controls) || controls.HasMatchBinding ||
            Unity.Netcode.NetworkManager.Singleton is { IsListening: true })
            return;

        _skills = _player.GetComponent<PlayerSkillController>();
        _research = _skills.Research;
        _selection = _player.GetComponent<PlayerWeaponSelection>();
        _armory = _player.GetComponent<PlayerArmory>();
        _health = _player.GetComponent<PlayerInfo>();
        _experience = _player.GetComponent<PlayerExperience>();
        _stats = _player.GetComponent<PlayerBaseStats>();
        _skillComponents = _player.GetComponents<PlayerSkillBase>();
        _practiceInput = new InputLockService();
        _player.GetComponent<PlayerInstallationHealthHud>()?.BindInputBlocker(_practiceInput);

        // 씬에 직접 배치한 플레이어도 연출과 치명타 판정에 각자 별도의 난수 스트림을 사용합니다.
        _presentationRandom = new RandomService(1);
        foreach (var component in _player.GetComponents<MonoBehaviour>())
            if (component is IPlayerPresentationRandomBinding binding)
                binding.BindPresentationRandom(_presentationRandom);

        _research.AllowPracticeResearch = true;
        _stats.BindPracticeRandom(_presentationRandom);
        EquipSkill(0, PlayerSkillId.FocusedBarrage);
        EquipSkill(1, PlayerSkillId.CryoBurst);
        _camera.Bind(_player.transform);
        _targets = new EnemyHealth[_targetStarts.Length];
        _respawnAt = new double[_targetStarts.Length];
        SpawnTargets();
        PrepareRepairTarget();
        BuildHud();
        if (_dummy != null)
        {
            _dummy.BindLabel(_font);
            _dummy.GetComponent<EnemyHealth>().DamageApplied += ShowDamage;
        }
    }

    internal bool EquipSkill(int slot, PlayerSkillId skill)
    {
        if (!_research.CanChangeCandidates || !_skills.IsAvailable(skill) || slot < 0 || slot > 1) return false;
        if (!_research.Contains(skill))
        {
            // 직접 장착한 스킬은 다른 사용 슬롯의 후보를 건드리지 않고 원형 퀵슬롯에도 넣습니다.
            PlayerSkillId keep = slot == 0 ? _skills.Loadout.E : _skills.Loadout.Q;
            for (int candidate = 0; candidate < 4; candidate++)
            {
                if (keep != PlayerSkillId.None && _research.Candidate(candidate) == keep) continue;
                if (_research.TrySetCandidate(candidate, skill)) break;
            }
        }
        return _skills.TryEquip(slot, skill);
    }

    internal void ResetCooldowns()
    {
        foreach (PlayerSkillBase skill in _skillComponents) skill.ResetPracticeCooldown();
        _player.GetComponent<PlayerDash>()?.ResetPracticeCooldown();
        _research.ResetPracticeShieldCooldown();
    }

    private void PrepareRepairTarget()
    {
        if (_repairTurret == null) return;
        var power = FieldTurretController.GetOrCreateForScene(gameObject.scene);
        int health = Mathf.RoundToInt(_repairTurret.Definition.MaxHealth * .55f);
        _repairTurret.PrepareInitialization(new FieldTurretInitializationData(_repairTurret.Definition, health), power);
        _repairTurret.gameObject.SetActive(true);
    }

    private void SpawnTargets()
    {
        for (int i = 0; i < _targets.Length; i++) SpawnTarget(i);
    }

    private void SpawnTarget(int slot)
    {
        EnemyHealth previous = _targets[slot];
        if (previous != null)
        {
            previous.DamageApplied -= ShowDamage;
            previous.gameObject.SetActive(false);
            Destroy(previous.gameObject);
        }
        _respawnAt[slot] = 0;
        Transform point = _targetStarts[slot];
        var instance = Instantiate(_targetPrefab, point.position, point.rotation, point);
        var target = instance.GetComponent<EnemyHealth>();
        // 고정 표적도 일반 적의 피격 레이어와 체력 판정을 사용합니다.
        if (target.TryGetComponent(out EnemyController brain)) brain.enabled = false;
        if (target.TryGetComponent(out NavMeshAgent agent)) agent.enabled = false;
        target.Initialize();
        _targets[slot] = target;
        target.DamageApplied += ShowDamage;
        target.Died += dead => QueueRespawn(slot, dead);
    }

    // 연습 표적은 네트워크 스폰을 거치지 않으므로 실제 체력이 줄어든 순간에 필드의 숫자 표시를 호출합니다.
    private void ShowDamage(EnemyHealth target, int damage, AttackSourceType source)
    {
        if (!isActiveAndEnabled || !_research.PracticeEnabled) return;
        EnemyDamageNumbers.Show(target, unchecked((uint)target.GetInstanceID()), damage);
    }

    private void QueueRespawn(int slot, EnemyHealth dead)
    {
        if (_targets[slot] != dead) return;
        dead.gameObject.SetActive(false);
        _respawnAt[slot] = FieldSimulationTime.Seconds(this) + _targetRespawnSeconds;
    }

    private void RespawnDefeatedTargets()
    {
        double now = FieldSimulationTime.Seconds(this);
        for (int i = 0; i < _respawnAt.Length; i++)
            if (_respawnAt[i] > 0 && now >= _respawnAt[i]) SpawnTarget(i);
    }

    private void BuildHud()
    {
        _ownsFont = _typeface != null;
        _font = _ownsFont ? TMP_FontAsset.CreateFontAsset(_typeface) : TMP_Settings.defaultFontAsset;
        AddZoneSign("사격 구역", new Vector2(-15, 22));
        AddZoneSign("설치 구역", new Vector2(19, 21));
        AddZoneSign("포탑 수리 구역", new Vector2(-15, -8));
        var canvas = new GameObject("Player Practice HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvas.transform.SetParent(transform, false);
        canvas.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.GetComponent<Canvas>().sortingOrder = 200;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1280, 720);
        scaler.matchWidthOrHeight = 1f;

        var header = Rect(canvas.transform, "Practice toolbar", 380, 12, 366, 33);
        MakeButton(header, "쿨타임 초기화", 0, 0, 135, 33, ResetCooldowns);
        _toggleText = MakeButton(header, "디버그 HUD 닫기", 144, 0, 222, 33, ToggleHud);

        _panel = Rect(canvas.transform, "Practice controls", 380, 52, 366, 539);
        _panel.gameObject.AddComponent<Image>().color = PanelColor;
        _summary = Label(_panel, "", 14, 5, 338, 41, 15);
        BuildSkillPages();
        const int weaponTop = 414;
        Label(_panel, "무기 선택 / 강화", 16, weaponTop, 220, 22, 18).color = Accent;
        foreach (WeaponType weapon in Weapons)
        {
            int top = weaponTop + 23 + _weaponLabels.Count * 25;
            _weaponLabels[weapon] = Label(_panel, "", 16, top, 170, 24, 15);
            if (PlayerArmoryState.IsGun(weapon))
            {
                MakeButton(_panel, "2", 172, top, 32, 24, () => _armory.TryConfigureForPractice(weapon, 0, false));
                MakeButton(_panel, "3", 208, top, 32, 24, () => _armory.TryConfigureForPractice(weapon, 1, false));
            }
            MakeButton(_panel, "사용", 244, top, 50, 24, () => SelectWeapon(weapon));
            MakeButton(_panel, "+", 298, top, 46, 24, () => _armory.TryConfigureForPractice(weapon, 0, true));
        }
        var utilities = Rect(canvas.transform, "Practice utilities", 380, 597, 366, 117);
        utilities.gameObject.AddComponent<Image>().color = PanelColor;
        MakeButton(utilities, "표적 다시 배치", 12, 9, 108, 29, SpawnTargets);
        MakeButton(utilities, "탄약 보충", 129, 9, 108, 29, () => _player.GetComponent<PlayerWeaponAmmo>()?.RestoreCheckpoint(null));
        MakeButton(utilities, "체력 회복", 246, 9, 108, 29, _health.RecoverHp);
        MakeButton(utilities, "피격 시험", 12, 45, 108, 29, () => _health.ApplyDamage(30));
        MakeButton(utilities, "경험치 +100", 129, 45, 108, 29, () => _experience.AddExperience(100));
        MakeButton(utilities, "보상 모두 받기", 246, 45, 108, 29, () => _stats.TryClaimAllRewards());
        MakeButton(utilities, "스탯 회수", 12, 81, 108, 27, () => _stats.TryResetInvestments());
        MakeButton(utilities, "패시브 초기화", 129, 81, 108, 27, ResetPassives);
        MakeButton(utilities, "누적 피해 초기화", 246, 81, 108, 27, () => _dummy?.ResetTotal());
        _utilities = utilities;
        RefreshHud();
    }

    private void BuildSkillPages()
    {
        _activeTab = MakeButton(_panel, "액티브", 12, 49, 168, 30, () => ShowPassives(false));
        _passiveTab = MakeButton(_panel, "패시브", 186, 49, 168, 30, () => ShowPassives(true));
        _activePage = Rect(_panel, "Active skills", 12, 86, 342, 325);
        _passivePage = Rect(_panel, "Passive skills", 12, 86, 342, 325);
        foreach (var group in PlayerSkillDescriptions.ActiveRows)
        {
            foreach (var id in group.Skills)
            {
                if (!_skills.IsConfiguredSkill(id)) continue;
                var row = SkillRow(_activePage, id.ToString(), PlayerSkillTreeIcons.Active(id), _activeRows.Count);
                _activeRows[id] = (Label(row, "", 27, 0, 183, 23, 14),
                    RowButton(row, "Q", 210, () => EquipSkill(0, id)),
                    RowButton(row, "E", 244, () => EquipSkill(1, id)),
                    RowButton(row, "-", 278, () => _research.LowerPracticeLevel(id)),
                    RowButton(row, "+", 312, () => _research.TryUpgrade(id)));
            }
        }
        foreach (PlayerPassiveSkill id in Enum.GetValues(typeof(PlayerPassiveSkill)))
        {
            var row = SkillRow(_passivePage, id.ToString(), PlayerSkillTreeIcons.Passive(id), _passiveRows.Count);
            _passiveRows[id] = (Label(row, "", 27, 0, 193, 23, 14),
                RowButton(row, "-", 222, () => ChangePassive(id, PassiveAction.Lower)),
                RowButton(row, "+", 256, () => ChangePassive(id, PassiveAction.Raise)),
                RowButton(row, "최대", 290, () => ChangePassive(id, PassiveAction.Maximize), 52));
        }
        ShowPassives(false);
    }

    private static RectTransform SkillRow(Transform page, string name, Sprite sprite, int index)
    {
        var row = Rect(page, name, 0, 25 * index, 342, 23);
        var icon = Rect(row, "Icon", 0, 1, 21, 21).gameObject.AddComponent<Image>();
        icon.sprite = sprite;
        icon.preserveAspect = true;
        icon.raycastTarget = false;
        return row;
    }

    private Button RowButton(Transform row, string title, int x, Action click, int width = 30) =>
        MakeButton(row, title, x, 0, width, 23, click).GetComponentInParent<Button>();

    private void ShowPassives(bool show)
    {
        _activePage.gameObject.SetActive(!show);
        _passivePage.gameObject.SetActive(show);
        _activeTab.color = show ? PlayerTerminalUi.Quiet : PlayerTerminalUi.Gold;
        _passiveTab.color = show ? PlayerTerminalUi.Gold : PlayerTerminalUi.Quiet;
    }

    private enum PassiveAction { Lower, Raise, Maximize }

    private void ChangePassive(PlayerPassiveSkill id, PassiveAction action)
    {
        if (!_research.PracticeEnabled) return;
        bool changed = action switch
        {
            PassiveAction.Lower => _research.RefundPassive(id),
            PassiveAction.Raise => _research.TryUpgradePassive(id),
            PassiveAction.Maximize => _research.MaximizePracticePassive(id),
            _ => false
        };
        if (!changed) return;
        if (id == PlayerPassiveSkill.EmergencyRepair && action == PassiveAction.Lower)
            _research.RestoreRepairShield(default);
        if (id is PlayerPassiveSkill.DefaultGunTrait or PlayerPassiveSkill.SniperTrait or PlayerPassiveSkill.CryoTrait)
            _player.GetComponent<PlayerAttack>().ResetPracticeWeaponState(id);
    }

    private void ResetPassives()
    {
        _research.ResetPracticePassives();
        _player.GetComponent<PlayerAttack>().ResetPracticeWeaponState();
    }

    private void AddZoneSign(string name, Vector2 position)
    {
        var sign = new GameObject(name, typeof(RectTransform)).AddComponent<TextMeshPro>();
        sign.transform.SetParent(transform, false);
        sign.transform.position = position;
        sign.font = _font;
        sign.fontSize = 7f;
        sign.alignment = TextAlignmentOptions.Center;
        sign.rectTransform.sizeDelta = new Vector2(22, 2);
        sign.sortingLayerID = SortingLayer.NameToID("Entities");
        sign.sortingOrder = 3;
        sign.color = Accent;
        sign.text = name;
    }


    private void ToggleHud()
    {
        bool open = !_panel.gameObject.activeSelf;
        _panel.gameObject.SetActive(open);
        _utilities.gameObject.SetActive(open);
        _toggleText.text = open ? "디버그 HUD 닫기" : "디버그 HUD 열기";
    }

    private void SelectWeapon(WeaponType weapon)
    {
        if (!_selection.IsWeaponAvailable(weapon)) _armory.TryConfigureForPractice(weapon, 1, false);
        _selection.TrySelectWeapon(weapon);
    }

    private void Update()
    {
        if (_respawnAt == null) return;
        RespawnDefeatedTargets();
        if (_panel == null || !_panel.gameObject.activeSelf || Time.unscaledTime < _nextRefresh) return;
        _nextRefresh = Time.unscaledTime + .1f;
        RefreshHud();
    }

    private void RefreshHud()
    {
        _summary.text = $"HP {_health.curHp}/{_health.maxHp}   Lv.{_experience.Level}   스킬 토큰 {_stats.AvailablePoints}\n" +
            $"Q  {PlayerSkillDescriptions.Name(_skills.Loadout.Q)}   E  {PlayerSkillDescriptions.Name(_skills.Loadout.E)}";
        if (_passivePage.gameObject.activeSelf) RefreshPassives();
        else RefreshActives();
        foreach (var pair in _weaponLabels)
        {
            WeaponType weapon = pair.Key;
            string slot = weapon == WeaponType.Spanner ? "1" :
                _armory.State.First == weapon ? "2" : _armory.State.Second == weapon ? "3" : "–";
            pair.Value.color = _selection.CurrentWeapon == weapon ? Accent : Color.white;
            pair.Value.text = $"{slot}  {WeaponName(weapon)}  Lv.{_armory.Level(weapon)}";
        }
    }

    private void RefreshActives()
    {
        foreach (var (id, row) in _activeRows)
        {
            var skill = _skills.FindSkill(id);
            int level = _research.Level(id);
            string status = skill.RemainingCooldown > 0 ? $"{skill.RemainingCooldown:0.0}초" : $"×{skill.AvailableCount}";
            row.Label.text = $"{PlayerSkillDescriptions.Name(id)}  Lv.{level}  {status}";
            row.Q.image.color = _skills.Loadout.Q == id ? EquippedColor : ButtonColor;
            row.E.image.color = _skills.Loadout.E == id ? EquippedColor : ButtonColor;
            row.Down.interactable = level > 1;
            row.Up.interactable = _research.CanUpgrade(id);
        }
    }

    private void RefreshPassives()
    {
        foreach (var (id, row) in _passiveRows)
        {
            int rank = _research.PassiveRank(id);
            string title = PlayerSkillTreePanel.PassiveName(id);
            if (rank > 0 && id is PlayerPassiveSkill.DefaultGunTrait or PlayerPassiveSkill.CryoTrait or PlayerPassiveSkill.SniperTrait)
                title = $"{title.Replace(" 특성", "")} · {PlayerSkillTreePanel.WeaponRankName(id, rank)}";
            row.Label.text = $"{title}  {rank}/{PlayerSkillResearch.MaximumPassiveRank(id)}";
            row.Label.color = rank > 0 ? PlayerTerminalUi.Learned : PlayerTerminalUi.Paper;
            row.Down.interactable = rank > 0;
            row.Up.interactable = row.Max.interactable = _research.CanUpgradePassive(id);
        }
    }

    private static string WeaponName(WeaponType weapon) => weapon switch
    {
        WeaponType.Spanner => "스패너",
        WeaponType.DefaultGun => "기본총",
        WeaponType.CryoBlaster => "냉각 스프레이",
        _ => "스나이퍼"
    };

    private TextMeshProUGUI MakeButton(Transform parent, string title, int x, int y, int width, int height, Action click)
    {
        var root = Rect(parent, title, x, y, width, height);
        var background = root.gameObject.AddComponent<Image>();
        background.color = ButtonColor;
        var button = root.gameObject.AddComponent<Button>();
        button.targetGraphic = background;
        button.onClick.AddListener(() => { GameInput.TryConsumePrimaryPointerPress(); click(); RefreshHud(); });
        var text = Label(root, title, 0, 0, width, height, 14);
        text.alignment = TextAlignmentOptions.Center;
        return text;
    }

    private TextMeshProUGUI Label(Transform parent, string value, int x, int y, int width, int height, int fontSize)
    {
        var text = Rect(parent, "Text", x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
        text.font = _font;
        text.text = value;
        text.fontSize = fontSize;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        return text;
    }

    private static RectTransform Rect(Transform parent, string objectName, int x, int y, int width, int height)
    {
        var rect = (RectTransform)new GameObject(objectName, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        bool right = parent.TryGetComponent<Canvas>(out _);
        rect.anchorMin = rect.anchorMax = new Vector2(right ? 1 : 0, 1);
        rect.pivot = new Vector2(0, 1);
        rect.anchoredPosition = new Vector2(right ? -x : x, -y);
        rect.sizeDelta = new Vector2(width, height);
        return rect;
    }

    private void OnDestroy()
    {
        if (_dummy != null && _dummy.TryGetComponent(out EnemyHealth health)) health.DamageApplied -= ShowDamage;
        if (_targets != null)
            foreach (var target in _targets)
                if (target != null) target.DamageApplied -= ShowDamage;
        if (_stats != null) _stats.BindPracticeRandom(null);
        if (_research != null) _research.AllowPracticeResearch = false;
        _practiceInput?.Dispose();
        _presentationRandom?.Dispose();
        if (_ownsFont && _font != null) Destroy(_font);
    }
}
