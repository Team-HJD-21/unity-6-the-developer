using UnityEngine;

// 보호막과 탈진 상태에 따라 본체 피격과 균열, 진액을 표시한다.
public sealed partial class Stage1BossController
{
    private float _shieldHitAt = float.NegativeInfinity;
    private float _crackHitAt = float.NegativeInfinity;
    private float _crackBrightness;

    // Inspector 설정과 제작 참조
    [SerializeField] private SpriteRenderer hitCrack;
    [SerializeField] private Sprite[] sapSprites;

    [Header("피격 나무껍질과 탈진 수액")]
    [SerializeField] private Color32 lightBarkColor = new Color32(199, 148, 100, 255);
    [SerializeField] private Color32 darkBarkColor = new Color32(145, 99, 80, 255);
    [SerializeField, Min(.001f)] private float sapHoldSeconds = .045f;
    [SerializeField, Min(.001f)] private float sapSpreadSeconds = .055f;
    [SerializeField] private Color sapColor = new Color(1f, .82f, .6f, 1f);

    // 실행 중 참조와 상태
    private bool _sapPending;
    private float _nextSapAt;
    private int _hitSequence;
    // 연속 피격 두 묶음과 보호막이 깨질 때의 파편 6개를 함께 표시한다.
    private readonly HitFragment[] _hitFragments = new HitFragment[12];
    private int _nextFragment;

    /// <summary>피격 파편이나 진액 한 방울의 시작 위치와 움직임, 수명을 보관한다.</summary>
    private struct HitFragment
    {
        public SpriteRenderer Renderer;
        public Vector3 Origin;
        public Vector2 Velocity;
        public float StartedAt;
        public float Lifetime;
        public float SapTravelDistance;
    }

    // 외부 호출과 상태 변경
    /// <summary>서버와 클라이언트에서 각각 확인한 보호와 탈진 상태에 맞춰 피격 연출을 시작한다.</summary>
    internal void PlayHitVisual(EnemyHitDeathVisual.BodyReaction reaction)
    {
        if (_bodyVisual == null || _bodyRenderer == null || skillView == null) return;
        bool shielded = skillView.IsServer ? damageRule.IsProtectedBySummons : skillView.ProtectionCount > 0;
        bool exposed = skillView.IsServer ? damageRule.IsExposed : skillView.IsExposed;
        int phase = skillView.IsServer ? Phase : skillView.CurrentPhaseEntry.Phase;
        PlayBodyImpact(reaction, shielded, exposed, phase);
    }

    // 내부 처리
    /// <summary>보호막과 약점 노출 여부에 따라 피격 동작과 점멸 강도, 파편을 정한다.</summary>
    private void PlayBodyImpact(EnemyHitDeathVisual.BodyReaction reaction, bool shielded, bool exposed, int phase)
    {
        if (shielded) reaction = EnemyHitDeathVisual.BodyReaction.None;
        else if (exposed && reaction != EnemyHitDeathVisual.BodyReaction.None)
            reaction = EnemyHitDeathVisual.BodyReaction.LeanOnly;
        if (!_bodyVisual.PlayHitFlash(reaction, shielded ? .42f : exposed ? 1.45f : 1f)) return;

        float now = Time.time;
        int seed = unchecked(++_hitSequence * 37);
        float side = SporeVariation(seed) < .5f ? -1f : 1f;
        if (exposed)
        {
            _crackHitAt = now;
            _crackBrightness = shielded ? .42f : 1f;
            _sapPending = !shielded && now >= _nextSapAt;
        }
        if (shielded)
        {
            _shieldHitAt = now;
            EmitHitFragments(GetBodyVisualPosition(new Vector3(side * .225f, .214f, 0f)), side, seed, now,
                blightSporeColors, 3);
            return;
        }
        if (exposed) return;

        // 128픽셀 시트에 포함된 투명 여백을 제외한 몸통 양옆에서 튀긴다.
        Vector3 origin = transform.TransformPoint(side * .135f, .15f + .12f * SporeVariation(seed + 1), 0f);
        if (PrepareDebris())
        {
            int count = 3 + Mathf.FloorToInt(3f * SporeVariation(seed + 2));
            for (int i = 0; i < count; i++)
            {
                float spread = SporeVariation(seed + 3 + i);
                _movementDebris.Emit(new ParticleSystem.EmitParams
                {
                    position = origin,
                    velocity = new Vector3(side * (3.8f + 4f * spread), 1.4f + 1.5f * i),
                    startLifetime = .22f + .1f * spread,
                    startSize = .34f + .22f * spread,
                    angularVelocity = side * (240f + spread * 420f),
                    startColor = i % 2 == 0 ? lightBarkColor : darkBarkColor
                }, 1);
            }
        }
        if (phase >= 2)
            EmitHitFragments(origin, side, seed, now, phase == 2 ? decaySporeColors : blightSporeColors,
                phase == 2 ? 2 : 3);
    }

    /// <summary>파편 렌더러를 순환 사용하고 시작 위치와 시각을 지정한다.</summary>
    private ref HitFragment BeginFragment(Vector3 origin, float now, Sprite sprite)
    {
        ref HitFragment fragment = ref _hitFragments[_nextFragment];
        _nextFragment = (_nextFragment + 1) % _hitFragments.Length;
        fragment.Origin = origin;
        fragment.StartedAt = now;
        fragment.SapTravelDistance = 0f;
        if (fragment.Renderer == null)
        {
            fragment.Renderer = Instantiate(infectionSporePrefab, transform, false);
            fragment.Renderer.name = "Treant Hit Fragment";
        }
        var renderer = fragment.Renderer;
        renderer.sprite = sprite;
        renderer.enabled = true;
        renderer.sortingOrder = _bodyRenderer.sortingOrder + 3;
        renderer.transform.SetPositionAndRotation(origin, Quaternion.identity);
        return ref fragment;
    }

    /// <summary>피격 또는 포효 위치에서 방향과 속도가 다른 파편을 뿌립니다. 포효는 작은 진액 알갱이를 지정하고 피격은 기본 포자를 사용합니다.</summary>
    private void EmitHitFragments(Vector3 origin, float side, int seed, float now, Color32[] colors, int count, Sprite sprite = null)
    {
        for (int i = 0; i < count; i++)
        {
            ref HitFragment fragment = ref BeginFragment(origin, now, sprite != null ? sprite : infectionSporePrefab.sprite);
            float speed = SporeVariation(seed + 10 + i);
            fragment.Lifetime = .22f + speed * .10f;
            fragment.Velocity = new Vector2(side * (4f + 5f * speed), 1.5f + 1.7f * i);
            fragment.Renderer.color = SporeColor(colors, i);
            fragment.Renderer.transform.localScale = Vector3.one * (.5f + .24f * speed);
        }
    }

    // 진액 연출

    /// <summary>탈진 중 피격으로 생긴 균열에서 진액 한 방울을 떨어뜨린다.</summary>
    private void EmitSapDrop(float now)
    {
        // 연사 중에도 균열 점멸과 별개로 가끔 한 방울만 떨어진다.
        _nextSapAt = now + .68f + .18f * SporeVariation(_hitSequence);
        float x = .026f * (SporeVariation(_hitSequence + 1) - .5f);
        Vector3 origin = transform.TransformPoint(CrackCenter() + new Vector3(x, -.026f));
        ref HitFragment drop = ref BeginFragment(origin, now, sapSprites[1]);
        drop.SapTravelDistance = origin.y - transform.TransformPoint(0f, -.008f, 0f).y;
        drop.Lifetime = sapHoldSeconds + Mathf.Sqrt(drop.SapTravelDistance / 66f) + sapSpreadSeconds;
        UpdateSapDrop(drop, 0f);
    }

    /// <summary>진액이 몸에 맺혔다가 떨어지는 동안 위치와 크기를 갱신한다.</summary>
    private void UpdateSapDrop(in HitFragment drop, float age)
    {
        float landing = drop.Lifetime - sapSpreadSeconds;
        float fall = Mathf.InverseLerp(sapHoldSeconds, landing, age);
        float spread = Mathf.InverseLerp(landing, drop.Lifetime, age);
        var renderer = drop.Renderer;
        renderer.sprite = age >= landing ? sapSprites[0] : fall > 0f && fall < .35f ? sapSprites[2] : sapSprites[1];
        renderer.transform.position = drop.Origin + Vector3.down * (drop.SapTravelDistance * fall * fall);
        float size = Mathf.Lerp(.32f, .54f, age / sapHoldSeconds);
        renderer.transform.localScale = age >= landing
            ? new Vector3(size * (1f + spread * .65f), size * (1f - spread), 1f)
            : Vector3.one * size;
        var tint = sapColor;
        tint.a *= 1f - spread;
        renderer.color = tint;
    }

    // 파편과 균열 갱신
    /// <summary>피격 파편과 진액의 움직임을 갱신하고 수명이 끝난 파편을 숨긴다.</summary>
    private void UpdateHitFragments(float now)
    {
        foreach (var fragment in _hitFragments)
        {
            var renderer = fragment.Renderer;
            if (renderer == null || !renderer.enabled) continue;
            float age = now - fragment.StartedAt;
            float progress = age / fragment.Lifetime;
            if (progress >= 1f)
            {
                renderer.enabled = false;
                continue;
            }
            if (fragment.SapTravelDistance > 0f)
            {
                UpdateSapDrop(fragment, age);
                continue;
            }
            Vector2 travel = fragment.Velocity * age + Vector2.down * (22f * age * age);
            renderer.transform.SetPositionAndRotation(fragment.Origin + (Vector3)travel,
                Quaternion.Euler(0f, 0f, -fragment.Velocity.x * age * 90f));
            Color tint = renderer.color;
            tint.a = Mathf.Clamp01((1f - progress) * 3f);
            renderer.color = tint;
        }
    }

    /// <summary>현재 본체에서 균열을 표시할 중심을 구한다.</summary>
    private Vector3 CrackCenter()
    {
        if (_exhaustionFacing.x != 0f)
            return new Vector3(-Mathf.Sign(_exhaustionFacing.x) * .035f, .105f);
        return _exhaustionFacing.y > 0f ? new Vector3(.015f, .125f) : new Vector3(0f, .105f);
    }

    /// <summary>탈진 중 피격 시각에 맞춰 균열의 밝기와 위치를 갱신한다.</summary>
    private void UpdateHitCrack(int frame, float now)
    {
        if (hitCrack == null) return;
        float strength = Mathf.Clamp01(1f - (now - _crackHitAt) / .17f);
        hitCrack.enabled = strength > 0f && frame is >= 7 and <= 29;
        if (!hitCrack.enabled) return;
        hitCrack.transform.localPosition = CrackCenter();
        hitCrack.flipX = _exhaustionFacing.x > 0f;
        hitCrack.sortingOrder = _bodyRenderer.sortingOrder + 2;
        hitCrack.color = new Color(1f, 1f, 1f, _crackBrightness * strength);
        if (_sapPending)
        {
            _sapPending = false;
            EmitSapDrop(now);
        }
    }

    /// <summary>몸통 균열 표시를 해제한다.</summary>
    private void HideHitCrack()
    {
        _sapPending = false;
        _nextSapAt = 0f;
        _crackHitAt = float.NegativeInfinity;
        if (hitCrack != null) hitCrack.enabled = false;
    }

    /// <summary>보호막 피격과 균열, 남아 있는 파편을 모두 정리한다.</summary>
    private void ClearHitVisuals()
    {
        HideHitCrack();
        _shieldHitAt = float.NegativeInfinity;
        foreach (var fragment in _hitFragments)
            if (fragment.Renderer != null) fragment.Renderer.enabled = false;
    }
}
