using System.Collections.Generic;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

namespace Map
{
    internal sealed class RegionStateOutlines : MonoBehaviour
    {
        private static readonly Color32 Captured = new Color32(105, 239, 170, 235);
        private static readonly Color32 Unlocked = new Color32(242, 192, 99, 235);
        private static readonly Color32 Uncaptured = new Color32(239, 114, 111, 235);
        private static readonly Color32 Outside = new Color32(165, 180, 193, 210);
        private static readonly Vector3Int[] Neighbours =
        {
            Vector3Int.down, Vector3Int.right, Vector3Int.up, Vector3Int.left
        };

        private readonly Dictionary<SpriteRenderer, SpriteOutline> _objects = new();
        private readonly Dictionary<Tilemap, LandOutline> _land = new();
        private readonly HashSet<Tilemap> _dirtyLand = new();
        private RegionSceneBinding _binding;
        private IRegionGridSource _source;
        private Material _material;
        private float _nextDiscovery;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= Attach;
            SceneManager.sceneLoaded += Attach;
        }

        private static void Attach(Scene scene, LoadSceneMode mode)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                var binding = root.GetComponentInChildren<RegionSceneBinding>(true);
                if (!binding) continue;

                var shader = Resources.Load<Shader>("RegionStateOutline");
                if (!shader) return;
                var host = new GameObject("Region State Outlines");
                SceneManager.MoveGameObjectToScene(host, scene);
                var outlines = host.AddComponent<RegionStateOutlines>();
                outlines._binding = binding;
                outlines._material = new Material(shader);
                return;
            }
        }

        private void OnEnable() => Tilemap.tilemapTileChanged += OnTilesChanged;

        private void OnDisable()
        {
            Tilemap.tilemapTileChanged -= OnTilesChanged;
            if (_source != null) _source.Changed -= UpdateColors;
            _source = null;
        }

        private void OnDestroy()
        {
            foreach (SpriteOutline outline in _objects.Values) DestroyLines(outline);
            foreach (LandOutline outline in _land.Values)
            {
                if (outline.Visual) Destroy(outline.Visual);
                Destroy(outline.Mesh);
            }
            if (_material) Destroy(_material);
        }

        private void LateUpdate()
        {
            if (!_binding || !_material) return;
            var source = _binding.Source;
            if (!ReferenceEquals(_source, source))
            {
                if (_source != null) _source.Changed -= UpdateColors;
                _source = source;
                if (_source != null) _source.Changed += UpdateColors;
                UpdateColors(_source?.Snapshot);
            }

            if (Time.unscaledTime >= _nextDiscovery)
            {
                _nextDiscovery = Time.unscaledTime + 1f;
                Discover();
            }

            foreach (Tilemap map in _dirtyLand)
                if (map && _land.TryGetValue(map, out var outline)) BuildLand(map, outline);
            _dirtyLand.Clear();
        }

        private void Discover()
        {
            var found = new Dictionary<SpriteRenderer, Transform>();
            AddTarget(found, LargestSprite(_binding.ControlUnit), _binding.ControlUnit);
            foreach (GameObject root in gameObject.scene.GetRootGameObjects())
            {
                foreach (var turret in root.GetComponentsInChildren<FieldTurretBase>())
                {
                    foreach (var renderer in turret.GetComponentsInChildren<SpriteRenderer>())
                    {
                        if (renderer.name != "Base") continue;
                        AddTarget(found, renderer, turret.transform);
                        break;
                    }
                }

                foreach (var renderer in root.GetComponentsInChildren<SpriteRenderer>())
                    if (renderer.name == "Spaceship" || renderer.name == "Spaceship_GB")
                        AddTarget(found, renderer, renderer.transform);

                foreach (var map in root.GetComponentsInChildren<Tilemap>())
                    if ((map.name == "Field_Map_Base" || map.name == "Initial_Overworld_Base") && !_land.ContainsKey(map))
                        AddLand(map);
            }

            var removed = new List<SpriteRenderer>();
            foreach (var entry in _objects)
                if (!entry.Key || !found.ContainsKey(entry.Key) || entry.Key.sprite != entry.Value.Sprite ||
                    entry.Key.flipX != entry.Value.FlipX || entry.Key.flipY != entry.Value.FlipY)
                {
                    DestroyLines(entry.Value);
                    removed.Add(entry.Key);
                }
            foreach (var renderer in removed) _objects.Remove(renderer);
            foreach (var target in found)
                if (!_objects.ContainsKey(target.Key))
                    _objects.Add(target.Key, BuildSprite(target.Key, target.Value));

            ColorObjects(_source?.Snapshot);
        }

        private static void AddTarget(Dictionary<SpriteRenderer, Transform> targets, SpriteRenderer renderer, Transform anchor)
        {
            if (renderer && renderer.enabled && renderer.sprite) targets[renderer] = anchor;
        }

        private static SpriteRenderer LargestSprite(Transform root)
        {
            if (!root) return null;
            if (root.TryGetComponent(out SpriteRenderer main) && main.enabled && main.sprite) return main;
            SpriteRenderer best = null;
            float largest = 0;
            foreach (var renderer in root.GetComponentsInChildren<SpriteRenderer>())
            {
                if (!renderer.enabled || !renderer.sprite) continue;
                Vector3 size = renderer.bounds.size;
                float area = size.x * size.y;
                if (area <= largest) continue;
                best = renderer;
                largest = area;
            }
            return best;
        }

        private SpriteOutline BuildSprite(SpriteRenderer renderer, Transform anchor)
        {
            var result = new SpriteOutline(renderer.sprite, anchor, renderer.flipX, renderer.flipY);
            var points = new List<Vector2>();
            for (int i = 0; i < renderer.sprite.GetPhysicsShapeCount(); i++)
            {
                renderer.sprite.GetPhysicsShape(i, points);
                if (points.Count >= 3) AddLine(points);
            }

            if (result.Lines.Count == 0)
            {
                Bounds bounds = renderer.sprite.bounds;
                AddLine(new[] {
                    new Vector2(bounds.min.x, bounds.min.y), new Vector2(bounds.max.x, bounds.min.y),
                    new Vector2(bounds.max.x, bounds.max.y), new Vector2(bounds.min.x, bounds.max.y)
                });
            }
            return result;

            void AddLine(IReadOnlyList<Vector2> path)
            {
                var visual = new GameObject("Region Outline");
                visual.transform.SetParent(renderer.transform, false);
                var line = visual.AddComponent<LineRenderer>();
                line.sharedMaterial = _material;
                line.useWorldSpace = false;
                line.loop = true;
                line.widthMultiplier = .045f;
                line.numCornerVertices = 2;
                line.sortingLayerID = renderer.sortingLayerID;
                line.sortingOrder = renderer.sortingOrder + 1;
                line.positionCount = path.Count;
                for (int i = 0; i < path.Count; i++)
                    line.SetPosition(i, new Vector3(path[i].x * (renderer.flipX ? -1f : 1f),
                        path[i].y * (renderer.flipY ? -1f : 1f)));
                result.Lines.Add(line);
            }
        }

        private static void DestroyLines(SpriteOutline outline)
        {
            foreach (var line in outline.Lines)
                if (line) Destroy(line.gameObject);
        }

        private void AddLand(Tilemap map)
        {
            var visual = new GameObject("Land Region Outline");
            visual.transform.SetParent(map.transform, false);
            var mesh = new Mesh { name = "Land Region Outline", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            visual.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = _material;
            if (map.TryGetComponent(out TilemapRenderer tileRenderer))
            {
                renderer.sortingLayerID = tileRenderer.sortingLayerID;
                renderer.sortingOrder = tileRenderer.sortingOrder + 1;
            }

            var outline = new LandOutline(visual, mesh);
            _land.Add(map, outline);
            BuildLand(map, outline);
        }

        private void OnTilesChanged(Tilemap map, Tilemap.SyncTile[] changes)
        {
            if (_land.ContainsKey(map)) _dirtyLand.Add(map);
        }

        private void BuildLand(Tilemap map, LandOutline outline)
        {
            outline.Samples.Clear();
            outline.Colors.Clear();
            var vertices = new List<Vector3>();
            var indices = new List<int>();
            var corners = new Vector3[4];
            foreach (Vector3Int cell in map.cellBounds.allPositionsWithin)
            {
                if (!map.HasTile(cell)) continue;
                corners[0] = map.CellToLocal(cell);
                corners[1] = map.CellToLocal(cell + Vector3Int.right);
                corners[2] = map.CellToLocal(cell + Vector3Int.right + Vector3Int.up);
                corners[3] = map.CellToLocal(cell + Vector3Int.up);
                for (int side = 0; side < 4; side++)
                {
                    if (map.HasTile(cell + Neighbours[side])) continue;
                    Vector3 a = corners[side];
                    Vector3 b = corners[(side + 1) % 4];
                    Vector3 perpendicular = Vector3.Cross(Vector3.forward, b - a).normalized * .025f;
                    int start = vertices.Count;
                    vertices.Add(a - perpendicular);
                    vertices.Add(a + perpendicular);
                    vertices.Add(b + perpendicular);
                    vertices.Add(b - perpendicular);
                    indices.Add(start);
                    indices.Add(start + 1);
                    indices.Add(start + 2);
                    indices.Add(start);
                    indices.Add(start + 2);
                    indices.Add(start + 3);
                    outline.Samples.Add(map.transform.TransformPoint((a + b) * .5f + perpendicular));
                    for (int vertex = 0; vertex < 4; vertex++) outline.Colors.Add(Outside);
                }
            }

            outline.Mesh.Clear();
            outline.Mesh.SetVertices(vertices);
            outline.Mesh.SetTriangles(indices, 0);
            ColorLand(outline, _source?.Snapshot);
        }

        private void UpdateColors(RegionGridSnapshot snapshot)
        {
            ColorObjects(snapshot);
            foreach (var outline in _land.Values) ColorLand(outline, snapshot);
        }

        private void ColorObjects(RegionGridSnapshot snapshot)
        {
            foreach (var entry in _objects)
            {
                if (!entry.Key || !entry.Value.Anchor) continue;
                Color32 color = At(snapshot, entry.Value.Anchor.position);
                foreach (var line in entry.Value.Lines)
                    if (line)
                    {
                        line.startColor = color;
                        line.endColor = color;
                    }
            }
        }

        private static void ColorLand(LandOutline outline, RegionGridSnapshot snapshot)
        {
            for (int i = 0; i < outline.Samples.Count; i++)
            {
                Color32 color = At(snapshot, outline.Samples[i]);
                for (int vertex = 0; vertex < 4; vertex++) outline.Colors[i * 4 + vertex] = color;
            }
            outline.Mesh.SetColors(outline.Colors);
        }

        private static Color32 At(RegionGridSnapshot snapshot, Vector3 position)
        {
            if (snapshot == null || !snapshot.Definition.TryGetCellIndex(new BattlefieldPoint(position.x, position.y), out int index))
                return Outside;
            if (snapshot.CapturedCells[index]) return Captured;
            if (!snapshot.Definition.CapturableCells[index]) return Outside;
            if (snapshot.Mode == RegionPolicyMode.Dynamic) return Uncaptured;
            int region = snapshot.Definition.RegionIds[index];
            if (region <= 0) return Outside;
            return snapshot.IsRegionUnlocked(region) ? Unlocked : Uncaptured;
        }

        private sealed class SpriteOutline
        {
            public readonly Sprite Sprite;
            public readonly Transform Anchor;
            public readonly bool FlipX;
            public readonly bool FlipY;
            public readonly List<LineRenderer> Lines = new();

            public SpriteOutline(Sprite sprite, Transform anchor, bool flipX, bool flipY)
            {
                Sprite = sprite;
                Anchor = anchor;
                FlipX = flipX;
                FlipY = flipY;
            }
        }

        private sealed class LandOutline
        {
            public readonly GameObject Visual;
            public readonly Mesh Mesh;
            public readonly List<Vector3> Samples = new();
            public readonly List<Color32> Colors = new();

            public LandOutline(GameObject visual, Mesh mesh)
            {
                Visual = visual;
                Mesh = mesh;
            }
        }
    }
}
