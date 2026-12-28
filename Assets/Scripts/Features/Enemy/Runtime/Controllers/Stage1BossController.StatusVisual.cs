using System.Collections.Generic;
using UnityEngine;

// 페이즈별 감염 포자와 소환수 보호막, 탈진 상태를 표시한다.
public sealed partial class Stage1BossController
{
    private readonly List<(LineRenderer strand, SpriteRenderer mote)> _summonLinks = new();
    private const int ExhaustionFramesPerDirection = 36;

    // Inspector 설정과 제작 참조
    [SerializeField] private SpriteRenderer summonShield;
    [SerializeField] private LineRenderer summonLinkPrefab;
    [SerializeField] private SpriteRenderer infectionSporePrefab;
    [SerializeField, ColorUsage(false)] private Color32[] decaySporeColors;
    [SerializeField, ColorUsage(false)] private Color32[] blightSporeColors;

    // 실행 중 참조와 상태
    private bool _showingExhaustion;
    private Vector2 _exhaustionFacing;
    private SpriteRenderer[] _phaseSpores;
    private int _burstPhase;
    private bool _showingPhaseEntry;

    // 페이즈 전환과 감염 포자
    /// <summary>페이즈별 포자 색상을 고르고 설정이 없으면 프리팹의 색상을 사용한다.</summary>
    private Color SporeColor(Color32[] palette, int index) =>
        palette is { Length: > 0 } ? (Color)palette[index % palette.Length] : infectionSporePrefab.color;

    /// <summary>페이즈 진입 시각을 기준으로 포효 자세와 감염 포자 연출을 갱신한다.</summary>
    private bool UpdatePhaseVisual(BossSkillNetworkView.PhaseEntry entry, double now)
    {
        if (entry.Phase < 2 || _bodyRenderer == null) return false;
        if (_phaseSpores == null)
        {
            _phaseSpores = new SpriteRenderer[28];
            for (int i = 0; i < _phaseSpores.Length; i++)
            {
                _phaseSpores[i] = Instantiate(infectionSporePrefab, transform, false);
                _phaseSpores[i].name = "Treant Spore";
            }
        }

        // Roar는 1.5초, 1/3 지점에서 실제 소환 이벤트가 발생한다.
        float elapsed = Mathf.Max(0f, (float)(now - entry.StartedAt));
        bool severe = entry.Phase == 3;
        float gather = Mathf.SmoothStep(0f, 1f, elapsed / .5f);
        float release = Mathf.Clamp01((elapsed - .5f) / .75f);
        int seed = (int)(entry.StartedAt * 1000d);
        if (release >= 1f)
        {
            if (_showingPhaseEntry) EndPhasePose();
            DrawAmbientSpores(elapsed - 1.25f, severe, seed);
            return false;
        }

        int amount = severe ? 28 : 18;
        for (int i = 0; i < _phaseSpores.Length; i++)
        {
            var spore = _phaseSpores[i];
            spore.enabled = i < amount;
            if (!spore.enabled) continue;
            float spread = SporeVariation(seed + i);
            Color color = SporeColor(severe ? blightSporeColors : decaySporeColors, i);
            Vector2 offset;
            if (severe)
            {
                // 한쪽 어깨가 터지고 반대쪽이 뒤따른다.
                float side = i % 2 == 0 ? -1f : 1f;
                float t = Mathf.Clamp01((release - (side > 0f ? .17f : 0f)) / .83f);
                offset = new Vector2(side * (.11f + .05f * gather * spread + (.2f + .32f * spread) * t * (2f - t)),
                    .27f + .10f * spread + (.08f + .44f * SporeVariation(seed + 40 + i)) * t - .56f * t * t);
            }
            else
            {
                float angle = i * 2.4f;
                float radius = .07f + gather * (.045f + .05f * spread)
                    + .32f * release * (2f - release) * (.55f + .45f * spread);
                offset = new Vector2(Mathf.Cos(angle) * radius,
                    .28f + Mathf.Sin(angle) * radius * .64f + .14f * release - .32f * release * release);
            }
            color.a = Mathf.Clamp01(elapsed * 12f) * (1f - release * release);
            PlaceSpore(i, offset, color, (severe ? .68f : .48f) + .24f * spread);
        }

        if (!_showingPhaseEntry)
        {
            ResetMovementVisual();
            ShowFootContacts(-.07f, .07f, Vector2.zero, .36f);
            _showingPhaseEntry = true;
        }
        if (elapsed >= .5f && _burstPhase != entry.Phase)
        {
            _burstPhase = entry.Phase;
            EmitDebris(transform.position, severe ? 16 : 9);
        }
        if (severe && release > 0f)
            skillView.DrawShockwave(transform.position, release < .8f ? Mathf.Lerp(1.4f, 6f, Mathf.Sqrt(release / .8f)) : 0f);
        float tension = gather * Mathf.Clamp01(1f - release * 6f);
        float kick = Mathf.Sin(Mathf.Clamp01(release * 2.5f) * Mathf.PI);
        float compression = (severe ? .16f : .10f) * tension - .08f * kick;
        float tremor = Mathf.Sin(elapsed * 90f) * tension * (severe ? .105f : .055f);
        if (_bodyVisual != null)
            _bodyVisual.SetAttackBodyPose(new Vector2(compression * .55f, -compression), 0f, Vector2.right * tremor);
        return true;
    }

    /// <summary>필드 시각을 기준으로 페이즈마다 다른 간격과 위치에 포자를 표시한다.</summary>
    private void DrawAmbientSpores(float elapsed, bool severe, int seed)
    {
        // 필드 시각으로 매 묶음을 재현한다. 마지막 알갱이가 사라진 뒤 다음 묶음까지 비워 둔다.
        float interval = severe ? 1.55f : 1.95f;
        int burst = Mathf.FloorToInt(elapsed / interval);
        seed += burst * 64;
        float age = elapsed - burst * interval - .08f - SporeVariation(seed) * (severe ? .48f : .85f);
        float side = SporeVariation(seed + 1) < .5f ? -1f : 1f;
        float height = .23f + .15f * SporeVariation(seed + 2);
        int firstCount = (severe ? 4 : 1) + Mathf.FloorToInt(3f * SporeVariation(seed + 3));
        int total = severe ? firstCount + 3 : firstCount;
        float secondDelay = .18f + .14f * SporeVariation(seed + 4);
        for (int i = 0; i < _phaseSpores.Length; i++)
        {
            var spore = _phaseSpores[i];
            if (i >= total)
            {
                if (spore.enabled) spore.enabled = false;
                continue;
            }
            bool second = i >= firstCount;
            int sample = seed + 8 + i * 5;
            float delay = (second ? secondDelay : 0f) + SporeVariation(sample) * (severe ? .04f : .18f);
            float lifetime = (severe ? .40f : .64f) + .17f * SporeVariation(sample + 1);
            float t = (age - delay) / lifetime;
            spore.enabled = t >= 0f && t < 1f;
            if (!spore.enabled) continue;

            float travel = SporeVariation(sample + 2);
            float lift = SporeVariation(sample + 3);
            float size = SporeVariation(sample + 4);
            float outward = severe ? (.15f + .22f * travel) * t * (2f - t) : (.05f + .10f * travel) * t;
            float rise = severe ? (.04f + .26f * lift) * t - .38f * t * t : .04f * lift * t - .22f * t * t;
            Vector2 offset = new((second ? -side : side) * (.14f + outward), (second ? .61f - height : height) + rise);
            Color color = SporeColor(severe ? blightSporeColors : decaySporeColors, i);
            color.a = Mathf.Clamp01(t * (severe ? 14f : 5f)) * (1f - Mathf.SmoothStep(0f, 1f, (t - .55f) / .45f));
            PlaceSpore(i, offset, color, severe ? .46f + .47f * size : .32f + .19f * size);
        }
    }

    /// <summary>전투 난수를 쓰지 않고 같은 포효 시각과 표본 번호에서 같은 연출 값을 구한다.</summary>
    private static float SporeVariation(int sample)
    {
        uint value = unchecked((uint)sample * 2654435769u);
        value = unchecked((value ^ (value >> 16)) * 2246822519u);
        return (value >> 8) / 16777216f;
    }

    /// <summary>포자 하나의 위치와 크기, 색상과 본체 앞뒤의 표시 순서를 정한다.</summary>
    private void PlaceSpore(int index, Vector2 offset, Color color, float scale)
    {
        var spore = _phaseSpores[index];
        spore.color = color;
        spore.sortingOrder = _bodyRenderer.sortingOrder + (index % 4 == 3 ? -1 : 2);
        spore.transform.localPosition = offset;
        spore.transform.localScale = Vector3.one * scale;
    }

    /// <summary>페이즈 진입 자세를 마치고 본체를 원래 상태로 돌린다.</summary>
    private void EndPhasePose()
    {
        _showingPhaseEntry = false;
        if (skillView != null) skillView.DrawShockwave(default, 0f);
        ResetMovementVisual();
    }

    // 소환수 보호막
    /// <summary>살아 있는 소환수와 보호막을 연결하고 마지막 연결이 끊어지면 파편을 뿌린다.</summary>
    private void UpdateSummonShield(double now)
    {
        int count = skillView.ProtectionCount;
        if (count == 0 || _bodyRenderer == null)
        {
            if (summonShield != null && summonShield.enabled)
            {
                HideSummonShield();
                if (_bodyRenderer != null)
                {
                    // 마지막 연결이 끊어지는 한 프레임에만 보호막 양쪽을 깨뜨린다.
                    EmitHitFragments(transform.TransformPoint(-.21f, .26f, 0f), -1f, 31, Time.time, blightSporeColors, 3);
                    EmitHitFragments(transform.TransformPoint(.21f, .18f, 0f), 1f, 47, Time.time, blightSporeColors, 3);
                }
            }
            return;
        }

        summonShield.enabled = true;
        summonShield.sortingOrder = _bodyRenderer.sortingOrder + 1;
        float impact = Mathf.Clamp01(1f - (Time.time - _shieldHitAt) / .14f);
        summonShield.color = Color.Lerp(new Color(1f, 1f, 1f, skillView.IsExposed ? .68f : .94f),
            new Color(1.65f, .58f, .42f, 1f), impact);
        Vector3 center = summonShield.transform.position;
        while (_summonLinks.Count < count)
        {
            var strand = Instantiate(summonLinkPrefab, transform, false);
            _summonLinks.Add((strand, strand.GetComponentInChildren<SpriteRenderer>()));
        }

        for (int i = 0; i < _summonLinks.Count; i++)
        {
            var (strand, mote) = _summonLinks[i];
            Transform summon = i < count ? skillView.GetProtectingSummon(i) : null;
            strand.enabled = summon != null;
            mote.enabled = strand.enabled && !skillView.IsExposed;
            if (summon == null) continue;

            // 트렌트의 몸에서 보스의 보호막 가장자리까지만 연결한다.
            Vector3 start = summon.TransformPoint(0f, .22f, 0f);
            start.z = center.z;
            Vector3 delta = center - start;
            float length = delta.magnitude;
            Vector3 direction = delta.normalized;
            Vector3 end = center - direction * Mathf.Min(length * .7f, .225f * transform.lossyScale.x);
            float phase = (float)now + i * .37f;
            Vector3 normal = new(-direction.y, direction.x);
            float bend = Mathf.Min(.43f, length * .05f) * (1f - .85f * impact);
            strand.sortingOrder = _bodyRenderer.sortingOrder - 1;
            mote.sortingOrder = _bodyRenderer.sortingOrder + 1;
            for (int j = 0; j < strand.positionCount; j++)
                strand.SetPosition(j, PointOnLink((float)j / (strand.positionCount - 1)));
            if (!mote.enabled) continue;
            float travel = Mathf.Repeat(phase * .68f, 1f);
            mote.transform.position = PointOnLink(travel);
            mote.color = new Color(1f, 1f, 1f, Mathf.Sin(travel * Mathf.PI));

            Vector3 PointOnLink(float t)
            {
                float twist = Mathf.Sin(phase * 1.6f + t * 7f) + .4f * Mathf.Sin(i + t * 24f);
                return Vector3.Lerp(start, end, t) + normal * (bend * twist * 4f * t * (1f - t));
            }
        }
    }

    // 탈진과 상태 정리
    /// <summary>탈진에 들어가면 진행 중인 공격 연출을 지우고 남은 시간에 맞춰 자세를 표시한다.</summary>
    private bool UpdateExhaustion(BossSkillNetworkView.ExhaustionMotion motion, double now, Vector2 facing)
    {
        if (motion.Duration <= 0f || now >= motion.EndsAt || _bodyRenderer == null)
        {
            EndExhaustion();
            return false;
        }
        if (!_showingExhaustion)
        {
            // Host와 Client 모두 이전 공격의 예고와 포효를 첫 탈진 프레임에 정리한다.
            skillView.ClearAttackVisuals();
            _showingPhaseEntry = false;
            if (_phaseSpores != null)
                foreach (var spore in _phaseSpores) spore.enabled = false;
            if (_movementAnimator != null && _movementAnimator.isInitialized)
            {
                _movementAnimator.ResetTrigger(AttackState);
                _movementAnimator.ResetTrigger(StompState);
                _movementAnimator.ResetTrigger(RoarState);
                _movementAnimator.Play("Base Layer.Idle", 0, 0f);
            }
            ResetMovementVisual();
            _exhaustionFacing = facing;
            _showingExhaustion = _showingCombat = true;
        }

        // 첫 12장은 무릎을 꿇고 마지막 12장은 일어난다. 중간 호흡만 한 주기씩 반복한다.
        const int segmentFrames = 12;
        float progress = Mathf.Clamp01(1f - (float)(motion.EndsAt - now) / motion.Duration);
        int totalFrames = Mathf.Max(2, Mathf.RoundToInt(motion.Duration)) * segmentFrames;
        int frame = Mathf.FloorToInt(progress * totalFrames);
        if (frame >= totalFrames - segmentFrames)
            frame = ExhaustionFramesPerDirection - (totalFrames - frame);
        else if (frame >= segmentFrames)
            frame = segmentFrames + frame % segmentFrames;
        ShowCombatFrame(exhaustionFrames, ExhaustionFramesPerDirection, _exhaustionFacing,
            Mathf.Min(frame, ExhaustionFramesPerDirection - 1));
        UpdateHitCrack(frame, Time.time);
        ShowFootContacts(-.065f, .065f, Vector2.zero, frame is >= 5 and <= 31 ? .38f : .26f);
        return true;
    }

    /// <summary>탈진 자세를 해제하고 본체 표시를 복구한다.</summary>
    private void EndExhaustion()
    {
        if (!_showingExhaustion) return;
        _showingExhaustion = false;
        HideHitCrack();
        ResetMovementVisual();
    }

    /// <summary>보호막과 소환수에 연결된 선을 숨긴다.</summary>
    private void HideSummonShield()
    {
        _shieldHitAt = float.NegativeInfinity;
        summonShield.enabled = false;
        foreach (var (strand, mote) in _summonLinks)
            strand.enabled = mote.enabled = false;
    }

    /// <summary>페이즈 전환과 포자, 보호막, 탈진 연출을 정리한다.</summary>
    private void HideStatusVisuals()
    {
        ClearHitVisuals();
        _burstPhase = 0;
        if (_showingPhaseEntry) EndPhasePose();
        if (_phaseSpores != null)
            foreach (var spore in _phaseSpores) spore.enabled = false;
        if (summonShield != null && summonShield.enabled) HideSummonShield();
        EndExhaustion();
    }
}
