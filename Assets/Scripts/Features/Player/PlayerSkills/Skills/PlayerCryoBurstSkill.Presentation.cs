using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>충전 동안 바닥을 얼리고, 방출 때 얼어붙은 구역에서 결정이 솟도록 표시합니다.</summary>
public sealed partial class PlayerCryoBurstSkill
{
    private const float BurstVisualSeconds = .94f;
    private const float GatherCycleSeconds = .7f;
    private static readonly Color IceColor = new(.31f, .85f, 1f, .9f);
    private static Sprite[] _frames, _gatherFrames;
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
    private static Sprite[] BurstFrames => _frames ??= PlayerCryoArt.ReadFrames("CryoBurst");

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
        _burstCenter = WorldPoint(center);
        _projectedCenter = projectedCenter;
        _burstRadius = radius;
        _burstAt = Now;
        _burstVisible = true;
        DrawBurst(0f);
    }

    private void DrawBurst(float t)
    {
        float alpha = PlayerCryoArt.BurstOpacity(t);
        DrawGroundIce(ref _groundIce, _burstCenter, _burstRadius, alpha);
        _primary.Crystals.Raise(transform, ref _spireMaterial, _burstCenter, _burstRadius, t);
        // 방출이 끝날 때까지 타격 당시 위치를 유지합니다. 시전자가 이동해도 따라가지 않습니다.
        if (!_projectedCenter.HasValue) return;
        var center = WorldPoint(_projectedCenter.Value);
        DrawGroundIce(ref _projectedIce, center, _burstRadius, alpha);
        _projection.Crystals.Raise(transform, ref _spireMaterial, center, _burstRadius, t);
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
        internal readonly PlayerCryoArt.SpireCluster Crystals;
        private SpriteRenderer _gather;
        private LineRenderer _stream, _core;

        internal FrostView(string prefix)
        {
            _prefix = prefix;
            Crystals = new PlayerCryoArt.SpireCluster(prefix);
        }

        internal void ChargeAt(PlayerCryoBurstSkill owner, Vector3 center, float charge, bool hasMuzzle, Vector3 muzzle)
        {
            float elapsed = (float)(owner.Now - owner._startedAt);
            Vector3 focus = center + new Vector3(.2f, -.12f);
            var frames = _gatherFrames ??= PlayerCryoArt.ReadFrames("CryoGather");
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
    }

    private void DrawGroundIce(ref SpriteRenderer groundIce, Vector3 center, float radius, float opacity)
    {
        if (groundIce == null || groundIce.gameObject.scene != gameObject.scene)
        {
            if (groundIce != null) Destroy(groundIce.gameObject);
            // 플레이어의 SortingGroup 밖에서 지면과 전투 유닛 사이에 그립니다.
            var ground = new GameObject("Cryo Ground Ice");
            FieldSimulationTime.BindSpawned(ground, this);
            groundIce = PlayerCryoArt.CreateGround(ground, ref _groundMaterial);
        }
        groundIce.transform.position = center;
        PlayerCryoArt.DrawGround(groundIce, radius, Mathf.Max(MinimumRadius, _maximumRadius), opacity);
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
        _primary.Crystals.Hide();
        _projection.Crystals.Hide();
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
