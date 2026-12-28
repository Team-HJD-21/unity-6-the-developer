using System.Collections.Generic;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>대침식의 예고와 파열을 같은 격자에 그린다. 앞 파동이 가라앉는 동안 다음 예고를 겹쳐 표시한다.</summary>
internal sealed class BossRootInvasionVisual
{
    // 상수와 공통 식별자
    private const int SpreadFrames = 30;
    private const double SpreadFrameSeconds = .04d;
    private const int FissureFrames = 16;
    private const int EruptionFrames = 20;
    private const int ShockwaveFrames = 14;
    private const int FinalWave = BossRootInvasion.WaveCount - 1;
    private const float FrameSeconds = .03f;
    private const float ShakeSeconds = .2f;

    // 실행 중 참조와 상태
    private readonly Sprite[] _spread;
    private readonly Sprite[] _fissures;
    private readonly Sprite[] _roots;
    private readonly Sprite[] _finale;
    private readonly Sprite[] _shockwave;
    private readonly GameAudioCue _impactSound;
    private GameAudioManager.VoiceHandle _voice;
    private double _lastImpact = double.NegativeInfinity;
    private Camera _output, _shakingCamera;
    private Vector3 _shakeOffset;
    private int _shakeFrame = -1;
    private readonly List<SpriteRenderer> _tiles = new(82);
    private readonly LineRenderer _reference;
    private readonly float _z;
    private int _used;

    // 생성자
    /// <summary>대침식에 필요한 균열과 뿌리 프레임을 확인하고 표시 기준을 정한다.</summary>
    internal BossRootInvasionVisual(LineRenderer reference, float z, Sprite[] spread, Sprite[] fissures, Sprite[] roots,
        Sprite[] finale, Sprite[] shockwave, GameAudioCue impactSound)
    {
        _reference = reference;
        _z = z;
        // 발밑 확산은 장식이므로 누락돼도 전장 예고와 피해 판정을 유지한다.
        _spread = HasFrames(spread, SpreadFrames) ? spread : null;
        _fissures = fissures;
        _roots = roots;
        _finale = HasFrames(finale, 6 * EruptionFrames) ? finale : roots;
        _shockwave = HasFrames(shockwave, ShockwaveFrames) ? shockwave : null;
        _impactSound = impactSound;
        IsReady = HasFrames(fissures, 6 * FissureFrames) && HasFrames(roots, 6 * EruptionFrames);
    }

    internal bool IsReady { get; }

    /// <summary>프레임 수가 맞고 빠진 스프라이트가 없는지 확인한다.</summary>
    private static bool HasFrames(Sprite[] frames, int expectedCount)
    {
        if (frames == null || frames.Length != expectedCount) return false;
        foreach (var frame in frames)
            if (frame == null) return false;
        return true;
    }

    // 파동별 지면 연출
    /// <summary>시전 시각에 맞춰 발밑 확산과 파동별 예고, 파열을 함께 그린다.</summary>
    internal void Draw(BossRootInvasion cast, double now, Vector2 bossFeet)
    {
        int previous = _used;
        _used = 0;
        for (int wave = 0; wave < BossRootInvasion.WaveCount; wave++)
        {
            double start = cast.WarningAt(wave);
            double impact = cast.ImpactAt(wave);
            if (now < start || now >= impact + BossRootInvasion.FadeDuration) continue;
            DrawWave(cast, wave, (float)((now - start) / (impact - start)), (float)(now - impact));
        }
        // 첫 균열과 동시에 보스 발밑에서 시작한다. 모든 위험 칸보다 한 층 아래에 그린다.
        if (_spread != null && now >= cast.StartedAt && now < cast.StartedAt + SpreadFrames * SpreadFrameSeconds)
        {
            int frame = (int)((now - cast.StartedAt) / SpreadFrameSeconds);
            DrawTile(bossFeet, _spread[Mathf.Min(frame, SpreadFrames - 1)], 1f, -1);
        }
        double impactAt = cast.ImpactAt(FinalWave);
        float age = (float)(now - impactAt);
        if (_shockwave != null && age >= 0f && age < ShockwaveFrames * FrameSeconds)
            DrawTile(bossFeet, _shockwave[Mathf.Min((int)(age / FrameSeconds), ShockwaveFrames - 1)], 1f, 10);
        UpdateImpact(cast, impactAt, age);
        for (int i = _used; i < previous; i++)
            if (_tiles[i] != null) _tiles[i].enabled = false;
    }

    /// <summary>파동의 각 위험 칸에 같은 방향의 균열과 뿌리를 차례로 표시한다.</summary>
    private void DrawWave(BossRootInvasion cast, int wave, float progress, float age)
    {
        var roots = wave == FinalWave ? _finale : _roots;
        int frame = Mathf.Min(FissureFrames - 1, (int)(progress * FissureFrames));
        float alpha = 1f - Smooth(.31f, (float)BossRootInvasion.FadeDuration, age);
        alpha *= 1f - .27f * Smooth(.03f, .17f, age);
        if (wave < 2) alpha *= 1f - .47f * Smooth(.12f, .42f, age);

        for (int row = 0; row < BossRootInvasion.Side; row++)
        for (int column = 0; column < BossRootInvasion.Side; column++)
        {
            var tile = BossRootInvasion.GetTile(wave, column, row);
            if (tile == BossRootInvasion.Tile.Safe) continue;
            Vector2 center = cast.CellCenter(column, row);
            // 가로·세로·교차에 각각 두 가지 그림이 있다. 같은 칸의 균열과 뿌리는 같은 변형을 사용한다.
            int variant = ((int)tile - 1) * 2 + ((column + row + column / 2) & 1);
            DrawTile(center, _fissures[variant * FissureFrames + frame], alpha, wave);
            int axis = tile == BossRootInvasion.Tile.Horizontal ? column : row;
            float localAge = age - Mathf.Abs(axis - BossRootInvasion.Side / 2) * .012f;
            // 끝 프레임의 흙과 잔가지를 잠시 남긴다. 가장 늦은 칸도 0.72초 안에 사라진다.
            if (localAge < 0f || localAge >= .68f) continue;
            int rootFrame = Mathf.Min(EruptionFrames - 1, (int)(localAge / FrameSeconds));
            DrawTile(center, roots[variant * EruptionFrames + rootFrame], 1f - Smooth(.48f, .68f, localAge), 3 + row);
        }
    }

    // 마지막 파동의 충격
    /// <summary>마지막 파동이 터지는 시점에 파열음과 화면 흔들림을 처리한다.</summary>
    private void UpdateImpact(BossRootInvasion cast, double impactAt, float age)
    {
        if (!Application.isPlaying || age < 0f || age >= ShakeSeconds)
        {
            StopShake();
            return;
        }

        var manager = CameraManager.Current;
        _output = manager != null ? manager.OutputCamera : Camera.main;
        if (_output == null || (manager != null && (manager.HasOverride || manager.IsBlending ||
            (manager.ActiveTarget != null && manager.ActiveTarget.gameObject.scene != _reference.gameObject.scene)))) return;
        Vector2 listener = _output.transform.position;
        Vector2 delta = listener - cast.Center;
        if (Mathf.Max(Mathf.Abs(delta.x), Mathf.Abs(delta.y)) > BossRootInvasion.Width * .5f + BossRootInvasion.CellSize)
            return;

        // 40칸이 동시에 터져도 화면에서 가장 가까운 파열음 하나만 재생한다.
        if (_lastImpact != impactAt && age < .15f)
        {
            _lastImpact = impactAt;
            if (_impactSound != null && GameAudioManager.Current != null)
                GameAudioManager.Current.TryPlay(_impactSound, _reference, NearestRoot(cast, listener), out _voice);
        }
        if (_shakeFrame < 0)
        {
            RenderPipelineManager.beginCameraRendering += BeginShake;
            RenderPipelineManager.endCameraRendering += EndShake;
        }
        _shakeFrame = Time.frameCount;
        float fade = 1f - age / ShakeSeconds;
        float unitsPerPixel = 2f * _output.orthographicSize / Mathf.Max(1, _output.pixelHeight);
        _shakeOffset = new Vector3(2f * Mathf.Sin(age * 109f), -4f * Mathf.Cos(age * 88f), 0f)
            * (fade * fade * unitsPerPixel);
    }

    /// <summary>마지막 파동의 위험 칸 중 청취 위치에 가장 가까운 중심을 구한다.</summary>
    private static Vector2 NearestRoot(BossRootInvasion cast, Vector2 listener)
    {
        float best = float.PositiveInfinity;
        Vector2 nearest = cast.Center;
        for (int row = 0; row < BossRootInvasion.Side; row++)
        for (int column = 0; column < BossRootInvasion.Side; column++)
        {
            if (BossRootInvasion.GetTile(FinalWave, column, row) == BossRootInvasion.Tile.Safe) continue;
            Vector2 center = cast.CellCenter(column, row);
            float distance = (center - listener).sqrMagnitude;
            if (distance >= best) continue;
            best = distance;
            nearest = center;
        }
        return nearest;
    }

    // 화면 흔들림
    /// <summary>이번 프레임을 그릴 카메라에만 흔들림을 적용한다.</summary>
    private void BeginShake(ScriptableRenderContext context, Camera camera)
    {
        // 플레이어 피격과 반동이 쓰는 Transform은 건드리지 않고 이번 렌더의 기본 뷰 행렬만 이동한다.
        if (_shakeFrame != Time.frameCount || camera != _output || !camera.orthographic || _shakingCamera != null) return;
        var view = camera.worldToCameraMatrix;
        if (view != Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * camera.transform.worldToLocalMatrix) return;
        _shakingCamera = camera;
        camera.worldToCameraMatrix = Matrix4x4.Translate(_shakeOffset) * view;
    }

    /// <summary>흔들림을 적용한 카메라의 렌더링이 끝나면 시점을 복구한다.</summary>
    private void EndShake(ScriptableRenderContext context, Camera camera)
    {
        if (_shakingCamera == camera) RestoreView();
    }

    /// <summary>카메라의 뷰 행렬을 원래 상태로 되돌린다.</summary>
    private void RestoreView()
    {
        if (_shakingCamera != null) _shakingCamera.ResetWorldToCameraMatrix();
        _shakingCamera = null;
    }

    /// <summary>화면 흔들림의 렌더링 콜백을 해제하고 카메라를 복구한다.</summary>
    private void StopShake()
    {
        if (_shakeFrame < 0) return;
        RenderPipelineManager.beginCameraRendering -= BeginShake;
        RenderPipelineManager.endCameraRendering -= EndShake;
        RestoreView();
        _shakeFrame = -1;
        _output = null;
    }

    // 격자 표시와 정리
    /// <summary>지정한 구간의 진행도를 시작과 끝에서 완만하게 보간한다.</summary>
    private static float Smooth(float start, float end, float value) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, value));

    /// <summary>칸마다 렌더러를 재사용해 해당 시점의 스프라이트를 표시한다.</summary>
    private void DrawTile(Vector2 center, Sprite sprite, float alpha, int order)
    {
        if (_used == _tiles.Count)
        {
            var tile = new GameObject("Root Invasion").AddComponent<SpriteRenderer>();
            tile.transform.SetParent(_reference.transform, true);
            tile.sortingLayerID = _reference.sortingLayerID;
            _tiles.Add(tile);
        }

        var renderer = _tiles[_used++];
        renderer.transform.position = new Vector3(center.x, center.y, _z);
        renderer.sortingOrder = _reference.sortingOrder - 10 + order;
        renderer.color = new Color(1f, 1f, 1f, alpha);
        renderer.sprite = sprite;
        renderer.enabled = true;
    }

    /// <summary>대침식 표시와 파열음, 화면 흔들림을 정리한다.</summary>
    internal void Clear()
    {
        StopShake();
        _voice.Stop();
        _voice = default;
        for (int i = 0; i < _used; i++)
            if (_tiles[i] != null) _tiles[i].enabled = false;
        _used = 0;
    }
}
