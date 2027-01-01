using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

// 최종보스가 LateUpdate에서 서버의 진입 방향과 필드 시각으로 각성 자세와 앞뒤 효과를 맞추고, 이후 감염과 소환수 상태를 표시합니다.
// 3페이즈에는 본체 프레임에 그린 감염핵을 같은 픽셀에 표시하고 필드 시각에 따라 발광 강도만 바꿉니다.
// 탈진이나 사망이 시작되면 진행 중인 포효 효과부터 정리해 공격 연출이 남지 않도록 합니다.
public sealed partial class Stage1BossController
{
    private readonly List<(LineRenderer strand, SpriteRenderer mote)> _summonLinks = new();
    private const int ExhaustionFramesPerDirection = 36;

    // Inspector 설정과 제작 참조
    [SerializeField] private SpriteRenderer summonShield;
    [SerializeField] private LineRenderer summonLinkPrefab;
    [SerializeField] private SpriteRenderer infectionSporePrefab;
    private Vector3? _shieldRestPosition;
    private int _lastRoarSporeFrame = -1;

    /// <summary>소환 포효 클립이 방출 자세에 닿으면 양 어깨에서 감염 포자가 옆으로 튑니다. 방향 클립이 섞이는 프레임에도 한 번만 표시합니다.</summary>
    public void PlaySummonRoarSpores()
    {
        if (!isActiveAndEnabled || skillView == null || !skillView.IsSpawned || enemyHealth == null || enemyHealth.IsDead ||
            skillView.IsExposed || skillView.CurrentPhaseEntry.IsAwakening || _bodyRenderer == null ||
            infectionSporePrefab == null || _lastRoarSporeFrame == Time.frameCount) return;

        _lastRoarSporeFrame = Time.frameCount;
        var colors = skillView.CurrentPhaseEntry.Phase >= 3 ? blightSporeColors : decaySporeColors;
        var spore = sapSprites is { Length: > 1 } ? sapSprites[1] : null;
        EmitHitFragments(GetBodyVisualPosition(new Vector3(-.15f, .30f)), -1f, 17, Time.time, colors, 2, spore);
        EmitHitFragments(GetBodyVisualPosition(new Vector3(.15f, .29f)), 1f, 29, Time.time, colors, 3, spore);
    }


    // [냉각 서리]
    /// <summary>본체와 같은 크기와 프레임 배치를 사용하며 흰색 픽셀이 화면에 드러난 양팔을 가리킵니다.</summary>
    [System.Serializable]
    private struct CryoArmMask
    {
        public Texture2D body;
        public Texture2D arms;
    }

    [SerializeField] private CryoArmMask[] cryoArmMasks;
    private static readonly int UseCryoArmMaskId = Shader.PropertyToID("_UseCryoArmMask");
    private static readonly int CryoArmMaskId = Shader.PropertyToID("_CryoArmMask");
    private Texture2D _cryoArmSource;

    /// <summary>본체 자세가 결정된 뒤 시트가 바뀌었을 때만 양팔 마스크를 연결합니다. 등록되지 않은 시트에는 공통 서리를 적용합니다.</summary>
    private void UpdateCryoArmMask()
    {
        if (_bodyRenderer == null) return;
        var sprite = _bodyRenderer.sprite;
        var source = sprite != null && !sprite.packed ? sprite.texture : null;
        if (_cryoArmSource == source) return;
        _cryoArmSource = source;

        Texture2D mask = null;
        if (source != null && cryoArmMasks != null)
        {
            foreach (var sheet in cryoArmMasks)
            {
                if (sheet.body != source || sheet.arms == null) continue;
                mask = sheet.arms;
                break;
            }
        }

        _bodyProperties ??= new MaterialPropertyBlock();
        _bodyRenderer.GetPropertyBlock(_bodyProperties);
        _bodyProperties.SetFloat(UseCryoArmMaskId, mask != null ? 1f : 0f);
        _bodyProperties.SetTexture(CryoArmMaskId, mask != null ? mask : Texture2D.blackTexture);
        _bodyRenderer.SetPropertyBlock(_bodyProperties);
    }

    /// <summary>본체 시트에서 각 자세의 투명 여백을 제외한 사각형을 왼쪽 위 칸부터 행 순서로 저장합니다.</summary>
    [System.Serializable]
    private struct BodySheet
    {
        public Texture2D texture;
        // 칸의 왼쪽 아래에서 잰 X, Y, 너비, 높이를 픽셀 단위로 각 1바이트에 저장합니다.
        public byte[] bounds;
    }

    [SerializeField, HideInInspector] private BodySheet[] bodySheets;

    /// <summary>전투 자세를 바꿀 때 미리 구한 몸체 영역을 셰이더의 텍스처 좌표로 변환합니다.</summary>
    /// <param name="sprite">이번 프레임에 본체 렌더러가 표시할 스프라이트입니다.</param>
    /// <returns>몸체의 최소·최대 UV입니다. 패킹되었거나 자료가 없는 자세는 영벡터를 반환해 공통 계산을 사용합니다.</returns>
    private Vector4 GetBodyUv(Sprite sprite)
    {
        if (bodySheets == null || sprite.packed) return Vector4.zero;
        var texture = sprite.texture;
        foreach (var sheet in bodySheets)
        {
            if (sheet.texture != texture) continue;
            var rect = sprite.rect;
            int offset = FrameIndex(texture, rect) * 4;
            var pixels = sheet.bounds;
            if (pixels == null || offset < 0 || offset + 3 >= pixels.Length ||
                pixels[offset + 2] == 0 || pixels[offset + 3] == 0) break;
            float x = rect.x + pixels[offset];
            float y = rect.y + pixels[offset + 1];
            return new Vector4(x / texture.width, y / texture.height,
                (x + pixels[offset + 2]) / texture.width, (y + pixels[offset + 3]) / texture.height);
        }
        return Vector4.zero;
    }

    /// <summary>감염핵과 냉각 효과가 같은 자세를 참조하도록 Unity 좌표를 시트의 행 순서로 바꿉니다.</summary>
    /// <param name="texture">동일한 크기의 칸으로 구성한 본체 시트입니다.</param>
    /// <param name="rect">왼쪽 아래 기준의 프레임 영역입니다. 단위는 픽셀입니다.</param>
    /// <returns>왼쪽 위 칸이 0인 프레임 번호입니다.</returns>
    private static int FrameIndex(Texture2D texture, Rect rect)
    {
        int columns = Mathf.RoundToInt(texture.width / rect.width);
        int row = Mathf.RoundToInt((texture.height - rect.yMax) / rect.height);
        return row * columns + Mathf.RoundToInt(rect.x / rect.width);
    }

#if UNITY_EDITOR
    /// <summary>본체 시트를 교체한 뒤 컴포넌트 메뉴에서 실행합니다. 원본 PNG만 읽어 게임의 텍스처 읽기 설정을 유지합니다.</summary>
    [ContextMenu("냉각 효과/몸체 영역 다시 계산")]
    private void BakeBodyBounds()
    {
        var sheets = new List<BodySheet>();
        // 전투 자세의 각 시트는 동일한 크기의 칸으로 구성됩니다. 지면과 전면의 별도 효과는 제외합니다.
        foreach (var sprite in new[] { breathFrames[0], strideFrames[0], stompFrames[0], leapFrames[0], chargeFrames[0],
                     cleaveFrames[0].body, backswingFrames[0].body, slamFrames[0].body, rootInvasionFrames[0],
                     exhaustionFrames[0], phase2Awakening.body[0], phase3Awakening.body[0] })
        {
            var source = sprite.texture;
            var image = new Texture2D(2, 2);
            try
            {
                string path = UnityEditor.AssetDatabase.GetAssetPath(sprite);
                if (!image.LoadImage(System.IO.File.ReadAllBytes(path)) ||
                    image.width != source.width || image.height != source.height)
                    throw new System.IO.InvalidDataException($"원본과 가져온 본체 시트의 크기를 확인해 주세요. {path}");

                int w = Mathf.RoundToInt(sprite.rect.width), h = Mathf.RoundToInt(sprite.rect.height);
                if (w > byte.MaxValue || h > byte.MaxValue || image.width % w != 0 || image.height % h != 0)
                    throw new System.IO.InvalidDataException($"본체 시트의 칸 크기를 확인해 주세요. {path}");
                var pixels = image.GetPixels32();
                var bounds = new byte[4 * (image.width / w) * (image.height / h)];
                for (int y = 0; y < image.height; y += h)
                for (int x = 0; x < image.width; x += w)
                {
                    int left = w, right = 0, bottom = h, top = 0;
                    for (int v = 0; v < h; v++)
                    for (int u = 0; u < w; u++)
                    {
                        if (pixels[(y + v) * image.width + x + u].a == 0) continue;
                        left = Mathf.Min(left, u);
                        bottom = Mathf.Min(bottom, v);
                        right = Mathf.Max(right, u + 1);
                        top = Mathf.Max(top, v + 1);
                    }
                    if (top == 0) continue;
                    int i = FrameIndex(source, new Rect(x, y, w, h)) * 4;
                    bounds[i] = (byte)left;
                    bounds[i + 1] = (byte)bottom;
                    bounds[i + 2] = (byte)(right - left);
                    bounds[i + 3] = (byte)(top - bottom);
                }
                sheets.Add(new BodySheet { texture = source, bounds = bounds });
            }
            finally { DestroyImmediate(image); }
        }
        // 모든 시트를 읽은 뒤 한 번만 교체합니다. 실패하면 이전 프리팹 데이터를 유지합니다.
        UnityEditor.Undo.RecordObject(this, "냉각 효과 몸체 영역 갱신");
        bodySheets = sheets.ToArray();
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif

    // [3페이즈 감염핵]
    /// <summary>본체 시트의 왼쪽 위부터 행 순서로 저장한 감염핵과 발광 마스크의 시작 칸을 지정합니다.</summary>
    [System.Serializable]
    private struct BlightSheet
    {
        [Tooltip("현재 자세를 식별하는 원본 스프라이트 시트입니다.")]
        public Texture2D source;
        [Tooltip("감염핵 시트에 저장한 첫 프레임 번호입니다. 가려진 프레임도 빈칸으로 유지합니다.")]
        public int firstFrame;
        [Tooltip("박동의 밝기 배율입니다. 탈진 시트에서만 평상시보다 약하게 박동합니다.")]
        public float glowScale;
        [Tooltip("박동에 더할 발광 강도입니다. 대침식 시전 중에는 빛이 더 오래 남습니다.")]
        public float glowBoost;
    }

    [SerializeField] private Material blightMaterial;
    [SerializeField] private BlightSheet[] blightSheets;
    private const int BlightTileSize = 32;
    private const int BlightColumns = 32;
    private static readonly int BlightRegionId = Shader.PropertyToID("_BlightRegion");
    private static readonly int BlightTileId = Shader.PropertyToID("_BlightTile");
    private MaterialPropertyBlock _bodyProperties;
    private Material _originalBodyMaterial;
    private Sprite _blightSprite;
    private BlightSheet _blightSheet;
    private Vector4 _blightRegion;
    private Vector4 _blightTile;

    /// <summary>페이즈별 본체와 효과를 분리합니다. 진입 자세만 방향별로 두고 정면 동작과 효과는 공유합니다.</summary>
    [System.Serializable]
    private struct AwakeningFrames
    {
        [Tooltip("아래, 왼쪽, 오른쪽, 위로 시작하는 자세를 각각 21장씩 놓고 공통 정면 동작을 이어 붙입니다.")]
        public Sprite[] body;
        [Tooltip("각성 시작부터 본체 뒤에 표시할 효과입니다. 효과가 없는 칸은 비워 둡니다.")]
        public Sprite[] back;
        [Tooltip("앞을 덮는 흙먼지와 포자입니다. 후면 효과와 같은 순서로 연결합니다.")]
        public Sprite[] front;
    }

    [SerializeField] private AwakeningFrames phase2Awakening;
    [SerializeField] private AwakeningFrames phase3Awakening;

    /// <summary>대침식에서 위험한 지면에 표시할 포자를 본체의 감염 연출과 공유합니다.</summary>
    internal Sprite RootSporeSprite => infectionSporePrefab == null ? null : infectionSporePrefab.sprite;

    [SerializeField, ColorUsage(false)] private Color32[] decaySporeColors;
    [SerializeField, ColorUsage(false)] private Color32[] blightSporeColors;

    // 실행 중 참조와 상태
    private bool _showingExhaustion;
    private Vector2 _exhaustionFacing;
    private const int FinalWaveSporeCount = 21;
    private SpriteRenderer[] _phaseSpores;
    // 직전 색 강도를 보관해 평상시와 대기 중에는 같은 셰이더 값을 반복해서 쓰지 않습니다.
    private float _phaseTint;
    private bool _showingPhaseEntry;

    // [페이즈 전환과 감염 포자]
    /// <summary>페이즈에 맞는 포자 색을 고르고 색상 목록이 비어 있으면 프리팹의 색을 사용합니다.</summary>
    private Color SporeColor(Color32[] palette, int index) =>
        palette is { Length: > 0 } ? (Color)palette[index % palette.Length] : infectionSporePrefab.color;

    /// <summary>서버의 각성 시각에 해당하는 한 장을 표시하고, 중도 합류 시에는 지나간 동작을 건너뜁니다.</summary>
    /// <param name="entry">첫 포효의 페이즈, 진입 방향, 시작 시각과 재생 여부입니다.</param>
    /// <param name="now">정지와 배속을 반영한 필드 시각입니다. 단위는 초입니다.</param>
    /// <returns>각성 자세가 다른 전투 자세보다 우선하는 동안만 참입니다.</returns>
    private bool UpdatePhaseVisual(BossSkillNetworkView.PhaseEntry entry, double now)
    {
        if (entry.Phase < 2 || _bodyRenderer == null)
        {
            HideAwakening();
            return false;
        }

        double elapsed = System.Math.Max(0d, now - entry.StartedAt);
        int length = AwakeningFrameCount(entry.Phase);
        bool severe = entry.Phase == 3;
        int frame = (int)(elapsed * AwakeningFramesPerSecond);
        if (!_showingExhaustion && entry.IsAwakening && frame < length)
        {
            if (!_showingPhaseEntry)
            {
                ResetActionPose();
                HideAwakening();
                ShowFootContacts(-.07f, .07f, Vector2.zero, .36f);
                _showingPhaseEntry = true;
            }

            // 방향별 자세가 먼지에 가려진 다음부터 끝까지 같은 정면 시트를 사용합니다.
            // 근접 공격과 각성은 동시에 실행되지 않으므로 기존 지면과 전면 렌더러를 재사용합니다.
            var frames = severe ? phase3Awakening : phase2Awakening;
            int bodyFrame = frame < DirectionalEntryFrames
                ? GetDirectionRow(entry.InitialFacing) * DirectionalEntryFrames + frame
                : 4 * DirectionalEntryFrames + (frame - DirectionalEntryFrames);
            SetCombatSprite(FrameAt(frames.body, bodyFrame));
            SetMeleeLayer(meleeGround, FrameAt(frames.back, frame));
            if (meleeForeground != null) meleeForeground.sortingOrder = _bodyRenderer.sortingOrder + 1;
            SetMeleeLayer(meleeForeground, FrameAt(frames.front, frame));
            return true;
        }

        if (_showingPhaseEntry) EndPhasePose();
        SetPhaseTint(severe ? .34f : .10f);

        // 평상시 포자와 대침식을 같은 풀에서 그리므로 마지막 파동에 필요한 수까지 확보합니다.
        if (_phaseSpores == null && infectionSporePrefab != null)
        {
            _phaseSpores = new SpriteRenderer[FinalWaveSporeCount];
            for (int i = 0; i < _phaseSpores.Length; i++)
            {
                _phaseSpores[i] = Instantiate(infectionSporePrefab, transform, false);
                _phaseSpores[i].name = "Treant Spore";
            }
        }
        if (_phaseSpores != null)
            DrawAmbientSpores(Mathf.Max(0f, (float)elapsed - (float)length / AwakeningFramesPerSecond),
                severe, (int)(entry.StartedAt * 1000d));
        return false;

        // 프리팹의 일부 프레임이 누락되어도 서버의 소환과 무적 종료를 방해하지 않습니다.
        static Sprite FrameAt(Sprite[] sheet, int index) =>
            sheet != null && index < sheet.Length ? sheet[index] : null;
    }

    /// <summary>색이 변할 때만 공통 광폭화 셰이더에 강도를 전달합니다.</summary>
    /// <param name="strength">원래 색은 0, 가장 강한 감염색은 1입니다.</param>
    private void SetPhaseTint(float strength)
    {
        if (_bodyVisual == null || _phaseTint == strength) return;
        _phaseTint = strength;
        _bodyVisual.SetEnrageTint(strength);
    }

    /// <summary>전투 및 탈진 자세를 결정한 뒤 본체와 같은 UV로 감염핵을 그립니다. 각성 중에는 전용 시트를 사용합니다.</summary>
    /// <param name="entry">서버가 공유한 페이즈와 박동의 기준이 되는 진입 시각입니다.</param>
    /// <param name="now">게임 정지와 배속을 반영한 현재 필드 시각입니다. 단위는 초입니다.</param>
    private void UpdateBlightCore(BossSkillNetworkView.PhaseEntry entry, double now)
    {
        var sprite = _bodyRenderer != null ? _bodyRenderer.sprite : null;
        if (entry.Phase != 3 || sprite == null || blightMaterial == null ||
            (sprite != _blightSprite && !TrySelectBlightFrame(sprite)))
        {
            ClearBlightCore();
            return;
        }

        // 두 번 뛰고 쉬는 한 주기를 반복합니다. 보행 속도나 피격 변형이 바뀌어도 박동은 끊기지 않습니다.
        float time = (float)(System.Math.Max(0d, now - entry.StartedAt) % .88d);
        float first = (time - .17f) / .094f;
        float second = (time - .38f) / .102f;
        float pulse = .095f + .78f * Mathf.Exp(-first * first) + .35f * Mathf.Exp(-second * second);
        _blightTile.z = Mathf.Clamp01(pulse * _blightSheet.glowScale + _blightSheet.glowBoost);

        // 피격과 냉각, 발 고정에 쓰는 값은 그대로 보존합니다.
        _bodyProperties ??= new MaterialPropertyBlock();
        _bodyRenderer.GetPropertyBlock(_bodyProperties);
        _bodyProperties.SetVector(BlightRegionId, _blightRegion);
        _bodyProperties.SetVector(BlightTileId, _blightTile);
        _bodyRenderer.SetPropertyBlock(_bodyProperties);
    }

    /// <summary>자세가 바뀌면 원본 시트의 프레임과 감염핵 시트의 같은 칸을 연결합니다.</summary>
    /// <param name="sprite">이번 화면에 표시할 본체 스프라이트입니다.</param>
    /// <returns>등록된 시트의 원본 좌표를 사용할 수 있으면 참입니다. 좌표가 달라진 패킹 시트는 원본만 표시합니다.</returns>
    private bool TrySelectBlightFrame(Sprite sprite)
    {
        if (blightSheets == null || sprite.packed) return false;
        var texture = sprite.texture;
        foreach (var sheet in blightSheets)
        {
            if (texture != sheet.source) continue;
            var rect = sprite.rect;
            int index = sheet.firstFrame + FrameIndex(texture, rect);

            // 감염핵 시트의 왼쪽 절반은 몸통에 직접 그린 픽셀, 오른쪽 절반은 같은 위치의 발광입니다.
            // 원본 발 피벗을 픽셀 경계로 맞춘 뒤 두 시트 모두 아래쪽부터 세는 Unity UV로 변환합니다.
            _blightRegion = new Vector4(texture.width, texture.height, rect.center.x - BlightTileSize / 2,
                rect.y + Mathf.Round(sprite.pivot.y));
            _blightTile = new Vector4(index % BlightColumns * BlightTileSize,
                (BlightColumns - 1 - index / BlightColumns) * BlightTileSize, 0f, BlightTileSize);
            if (_blightSprite == null)
            {
                _originalBodyMaterial = _bodyRenderer.sharedMaterial;
                _bodyRenderer.sharedMaterial = blightMaterial;
            }
            _blightSprite = sprite;
            _blightSheet = sheet;
            return true;
        }
        return false;
    }

    /// <summary>감염핵을 사용하지 않는 자세와 페이즈로 전환하거나 풀에 반환할 때 원래 재질을 복구합니다.</summary>
    private void ClearBlightCore()
    {
        if (_blightSprite == null) return;
        if (_bodyRenderer != null)
        {
            _bodyRenderer.GetPropertyBlock(_bodyProperties);
            _bodyProperties.SetVector(BlightRegionId, Vector4.zero);
            _bodyProperties.SetVector(BlightTileId, Vector4.zero);
            _bodyRenderer.SetPropertyBlock(_bodyProperties);
            _bodyRenderer.sharedMaterial = _originalBodyMaterial;
        }
        _blightSprite = null;
        _originalBodyMaterial = null;
    }

    /// <summary>각성 시작과 사망 또는 재사용 시 이전 각성 자세와 감염색, 포자를 함께 지웁니다.</summary>
    private void HideAwakening()
    {
        if (_showingPhaseEntry) EndPhasePose();
        if (_phaseSpores != null)
            foreach (var spore in _phaseSpores) spore.enabled = false;
        SetPhaseTint(0f);
        ClearBlightCore();
    }

    /// <summary>필드 시각을 기준으로 페이즈마다 다른 간격과 위치에 포자를 표시합니다.</summary>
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
        // 탈진 중에는 몸이 낮아지므로 어깨 가까이에서 포자 하나만 희미하게 흘립니다.
        int total = _showingExhaustion ? 1 : severe ? firstCount + 3 : firstCount;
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
            if (_showingExhaustion)
            {
                offset *= .6f;
                color.a *= .35f;
            }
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

    /// <summary>첫 포효가 끝나면 앞뒤 효과를 숨기고 본체를 현재 방향의 일반 애니메이션에 돌려줍니다.</summary>
    private void EndPhasePose()
    {
        SetMeleeLayer(meleeGround, null);
        SetMeleeLayer(meleeForeground, null);
        _showingPhaseEntry = false;
        ResetMovementVisual();
    }

    /// <summary>보행 접지와 도약으로 셰이더가 옮긴 거리를 반영해 몸에 붙는 효과의 위치를 구합니다.</summary>
    /// <param name="localPoint">보스의 발 피벗을 기준으로 한 로컬 좌표입니다.</param>
    /// <returns>충돌 판정은 유지하면서 화면의 몸통을 따라가는 월드 좌표입니다.</returns>
    private Vector3 GetBodyVisualPosition(Vector3 localPoint) =>
        transform.TransformPoint(localPoint) + (_bodyVisual != null ? (Vector3)_bodyVisual.BodyOffset : Vector3.zero);

    // [소환수 가림과 보호막]
    private static readonly int SummonTint = Shader.PropertyToID("_Color");
    // 여러 개체가 겹쳐도 실제로 색을 바꾼 본체만 기억합니다. 소환 목록 인덱스는 사망할 때마다 바뀝니다.
    private readonly List<(SpriteRenderer body, Color tint, float opacity, int frame)> _fadedSummons = new();
    private MaterialPropertyBlock _summonProperties;
    // 첫 연결이 보인 필드 시각입니다. 다음 소환 묶음이 나타나면 다시 기록합니다.
    private double _summonLinkedAt;

    /// <summary>필드 카메라가 따라가는 로컬 플레이어만 찾습니다. 시점이 바뀌면 가림 처리를 해제합니다.</summary>
    /// <returns>로컬 플레이어의 본체입니다. 카메라가 다른 대상을 비추거나 추적 대상이 없으면 null입니다.</returns>
    internal static SpriteRenderer GetFollowedPlayer()
    {
        var camera = CameraManager.Current;
        var target = camera != null && !camera.HasOverride ? camera.ActiveTarget : null;
        return target != null ? target.GetComponent<SpriteRenderer>() : null;
    }

    /// <summary>렌더러의 투명 여백을 제외하고 플레이어 앞을 가리는 트렌트의 불투명도를 구합니다.</summary>
    /// <param name="treant">표시할 트렌트의 발 피벗입니다.</param>
    /// <param name="player">현재 카메라가 따라가는 플레이어 본체입니다.</param>
    /// <param name="heightPixels">현재 프레임에서 흙 위로 나온 몸통 높이입니다. 단위는 원본 픽셀입니다.</param>
    /// <returns>떨어져 있으면 1이며 몸이 겹칠수록 0.28까지 낮아집니다.</returns>
    internal static float GetTreantOpacity(Transform treant, SpriteRenderer player, float heightPixels = 44f)
    {
        if (player == null || !player.enabled || !player.gameObject.activeInHierarchy || player.sprite == null ||
            treant.gameObject.scene != player.gameObject.scene || treant.position.y >= player.transform.position.y)
            return 1f;

        // 128픽셀 시트에서 팔을 뺀 몸통은 약 28×44픽셀입니다. 등장 시트도 같은 100 PPU를 사용합니다.
        Vector3 scale = treant.lossyScale;
        Bounds bounds = player.bounds;
        float overlapX = Mathf.Abs(scale.x) * .14f + Mathf.Min(.65f, bounds.extents.x)
            - Mathf.Abs(player.transform.position.x - treant.position.x);
        float overlapY = treant.position.y + heightPixels * Mathf.Abs(scale.y) * .01f
            - (bounds.center.y - Mathf.Min(.85f, bounds.extents.y));
        return Mathf.SmoothStep(1f, .28f, Mathf.Min(overlapX, overlapY));
    }

    /// <summary>피격·냉각·사망 효과를 보존하고 플레이어를 가리는 동안에만 재질의 투명도를 낮춥니다.</summary>
    /// <param name="body">이번 프레임에 플레이어를 가린 소환수입니다.</param>
    /// <param name="opacity">기존 재질 알파에 곱할 불투명도입니다.</param>
    private void FadeSummon(SpriteRenderer body, float opacity)
    {
        _summonProperties ??= new MaterialPropertyBlock();
        int i = 0;
        while (i < _fadedSummons.Count && _fadedSummons[i].body != body) i++;
        if (i == _fadedSummons.Count)
        {
            body.GetPropertyBlock(_summonProperties);
            Color original = _summonProperties.HasColor(SummonTint) ? _summonProperties.GetColor(SummonTint) :
                body.sharedMaterial.GetColor(SummonTint);
            _fadedSummons.Add((body, original, 1f, Time.frameCount));
        }
        var previous = _fadedSummons[i];
        _fadedSummons[i] = (body, previous.tint, opacity, Time.frameCount);
        if (previous.opacity == opacity) return;
        Color tint = previous.tint;
        tint.a *= opacity;
        SetSummonTint(body, tint);
    }

    /// <summary>가림이 끝나거나 소환 목록에서 빠진 본체의 색을 복구합니다.</summary>
    /// <param name="all">보호막이 꺼지면 마지막으로 가린 프레임과 관계없이 모두 복구합니다.</param>
    private void RestoreSummonColors(bool all)
    {
        for (int i = _fadedSummons.Count - 1; i >= 0; i--)
        {
            var item = _fadedSummons[i];
            if (!all && item.frame == Time.frameCount) continue;
            if (item.body != null) SetSummonTint(item.body, item.tint);
            _fadedSummons.RemoveAt(i);
        }
    }

    /// <summary>다른 효과가 갱신한 속성을 읽은 후 해당 소환수의 재질 색만 교체합니다.</summary>
    /// <param name="body">현재 색을 바꿀 트렌트의 본체입니다.</param>
    /// <param name="tint">가림을 반영한 색이나 복구할 원래 색입니다.</param>
    private void SetSummonTint(SpriteRenderer body, Color tint)
    {
        body.GetPropertyBlock(_summonProperties);
        _summonProperties.SetColor(SummonTint, tint);
        body.SetPropertyBlock(_summonProperties);
    }

    /// <summary>이전 프레임의 도약 변위가 누적되지 않도록 항상 프리팹의 보호막 중심에서 다시 계산합니다.</summary>
    private void PositionSummonShield()
    {
        _shieldRestPosition ??= summonShield.transform.localPosition;
        summonShield.transform.position = GetBodyVisualPosition(_shieldRestPosition.Value);
    }

    /// <summary>살아 있는 소환수와 현재 화면의 보호막을 연결하고 마지막 연결이 끊어지면 파편을 뿌립니다.</summary>
    /// <param name="now">연결선과 수액의 이동에 사용하는 필드 시각입니다. 단위는 초입니다.</param>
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
                    // 마지막 연결이 끊어진 프레임에만 화면에 보이던 보호막 양쪽에서 파편이 튑니다.
                    EmitHitFragments(GetBodyVisualPosition(new Vector3(-.21f, .26f, 0f)), -1f, 31, Time.time, blightSporeColors, 3);
                    EmitHitFragments(GetBodyVisualPosition(new Vector3(.21f, .18f, 0f)), 1f, 47, Time.time, blightSporeColors, 3);
                }
            }
            return;
        }

        var player = GetFollowedPlayer();
        // 방출할 때 네 줄이 동시에 번쩍이지 않도록, 흙이 가라앉는 동안 소환수에서 보호막으로 이어집니다.
        if (!summonShield.enabled) _summonLinkedAt = now;
        float growth = Mathf.SmoothStep(0f, 1f, (float)(now - _summonLinkedAt) / .2f);
        PositionSummonShield();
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

            float opacity = GetTreantOpacity(summon, player);
            if (opacity < 1f && summon.TryGetComponent<SpriteRenderer>(out var body))
                FadeSummon(body, opacity);

            // 수액도 본체와 플레이어 뒤에 그려 얼굴을 가리지 않고 보호막 가장자리까지만 연결합니다.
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
            mote.sortingOrder = strand.sortingOrder;
            for (int j = 0; j < strand.positionCount; j++)
                strand.SetPosition(j, PointOnLink(growth * j / (strand.positionCount - 1)));
            if (!mote.enabled) continue;
            float travel = Mathf.Repeat(phase * .68f, 1f);
            mote.transform.position = PointOnLink(travel * growth);
            mote.color = new Color(1f, 1f, 1f, growth * Mathf.Sin(travel * Mathf.PI));

            Vector3 PointOnLink(float t)
            {
                float twist = Mathf.Sin(phase * 1.6f + t * 7f) + .4f * Mathf.Sin(i + t * 24f);
                return Vector3.Lerp(start, end, t) + normal * (bend * twist * 4f * t * (1f - t));
            }
        }
        RestoreSummonColors(all: false);
    }

    /// <summary>각성이나 탈진 첫 프레임에 이전 공격 클립을 끊고 각 화면의 이동 변위와 타격 효과를 정리합니다.</summary>
    private void ResetActionPose()
    {
        if (_movementAnimator != null && _movementAnimator.isInitialized)
        {
            _movementAnimator.ResetTrigger(AttackState);
            _movementAnimator.ResetTrigger(StompState);
            _movementAnimator.ResetTrigger(RoarState);
            _movementAnimator.Play("Base Layer.Idle", 0, 0f);
        }
        ResetMovementVisual();
    }

    // [탈진과 상태 정리]
    /// <summary>탈진 첫 프레임에 공격 예고와 전환 효과를 숨긴 뒤 서버의 남은 시간에 맞춰 자세를 표시합니다.</summary>
    /// <param name="motion">서버가 정한 탈진 종료 시각과 지속 시간입니다.</param>
    /// <param name="now">현재 필드 시각입니다. 단위는 초입니다.</param>
    /// <param name="facing">탈진을 시작하는 순간 고정할 본체 방향입니다.</param>
    /// <returns>탈진 자세를 우선하고 다른 모션을 생략해야 하면 참입니다.</returns>
    private bool UpdateExhaustion(BossSkillNetworkView.ExhaustionMotion motion, double now, Vector2 facing)
    {
        if (motion.Duration <= 0f || now >= motion.EndsAt || _bodyRenderer == null)
        {
            EndExhaustion();
            return false;
        }
        if (!_showingExhaustion)
        {
            // Host와 Client 모두 이전 공격의 예고와 포효를 첫 탈진 프레임에 정리합니다.
            skillView.ClearAttackVisuals();
            // 각성 연출만 끝내고 감염 상태는 유지합니다. 동기화 순서가 달라도 각성을 다시 시작하지 않습니다.
            if (_showingPhaseEntry) EndPhasePose();
            ResetActionPose();
            _exhaustionFacing = facing;
            _showingExhaustion = _showingCombat = true;
        }

        // 첫 12장에서 무릎을 꿇고 마지막 12장에서 일어납니다. 중간 호흡만 한 주기씩 반복합니다.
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

    /// <summary>탈진 자세를 해제하고 다음 행동에서 본체와 박동을 갱신할 수 있도록 복구합니다.</summary>
    private void EndExhaustion()
    {
        if (!_showingExhaustion) return;
        _showingExhaustion = false;
        HideHitCrack();
        ResetMovementVisual();
    }

    /// <summary>보호막과 연결선을 숨기고 다음 소환에 쓸 보호막의 기준 위치를 복구합니다.</summary>
    private void HideSummonShield()
    {
        RestoreSummonColors(all: true);
        _shieldHitAt = float.NegativeInfinity;
        summonShield.enabled = false;
        if (_shieldRestPosition.HasValue) summonShield.transform.localPosition = _shieldRestPosition.Value;
        _shieldRestPosition = null;
        foreach (var (strand, mote) in _summonLinks)
            strand.enabled = mote.enabled = false;
    }

    /// <summary>사망 및 비활성화 시 감염색과 감염핵, 포자, 보호막, 탈진 연출을 정리합니다.</summary>
    private void HideStatusVisuals()
    {
        ClearHitVisuals();
        HideAwakening();
        if (summonShield != null && summonShield.enabled) HideSummonShield();
        EndExhaustion();
    }
}
