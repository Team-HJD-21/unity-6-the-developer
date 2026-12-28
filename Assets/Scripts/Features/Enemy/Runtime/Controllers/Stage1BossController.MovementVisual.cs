using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

// 보행과 전투 모션에 맞춰 본체 자세와 발밑 그림자, 파편을 조절한다.
public sealed partial class Stage1BossController
{
    // 0.5초짜리 보행 클립에 두 걸음. 감속과 페이즈에 관계없이 한 걸음은 약 1.625유닛이다.
    protected override float WalkAnimationReferenceSpeed => 6.5f;

    // 상수와 공통 식별자
    private static readonly int MoveState = Animator.StringToHash("Move");
    private static readonly int IdleState = Animator.StringToHash("Idle");
    private static readonly int Moving = Animator.StringToHash("IsMoving");
    private static readonly int FacingX = Animator.StringToHash("MoveX");
    private static readonly int FacingY = Animator.StringToHash("MoveY");

    // 실행 중 참조와 상태
    private Animator _movementAnimator;
    private bool _walking;
    private int _lastFootfall;
    private Vector2 _plantedAt;
    private Vector2 _walkFacing;
    private SpriteRenderer _supportShadow;
    private SpriteRenderer _otherShadow;
    private EnemyHitDeathVisual _bodyVisual;
    [SerializeField] private ParticleSystem movementDebrisPrefab;
    private ParticleSystem _movementDebris;

    // Inspector 설정과 제작 참조
    [Header("전투 모션 · 아래 / 왼쪽 / 오른쪽 / 위")]
    [SerializeField] private Sprite[] chargeFrames;
    [SerializeField] private Sprite[] stompFrames;
    [SerializeField] private Sprite[] rootInvasionFrames;
    [SerializeField] private Sprite[] exhaustionFrames;
    [SerializeField] private Sprite[] deathFrames;

    // 대침식과 사망 모션 상태
    private const int InvasionFramesPerDirection = 40;
    // 준비 시작부터 1/100초 단위. 45에 양팔을 심고 185, 295, 435에 각 파동을 내리찍는다.
    private static readonly (int Start, int Frame)[] InvasionPoses =
    {
        (0, 0), (5, 1), (11, 2), (18, 3), (33, 26), (40, 4),
        (45, 5), (53, 27), (61, 7), (71, 6), (83, 7), (96, 8),
        (108, 9), (120, 6), (130, 10), (141, 11), (151, 12), (159, 28),
        (171, 12), (176, 11), (181, 29), (185, 13), (192, 5), (198, 7),
        (207, 6), (217, 7), (229, 8), (240, 14), (251, 15), (261, 16),
        (269, 30), (281, 16), (286, 15), (291, 31), (295, 17), (302, 5),
        (310, 7), (319, 6), (332, 7), (341, 9), (349, 27), (356, 18),
        (365, 19), (374, 20), (382, 21), (390, 32), (405, 33), (422, 34),
        (426, 22), (431, 39), (435, 23), (445, 35), (452, 36), (460, 24),
        (468, 37), (476, 38), (484, 25), (492, 1), (499, 0),
    };
    private Vector2 _invasionFacing;
    private const int DeathFramesPerDirection = 24;
    private const float DeathFramesPerSecond = 12f;
    private bool _showingDeath;
    private Vector2 _deathFacing;
    private SpriteRenderer _bodyRenderer;
    private Sprite _animatorSprite;
    private Sprite _combatSprite;
    private BossChargeAbility.ChargeState _shownCharge;
    private Vector2 _lastDebrisPosition;
    private double _lastStompImpact = double.NegativeInfinity;
    private bool _showingCombat;
    private bool _swingLanded;

    // Unity 생명주기
    /// <summary>사망과 탈진을 우선하고 현재 행동에 맞춰 본체와 발밑 연출을 갱신한다.</summary>
    private void LateUpdate()
    {
        // 사망은 서버가 통지한 시각을 따른다. 클라이언트의 로컬 HP와 필드 정지 여부에 의존하지 않는다.
        if (_bodyVisual != null && _bodyVisual.DeathPoseDuration > 0f && _bodyVisual.DeathElapsed >= 0f)
        {
            UpdateDeathVisual(_bodyVisual.DeathElapsed);
            return;
        }
        if (_showingDeath) ResetMovementVisual();
        if (skillView != null && skillView.IsServer)
            skillView.SyncDamageStatus(enemyHealth != null && !enemyHealth.IsDead ? damageRule : null,
                _waitEndsAt, RestDuration);
        if (skillView == null || !skillView.IsSpawned || chargeAbility == null || !chargeAbility.isActiveAndEnabled ||
            _movementAnimator == null || !_movementAnimator.isActiveAndEnabled || enemyHealth == null || enemyHealth.IsDead)
        {
            HideStatusVisuals();
            if (_walking || _showingCombat || (_supportShadow != null && _supportShadow.enabled))
                ResetMovementVisual();
            return;
        }
        if (!FieldSimulationTime.CanAdvance(this)) return;

        var state = _movementAnimator.GetCurrentAnimatorStateInfo(0);
        Vector2 facing = new(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY));
        double now = FieldSimulationTime.Seconds(this);
        UpdateHitFragments(Time.time);
        UpdateSummonShield(now);
        // 포효나 대침식 도중 전멸한 경우에도 서버의 탈진 시각을 우선한다.
        if (UpdateExhaustion(skillView.CurrentExhaustion, now, facing)) return;
        if (UpdatePhaseVisual(skillView.CurrentPhaseEntry, now)) return;
        if (skillView.DrawRootInvasion(now, out var invasion))
        {
            UpdateRootInvasionVisual(invasion, now, facing);
            return;
        }
        if (_invasionFacing != Vector2.zero) ResetMovementVisual();
        var charge = skillView.CurrentCharge;
        if (charge.State != BossChargeAbility.ChargeState.Idle)
        {
            if (_walking) ResetMovementVisual();
            _showingCombat = true;
            UpdateChargeVisual(charge, now);
            return;
        }
        if (_shownCharge != BossChargeAbility.ChargeState.Idle) ResetMovementVisual();

        if (state.shortNameHash == AttackState)
        {
            if (_walking || _combatSprite != null) ResetMovementVisual();
            _showingCombat = true;
            UpdateSwingVisual(state.normalizedTime, facing);
            return;
        }

        // 한 모션에 여러 번 가시가 솟아도 매번 실제 파열과 같은 프레임에 발을 내린다.
        if (state.shortNameHash == StompState || skillView.HasGroundWarning ||
            (state.shortNameHash == IdleState && now - skillView.LastGroundImpactAt < .22d))
        {
            if (_walking) ResetMovementVisual();
            _showingCombat = true;
            UpdateStompVisual(facing, now, skillView.LastGroundImpactAt, skillView.HasGroundWarning);
            return;
        }

        if (_showingCombat) ResetMovementVisual();
        UpdateWalkVisual();
    }

    // 사망과 전투 모션
    /// <summary>서버가 알린 사망 시각을 기준으로 쓰러지는 자세를 표시한다.</summary>
    private void UpdateDeathVisual(float elapsed)
    {
        if (!_showingDeath)
        {
            _deathFacing = _movementAnimator != null && _movementAnimator.isInitialized
                ? EnemyAnimation.GetAnimationDirection(new Vector2(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY)))
                : Vector2.down;
            HideStatusVisuals();
            ResetMovementVisual();
            if (skillView != null)
            {
                if (skillView.IsServer) skillView.SyncDamageStatus(null);
                skillView.ClearAttackVisuals();
            }
            _showingDeath = true;
        }
        int frame = Mathf.Min(Mathf.FloorToInt(elapsed * DeathFramesPerSecond), DeathFramesPerDirection - 1);
        ShowCombatFrame(deathFrames, DeathFramesPerDirection, _deathFacing, frame);
    }

    /// <summary>돌진 방향과 준비, 이동, 제동 단계에 맞는 프레임을 표시한다.</summary>
    private void UpdateChargeVisual(BossSkillNetworkView.ChargeMotion motion, double now)
    {
        Vector2 facing = EnemyAnimation.GetAnimationDirection(motion.Travel);
        float elapsed = Mathf.Max(0f, (float)(now - motion.StartedAt));
        float progress = Mathf.Clamp01(elapsed / Mathf.Max(.001f, motion.Duration));
        bool entering = _shownCharge != motion.State;
        _shownCharge = motion.State;
        Vector2 position = transform.position;
        int frame;
        if (motion.State == BossChargeAbility.ChargeState.Windup)
        {
            frame = progress < .25f ? 0 : progress < .60f ? 1 : 2;
            ShowFootContacts(-.065f, .065f, Vector2.zero, .32f);
            if (entering) EmitDebris(position, 4);
        }
        else if (motion.State == BossChargeAbility.ChargeState.Charging)
        {
            // 한 주기 두 걸음. 일반 보행의 Animator 속도와 분리한다.
            frame = 3 + Mathf.FloorToInt(elapsed * 18f) % 6;
            HideFootContacts();
            if (entering || (position - _lastDebrisPosition).sqrMagnitude >= 1.5f * 1.5f)
            {
                EmitDebris(position - motion.Travel.normalized * .45f, entering ? 6 : 3);
                _lastDebrisPosition = position;
            }
        }
        else
        {
            frame = progress < .30f ? 9 : progress < .68f ? 10 : 11;
            ShowFootContacts(-.075f, .075f, Vector2.zero, .38f);
            if (entering) EmitDebris(position + motion.Travel.normalized * .65f, 9);
        }
        ShowCombatFrame(chargeFrames, 12, facing, frame);
        if (_bodyVisual != null) _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);
    }

    /// <summary>근접 타격 시점에 맞춰 발을 고정하고 몸통을 휘두른다.</summary>
    private void UpdateSwingVisual(float progress, Vector2 facing)
    {
        // 7틱 클립의 2번째 틱에 타격 이벤트가 발생한다. 양발은 고정한다.
        const float hit = 2f / 7f;
        float pull = Mathf.Sin(Mathf.PI * Mathf.Clamp01(progress / hit));
        float strike = progress < hit ? 0f : 1f - Mathf.SmoothStep(0f, 1f, (progress - hit) / .48f);
        if (progress >= hit && !_swingLanded)
        {
            _swingLanded = true;
            EmitDebris((Vector2)transform.position + facing * .75f, 4, true);
        }
        ShowFootContacts(-.07f, .07f, Vector2.zero, .32f);
        if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(new Vector2(.025f, -.045f) * pull + new Vector2(.035f, -.025f) * strike,
                facing.x * (.095f * strike - .065f * pull));
    }

    /// <summary>대침식의 시전 시각으로 현재 자세를 찾고 파동에 맞춰 파편을 뿌린다.</summary>
    private void UpdateRootInvasionVisual(BossRootInvasion cast, double now, Vector2 facing)
    {
        if (_invasionFacing == Vector2.zero)
        {
            ResetMovementVisual();
            _invasionFacing = facing == Vector2.zero ? Vector2.down : EnemyAnimation.GetAnimationDirection(facing);
            _showingCombat = true;
        }

        // 시간 누적 없이 중간 접속과 일시 정지 후에도 현재 자세를 바로 찾는다.
        double elapsed = now - cast.StartedAt + BossRootInvasion.PreparationDuration;
        int ticks = (int)(elapsed * 100d + 1e-6d);
        int pose = InvasionPoses.Length - 1;
        while (pose > 0 && ticks < InvasionPoses[pose].Start) pose--;
        ShowCombatFrame(rootInvasionFrames, InvasionFramesPerDirection, _invasionFacing, InvasionPoses[pose].Frame);
        float stance = ticks is >= 11 and < 484 ? .085f : .06f;
        ShowFootContacts(-stance, stance, Vector2.zero, .34f);

        // 첫 균열에는 뿌리를 심고, 이후에는 실제 파동에 맞춰 파편을 한 번만 뿌린다.
        if (now < cast.StartedAt) return;
        int wave = BossRootInvasion.WaveCount - 1;
        while (wave >= 0 && now < cast.ImpactAt(wave)) wave--;
        double impact = wave < 0 ? cast.StartedAt : cast.ImpactAt(wave);
        float age = (float)(now - impact);
        bool final = wave == BossRootInvasion.WaveCount - 1;
        if (age < .15f && _lastStompImpact != impact)
        {
            _lastStompImpact = impact;
            EmitDebris(transform.position, final ? 16 : wave < 0 ? 5 : 10);
        }

        DrawInvasionSpores(wave, age);
    }

    /// <summary>대침식 동작에 맞춰 본체 주변의 포자를 표시한다.</summary>
    private void DrawInvasionSpores(int wave, float age)
    {
        if (_phaseSpores == null || age >= .65f) return;
        bool final = wave == BossRootInvasion.WaveCount - 1;
        int count = final ? 21 : wave < 0 ? 4 : 9;
        for (int i = 0; i < count; i++)
        {
            int seed = 45 * (wave + 1) + i;
            float t = age / (.32f + .33f * SporeVariation(seed));
            _phaseSpores[i].enabled = t < 1f;
            if (t >= 1f) continue;
            float side = i % 2 == 0 ? -1f : 1f;
            float travel = (final ? 1.2f : .78f) * t * (2f - t);
            Vector2 offset = new(side * (.09f + (.04f + .14f * SporeVariation(seed + 21)) * travel),
                .27f + (.08f + .2f * SporeVariation(seed + 42)) * travel - .19f * t * t);
            Color color = SporeColor(blightSporeColors, i);
            color.a = 1f - t * t;
            PlaceSpore(i, offset, color, .6f);
        }
    }

    /// <summary>실제로 가시가 솟는 시점에 맞춰 발을 구르는 자세를 표시한다.</summary>
    private void UpdateStompVisual(Vector2 facing, double now, double impact, bool warning)
    {
        float sinceImpact = (float)(now - impact);
        int frame;
        float compression;
        if (sinceImpact < .22f)
        {
            if (_lastStompImpact != impact)
            {
                _lastStompImpact = impact;
                EmitDebris(transform.position, 10);
            }
            frame = sinceImpact < .07f ? 3 : sinceImpact < .14f ? 4 : 5;
            compression = 1f - Mathf.SmoothStep(0f, 1f, sinceImpact / .22f);
        }
        else
        {
            float lift = Mathf.Clamp01((float)(now - System.Math.Max(
                skillView.GroundWarningStartedAt, impact + .22d)) / .20f);
            frame = !warning ? 0 : lift < .55f ? 1 : 2;
            compression = warning ? -.3f * lift : 0f;
        }
        ShowCombatFrame(stompFrames, 6, facing, frame);
        ShowFootContacts(-.06f, .06f, Vector2.zero, .28f + .13f * compression);
        if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(new Vector2(.07f, -.095f) * compression, 0f);
    }

    /// <summary>선택한 전투 프레임을 본체에 적용한다.</summary>
    private void ShowCombatFrame(Sprite[] frames, int stride, Vector2 facing, int frame)
    {
        if (_bodyRenderer == null || frames == null || frames.Length != stride * 4) return;
        int row = facing.x < 0f ? 1 : facing.x > 0f ? 2 : facing.y > 0f ? 3 : 0;
        Sprite sprite = frames[row * stride + frame];
        if (sprite == null) return;
        if (_bodyRenderer.sprite != _combatSprite) _animatorSprite = _bodyRenderer.sprite;
        _bodyRenderer.sprite = _combatSprite = sprite;
    }

    // 보행과 접지 보정
    /// <summary>보행 모션의 진행도와 방향을 확인하고 발을 디디는 자세를 갱신한다.</summary>
    private void UpdateWalkVisual()
    {
        if (_movementAnimator == null || !_movementAnimator.isActiveAndEnabled)
        {
            ResetMovementVisual();
            return;
        }
        var state = _movementAnimator.GetCurrentAnimatorStateInfo(0);
        var facing = new Vector2(_movementAnimator.GetFloat(FacingX), _movementAnimator.GetFloat(FacingY));
        if (state.shortNameHash != MoveState || !_movementAnimator.GetBool(Moving))
        {
            if (_walking) ResetMovementVisual();
            if (state.shortNameHash == IdleState)
                ShowFootContacts(-.06f, .06f, Vector2.zero, .26f);
            else HideFootContacts();
            return;
        }
        UpdateWalkPose(state.normalizedTime, facing);
    }

    /// <summary>발을 디딘 동안 몸통이 앞으로 미끄러지지 않도록 이동량을 보정한다.</summary>
    private void UpdateWalkPose(float cycle, Vector2 facing)
    {
        // 4방향 모두 여섯 장 중 세 번째와 여섯 번째에 앞발이 땅에 닿는다.
        float steps = (cycle - 2f / 6f) * 2f;
        int footfall = Mathf.FloorToInt(steps);
        float progress = steps - footfall;
        float side = (footfall & 1) == 0 ? -1f : 1f;
        Vector2 position = transform.position;
        bool landed = _walking && footfall > _lastFootfall;
        if (!_walking || footfall != _lastFootfall || _walkFacing != facing)
            _plantedAt = position;
        _walking = true;
        _lastFootfall = footfall;
        _walkFacing = facing;

        // 디딘 직후에만 실제 이동량을 상쇄하고, 발을 떼기 전에 부드럽게 따라잡는다.
        bool canPose = _bodyVisual != null && !_bodyVisual.IsHitDeforming;
        float hold = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.13f, .72f, progress));
        Vector2 offset = canPose ? Vector2.ClampMagnitude(_plantedAt - position, .20f) * hold : Vector2.zero;
        float weight = .5f + .5f * Mathf.Cos((progress - .14f) * 2f * Mathf.PI);
        float sway = side * Mathf.Cos((progress - .28f) * Mathf.PI);
        float lean = facing.x != 0f ? facing.x * (.013f + .012f * weight) : -facing.y * sway * .025f;
        if (canPose)
            _bodyVisual.SetAttackBodyPose(new Vector2(.003f, -.015f) * weight, lean, offset);
        else if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);

        // Mushroom_Treant_Move의 발바닥 중심. 한 걸음의 세 장은 착지 → 지지 → 발 떼기 순이다.
        int frame = Mathf.Min(2, (int)(progress * 3f));
        bool lateral = facing.x != 0f;
        float footX = lateral
            ? facing.x * (frame == 0 ? .065f : frame == 1 ? .02f : -.06f)
            : -facing.y * side * (frame == 0 ? .05f : .035f);
        float otherX = lateral && frame == 0 ? -footX : 0f;
        ShowFootContacts(footX, otherX, offset, .22f + .14f * weight);
        if (landed)
        {
            Vector2 contact = transform.TransformPoint(footX, 0f, 0f);
            EmitDebris(contact + offset, 2, true);
        }
    }

    /// <summary>디딘 발과 반대쪽 발의 위치에 그림자를 맞춘다.</summary>
    private void ShowFootContacts(float supportX, float otherX, Vector2 offset, float opacity)
    {
        if (_supportShadow == null)
        {
            var shadow = transform.Find("Shadow");
            if (shadow == null || !shadow.TryGetComponent<SpriteRenderer>(out var source)) return;
            _supportShadow = Instantiate(source, transform);
            _otherShadow = Instantiate(source, transform);
            _supportShadow.name = "Foot Contact";
            _otherShadow.name = "Second Foot Contact";
            _supportShadow.transform.localScale = _otherShadow.transform.localScale = new Vector3(.115f, .029f, 1f);
        }
        _supportShadow.enabled = true;
        _supportShadow.color = new Color(0f, 0f, 0f, opacity);
        _supportShadow.transform.position = transform.TransformPoint(supportX, -.006f, 0f) + (Vector3)offset;
        _otherShadow.enabled = otherX != 0f;
        if (!_otherShadow.enabled) return;
        _otherShadow.color = new Color(0f, 0f, 0f, opacity * .8f);
        _otherShadow.transform.position = transform.TransformPoint(otherX, -.006f, 0f) + (Vector3)offset;
    }

    /// <summary>두 발의 접지 그림자를 숨긴다.</summary>
    private void HideFootContacts()
    {
        if (_supportShadow != null) _supportShadow.enabled = false;
        if (_otherShadow != null) _otherShadow.enabled = false;
    }

    /// <summary>이전 보행 자세와 발 위치 보정을 초기화한다.</summary>
    private void ResetMovementVisual()
    {
        _showingDeath = false;
        _invasionFacing = Vector2.zero;
        HideFootContacts();
        _walking = false;
        if (_bodyVisual != null) _bodyVisual.SetAttackBodyPose(Vector2.zero, 0f);
        if (_bodyRenderer != null && _combatSprite != null && _bodyRenderer.sprite == _combatSprite)
            _bodyRenderer.sprite = _animatorSprite;
        _combatSprite = _animatorSprite = null;
        _shownCharge = BossChargeAbility.ChargeState.Idle;
        _showingCombat = _swingLanded = false;
    }

    // 이동 파편
    /// <summary>걸음과 전투 모션에서 재사용할 파편 효과를 준비한다.</summary>
    private bool PrepareDebris()
    {
        if (_movementDebris == null)
        {
            if (movementDebrisPrefab == null) return false;
            _movementDebris = Instantiate(movementDebrisPrefab, transform, false);
            _movementDebris.name = "Movement Debris";
        }

        // 원본은 재생 시간이 짧아 다음 발걸음 전에 정지할 수 있다.
        if (!_movementDebris.isPlaying) _movementDebris.Play(false);
        return true;
    }

    /// <summary>발을 디디거나 내리찍은 위치에서 파편을 튀긴다.</summary>
    private void EmitDebris(Vector2 position, int count, bool footstep = false)
    {
        if (!PrepareDebris()) return;
        for (int i = 0; i < count; i++)
        {
            float side = i % 2 == 0 ? -1f : 1f;
            _movementDebris.Emit(new ParticleSystem.EmitParams
            {
                position = position + Vector2.right * (side * (footstep ? .55f : .4f + i * .18f)),
                velocity = footstep ? new Vector3(side * 3f, 2.1f, 0f) : new Vector3(side * (2f + i * .5f), 2f + i % 3),
                startLifetime = footstep ? .12f : .24f + i % 3 * .05f,
                startSize = footstep ? .2f + i * .05f : .32f + i % 3 * .09f,
                startColor = footstep ? new Color32(193, 156, 104, 185) :
                    i % 3 == 0 ? new Color32(169, 197, 86, 230) : new Color32(204, 161, 105, 215)
            }, 1);
        }
    }
}
