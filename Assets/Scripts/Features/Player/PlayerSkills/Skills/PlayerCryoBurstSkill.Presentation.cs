using System;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>충전 동안 바닥을 얼리고, 방출 때 얼어붙은 구역에서 결정이 솟도록 표시합니다.</summary>
public sealed partial class PlayerCryoBurstSkill
{
    private const float BurstVisualSeconds = .94f;
    private const float GatherCycleSeconds = .7f;
    // CryoGroundSpread 시트의 각 프레임은 192px이며 88px가 최대 결빙 반경입니다.
    private const float GroundRadiusRatio = 88f / 96f;
    private static readonly Color IceColor = new(.31f, .85f, 1f, .9f);
    // 반경에 대한 발밑 좌표와 높이 비율입니다. 시전마다 같은 지점에서 안쪽부터 솟습니다.
    private static readonly Vector3[] Spires =
    {
        new(0, .16f, 1.12f), new(-.29f, .28f, .78f), new(.32f, .23f, .88f),
        new(-.32f, -.24f, .66f), new(.36f, -.32f, .75f), new(.02f, -.48f, .53f),
        new(-.12f, .57f, .75f), new(.52f, .52f, .6f), new(-.59f, .46f, .61f),
        new(-.64f, .12f, .82f), new(.62f, .07f, .92f), new(-.59f, -.39f, .64f),
        new(.56f, -.43f, .68f), new(-.24f, -.67f, .54f), new(.24f, -.69f, .48f),
        new(.19f, .70f, .5f), new(-.41f, .63f, .48f), new(-.78f, -.13f, .52f),
        new(.77f, -.14f, .46f)
    };
    private static Sprite[] _frames, _gatherFrames, _groundFrames;
    private static Sprite _spire;
    private Material _lineMaterial, _groundMaterial, _spireMaterial;
    private SpriteRenderer _body, _groundIce, _projectedIce, _gaugeFrame, _gaugeTrack, _gaugeFill;
    private readonly FrostView _primary = new("Cryo");
    private readonly FrostView _projection = new("Projected Cryo");
    private Vector3 _burstCenter;
    private Vector2? _projectedCenter;
    private float _burstRadius;
    private double _burstAt;
    private bool _burstVisible;

    internal static Sprite Icon => BurstFrames.Length > 5 ? BurstFrames[5] : null;
    private static Sprite[] BurstFrames => _frames ??= ReadFrames("CryoBurst");

    private static Sprite[] ReadFrames(string path)
    {
        var frames = Resources.LoadAll<Sprite>(path);
        Array.Sort(frames, (a, b) => string.CompareOrdinal(a.name, b.name));
        return frames;
    }

    private void LateUpdate()
    {
        if (IsCharging) DrawCharge();
        if (!_burstVisible) return;
        float t = (float)(Now - _burstAt) / BurstVisualSeconds;
        if (t >= 1f || _castScene != gameObject.scene.handle) { HideBurstVisual(); return; }
        DrawBurst(t);
    }

    private void StartBurstVisual(Vector2 center, float radius, Vector2? projectedCenter)
    {
        if (_spireMaterial == null && Resources.Load<Shader>("CryoSpirePalette") is Shader palette && palette.isSupported)
            _spireMaterial = new Material(palette);
        _burstCenter = WorldPoint(center);
        _projectedCenter = projectedCenter;
        _burstRadius = radius;
        _burstAt = Now;
        _burstVisible = true;
        DrawBurst(0f);
    }

    private void DrawBurst(float t)
    {
        float alpha = 1f - Mathf.SmoothStep(0f, 1f, (t - .32f) / .68f);
        DrawGroundIce(ref _groundIce, _burstCenter, _burstRadius, alpha);
        _primary.Raise(this, _burstCenter, _burstRadius, t);
        // 방출이 끝날 때까지 타격 당시 위치를 유지합니다. 시전자가 이동해도 따라가지 않습니다.
        if (!_projectedCenter.HasValue) return;
        var center = WorldPoint(_projectedCenter.Value);
        DrawGroundIce(ref _projectedIce, center, _burstRadius, alpha);
        _projection.Raise(this, center, _burstRadius, t);
    }

    private void DrawCharge()
    {
        Vector3 center = WorldPoint(Center);
        float charge = Charge;
        Vector3 muzzle = default;
        bool hasMuzzle = _weaponVisual != null && _weaponVisual.TryGetMuzzlePosition(out muzzle);
        DrawGroundIce(ref _groundIce, center, Radius(charge), .88f);
        _primary.ChargeAt(this, center, charge, hasMuzzle, muzzle);
        DrawGauge(charge);
        if (TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active)
        {
            Vector3 copy = echo.Translate(center);
            DrawGroundIce(ref _projectedIce, copy, Radius(charge), .88f);
            _projection.ChargeAt(this, copy, charge, hasMuzzle, echo.Muzzle(muzzle));
        }
        else
        {
            if (_projectedIce != null) _projectedIce.enabled = false;
            _projection.HideCharge();
        }
    }

    private void DrawGauge(float charge)
    {
        if (_gaugeFrame == null)
        {
            _body = GetComponent<SpriteRenderer>();
            _gaugeFrame = PlayerSupportArt.Part(transform, "Cryo Charge Frame", PlayerSupportArt.Pixel, 30);
            _gaugeTrack = PlayerSupportArt.Part(transform, "Cryo Charge Track", PlayerSupportArt.Pixel, 31);
            _gaugeFill = PlayerSupportArt.Part(transform, "Cryo Charge Fill", PlayerSupportArt.Pixel, 32);
            _gaugeFrame.transform.localScale = new Vector3(2.64f, .3f, 1);
            _gaugeTrack.transform.localScale = new Vector3(2.54f, .2f, 1);
            _gaugeTrack.color = new Color32(11, 30, 49, 255);
        }
        _gaugeFrame.enabled = _gaugeTrack.enabled = _gaugeFill.enabled = true;
        Vector3 head = transform.position;
        head.y = _body != null ? _body.bounds.max.y + .34f : head.y + 2.7f;
        _gaugeFrame.transform.position = _gaugeTrack.transform.position = head;
        _gaugeFill.transform.localPosition = _gaugeTrack.transform.localPosition + Vector3.left * (1.23f * (1f - charge));
        _gaugeFill.transform.localScale = new Vector3(2.46f * charge, .14f, 1);
        _gaugeFrame.color = charge >= 1 ? Color.white : IceColor;
        _gaugeFill.color = charge >= 1 ? new Color32(255, 210, 95, 255) : new Color32(65, 229, 255, 255);
    }

    // 본체와 홀로그램이 같은 프레임과 솟는 궤적을 사용하지만 렌더러와 위치는 독립적입니다.
    private sealed class FrostView
    {
        private readonly string _prefix;
        private readonly SpriteRenderer[] _crystals = new SpriteRenderer[Spires.Length];
        private SpriteRenderer _gather;
        private LineRenderer _stream, _core;

        internal FrostView(string prefix) => _prefix = prefix;

        internal void Raise(PlayerCryoBurstSkill owner, Vector3 center, float radius, float t)
        {
            if (_spire == null) _spire = Resources.Load<Sprite>("CryoSpire");
            if (_spire == null) return;
            float height = radius * .57f;
            for (int i = 0; i < Spires.Length; i++)
            {
                Vector3 item = Spires[i];
                Vector2 offset = item;
                float age = i == 0 ? t : t - offset.magnitude * .26f;
                if (age < 0) continue;
                var crystal = _crystals[i];
                if (crystal == null)
                {
                    crystal = _crystals[i] = owner.MakeSprite(i == 0 ? $"{_prefix} Burst Shards" :
                        $"{_prefix} Ice Crystal {i}", item.y > 0 ? -1 : 7);
                    if (owner._spireMaterial != null) crystal.sharedMaterial = owner._spireMaterial;
                    crystal.sprite = _spire;
                    crystal.flipX = item.x < 0;
                }
                // 밑동은 고정하고 높이만 빠르게 뻗었다가 살짝 가라앉습니다.
                float rise = 1f - Mathf.Pow(1f - Mathf.Clamp01(age / .17f), 3f);
                float settle = Mathf.SmoothStep(0f, .09f, (age - .17f) / .15f);
                float fade = 1f - Mathf.SmoothStep(0f, 1f, (age - .42f) / .34f);
                float size = height * item.z / _spire.bounds.size.y;
                crystal.transform.position = center + (Vector3)offset * radius;
                crystal.transform.localScale = new Vector3(size * (.72f + .28f * rise),
                    size * Mathf.Max(.01f, rise - settle) * (.78f + .22f * fade), 1);
                crystal.color = new Color(1, 1, 1, fade);
                crystal.enabled = fade > .01f;
            }
        }

        internal void ChargeAt(PlayerCryoBurstSkill owner, Vector3 center, float charge, bool hasMuzzle, Vector3 muzzle)
        {
            float elapsed = (float)(owner.Now - owner._startedAt);
            Vector3 focus = center + new Vector3(.2f, -.12f);
            var frames = _gatherFrames ??= ReadFrames("CryoGather");
            if (frames.Length > 0)
            {
                _gather ??= owner.MakeSprite($"{_prefix} Ground Vortex", 6);
                _gather.transform.position = focus;
                _gather.transform.localScale = Vector3.one * Mathf.Lerp(.56f, 1.3f, charge);
                _gather.sprite = FrameAt(frames, Mathf.Repeat(elapsed / GatherCycleSeconds, 1f));
                _gather.enabled = true;
            }
            if (!hasMuzzle)
            {
                if (_stream != null) _stream.enabled = _core.enabled = false;
                return;
            }
            _stream ??= owner.MakeLine($"{_prefix} Ground Spray", .26f, 7);
            _core ??= owner.MakeLine($"{_prefix} Ground Spray Core", .085f, 8);
            _stream.enabled = _core.enabled = true;
            _stream.widthMultiplier = .55f + charge * .43f + .2f * (1f + Mathf.Sin(elapsed * 43f));
            _core.startColor = Color.white;
            _core.endColor = IceColor;
            PlayerFieldLineFactory.SetLine(_stream, muzzle, focus);
            PlayerFieldLineFactory.SetLine(_core, muzzle, focus);
        }

        internal void HideCharge()
        {
            if (_stream != null) _stream.enabled = _core.enabled = false;
            if (_gather != null) _gather.enabled = false;
        }

        internal void HideBurst()
        {
            foreach (var crystal in _crystals)
                if (crystal != null) crystal.enabled = false;
        }
    }

    private void DrawGroundIce(ref SpriteRenderer groundIce, Vector3 center, float radius, float opacity)
    {
        var frames = _groundFrames ??= ReadFrames("CryoGroundSpread");
        if (frames.Length < 2) return;
        if (groundIce == null || groundIce.gameObject.scene != gameObject.scene)
        {
            if (groundIce != null) Destroy(groundIce.gameObject);
            // 플레이어의 SortingGroup 밖에서 지면과 전투 유닛 사이에 그립니다.
            var ground = new GameObject("Cryo Ground Ice");
            FieldSimulationTime.BindSpawned(ground, this);
            groundIce = ground.AddComponent<SpriteRenderer>();
            groundIce.sortingLayerName = "Territory";
            groundIce.sortingOrder = 20;
            // Territory 조명 적용 여부와 관계없이 얼음의 파란색을 표시합니다.
            if (_groundMaterial == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
                if (shader != null) _groundMaterial = new Material(shader);
            }
            if (_groundMaterial != null) groundIce.sharedMaterial = _groundMaterial;
        }
        // 프레임마다 같은 세계 좌표의 얼음판을 그려 크기만 늘린 한 장의 그림처럼 보이지 않게 합니다.
        float referenceRadius = Mathf.Max(MinimumRadius, _maximumRadius);
        int frame = Mathf.Clamp(Mathf.CeilToInt(radius / referenceRadius * (frames.Length - 1)), 1, frames.Length - 1);
        groundIce.sprite = frames[frame];
        groundIce.transform.position = center;
        float diameter = 2f * referenceRadius / GroundRadiusRatio;
        Vector3 spriteSize = groundIce.sprite.bounds.size;
        groundIce.transform.localScale = new Vector3(diameter / spriteSize.x, diameter / spriteSize.y, 1f);
        groundIce.color = new Color(1f, 1f, 1f, opacity);
        groundIce.enabled = opacity > .01f;
    }

    private static Sprite FrameAt(Sprite[] frames, float fraction) =>
        frames[Mathf.Clamp((int)(fraction * frames.Length), 0, frames.Length - 1)];

    private Vector3 WorldPoint(Vector2 point) => new(point.x, point.y, transform.position.z);

    private LineRenderer MakeLine(string effectName, float width, int order)
    {
        if (_lineMaterial == null && Shader.Find("Sprites/Default") is Shader shader)
            _lineMaterial = new Material(shader);
        var line = PlayerFieldLineFactory.Line(effectName, _lineMaterial, width, IceColor, transform);
        line.alignment = LineAlignment.TransformZ;
        line.sortingLayerName = "Entities";
        line.sortingOrder = order;
        return line;
    }

    private SpriteRenderer MakeSprite(string effectName, int order)
    {
        var effect = new GameObject(effectName);
        effect.transform.SetParent(transform, false);
        var renderer = effect.AddComponent<SpriteRenderer>();
        renderer.sortingLayerName = "Entities";
        renderer.sortingOrder = order;
        return renderer;
    }

    private void HideChargeVisual()
    {
        if (_groundIce != null) _groundIce.enabled = false;
        if (_projectedIce != null) _projectedIce.enabled = false;
        if (_gaugeFrame != null) _gaugeFrame.enabled = _gaugeTrack.enabled = _gaugeFill.enabled = false;
        _primary.HideCharge();
        _projection.HideCharge();
    }

    private void HideBurstVisual()
    {
        _burstVisible = false;
        if (_groundIce != null) _groundIce.enabled = false;
        if (_projectedIce != null) _projectedIce.enabled = false;
        _primary.HideBurst();
        _projection.HideBurst();
    }

    private void OnDestroy()
    {
        if (_groundIce != null) Destroy(_groundIce.gameObject);
        if (_projectedIce != null) Destroy(_projectedIce.gameObject);
        if (_lineMaterial != null) Destroy(_lineMaterial);
        if (_groundMaterial != null) Destroy(_groundMaterial);
        if (_spireMaterial != null) Destroy(_spireMaterial);
    }
}
