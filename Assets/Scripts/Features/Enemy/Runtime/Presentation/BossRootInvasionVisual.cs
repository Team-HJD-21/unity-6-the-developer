using System.Collections.Generic;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 보스 네트워크 뷰가 전달한 시전 정보와 필드 시각으로 뿌리 파열과 대침식을 표시합니다.
/// 두 패턴은 지면 균열과 뿌리 시트, 타일 렌더러를 공유합니다. 피해 판정은 서버의 땅구르기 능력이 담당합니다.
/// </summary>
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
    // 마지막 파동의 십자형 위험 칸에서 지면 잔상이 사라지면 그 렌더러로 떨어지는 진액을 표시합니다. 단위는 타격 후 초입니다.
    private const float SapFallStart = .36f;

    // 실행 중 참조와 상태
    private readonly Sprite[] _spread;
    private readonly Sprite[] _fissures;
    private readonly Material _ruptureWarningMaterial;
    private Material _defaultTileMaterial;
    private readonly Sprite[] _roots;
    private readonly Sprite[] _finale;
    private readonly Sprite[] _shockwave;
    private readonly Sprite _spore;
    private readonly float _sporeScale;
    private readonly GameAudioCue _impactSound;
    private GameAudioManager.VoiceHandle _voice;
    private double _lastImpact = double.NegativeInfinity;
    private Camera _output, _shakingCamera;
    private Vector3 _shakeOffset;
    private int _shakeFrame = -1;
    // 두 번째 파동의 균열과 뿌리 42개, 마지막 예고 40개가 동시에 표시됩니다.
    // 포자는 직전 파동의 잔상이 줄어든 뒤에만 그려 같은 렌더러를 재사용합니다.
    private readonly List<SpriteRenderer> _tiles = new(82);
    private readonly LineRenderer _reference;
    private readonly float _z;
    private int _used;
    // 대침식은 격자 전체에 한 번, 파열은 갈래마다 한 번 계산해 지면과 뿌리의 방향과 폭을 맞춥니다.
    private Quaternion _tileRotation;
    private Vector3 _tileScale;

    // 생성자
    /// <summary>네트워크 뷰가 등록한 대침식 시트와 본체 포자를 받아 화면에 표시할 수 있는 효과를 확인합니다.</summary>
    /// <param name="reference">지면 효과의 부모와 정렬 기준을 제공하는 돌진 예고선입니다.</param>
    /// <param name="z">지면에 표시할 월드 Z 좌표입니다.</param>
    /// <param name="spread">보스 발밑에서 퍼지는 장식용 균열입니다.</param>
    /// <param name="fissures">타격할 칸의 균열 프레임입니다.</param>
    /// <param name="roots">지면에서 솟는 뿌리의 기본 프레임입니다.</param>
    /// <param name="finale">마지막 파동의 뿌리입니다. 누락되면 기본 프레임을 사용합니다.</param>
    /// <param name="shockwave">마지막 파동의 발밑 충격파입니다.</param>
    /// <param name="impactSound">마지막 파동에 맞춰 재생할 소리입니다.</param>
    /// <param name="spore">최종보스의 감염 포자입니다. 누락되어도 위험 칸과 안전 칸은 그대로 표시합니다.</param>
    /// <param name="ruptureWarningMaterial">일반 파열에서만 사각 경계를 흙으로 바꿉니다. 없으면 원본 예고를 표시합니다.</param>
    internal BossRootInvasionVisual(LineRenderer reference, float z, Sprite[] spread, Sprite[] fissures, Sprite[] roots,
        Sprite[] finale, Sprite[] shockwave, GameAudioCue impactSound, Sprite spore,
        Material ruptureWarningMaterial)
    {
        _reference = reference;
        _z = z;
        // 발밑 확산은 장식이므로 누락돼도 전장 예고와 피해 판정을 유지한다.
        _spread = HasFrames(spread, SpreadFrames) ? spread : null;
        _fissures = fissures;
        _ruptureWarningMaterial = ruptureWarningMaterial;
        _roots = roots;
        _finale = HasFrames(finale, 6 * EruptionFrames) ? finale : roots;
        _shockwave = HasFrames(shockwave, ShockwaveFrames) ? shockwave : null;
        _impactSound = impactSound;
        // 보스의 감염 포자 시트를 공유합니다. 누락되어도 균열과 타격 시각에는 영향이 없습니다.
        _spore = spore;
        if (_spore != null) _sporeScale = .48f / Mathf.Max(.001f, _spore.bounds.size.x);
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

    // [뿌리 파열]
    /// <summary>처음부터 전체 경로를 표시하고 각 칸의 피해 시각에 맞춰 균열 위에 뿌리를 솟게 합니다.</summary>
    /// <param name="cast">서버가 시전 시 고정한 경로와 칸별 타격 시각입니다.</param>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="openingRoots">1·2페이즈에 공통으로 사용하는 세워진 뿌리 두 종류입니다. 없으면 기존 방향별 시트를 사용합니다.</param>
    internal void DrawRupture(BossRootRupture cast, double now, Sprite[] openingRoots)
    {
        int previous = _used;
        _used = 0;
        DrawRuptureBranch(cast, now, 0, openingRoots);
        if (cast.SideCount > 0)
        {
            DrawRuptureBranch(cast, now, 1, openingRoots);
            DrawRuptureBranch(cast, now, -1, openingRoots);
        }
        HideUnusedTiles(previous);
    }

    /// <summary>시전 직후부터 모든 칸을 표시하되 양옆은 서버가 정한 지연만큼 늦게 솟습니다.</summary>
    /// <param name="cast">시전 때 고정된 원점과 방향, 시작 시각입니다.</param>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="side">중앙은 0, 왼쪽은 1, 오른쪽은 -1입니다.</param>
    /// <param name="openingRoots">중앙과 양옆에서 사용할 뿌리입니다. 3페이즈에는 기본 방향별 시트를 사용합니다.</param>
    private void DrawRuptureBranch(BossRootRupture cast, double now, int side, Sprite[] openingRoots)
    {
        Vector2 direction = cast.DirectionFor(side);
        int count = cast.CountFor(side);
        if (count == 0) return;
        // 가장 가까운 가로 또는 세로 시트에서 남은 각도만 회전해 반대 방향에서도 뿌리가 뒤집히지 않게 합니다.
        float angle = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        bool joinsCenter = cast.Branching && side != 0 && _ruptureWarningMaterial != null;
        if (joinsCenter) DrawBranchJunction(cast, now, direction, angle);
        int quadrant = Mathf.RoundToInt(angle / 90f);
        // 분기점에 이어지는 쪽에는 끝단 감쇠를 적용하지 않습니다. 반대로 향한 시트에서도 바깥쪽만 흐려집니다.
        int firstEnd = joinsCenter ? -1 : 0;
        int negativeEnd = (quadrant & 2) == 0 ? firstEnd : count - 1;
        int positiveEnd = (quadrant & 2) == 0 ? count - 1 : firstEnd;
        SetTileTransform(angle - quadrant * 90f, Vector2.one * (BossRootRupture.Width / BossRootInvasion.BaseCellSize));
        for (int i = 0; i < count; i++)
        {
            // 중도 접속하거나 프레임이 늦어져도 이미 지나간 칸은 처음부터 재생하지 않습니다.
            float age = (float)(now - cast.ImpactAt(i, side != 0));
            if (age >= BossRootRupture.Recovery) continue;
            Vector2 center = cast.Center(i, direction, side != 0);
            int variant = (quadrant & 1) * 2 + (i & 1);
            float progress = Mathf.Clamp01(1f + age / BossRootRupture.Windup);
            // 후반 칸도 첫 예고부터 갈라진 흙이 보이도록 균열이 이어지는 프레임부터 시작합니다.
            int fissure = Mathf.Min(FissureFrames - 1, 5 + (int)(progress * (FissureFrames - 5)));
            float fade = 1f - Smooth(.22f, BossRootRupture.Recovery, age);
            float alpha = (.68f + .32f * progress) * fade;
            // 전용 셰이더는 RGB로 시트의 음·양 끝과 세로 여부를 받습니다. 중간 칸의 이음새는 지우지 않습니다.
            Color edges = _ruptureWarningMaterial != null
                ? new Color(i == negativeEnd ? 1f : 0f, i == positiveEnd ? 1f : 0f, quadrant & 1, alpha)
                : new Color(1f, 1f, 1f, alpha);
            DrawSprite(center, _fissures[variant * FissureFrames + fissure], edges, 0, 1f,
                material: _ruptureWarningMaterial);
            if (age < 0f) continue;

            int frame = Mathf.Min(EruptionFrames - 1, (int)(age / BossRootRupture.Recovery * EruptionFrames));
            var root = openingRoots != null && openingRoots.Length == 2 * EruptionFrames
                ? openingRoots[(i & 1) * EruptionFrames + frame] : null;
            // 새 시트에는 땅으로 들어가는 동작과 투명도가 포함됩니다. 균열은 경로를 따라 돌리되
            // 뿌리는 지면의 중심에서 화면 위로 자라도록 원래 크기와 방향을 유지합니다.
            if (root != null)
                DrawSprite(center, root, Color.white, 1, BossRootInvasion.BaseCellSize / BossRootRupture.Width, true);
            else
                DrawTile(center, _roots[variant * EruptionFrames + frame], fade, 1);
        }
    }

    /// <summary>중앙에서 갈라지는 지면을 첫 측면 칸과 같은 시트로 잇습니다. 타격 칸과 피해 시각은 그대로 유지합니다.</summary>
    /// <param name="cast">시전 때 결정한 중앙 경로와 좌우 방향입니다.</param>
    /// <param name="now">잔상을 회수할 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="direction">중앙 분기점에서 측면으로 향하는 단위 방향입니다.</param>
    /// <param name="angle">가로 균열을 해당 방향으로 회전할 각도입니다. 단위는 도입니다.</param>
    private void DrawBranchJunction(BossRootRupture cast, double now, Vector2 direction, float angle)
    {
        float age = (float)(now - cast.ImpactAt(0, true));
        if (age >= BossRootRupture.Recovery) return;

        // 대각선 첫 칸은 모서리만 중앙과 겹칩니다. 중앙에서 첫 칸 안쪽 면까지 폭이 있는 흙을 이어 줍니다.
        Vector2 junction = cast.Center(BossRootRupture.Count / 2, cast.Direction, false);
        Vector2 innerEdge = cast.Center(0, direction, true) - direction * (BossRootRupture.Width * .5f);
        float length = Vector2.Distance(junction, innerEdge);
        SetTileTransform(angle, new Vector2(length, BossRootRupture.Width * .75f) / BossRootInvasion.BaseCellSize);
        float progress = Mathf.Clamp01(1f + age / BossRootRupture.Windup);
        float alpha = (.68f + .32f * progress) * (1f - Smooth(.22f, BossRootRupture.Recovery, age));
        int frame = 5 + (int)(progress * 5f);
        DrawSprite((junction + innerEdge) * .5f, _fissures[frame], new Color(1f, 0f, 0f, alpha), 0, 1f,
            material: _ruptureWarningMaterial);
    }

    // [파동별 지면 연출]
    /// <summary>시전 시각에 맞춰 발밑 확산과 파동별 예고, 파열을 함께 그립니다.</summary>
    /// <param name="cast">서버가 확정한 전장 중심과 가로·세로 길이, 첫 균열 시각입니다.</param>
    /// <param name="now">정지와 재개를 반영한 현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="bossFeet">격자와 별개로 확산과 마지막 충격파를 표시할 보스의 발 위치입니다.</param>
    internal void Draw(BossRootInvasion cast, double now, Vector2 bossFeet)
    {
        int previous = _used;
        _used = 0;
        // 균열 원본의 한 변은 6유닛입니다. 서버의 판정 칸과 맞도록 가로와 세로를 각각 조절합니다.
        SetTileTransform(0f, cast.CellSize / BossRootInvasion.BaseCellSize);
        for (int wave = 0; wave < BossRootInvasion.WaveCount; wave++)
        {
            double start = cast.WarningAt(wave);
            double impact = cast.ImpactAt(wave);
            if (now < start || now >= impact + BossRootInvasion.FadeDuration) continue;
            DrawWave(cast, wave, (float)((now - start) / (impact - start)), (float)(now - impact));
        }
        // 보스 발밑의 확산과 충격파는 피해 판정이 없는 장식입니다. 전장 크기와 관계없이 원래 배율로 표시합니다.
        SetTileTransform(0f, Vector2.one);
        if (_spread != null && now >= cast.StartedAt && now < cast.StartedAt + SpreadFrames * SpreadFrameSeconds)
        {
            int frame = (int)((now - cast.StartedAt) / SpreadFrameSeconds);
            DrawTile(bossFeet, _spread[Mathf.Min(frame, SpreadFrames - 1)], 1f, -1);
        }
        double impactAt = cast.ImpactAt(FinalWave);
        float age = (float)(now - impactAt);
        if (_shockwave != null && age >= 0f && age < ShockwaveFrames * FrameSeconds)
        {
            // 장식용 충격파만 발밑에서 빠르게 펼친 뒤 감속합니다. 위험 칸의 위치와 크기는 바뀌지 않습니다.
            float progress = age / (ShockwaveFrames * FrameSeconds);
            int frame = Mathf.Min((int)(age / FrameSeconds), ShockwaveFrames - 1);
            float scale = 1f + .18f * progress * (2f - progress);
            Color dust = Color.Lerp(Color.white, new Color(1f, .75f, .58f, 0f), Smooth(.63f, 1f, progress));
            DrawSprite(bossFeet, _shockwave[frame], dust, 10, scale);
        }
        UpdateImpact(cast, impactAt, age);
        HideUnusedTiles(previous);
    }

    /// <summary>이번 프레임에서 줄어든 타일만 숨겨 이전 예고가 화면에 남지 않게 합니다.</summary>
    private void HideUnusedTiles(int previous)
    {
        for (int i = _used; i < previous; i++)
            if (_tiles[i] != null) _tiles[i].enabled = false;
    }

    /// <summary>서버와 동일한 격자의 위험 칸에만 균열과 뿌리를 표시합니다. 마지막 안전칸은 직전 타격 직후부터 비웁니다.</summary>
    /// <param name="cast">예고를 시작할 때 고정된 격자와 필드 시각입니다.</param>
    /// <param name="wave">첫 파동을 0으로 세는 순서입니다.</param>
    /// <param name="progress">예고 시작부터 타격까지의 진행률입니다. 타격 이후에는 1을 넘습니다.</param>
    /// <param name="age">타격 후 경과한 초입니다. 예고 중에는 음수입니다.</param>
    private void DrawWave(BossRootInvasion cast, int wave, float progress, float age)
    {
        bool final = wave == FinalWave;
        var roots = final ? _finale : _roots;
        const int middle = BossRootInvasion.Side / 2;
        float alpha = 1f - Smooth(.31f, (float)BossRootInvasion.FadeDuration, age);
        alpha *= 1f - .27f * Smooth(.03f, .17f, age);
        if (!final) alpha *= 1f - .47f * Smooth(.12f, .42f, age);
        float crossFade = final && _spore != null ? 1f - Smooth(.18f, SapFallStart, age) : 1f;
        float rootFade = final ? Smooth(.25f, .58f, age) : 0f;
        Color rootColor = Color.Lerp(Color.white, new Color(.67f, .44f, .48f), rootFade);

        for (int row = 0; row < BossRootInvasion.Side; row++)
        for (int column = 0; column < BossRootInvasion.Side; column++)
        {
            var tile = BossRootInvasion.GetTile(wave, column, row);
            if (tile == BossRootInvasion.Tile.Safe) continue;
            Vector2 center = cast.CellCenter(column, row);
            // 직전 파동의 타격은 보여 주되, 다음 안전칸의 잔상만 빨리 지워 이동할 위치를 드러냅니다.
            float visibility = wave == FinalWave - 1 && age >= 0f &&
                BossRootInvasion.GetTile(FinalWave, column, row) == BossRootInvasion.Tile.Safe
                ? 1f - Smooth(.06f, .2f, age) : 1f;
            if (visibility <= 0f) continue;
            // 가로·세로·교차에 각각 두 가지 그림이 있습니다. 같은 칸의 균열과 뿌리는 같은 변형을 사용합니다.
            int variant = ((int)tile - 1) * 2 + ((column + row + column / 2) & 1);
            int axis = tile == BossRootInvasion.Tile.Horizontal ? column : row;
            int distance = Mathf.Abs(axis - middle);

            // 경계는 첫 프레임부터 전부 표시합니다. 균열만 처음 두 파동에서는 양끝으로, 마지막에는 바깥에서
            // 안으로 번집니다. 예고 후반 30%는 모든 칸이 같은 프레임에서 수액을 두 번 밝히고 동시에 터집니다.
            int delaySteps = final ? middle - Mathf.Max(Mathf.Abs(column - middle), Mathf.Abs(row - middle)) : distance;
            float growth = progress < .7f ? .7f * Mathf.InverseLerp(.05f * delaySteps, .7f, progress) : progress;
            int frame = Mathf.Min(FissureFrames - 1, (int)(growth * FissureFrames));
            Color crack = Color.Lerp(new Color(.9f, .61f, .62f), Color.white, Smooth(0f, .42f, growth));
            bool cross = tile == BossRootInvasion.Tile.Cross;
            crack.a = alpha * visibility * (cross ? crossFade : 1f);
            if (crack.a > 0f) DrawSprite(center, _fissures[variant * FissureFrames + frame], crack, wave, 1f);

            // 앞선 두 파동의 교차점은 안전 칸입니다. 십자형 위험 칸에서만 균열을 진액 한 방울로 대체합니다.
            if (final && _spore != null && ((age < 0f && age > -.6f) || (cross && age >= SapFallStart)))
                DrawFissureSpore(center, row * BossRootInvasion.Side + column, age);

            float localAge = age - distance * .012f;
            if (localAge < 0f || localAge >= .68f) continue;
            int rootFrame = final ? FinaleFrame(localAge) : Mathf.Min(EruptionFrames - 1, (int)(localAge / FrameSeconds));
            rootColor.a = visibility * (1f - Smooth(.48f, .68f, localAge));
            DrawSprite(center, roots[variant * EruptionFrames + rootFrame], rootColor, 3 + row, 1f);
        }
    }

    /// <summary>마지막 파동의 거대한 뿌리가 높이 솟는 자세에 시간을 더 배분합니다.</summary>
    /// <param name="age">해당 칸에서 뿌리가 솟기 시작한 후 경과한 초입니다.</param>
    /// <returns>0.12초에 정점에 도달해 0.32초까지 버틴 뒤 기존 시각에 잔해만 남기는 시트 번호입니다.</returns>
    private static int FinaleFrame(float age)
    {
        if (age < .12f) return (int)(7f * age / .12f);
        if (age < .32f) return 7 + (int)(4f * (age - .12f) / .20f);
        return Mathf.Min(EruptionFrames - 1, 11 + (int)((age - .32f) / FrameSeconds));
    }

    /// <summary>마지막 타격 직전에는 위험 칸의 포자를 균열로 끌어당기고, 뿌리가 가라앉을 때 십자형 위험 칸에만 진액을 흩뿌립니다.</summary>
    /// <param name="center">위험 칸의 중심입니다. 포자와 진액은 이 칸의 경계를 넘지 않습니다.</param>
    /// <param name="index">시작 시각과 방향을 화면마다 동일하게 분산하는 격자 순서입니다.</param>
    /// <param name="age">타격 후 경과한 초입니다. 예고 중에는 음수입니다.</param>
    private void DrawFissureSpore(Vector2 center, int index, float age)
    {
        float variation = (index * 7 % 13) / 12f;
        float side = index % 3 == 0 ? -1f : 1f;
        float scale = _sporeScale * (.8f + .4f * variation);
        if (age >= SapFallStart)
        {
            float t = Mathf.InverseLerp(SapFallStart + .06f * variation, (float)BossRootInvasion.FadeDuration, age);
            if (t <= 0f) return;
            Vector2 fall = new(side * (.4f + 1.8f * t), 1f + .5f * variation + t * (2.6f - 4.9f * t));
            Color sap = new Color32(143, 37, 30, 255);
            sap.a = Smooth(0f, .12f, t) * (1f - Smooth(.58f, 1f, t));
            DrawSprite(center + fall, _spore, sap, 10, scale * (1f - .5f * t));
            return;
        }

        float progress = 1f + age / (.38f + .22f * variation);
        if (progress <= 0f) return;
        Vector2 offset = new(side * (.26f + variation + .55f * progress),
            progress * (2.6f + variation - 1.5f * progress));
        float pull = Smooth(-.18f, 0f, age);
        Color color = Color.Lerp(new Color32(166, 36, 48, 255), new Color32(255, 159, 78, 255), pull);
        color.a = Smooth(0f, .12f, progress) * (1f - Smooth(-.07f, 0f, age));
        DrawSprite(center + offset * (1f - pull), _spore, color, 3, scale);
    }

    // [마지막 파동의 충격]
    /// <summary>마지막 파동이 터지는 시점에 파열음과 화면 흔들림을 처리합니다.</summary>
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
        Vector2 range = cast.Size * .5f + cast.CellSize;
        if (Mathf.Abs(delta.x) > range.x || Mathf.Abs(delta.y) > range.y)
            return;

        // 40칸이 동시에 터져도 화면에서 가장 가까운 파열음 하나만 재생합니다.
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

    /// <summary>마지막 파동의 위험 칸 중 청취 위치에 가장 가까운 중심을 구합니다.</summary>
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

    // [격자 표시와 정리]
    /// <summary>지정한 구간의 진행도를 시작과 끝에서 완만하게 보간합니다.</summary>
    private static float Smooth(float start, float end, float value) =>
        Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, value));

    /// <summary>보스의 크기를 상쇄하고 파열 경로 또는 대침식 격자의 판정 범위에 맞춰 표시 배율을 정합니다.</summary>
    /// <param name="angle">시트의 기본 방향에서 추가로 회전할 각도입니다. 단위는 도입니다.</param>
    /// <param name="scale">원본 균열 한 칸에 대한 월드 가로·세로 길이의 비율입니다.</param>
    private void SetTileTransform(float angle, Vector2 scale)
    {
        _tileRotation = Quaternion.Euler(0f, 0f, angle);
        Vector3 parent = _reference.transform.lossyScale;
        _tileScale = new Vector3(scale.x / Mathf.Max(.0001f, Mathf.Abs(parent.x)),
            scale.y / Mathf.Max(.0001f, Mathf.Abs(parent.y)), 1f);
    }

    /// <summary>한 칸의 균열 또는 뿌리 렌더러를 재사용하고 현재 시각에 맞는 프레임을 표시합니다.</summary>
    private void DrawTile(Vector2 center, Sprite sprite, float alpha, int order) =>
        DrawSprite(center, sprite, new Color(1f, 1f, 1f, alpha), order, 1f);

    /// <summary>균열과 뿌리, 포자 사이에서 렌더러를 돌려 쓸 때 이전 색상과 배율까지 덮어씁니다.</summary>
    /// <param name="center">그림의 중심을 놓을 월드 좌표입니다.</param>
    /// <param name="sprite">필드 시각으로 고른 프레임 또는 포자입니다.</param>
    /// <param name="color">투명도를 포함한 표시 색상입니다.</param>
    /// <param name="order">지면 기준의 상대 그리기 순서입니다.</param>
    /// <param name="scale">현재 갈래 또는 격자의 배율에 곱할 값입니다.</param>
    /// <param name="upright">경로 각도와 관계없이 위로 자라는 뿌리라면 true입니다.</param>
    /// <param name="material">일반 파열의 균열만 전용 머티리얼을 사용합니다. 그 외에는 기본 머티리얼로 복원합니다.</param>
    private void DrawSprite(Vector2 center, Sprite sprite, Color color, int order, float scale, bool upright = false,
        Material material = null)
    {
        if (_used == _tiles.Count)
        {
            var tile = new GameObject("Root Invasion").AddComponent<SpriteRenderer>();
            tile.transform.SetParent(_reference.transform, true);
            tile.sortingLayerID = _reference.sortingLayerID;
            if (_tiles.Count == 0) _defaultTileMaterial = tile.sharedMaterial;
            _tiles.Add(tile);
        }

        var renderer = _tiles[_used++];
        var selected = material != null ? material : _defaultTileMaterial;
        if (renderer.sharedMaterial != selected) renderer.sharedMaterial = selected;
        renderer.transform.SetPositionAndRotation(new Vector3(center.x, center.y, _z), upright ? Quaternion.identity : _tileRotation);
        renderer.transform.localScale = _tileScale * scale;
        renderer.sortingOrder = _reference.sortingOrder - 10 + order;
        renderer.color = color;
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
