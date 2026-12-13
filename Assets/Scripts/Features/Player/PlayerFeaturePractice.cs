using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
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
    private static readonly Color Accent = new(.55f, .87f, .86f);
    private static readonly WeaponType[] Weapons =
        { WeaponType.Spanner, WeaponType.DefaultGun, WeaponType.CryoBlaster, WeaponType.Sniper };
    private EnemyHealth[] _targets;
    private double[] _respawnAt;
    private readonly Dictionary<PlayerSkillId, TextMeshProUGUI> _skillLabels = new();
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
    private RectTransform _panel, _utilities;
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

        // 씬에 직접 배치한 플레이어에도 일반 스폰과 같은 시각 효과용 난수 스트림을 연결합니다.
        _presentationRandom = new RandomService(1);
        foreach (var component in _player.GetComponents<MonoBehaviour>())
            if (component is IPlayerPresentationRandomBinding binding)
                binding.BindPresentationRandom(_presentationRandom);

        _research.AllowPracticeResearch = true;
        EquipSkill(0, PlayerSkillId.FocusedBarrage);
        EquipSkill(1, PlayerSkillId.CryoBurst);
        _camera.Bind(_player.transform);
        _targets = new EnemyHealth[_targetStarts.Length];
        _respawnAt = new double[_targetStarts.Length];
        SpawnTargets();
        PrepareRepairTarget();
        BuildHud();
        _dummy?.BindLabel(_font);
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
        target.Died += dead => QueueRespawn(slot, dead);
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
        _summary = Label(_panel, "", 16, 11, 334, 48, 15);
        Label(_panel, "스킬 장착 / 강화", 16, 61, 220, 22, 18).color = Accent;
        foreach (PlayerSkillId skill in Enum.GetValues(typeof(PlayerSkillId)))
        {
            if (!_skills.IsConfiguredSkill(skill)) continue;
            int top = 87 + _skillLabels.Count * 26;
            _skillLabels[skill] = Label(_panel, "", 16, top, 207, 24, 15);
            MakeButton(_panel, "Q", 222, top, 34, 24, () => EquipSkill(0, skill));
            MakeButton(_panel, "E", 260, top, 34, 24, () => EquipSkill(1, skill));
            MakeButton(_panel, "+", 298, top, 46, 24, () => _research.TryUpgrade(skill));
        }

        int weaponTop = 91 + _skillLabels.Count * 26;
        Label(_panel, "무기 선택 / 강화", 16, weaponTop, 220, 22, 18).color = Accent;
        foreach (WeaponType weapon in Weapons)
        {
            int top = weaponTop + 26 + _weaponLabels.Count * 26;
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
        MakeButton(utilities, "공격 +", 12, 81, 80, 27, () => _stats.TryInvest(PlayerBaseStat.Attack));
        MakeButton(utilities, "이동 +", 99, 81, 80, 27, () => _stats.TryInvest(PlayerBaseStat.Movement));
        MakeButton(utilities, "치명 +", 186, 81, 80, 27, () => _stats.TryInvest(PlayerBaseStat.CriticalChance));
        MakeButton(utilities, "스탯 회수", 273, 81, 81, 27, () => _stats.TryResetInvestments());
        _utilities = utilities;
        RefreshHud();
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
        foreach (PlayerSkillBase skill in _skillComponents)
        {
            if (!_skillLabels.TryGetValue(skill.Id, out var label)) continue;
            string readiness = skill.RemainingCooldown > 0 ? $"{skill.RemainingCooldown:0.0}s" : $"×{skill.AvailableCount}";
            label.text = $"{PlayerSkillDescriptions.Name(skill.Id)}  Lv.{_research.Level(skill.Id)}  {readiness}";
        }
        foreach (var pair in _weaponLabels)
        {
            WeaponType weapon = pair.Key;
            string slot = weapon == WeaponType.Spanner ? "1" :
                _armory.State.First == weapon ? "2" : _armory.State.Second == weapon ? "3" : "–";
            pair.Value.color = _selection.CurrentWeapon == weapon ? Accent : Color.white;
            pair.Value.text = $"{slot}  {WeaponName(weapon)}  Lv.{_armory.Level(weapon)}";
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
        _practiceInput?.Dispose();
        _presentationRandom?.Dispose();
        if (_ownsFont && _font != null) Destroy(_font);
    }
}
