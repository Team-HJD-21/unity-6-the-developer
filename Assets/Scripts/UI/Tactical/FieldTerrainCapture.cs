using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using Object = UnityEngine.Object;

/// <summary>
/// 필드의 활성 Tilemap만 직교 투영한다. 전체 지형은 한 번 그리고, 확대 지형은 여백을 벗어날 때만 다시 그린다.
/// 마커, 전장의 안개, 점유선은 이 텍스처에 넣지 않고 기존 UI가 월드 좌표에 그린다.
/// </summary>
internal sealed class FieldTerrainCapture : IDisposable
{
    private readonly Scene _scene;
    private readonly List<GameObject> _roots = new();
    private readonly List<Renderer> _renderers = new();
    private readonly List<Renderer> _hidden = new();
    private readonly List<(TilemapRenderer renderer, Material material)> _tiles = new();
    private readonly List<TilemapRenderer> _layers = new();
    private Camera _camera;
    private Material _unlit;
    private RenderTexture _overview, _detail;
    private bool _dirty = true, _failed;
    private int _signature;
    private float _detailScale;
    public Rect Bounds { get; private set; }
    public Rect DetailBounds { get; private set; }
    public Texture Overview => _overview;
    public Texture Detail => _detail;
    public float DetailWeight { get; private set; }

    public FieldTerrainCapture(Scene scene)
    {
        _scene = scene;
        Tilemap.tilemapTileChanged += OnTilesChanged;
    }

    private void OnTilesChanged(Tilemap tilemap, Tilemap.SyncTile[] changes)
    {
        if (tilemap != null && tilemap.gameObject.scene == _scene) _dirty = true;
    }

    private void RefreshLayers()
    {
        _layers.Clear();
        foreach (var layer in Object.FindObjectsByType<TilemapRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (layer.gameObject.scene == _scene) _layers.Add(layer);
    }

    public void Update(Rect world, Rect viewport, bool tactical, float blur)
    {
        DetailWeight = 0;
        // 그래픽 장치가 없는 Host·검증 프로세스도 지형을 그리지 않고 동일한 명령·시야 판정을 사용한다.
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) return;
        if (_failed || !_scene.isLoaded || world.width <= 0 || world.height <= 0) return;
        try
        {
            if (_dirty) RefreshLayers();
            int mask = 0;
            var signature = new HashCode();
            foreach (var layer in _layers)
            {
                if (layer == null || !layer.enabled || !layer.gameObject.activeInHierarchy) continue;
                mask |= 1 << layer.gameObject.layer;
                signature.Add(layer.GetInstanceID());
                signature.Add(layer.localToWorldMatrix);
                signature.Add(layer.sortingLayerID);
                signature.Add(layer.sortingOrder);
            }
            int revision = signature.ToHashCode();
            if (mask == 0)
            {
                Release(ref _overview);
                Release(ref _detail);
                return;
            }
            if (_dirty || Bounds != world || revision != _signature || _overview == null || !_overview.IsCreated())
            {
                Draw(ref _overview, world, 2048, mask, "Stage terrain");
                Bounds = world;
                _signature = revision;
                _dirty = false;
                _detailScale = 0;
            }
            if (!tactical || viewport.width <= 0 || viewport.height <= 0 || blur >= .65f) return;

            // 배율을 두 배 단위로 묶는다. 팬·줌 보간 중에는 같은 지형을 UV만 바꾸어 사용한다.
            float span = Mathf.Max(viewport.width, viewport.height);
            float size = Mathf.NextPowerOfTwo(Mathf.CeilToInt(span * 1.3f));
            if (_detail == null || !_detail.IsCreated() || _detailScale != size ||
                !DetailBounds.Contains(viewport.min) || !DetailBounds.Contains(viewport.max))
            {
                var bounds = new Rect(viewport.center - Vector2.one * (size * .5f), Vector2.one * size);
                Draw(ref _detail, bounds, 2048, mask, "Tactical close terrain");
                _detailScale = size;
                DetailBounds = bounds;
            }
            DetailWeight = 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.08f, .65f, blur));
        }
        catch (Exception error)
        {
            // 렌더 요청이 지원되지 않아도 입력과 시야는 유지하고, 같은 오류를 매 프레임 반복하지 않는다.
            _failed = true;
            Dispose();
            Debug.LogWarning("지도 전용 렌더링을 사용할 수 없어 기존 지형으로 표시합니다. " + error.Message);
        }
    }

    private void Draw(ref RenderTexture target, Rect area, int resolution, int mask, string label)
    {
        if (_camera == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default") ?? Shader.Find("Sprites/Default");
            if (shader == null) throw new InvalidOperationException("지도용 Sprite 셰이더를 찾지 못했습니다.");
            _unlit = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var go = new GameObject("Tactical terrain camera") { hideFlags = HideFlags.HideAndDontSave };
            SceneManager.MoveGameObjectToScene(go, _scene);
            _camera = go.AddComponent<Camera>();
            _camera.enabled = false;
            _camera.orthographic = true;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(.035f, .055f, .06f, 1);
            _camera.allowHDR = _camera.allowMSAA = false;
            _camera.useOcclusionCulling = false;
            _camera.farClipPlane = 200;
        }
        float scale = Mathf.Min(resolution, SystemInfo.maxTextureSize) / Mathf.Max(area.width, area.height);
        int width = Mathf.Max(1, Mathf.RoundToInt(area.width * scale));
        int height = Mathf.Max(1, Mathf.RoundToInt(area.height * scale));
        if (target != null && (target.width != width || target.height != height)) Release(ref target);
        if (target == null)
            target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
            {
                name = label, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
        if (!target.IsCreated() && !target.Create()) throw new InvalidOperationException("지형 렌더 타깃 생성 실패");
        _camera.transform.position = new Vector3(area.center.x, area.center.y, -100);
        _camera.orthographicSize = area.height * .5f;
        _camera.aspect = area.width / area.height;
        _camera.cullingMask = mask;
        var previous = RenderTexture.active;
        try
        {
            // Forest 등은 일반 Sprite와 레이어를 공유한다. 동기 요청 동안만 제외하고 물리 레이어는 유지한다.
            FilterTerrain(mask);
            _camera.targetTexture = target;
            if (GraphicsSettings.currentRenderPipeline == null) _camera.Render();
            else
            {
                var request = new RenderPipeline.StandardRequest { destination = target };
                if (!RenderPipeline.SupportsRenderRequest(_camera, request)) throw new NotSupportedException("지도 카메라 미지원");
                RenderPipeline.SubmitRenderRequest(_camera, request);
            }
        }
        finally
        {
            _camera.targetTexture = null;
            RenderTexture.active = previous;
            foreach (var renderer in _hidden) if (renderer != null) renderer.forceRenderingOff = false;
            foreach (var tile in _tiles) if (tile.renderer != null) tile.renderer.sharedMaterial = tile.material;
            _hidden.Clear();
            _tiles.Clear();
        }
    }

    private void FilterTerrain(int mask)
    {
        for (int index = 0; index < SceneManager.sceneCount; index++)
        {
            var scene = SceneManager.GetSceneAt(index);
            if (!scene.isLoaded) continue;
            scene.GetRootGameObjects(_roots);
            foreach (var root in _roots)
            {
                root.GetComponentsInChildren(false, _renderers);
                foreach (var renderer in _renderers)
                {
                    if (!renderer.enabled || renderer.forceRenderingOff || (mask & (1 << renderer.gameObject.layer)) == 0) continue;
                    if (renderer is TilemapRenderer tile && scene == _scene)
                    {
                        _tiles.Add((tile, tile.sharedMaterial));
                        tile.sharedMaterial = _unlit;
                    }
                    else
                    {
                        _hidden.Add(renderer);
                        renderer.forceRenderingOff = true;
                    }
                }
            }
        }
        _roots.Clear();
        _renderers.Clear();
    }

    private static void Release(ref RenderTexture texture)
    {
        if (texture == null) return;
        texture.Release();
        CoreUtils.Destroy(texture);
        texture = null;
    }

    public void Dispose()
    {
        Tilemap.tilemapTileChanged -= OnTilesChanged;
        Release(ref _detail);
        Release(ref _overview);
        if (_camera != null) CoreUtils.Destroy(_camera.gameObject);
        if (_unlit != null) CoreUtils.Destroy(_unlit);
    }
}
