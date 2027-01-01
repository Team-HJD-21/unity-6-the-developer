using System;
using System.Collections;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>축소 훈련장에서 이동, 스킬, 사격, 포탑 운용과 제어장치 주변 점유를 연습합니다.</summary>
// 대화 건너뛰기에 쓴 Esc를 AppRoot의 메뉴 처리보다 먼저 소비합니다.
[DefaultExecutionOrder(-400)]
public sealed class PlayerFieldTutorial : MonoBehaviour
{
    private enum Step { Move, HudOverview, Bomb, Shoot, Activate, Repair, Briefing, Defend, Complete, Failed }
    private enum HudPage { Status, Tactical, Health, ControlUnit, DayNight, Minimap, Ammo, Skills }

    // 필드에서는 화면 표시와 전투 중 확인할 정보만 설명합니다.
    private static readonly string[] HudPages =
    {
        "hud.status",
        "hud.tactical",
        "hud.health",
        "hud.controlUnit",
        "hud.dayNight",
        "hud.minimap",
        "hud.ammo",
        "hud.skills"
    };

    private static string BombEquipInstruction => PlayerTutorialText.Get("bomb.equip");

    // 가운데를 비워 폭탄 한 발의 범위에 슬라임 세 마리를 넣습니다.
    private static readonly Vector2[] BombTargetOffsets = { new(-2.6f, 0f), new(1.8f, 2.1f), new(1.8f, -2.1f) };

    private const int WaveCount = 3;
    private const double SecondWaveDelay = 6;
    private static readonly Vector2[] DefenseSpawnOffsets =
    {
        Vector2.zero, new(-1.75f, 2.25f), new(-1.75f, -2.25f)
    };

    private enum TacticalTutorialPage { Player, ControlUnit, SelectTurret, UnlockTurret, ToggleTurret }
    private static readonly string[] TacticalTutorialTextKeys =
    {
        "hud.map.player", "hud.map.controlUnit", "hud.map.selectTurret", "hud.map.unlockTurret", "hud.map.toggleTurret"
    };

    private TacticalTutorialPage? _tacticalTutorial;
    private GameObject _tacticalBlocker;

    private void BeginTacticalTutorial()
    {
        _tacticalBlocker = new GameObject("Tactical Tutorial Blocker", typeof(RectTransform), typeof(Image));
        var rect = (RectTransform)_tacticalBlocker.transform;
        rect.SetParent(_guide.transform, false);
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        rect.SetAsFirstSibling();
        _tacticalBlocker.GetComponent<Image>().color = Color.clear;
        _tacticalTutorial = TacticalTutorialPage.Player;
        ShowTacticalTutorialStep();
    }

    private void ShowTacticalTutorialStep()
    {
        var page = _tacticalTutorial.Value;
        var tactical = _stageHud.Tactical;
        if (page == TacticalTutorialPage.SelectTurret) tactical.FocusTutorialTurret(_turret);
        if (page == TacticalTutorialPage.UnlockTurret) tactical.SelectTutorialTurret(_turret);
        // 위치 이동과 포탑 선택은 직접 해 보고, 잠긴 조작 버튼은 미리보기로 안내합니다.
        _tacticalBlocker.SetActive(page >= TacticalTutorialPage.UnlockTurret);
        _instruction.text = $"{PlayerTutorialText.Get("hud.tactical.title")}   ({(int)page + 1}/{TacticalTutorialTextKeys.Length})";
        _hudDetails.text = PlayerTutorialText.Get(TacticalTutorialTextKeys[(int)page]);
        _hudNext.gameObject.SetActive(true);
        _hudNextLabel.text = PlayerTutorialText.Get("channel.next");
    }

    private void UpdateTacticalTutorialFocus(TacticalTutorialPage page)
    {
        var view = _stageHud.Tactical.View;
        var button = page switch
        {
            TacticalTutorialPage.Player => view.FocusPlayer,
            TacticalTutorialPage.ControlUnit => view.FocusCU,
            TacticalTutorialPage.UnlockTurret or TacticalTutorialPage.ToggleTurret => view.ToggleTurret,
            _ => null
        };
        if (button == null || !button.gameObject.activeInHierarchy)
        {
            _hudFocus.Clear();
            return;
        }
        var target = (RectTransform)button.transform;
        _hudFocus.PointAt(target, target, Vector2.down);
    }

    private void EndTacticalTutorial()
    {
        _hudFocus.Clear();
        _tacticalBlocker.SetActive(false);
        Destroy(_tacticalBlocker);
        _tacticalBlocker = null;
        _stageHud.Tactical.RefreshTutorialPreview();
        _tacticalTutorial = null;
        _hudNext.gameObject.SetActive(false);
    }

    [SerializeField] private GameObject _playerPrefab;
    [SerializeField] private PlayerStart _playerStart;
    [SerializeField] private MatchCameraFollow _cameraFollow;
    [SerializeField] private FieldTurretController _power;
    [SerializeField] private FieldTurretBase _turret;
    [SerializeField] private ControlUnitHealth _controlUnit;
    [SerializeField] private Transform _waypoint;
    [SerializeField] private EnemyHealth _target;
    [SerializeField] private EnemyHealth _attacker;
    [SerializeField] private TMP_Text _title;
    [SerializeField] private TMP_Text _instruction;
    [SerializeField] private RectTransform _marker;
    [SerializeField] private InitialStagePlayerHUD _stageHud;
    [SerializeField] private PlayerSkillHudSceneBinding _skillHud;
    [SerializeField] private Canvas _guide;
    [SerializeField] private PlayerBossCutscenePreview _bossEntrance;
    [SerializeField] private TMP_Text _hudDetails;
    [SerializeField] private Button _hudNext;
    [SerializeField] private TMP_Text _hudNextLabel;

    private static readonly PlayerId LocalPlayer = new("tutorial-player");
    private static readonly MatchId TutorialScope = new("stage-1-tutorial");
    private readonly InputLockService _input = new();
    private LocalPlayerActorSpawner _spawner;
    private GameObject _player;
    private PlayerInfo _health;
    private PlayerSkillController _skills;
    private PlayerBomb _bomb;
    private CombatSkillPicker _bombPicker;
    private PlayerStatusPanel _status;
    private PlayerFieldTutorialHudFocus _hudFocus;
    private TacticalGoalArrow _objectiveArrow;
    private PlayerFieldTutorialCinematic _cinematic;
    private CombatVitalsGroup _playerVitals;
    private CombatVitalsGroup _controlUnitVitals;
    private CombatHudHeader _header;
    private CombatWeaponStack _weaponHud;
    private RandomService _random;
    private IDisposable _powerRandom;
    private MatchClock _clock;
    private IDisposable _dayNightBinding;
    private Step _step;
    private readonly List<EnemyHealth> _attackers = new();
    private int _waveNumber;
    private double _defenseStartedAt;
    private PlayerTutorialCapture _capture;
    private double _nextCaptureSample;
    private double _finishAt;
    private HudPage _hudPage;
    private bool _hudPanelOpened;
    private Transform _goal;
    private readonly EnemyHealth[] _bombTargets = new EnemyHealth[BombTargetOffsets.Length];
    private readonly Dictionary<PlayerBombExplosion, int> _practiceBombs = new();
    private bool _bombPracticeComplete;
    private bool _bombPracticeRetry;
    private string BombSlot => _skills.Loadout.Q == PlayerSkillId.Bomb ? "Q" :
        _skills.Loadout.E == PlayerSkillId.Bomb ? "E" : null;

    private void Start()
    {
        var app = FindFirstObjectByType<AppRoot>();
        _spawner = new LocalPlayerActorSpawner(_playerPrefab, transform, app?.PresentationRandom);
        _player = _spawner.Spawn(LocalPlayer, _playerStart);
        _health = _player.GetComponent<PlayerInfo>();
        _skills = _player.GetComponent<PlayerSkillController>();
        _bomb = _player.GetComponent<PlayerBomb>();
        _bomb.Placed += OnPracticeBombPlaced;
        IInputBlocker input = app != null && app.IsInitialized ? app.LocalInput : _input;
        // 튜토리얼 장착 상태는 출격·우주선 세션에 전달하지 않습니다. 조작 잠금은 공용 입력을 따릅니다.
        foreach (var behaviour in _player.GetComponents<MonoBehaviour>())
            if (behaviour is ILocalInputConsumer consumer && behaviour != _skills) consumer.BindInputBlocker(input);
        _cameraFollow.Bind(_player.transform);

        _random = new RandomService(1);
        _powerRandom = _power.BindRandom(_random);
        int startingHealth = Mathf.Max(1, Mathf.RoundToInt(_turret.MaxHealth * .55f));
        _turret.PrepareInitialization(new FieldTurretInitializationData(_turret.Definition, startingHealth), _power);
        _turret.gameObject.SetActive(true);
        FieldTurretInstanceRegistry.LevelUpgraded += OnTurretReplaced;
        FieldTurretInstanceRegistry.LevelDowngraded += OnTurretReplaced;

        // 필드 HUD를 이 훈련장의 로컬 플레이어에 연결합니다.
        _capture = new PlayerTutorialCapture(TutorialScope, _power, _controlUnit.transform.position);
        _stageHud.Tactical.StandaloneFieldSight = true;
        _stageHud.BindLocalActor(TutorialScope, LocalPlayer, _player);
        _skillHud.BindLocalPlayer(_skills);
        // 전장 진입 암전과 안내 문구 대신 시뮬레이터의 첫 대화를 보여 줍니다.
        _stageHud.GetComponent<CombatHudIntro>()?.CompleteEntry();
        _skillHud.GetComponent<CombatHudIntro>()?.CompleteEntry();
        _bombPicker = _skillHud.GetComponent<PlayerSkillHud>().CombatPicker;
        _bossEntrance.BindInputBlocker(input);
        _status = _stageHud.GetComponent<PlayerStatusPanel>();
        foreach (var vitals in _stageHud.GetComponentsInChildren<CombatVitalsGroup>(true))
            if (vitals.RightEdge) _controlUnitVitals = vitals;
            else _playerVitals = vitals;
        _header = _skillHud.GetComponentInChildren<CombatHudHeader>(true);
        var dayNight = gameObject.AddComponent<MatchDayNightCycle>();
        _clock = new MatchClock(TutorialScope, new UnityTimestampSource());
        _dayNightBinding = dayNight.BindAuthority(TutorialScope, _clock, 1, () => true, default);
        _weaponHud = _skillHud.GetComponentInChildren<CombatWeaponStack>(true);
        _hudFocus = PlayerFieldTutorialHudFocus.Create((RectTransform)_guide.transform);
        _objectiveArrow = CreateObjectiveArrow();
        _hudNext.onClick.AddListener(AdvanceHudPage);
        Enter(Step.Move, PlayerTutorialText.Get("move.title"), PlayerTutorialText.Get("move.details"), _waypoint);
        _stageHud.Tactical.TryGetAuthoredCameraBounds(out var mapBounds);
        _cinematic = new PlayerFieldTutorialCinematic(transform, _instruction.font, _cameraFollow.Manager,
            input, _player.transform, _controlUnit.transform, mapBounds);
        _cinematic.PlayOpening();
    }

    private void Update()
    {
        _clock?.Pump();
        // 마지막 대화는 실습 완료 상태에서도 진행하고, 대화 중에는 실습 조건을 판정하지 않습니다.
        if (_cinematic is { IsPlaying: true })
        {
            _cinematic.Tick();
            return;
        }
        if (_player == null || _step is Step.Complete or Step.Failed) return;
        if (_health.IsDestroyed || _controlUnit.IsDestroyed || _turret.IsDestroyed)
        {
            if (_step == Step.Bomb) EndBombPractice();
            Enter(Step.Failed, PlayerTutorialText.Get("failed.title"), PlayerTutorialText.Get("failed.details"));
            return;
        }

        switch (_step)
        {
            case Step.Move when Vector2.Distance(_waypoint.position, _player.transform.position) <= 1.5f:
                ShowHudPage();
                break;
            case Step.HudOverview when IsHudPanelPage:
                UpdateHudPanelPractice();
                break;
            case Step.Bomb:
                UpdateBombPractice();
                break;
            case Step.Shoot when _target.IsDead && !_target.gameObject.activeSelf:
                if (IsPanelOpen) break;
                Enter(Step.Activate, PlayerTutorialText.Get("activate.title"), PlayerTutorialText.Get("activate.details"), _turret.transform);
                _cinematic.PlayTurret(_turret.transform);
                break;
            case Step.Activate when _turret.IsActivated:
                Enter(Step.Repair, PlayerTutorialText.Get("repair.title"), PlayerTutorialText.Get("repair.details"), _turret.transform);
                break;
            case Step.Repair when _turret.CurrentHealth >= _turret.MaxHealth:
                if (IsPanelOpen) break;
                BeginCaptureBriefing();
                break;
            case Step.Briefing:
                StartDefense();
                break;
            case Step.Defend:
                UpdateDefense();
                break;
        }
    }

    private void UpdateBombPractice()
    {
        // 사망 연출이 끝나기 전에 같은 자리에 새 표적을 겹쳐 놓지 않습니다.
        if (Array.Exists(_bombTargets, slime => slime != null && slime.IsDead && slime.gameObject.activeSelf)) return;
        if (_bombPracticeComplete)
        {
            EndBombPractice();
            ActivateSlime(_target, stationary: true);
            Enter(Step.Shoot, PlayerTutorialText.Get("shoot.title"), PlayerTutorialText.Get("shoot.details"), _target.transform);
            return;
        }

        if (_practiceBombs.Count > 0)
        {
            _instruction.text = PlayerTutorialText.Get("bomb.wait");
            return;
        }

        string key = BombSlot;
        if (key == null)
        {
            _instruction.text = BombEquipInstruction;
            return;
        }

        if (Array.Exists(_bombTargets, target => target == null || target.IsDead))
        {
            _bombPracticeRetry |= _bombTargets[0] != null;
            SpawnBombTargets();
        }

        if (_bomb.IsPlacing)
            _instruction.text = PlayerTutorialText.Get("bomb.aim");
        else if (_bomb.CurrentBombCount == 0)
            _instruction.text = PlayerTutorialText.Get("bomb.charge", key);
        else
            _instruction.text = _bombPracticeRetry
                ? PlayerTutorialText.Get("bomb.retry", key)
                : PlayerTutorialText.Get("bomb.fire", key);
    }

    private void SpawnBombTargets()
    {
        RemoveBombTargets();
        for (int i = 0; i < _bombTargets.Length; i++)
        {
            Vector3 position = _target.transform.position + (Vector3)BombTargetOffsets[i];
            var slime = Instantiate(_target, position, _target.transform.rotation, transform);
            slime.gameObject.name = $"Bomb Practice Slime {i + 1}";
            ActivateSlime(slime, stationary: true);
            _bombTargets[i] = slime;
        }
        _goal = _target.transform;
    }

    private void RemoveBombTargets()
    {
        for (int i = 0; i < _bombTargets.Length; i++)
        {
            var slime = _bombTargets[i];
            _bombTargets[i] = null;
            if (slime == null) continue;
            slime.gameObject.SetActive(false);
            Destroy(slime.gameObject);
        }
    }

    private void OnPracticeBombPlaced(PlayerBombExplosion bomb)
    {
        if (_step != Step.Bomb || _bombPracticeComplete || _bombTargets[0] == null) return;
        _practiceBombs.Add(bomb, 0);
        bomb.EnemyDefeated += OnPracticeEnemyDefeated;
        bomb.Retired += OnPracticeBombRetired;
    }

    private void OnPracticeEnemyDefeated(PlayerBombExplosion bomb, EnemyHealth enemy)
    {
        if (!_practiceBombs.TryGetValue(bomb, out int count) || Array.IndexOf(_bombTargets, enemy) < 0) return;
        _practiceBombs[bomb] = ++count;
        _bombPracticeComplete = count == _bombTargets.Length;
    }

    private void OnPracticeBombRetired(PlayerBombExplosion bomb)
    {
        bomb.EnemyDefeated -= OnPracticeEnemyDefeated;
        bomb.Retired -= OnPracticeBombRetired;
        _practiceBombs.Remove(bomb);
        _bombPracticeRetry = true;
    }

    private void EndBombPractice()
    {
        foreach (var bomb in _practiceBombs.Keys)
        {
            if (bomb == null) continue;
            bomb.EnemyDefeated -= OnPracticeEnemyDefeated;
            bomb.Retired -= OnPracticeBombRetired;
        }
        _practiceBombs.Clear();
        if (_bomb != null) _bomb.CancelPlacement();
        RemoveBombTargets();
    }

    private void BeginCaptureBriefing()
    {
        Enter(Step.Briefing, PlayerTutorialText.Get("defend.title"), PlayerTutorialText.Get("defend.briefing"));
        _cinematic.PlayCapture(_turret.transform);
    }

    private void StartDefense()
    {
        _defenseStartedAt = FieldSimulationTime.Seconds(this);
        Enter(Step.Defend, PlayerTutorialText.Get("defend.title"), PlayerTutorialText.Get("defend.details"));
        SpawnDefenseWave();
        UpdateDefense();
    }

    private void SpawnDefenseWave()
    {
        _waveNumber++;
        // 마지막 무리는 이미 확보한 가운데 칸 대신 포탑 쪽 미점유 칸에서 출발합니다.
        Vector3 origin = _attacker.transform.position;
        if (_waveNumber == WaveCount)
            origin.x -= (float)_power.Regions.Snapshot.Definition.Geometry.CellWidth;
        foreach (var offset in DefenseSpawnOffsets)
        {
            var slime = Instantiate(_attacker, origin + (Vector3)offset, _attacker.transform.rotation, transform);
            slime.gameObject.name = $"Defense Slime {_attackers.Count + 1}";
            _attackers.Add(slime);
            ActivateSlime(slime, stationary: false);
        }
    }

    // 훈련장은 서버에 스폰하지 않으므로 같은 슬라임 프리팹의 로컬 피격·사망 연출을 연결합니다.
    private void ActivateSlime(EnemyHealth slime, bool stationary)
    {
        if (stationary)
        {
            slime.GetComponent<EnemyNetworkController>().enabled = false;
            slime.GetComponent<Rigidbody2D>().constraints = RigidbodyConstraints2D.FreezeAll;
        }
        slime.gameObject.SetActive(true);
        if (stationary) slime.Initialize();
        slime.DamageApplied += ShowSlimeHit;
        slime.Died += OnSlimeDied;
    }

    private static void ShowSlimeHit(EnemyHealth slime, int damage, AttackSourceType source)
    {
        var visual = slime.GetComponent<EnemyHitDeathVisual>();
        if (!slime.IsDead) visual.PlayHitFlash();
        visual.PlayHitParticles();
        EnemyDamageNumbers.Show(slime, unchecked((uint)slime.GetInstanceID()), damage);
    }

    private void OnSlimeDied(EnemyHealth slime)
    {
        slime.DamageApplied -= ShowSlimeHit;
        slime.Died -= OnSlimeDied;
        slime.Deactivate();
        slime.GetComponent<EnemyMovement>().DisableAgentMovement();
        slime.GetComponent<EnemyAnimation>().StopMovementAnimation();
        foreach (var ability in slime.GetComponents<EnemyAbility>()) ability.enabled = false;
        var visual = slime.GetComponent<EnemyHitDeathVisual>();
        visual.BeginDeathFade(Time.timeAsDouble, Time.timeAsDouble);
        if (_goal == slime.transform) _goal = null;
        StartCoroutine(HideSlimeAfterFade(slime, visual.DeathFadeDuration));
    }

    private static IEnumerator HideSlimeAfterFade(EnemyHealth slime, float duration)
    {
        yield return new WaitForSeconds(duration);
        if (slime != null) slime.gameObject.SetActive(false);
    }

    private void UpdateDefense()
    {
        double now = FieldSimulationTime.Seconds(this);
        // 표본 사이의 게임 시간은 점유 규칙이 누적하므로 안내 문구는 초당 열 번만 갱신합니다.
        if (now < _nextCaptureSample) return;
        _nextCaptureSample = now + .1;
        if ((_waveNumber == 1 && now - _defenseStartedAt >= SecondWaveDelay) ||
            (_waveNumber == 2 && _capture.Owned >= 2))
            SpawnDefenseWave();
        _capture.Tick(now, _attackers);
        _goal = _capture.Target;
        _title.text = PlayerTutorialText.Get("defend.wave", _waveNumber, WaveCount, _capture.Owned, _capture.Total);
        _instruction.text = _capture.Instruction;
        if (_waveNumber == WaveCount && _capture.Complete)
        {
            // 마지막 칸이 칠해지는 동안 전장을 보여 준 뒤 엔딩 대화로 넘어갑니다.
            if (_finishAt == 0) _finishAt = now + 1.5;
            if (IsPanelOpen || now < _finishAt) return;
            Enter(Step.Complete, PlayerTutorialText.Get("complete.title"), PlayerTutorialText.Get("complete.details"));
            _cinematic.PlayEnding();
        }
    }

    private bool IsPanelOpen => _stageHud.Tactical.IsOpen || _status.IsOpen || _bossEntrance.IsPlaying;

    private void LateUpdate()
    {
        if (_player == null) return;
        _guide.enabled = (!IsPanelOpen || (_step == Step.HudOverview && _tacticalTutorial.HasValue && _stageHud.Tactical.IsMapPresented)) && !_cinematic.IsPlaying;
        if (_guide.enabled && _step == Step.HudOverview && _stageHud.Tactical.IsHudEntryComplete)
            UpdateHudFocus();
        else if (_guide.enabled && _step == Step.Bomb && BombSlot == null && _bombPicker != null && !_bombPicker.IsOpen)
        {
            var slot = _bombPicker.Hud.SlotRect(0);
            _hudFocus.PointAt(slot, slot, Vector2.down);
        }
        else
            _hudFocus.Clear();
    }

    private TacticalGoalArrow CreateObjectiveArrow()
    {
        var arrow = new GameObject("Objective Direction", typeof(RectTransform)).AddComponent<TacticalGoalArrow>();
        var rect = arrow.rectTransform;
        rect.SetParent(_marker.parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = new Vector2(24, 28);
        arrow.color = new Color(.584f, .886f, .8f);
        arrow.raycastTarget = false;
        var outline = arrow.gameObject.AddComponent<Outline>();
        outline.effectDistance = Vector2.one * 1.5f;
        outline.effectColor = new Color(.08f, .18f, .19f);
        arrow.gameObject.SetActive(false);
        return arrow;
    }

    // 카메라 추적이 끝난 뒤 목표 위의 월드 좌표를 화면에 표시합니다.
    private void RefreshObjectiveMarker()
    {
        // 씬을 닫는 중에는 마지막 캔버스 갱신보다 카메라가 먼저 제거될 수 있습니다.
        if (_objectiveArrow == null || _marker == null || _cameraFollow == null || _cameraFollow.Manager == null) return;
        var camera = _cameraFollow.Manager.OutputCamera;
        if (camera == null) return;
        bool show = _player != null && _guide != null && _guide.enabled && _goal != null;
        Vector3 screen = show ? camera.WorldToScreenPoint(_goal.position + Vector3.up * 1.6f) : default;
        show &= screen.z > 0;

        var canvas = (RectTransform)_marker.parent;
        Rect viewport = camera.pixelRect;
        bool onScreen = show && viewport.Contains(screen);
        _marker.gameObject.SetActive(onScreen);
        _objectiveArrow.gameObject.SetActive(show && !onScreen);
        if (!show) return;

        if (onScreen)
        {
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, screen, null, out var point))
                _marker.anchoredPosition = point;
            return;
        }

        // 안내 문구와 하단 HUD를 피한 화면 가장자리까지 목표 방향의 직선을 연장합니다.
        Vector2 direction = (Vector2)screen - viewport.center;
        Rect safe = Rect.MinMaxRect(viewport.xMin + viewport.width * .04f, viewport.yMin + viewport.height * .12f,
            viewport.xMax - viewport.width * .04f, viewport.yMax - viewport.height * .22f);
        float horizontal = direction.x < 0 ? viewport.center.x - safe.xMin : safe.xMax - viewport.center.x;
        float vertical = direction.y < 0 ? viewport.center.y - safe.yMin : safe.yMax - viewport.center.y;
        float travel = Mathf.Min(horizontal / Mathf.Max(.001f, Mathf.Abs(direction.x)),
            vertical / Mathf.Max(.001f, Mathf.Abs(direction.y)));
        Vector2 edge = viewport.center + direction * travel;
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(canvas, edge, null, out var arrowPoint))
            _objectiveArrow.rectTransform.anchoredPosition = arrowPoint;
        _objectiveArrow.rectTransform.localRotation = Quaternion.Euler(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90);
    }

    private bool IsHudPanelPage => _hudPage is HudPage.Status or HudPage.Tactical;

    private void UpdateHudPanelPractice()
    {
        if (_hudPage == HudPage.Tactical)
        {
            var tactical = _stageHud.Tactical;
            if (!_tacticalTutorial.HasValue && tactical.IsMapPresented) BeginTacticalTutorial();
            else if (_tacticalTutorial.HasValue && !tactical.IsOpen)
            {
                EndTacticalTutorial();
                if (_hudPanelOpened) NextHudPage();
                else ShowHudPage();
            }
            return;
        }

        if (_status.IsOpen) _hudPanelOpened = true;
        else if (_hudPanelOpened) NextHudPage();
    }

    private void ShowHudPage()
    {
        int pageIndex = (int)_hudPage;
        var page = HudPages[pageIndex];
        string title = PlayerTutorialText.Get(page + ".title");
        _hudPanelOpened = false;
        Enter(Step.HudOverview, PlayerTutorialText.Get("hud.title"), $"{title}   ({pageIndex + 1} / {HudPages.Length})");
        _hudDetails.text = PlayerTutorialText.Get(page + ".details");
        _hudNext.gameObject.SetActive(!IsHudPanelPage);
        _hudNextLabel.text = _hudPage == HudPage.Skills ? PlayerTutorialText.Get("hud.bomb") : PlayerTutorialText.Get("channel.next");
    }

    private void AdvanceHudPage()
    {
        if (_step != Step.HudOverview) return;
        if (_tacticalTutorial is TacticalTutorialPage page)
        {
            _hudFocus.Clear();
            if (page == TacticalTutorialPage.ToggleTurret)
            {
                _hudPanelOpened = true;
                _hudNext.gameObject.SetActive(false);
                _stageHud.Tactical.Close();
                return;
            }

            _tacticalTutorial = page + 1;
            ShowTacticalTutorialStep();
        }
        else if (!IsHudPanelPage) NextHudPage();
    }

    private void NextHudPage()
    {
        if (_hudPage != HudPage.Skills)
        {
            _hudPage++;
            ShowHudPage();
            return;
        }
        Enter(Step.Bomb, PlayerTutorialText.Get("bomb.title"), BombEquipInstruction);
        _cinematic.PlayBomb();
    }

    private void UpdateHudFocus()
    {
        if (_tacticalTutorial is TacticalTutorialPage page)
        {
            UpdateTacticalTutorialFocus(page);
            return;
        }
        switch (_hudPage)
        {
            case HudPage.Health:
                _hudFocus.PointAt(_playerVitals.Slide, _playerVitals.Slide, Vector2.left, Vector2.zero);
                break;
            case HudPage.ControlUnit:
                _hudFocus.PointAt(_controlUnitVitals.Slide, _controlUnitVitals.Slide, Vector2.right, Vector2.right);
                break;
            case HudPage.DayNight:
                _hudFocus.PointAt((RectTransform)_header.transform, _header.HeaderBackplate, Vector2.left,
                    keepAbove: (RectTransform)_title.transform.parent);
                break;
            case HudPage.Minimap:
                var mini = _stageHud.Tactical.LocalMinimap;
                if (mini != null && mini.gameObject.activeInHierarchy)
                {
                    _hudDetails.text = PlayerTutorialText.Get("hud.minimap.details");
                    _hudFocus.PointAt(mini, mini, Vector2.right, Vector2.one);
                }
                else
                {
                    _hudFocus.Clear();
                    _hudDetails.text = PlayerTutorialText.Get("hud.minimap.hidden");
                }
                break;
            case HudPage.Ammo:
                // 체력바 오른쪽의 빈 공간에서 잔탄 수를 가리킵니다.
                _hudFocus.PointAt((RectTransform)_weaponHud.transform, _weaponHud.PanelRect, Vector2.down, Vector2.up, .29f);
                break;
            case HudPage.Skills:
                var slots = _bombPicker.CompactRect;
                var dock = _bombPicker.Hud.DisplaySettings?.SkillDock ?? SkillDockPosition.Left;
                Vector2 arrow = dock switch
                {
                    SkillDockPosition.Left => Vector2.left,
                    SkillDockPosition.Right => Vector2.right,
                    _ => Vector2.down
                };
                _hudFocus.PointAt(slots, _bombPicker.Hud.SlotRect(0), arrow,
                    secondFrame: _bombPicker.Hud.SlotRect(1));
                break;
            default:
                _hudFocus.Clear();
                break;
        }
    }

    private void OnTurretReplaced(FieldTurretBase previous, FieldTurretBase replacement)
    {
        if (previous != _turret) return;
        if (_goal == previous.transform) _goal = replacement.transform;
        _turret = replacement;
    }

    private void Enter(Step step, string title, string instruction, Transform goal = null)
    {
        _step = step;
        _goal = goal;
        _title.text = title;
        _instruction.text = instruction;
        _hudDetails.transform.parent.gameObject.SetActive(step == Step.HudOverview);
    }

    private void OnEnable() => Canvas.preWillRenderCanvases += RefreshObjectiveMarker;

    private void OnDisable()
    {
        Canvas.preWillRenderCanvases -= RefreshObjectiveMarker;
        if (_marker != null) _marker.gameObject.SetActive(false);
        if (_objectiveArrow != null) _objectiveArrow.gameObject.SetActive(false);
        _cinematic?.Stop();
        if (_hudFocus != null) _hudFocus.Clear();
    }

    private void OnDestroy()
    {
        _cinematic?.Dispose();
        _capture?.Dispose();
        if (_bomb != null) _bomb.Placed -= OnPracticeBombPlaced;
        EndBombPractice();
        FieldTurretInstanceRegistry.LevelUpgraded -= OnTurretReplaced;
        FieldTurretInstanceRegistry.LevelDowngraded -= OnTurretReplaced;
        if (_hudNext != null) _hudNext.onClick.RemoveListener(AdvanceHudPage);
        _dayNightBinding?.Dispose();
        _clock?.Dispose();
        _powerRandom?.Dispose();
        _random?.Dispose();
        _spawner?.Dispose();
        _input.Dispose();
    }
}
