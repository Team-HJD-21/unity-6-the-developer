using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;
using UnityEngine.Tilemaps;

namespace Map
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(true, sourceNamespace: "Map", sourceAssembly: "Assembly-CSharp", sourceClassName: "StageTileShadows")]
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class FieldTileShadows : MonoBehaviour
    {
        private const float NightTwilightFraction = 0.05f;
        private const float ShadowStep = 0.025f;

        [SerializeField] private GameObject _timeSource;
        [SerializeField] private Light2D _sun;
        [FormerlySerializedAs("_trees")]
        [SerializeField] private Tilemap _tilemap;
        [SerializeField, Min(0f)] private float _noonShadowLength = 0.8f;
        [SerializeField, Min(0f)] private float _horizonShadowLength = 1.36f;
        [SerializeField] private float _horizontalOffsetPixels;
        [SerializeField] private float _verticalOffsetPixels;

        private NativeArray<ShadowVertex> _projection;
        private NativeArray<Vector3> _vertices;
        private NativeArray<Color32> _colors;
        private Material[] _materials;
        private Matrix4x4 _tilemapToShadow;

        private IMatchDayNightCycle _cycle;
        private Mesh _mesh;
        private MeshRenderer _renderer;
        private Vector3 _initialSunPosition;
        private float _daylightIntensity;
        private Vector2 _lastProjectionOffset;
        private Vector2 _lastPositionOffsetPixels;
        private float _lastStrength;
        private float _lastContactStrength;
        private bool _lastMoonlight;
        private bool _hasShadow;
        private bool _stageOne;
        private WeatherManager _weather;

        private void Awake()
        {
            _renderer = GetComponent<MeshRenderer>();
            _renderer.enabled = false;
            if (_timeSource == null || _sun == null || _tilemap == null || _renderer.sharedMaterial == null)
            {
                enabled = false;
                return;
            }

            _stageOne = gameObject.scene.path == StageOneLighting.ScenePath;
            if (_stageOne) _weather = _timeSource.GetComponent<WeatherManager>();
            _initialSunPosition = _sun.transform.localPosition;
            _daylightIntensity = _sun.intensity;
            _mesh = new Mesh { name = "Runtime tile shadows" };
            _mesh.MarkDynamic();
            ConfigureMesh(_renderer.sharedMaterial);
            GetComponent<MeshFilter>().sharedMesh = _mesh;
        }

        private void LateUpdate()
        {
            if (_timeSource == null || _sun == null)
            {
                _renderer.enabled = false;
                return;
            }

            _cycle ??= _timeSource.GetComponent<IMatchDayNightCycle>();
            if (_cycle == null || _cycle.TimeOfDayId.IsEmpty) return;

            bool isDay = _cycle.Phase == DayNightPhase.Day;
            double duration = isDay ? _cycle.DaySeconds : _cycle.NightSeconds;
            double remaining = _cycle.RemainingSeconds;
            if (!double.IsFinite(duration) || duration <= 0d || !double.IsFinite(remaining)) return;

            float progress = Mathf.Clamp01((float)(1d - remaining / duration));
            Vector2 initialOffset = _initialSunPosition;
            if (_stageOne) initialOffset.x = Mathf.Abs(initialOffset.x); // 동쪽에서 떠서 서쪽으로 지도록 시작 방향을 맞춘다.
            float morningAngle = Mathf.Atan2(initialOffset.x, initialOffset.y);
            float eveningAngle = -morningAngle;
            float nextMorningAngle = morningAngle + (morningAngle > 0f ? -2f : 2f) * Mathf.PI;
            float angle = isDay
                ? Mathf.Lerp(morningAngle, eveningAngle, progress)
                : Mathf.Lerp(eveningAngle, nextMorningAngle, progress);
            float darkness = isDay ? 0f : Mathf.Clamp01(Mathf.Min(progress, 1f - progress) / NightTwilightFraction);
            float length = isDay
                ? Mathf.Lerp(_noonShadowLength, _horizonShadowLength, Mathf.Abs(2f * progress - 1f))
                : _horizonShadowLength;

            ApplySun(angle, initialOffset.magnitude, length, 1f - darkness, isDay ? 0f : Mathf.Min(progress, 1f - progress));
        }

        private void ApplySun(float angle, float radius, float length, float strength, float nightEdge)
        {
            Vector2 sunDirection = new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
            Vector2 sunPosition = sunDirection * radius;
            _sun.transform.localPosition = new Vector3(sunPosition.x, sunPosition.y, _initialSunPosition.z);
            _sun.intensity = _daylightIntensity * strength;

            _renderer.enabled = (_stageOne || strength > 0f) && _vertices.Length > 0;
            if (!_renderer.enabled) return;

            Vector3 worldDirection = _sun.transform.parent == null
                ? (Vector3)sunDirection : _sun.transform.parent.TransformDirection(sunDirection);
            Vector2 projectionOffset = transform.InverseTransformVector(-worldDirection * length);
            bool moonlight = false;
            float contactStrength = strength;
            if (_stageOne)
            {
                bool overcast = StageOneLighting.IsOvercast(_weather);
                moonlight = nightEdge >= NightTwilightFraction; // 태양 그림자가 사라진 뒤에만 방향을 바꾼다.
                contactStrength = Mathf.Lerp(.48f, 1f, overcast ? strength * .18f : strength);
                if (moonlight)
                {
                    float fade = Mathf.InverseLerp(NightTwilightFraction, .25f, nightEdge);
                    strength = overcast ? 0f : Mathf.SmoothStep(0f, .40f, fade);
                    projectionOffset = transform.InverseTransformVector(new Vector3(-1.15f, -.82f, 0f));
                }
                else
                {
                    var cast = -worldDirection * (length * 1.8f + .23f);
                    if (overcast) cast = Vector3.Lerp(Vector3.down * .48f, cast, .18f);
                    projectionOffset = transform.InverseTransformVector(cast);
                    strength *= overcast ? .66f : 1f;
                }
            }
            var positionOffsetPixels = new Vector2(_horizontalOffsetPixels, _verticalOffsetPixels);
            if (_hasShadow && (projectionOffset - _lastProjectionOffset).sqrMagnitude < ShadowStep * ShadowStep
                && moonlight == _lastMoonlight && (strength == 0f) == (_lastStrength == 0f)
                && Mathf.Abs(contactStrength - _lastContactStrength) < ShadowStep
                && Mathf.Abs(strength - _lastStrength) < (moonlight ? .005f : ShadowStep)
                && positionOffsetPixels.Equals(_lastPositionOffsetPixels)) return;

            Vector3 positionOffset = _tilemapToShadow.MultiplyVector(positionOffsetPixels);
            DrawShadows(projectionOffset, positionOffset, strength, contactStrength, moonlight);
            _lastContactStrength = contactStrength;
            _lastMoonlight = moonlight;
            _lastProjectionOffset = projectionOffset;
            _lastPositionOffsetPixels = positionOffsetPixels;
            _lastStrength = strength;
            _hasShadow = true;
        }

        private void ConfigureMesh(Material template)
        {
            var projection = new List<ShadowVertex>();
            var uv = new List<Vector2>();
            var submeshByTexture = new Dictionary<Texture2D, int>();
            var submeshes = new List<List<int>>();
            var materials = new List<Material>();
            var geometryBySprite = new Dictionary<Sprite, SpriteGeometry>();
            var masks = new Dictionary<string, Sprite>();
            if (_stageOne)
                foreach (Sprite mask in Resources.LoadAll<Sprite>("StageOnePropShadows"))
                    masks.Add(mask.name, mask); // 원본과 같은 이름의 전용 그림자를 타일 종류별로 한 번만 연결한다.

            masks.TryGetValue("TreeContact", out Sprite contact);
            masks.TryGetValue("Overworld_Trees_1", out Sprite tree);
            var contactUv = contact != null ? contact.uv : null;
            var contactIndices = contact != null ? contact.triangles : null;
            var contactPoints = contact != null ? contact.vertices : null;
            if (contact != null)
            {
                for (int i = 0; i < contactPoints.Length; i++)
                    contactPoints[i] *= contact.pixelsPerUnit / contact.rect.width; // 밑동 폭에 맞출 수 있도록 가로 폭을 1로 정규화한다.
            }

            _tilemapToShadow = transform.worldToLocalMatrix * _tilemap.transform.localToWorldMatrix;

            foreach (Vector3Int cell in _tilemap.cellBounds.allPositionsWithin)
            {
                Sprite sprite = _tilemap.GetSprite(cell);
                if (sprite == null) continue;

                if (!geometryBySprite.TryGetValue(sprite, out SpriteGeometry geometry))
                {
                    masks.TryGetValue(sprite.name, out Sprite mask);
                    geometry = new SpriteGeometry(sprite, mask, mask != null && mask == tree && contact != null);
                    geometryBySprite.Add(sprite, geometry);
                }

                Texture2D texture = geometry.Texture;
                if (!submeshByTexture.TryGetValue(texture, out int submesh))
                {
                    submesh = materials.Count;
                    submeshByTexture.Add(texture, submesh);
                    materials.Add(new Material(template) { mainTexture = texture });
                    submeshes.Add(new List<int>());
                }

                Matrix4x4 tileToShadow = _tilemapToShadow * Matrix4x4.Translate(_tilemap.GetCellCenterLocal(cell))
                    * _tilemap.orientationMatrix * _tilemap.GetTransformMatrix(cell);
                float unitsPerPixel = 1f / sprite.pixelsPerUnit;
                bool lowProp = _stageOne && sprite.bounds.size.y < 4f;
                bool anchored = lowProp || geometry.HasMask; // 전용 그림자는 원본 타일 오프셋 없이 밑동에 고정한다.
                float baseY = anchored ? sprite.bounds.min.y : geometry.GroundY;
                float contactY = geometry.GroundY + geometry.ContactInset; // 그림자 밑면이 본체와 겹치도록 한다.
                float scale = lowProp ? .26f : geometry.HeightScale; // 낮은 지형은 실제 높이에 비례해 밑면에서부터 기울인다.
                int firstVertex = projection.Count;
                foreach (Vector2 position in geometry.Positions)
                {
                    Vector3 ground = tileToShadow.MultiplyPoint3x4(new Vector3(position.x, contactY, 0f));
                    float height = Mathf.Max(0f, position.y - baseY) * scale;
                    ground.y -= geometry.ContactInset * Mathf.Clamp01((position.y - baseY) / sprite.bounds.size.y); // 시작점만 안쪽으로 넣고 끝점은 지면 높이를 유지한다.
                    projection.Add(new ShadowVertex(ground, height, anchored ? 0f : unitsPerPixel));
                }

                uv.AddRange(geometry.Uv);
                foreach (ushort index in geometry.Indices)
                    submeshes[submesh].Add(firstVertex + index);

                if (!geometry.HasTreeContact) continue;
                firstVertex = projection.Count;
                float width = sprite.bounds.size.x * .51f;
                foreach (Vector2 point in contactPoints)
                {
                    Vector3 local = new Vector3(point.x * width, geometry.GroundY + (point.y - .08f) * width, 0f);
                    projection.Add(new ShadowVertex(tileToShadow.MultiplyPoint3x4(local), 0f, 0f, isContact: true)); // 투영 높이를 0으로 두어 해가 이동해도 뿌리에 고정한다.
                }
                uv.AddRange(contactUv);
                foreach (ushort index in contactIndices)
                    submeshes[submesh].Add(firstVertex + index);
            }

            if (_stageOne && contact != null && masks.TryGetValue("TotemBody", out Sprite totemMask)
                && masks.TryGetValue("LandedShip", out Sprite shipMask))
            {
                foreach (GameObject root in gameObject.scene.GetRootGameObjects())
                {
                    foreach (var flame in root.GetComponentsInChildren<FireTotemLight>())
                        AddProp(flame.GetComponentInParent<SpriteRenderer>(), totemMask, false);

                    foreach (var door in root.GetComponentsInChildren<SpaceshipEnter>())
                    {
                        var ship = door.GetComponentInParent<Animator>();
                        if (ship != null) AddProp(ship.GetComponent<SpriteRenderer>(), shipMask, true);
                    }
                }
            }

            void AddProp(SpriteRenderer body, Sprite mask, bool ship)
            {
                if (!body || !body.sprite || !submeshByTexture.TryGetValue(mask.texture, out int submesh)) return;
                Bounds frame = body.sprite.bounds;
                Matrix4x4 localToShadow = transform.worldToLocalMatrix * body.localToWorldMatrix;

                // 원본 프레임에서 투명 여백과 불꽃을 제외한 본체만 투영한다.
                if (ship)
                {
                    AddLayer(mask, new Rect(-.355f, -.41f, .71f, .82f), .44f, .78f);
                    AddLayer(contact, new Rect(-.39f, -.51f, .78f, .71f), 0f, 0f);
                }
                else
                {
                    AddLayer(mask, new Rect(-.25f, -.375f, .5f, 0f), 0f, .88f); // 받침 중심에서 빛의 방향으로만 뻗는다.
                    AddLayer(contact, new Rect(-.34f, -.47f, .68f, .19f), 0f, 0f);
                }

                void AddLayer(Sprite layer, Rect area, float nearHeight, float farHeight)
                {
                    int first = projection.Count;
                    Bounds bounds = layer.bounds;
                    foreach (Vector2 point in layer.vertices)
                    {
                        float u = Mathf.InverseLerp(bounds.min.x, bounds.max.x, point.x);
                        float v = Mathf.InverseLerp(bounds.min.y, bounds.max.y, point.y);
                        Vector2 offset = Rect.NormalizedToPoint(area, new Vector2(u, v));
                        Vector3 local = frame.center + Vector3.Scale(frame.size, offset);
                        projection.Add(new ShadowVertex(localToShadow.MultiplyPoint3x4(local),
                            Mathf.Lerp(nearHeight, farHeight, v), 0f, isContact: farHeight == 0f));
                    }
                    uv.AddRange(layer.uv);
                    foreach (ushort index in layer.triangles)
                        submeshes[submesh].Add(first + index);
                }
            }

            _projection = new NativeArray<ShadowVertex>(projection.ToArray(), Allocator.Persistent);
            _vertices = new NativeArray<Vector3>(_projection.Length, Allocator.Persistent);
            _colors = new NativeArray<Color32>(_projection.Length, Allocator.Persistent);
            _materials = materials.ToArray();

            if (_vertices.Length > ushort.MaxValue) _mesh.indexFormat = IndexFormat.UInt32;
            _mesh.SetVertices(_vertices);
            _mesh.SetUVs(0, uv);
            _mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++)
                _mesh.SetTriangles(submeshes[i], i, false);
            _renderer.sharedMaterials = _materials;
        }

        private void DrawShadows(Vector2 projectionOffset, Vector3 positionOffset, float strength, float contactStrength, bool moonlight)
        {
            var job = new ProjectShadowsJob
            {
                Projection = _projection,
                Vertices = _vertices,
                Colors = _colors,
                ProjectionOffset = projectionOffset,
                PositionOffset = positionOffset,
                StageOne = _stageOne,
                ContactStrength = contactStrength,
                Tint = !_stageOne ? new Color32(0, 0, 0, 0) : moonlight ? new Color32(1, 2, 6, 0) : new Color32(20, 32, 56, 0),
                Strength = strength
            };
            if (_projection.Length >= 4096)
                job.Schedule(_projection.Length, 128).Complete();
            else
                for (int index = 0; index < _projection.Length; index++)
                    job.Execute(index);

            _mesh.SetVertices(_vertices, 0, _vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            _mesh.SetColors(_colors);
            _mesh.RecalculateBounds();
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        private struct ProjectShadowsJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<ShadowVertex> Projection;
            [WriteOnly] public NativeArray<Vector3> Vertices;
            [WriteOnly] public NativeArray<Color32> Colors;
            public Vector3 ProjectionOffset;
            public Vector3 PositionOffset;
            public float Strength;
            public float ContactStrength;
            public Color32 Tint;
            public bool StageOne;

            public void Execute(int index)
            {
                ShadowVertex point = Projection[index];
                Vertices[index] = point.Ground + ProjectionOffset * point.Height + PositionOffset * point.UnitsPerPixel;
                float opacity = StageOne ? Mathf.Lerp(119f, 18f, point.Height * point.Height) : Mathf.Lerp(92f, 26f, point.Height);
                var color = point.IsContact ? new Color32(20, 32, 56, 0) : Tint;
                color.a = (byte)Mathf.RoundToInt(opacity * (point.IsContact ? ContactStrength : Strength));
                Colors[index] = color;
            }
        }

        private readonly struct ShadowVertex
        {
            public readonly Vector3 Ground;
            public readonly float Height;
            public readonly float UnitsPerPixel;
            public readonly bool IsContact;

            public ShadowVertex(Vector3 ground, float height, float unitsPerPixel, bool isContact = false)
            {
                Ground = ground;
                Height = height;
                UnitsPerPixel = unitsPerPixel;
                IsContact = isContact;
            }
        }

        private readonly struct SpriteGeometry
        {
            public readonly Vector2[] Positions;
            public readonly Vector2[] Uv;
            public readonly ushort[] Indices;
            public readonly float GroundY;
            public readonly float HeightScale;

            public readonly Texture2D Texture;
            public readonly float ContactInset;
            public readonly bool HasMask;

            public readonly bool HasTreeContact;

            public SpriteGeometry(Sprite sprite, Sprite mask, bool hasTreeContact)
            {
                Sprite silhouette = mask != null ? mask : sprite;
                Texture = silhouette.texture;
                Positions = silhouette.vertices;
                Uv = silhouette.uv;
                Indices = silhouette.triangles;
                Bounds bounds = sprite.bounds;
                HasMask = mask != null;
                HasTreeContact = hasTreeContact;
                ContactInset = 0f;
                if (mask != null)
                {
                    Bounds source = mask.bounds;
                    var scale = new Vector2(bounds.size.x / source.size.x, bounds.size.y / source.size.y);
                    for (int i = 0; i < Positions.Length; i++)
                        Positions[i] = (Vector2)bounds.center + Vector2.Scale(Positions[i] - (Vector2)source.center, scale);
                    ContactInset = bounds.size.y < 4f ? bounds.size.y * .17f : 0f; // 나무는 줄기의 피벗에서 바로 투영한다.
                }
                GroundY = bounds.max.y > 0f ? 0f : bounds.min.y;
                HeightScale = 1f / Mathf.Max(HasMask ? bounds.size.y : bounds.max.y - GroundY, 1f); // Short props cast proportionally shorter shadows.
            }
        }

        private void OnDisable()
        {
            if (_mesh == null) return;
            _renderer.enabled = false;
            _hasShadow = false;
            if (_sun == null) return;
            _sun.transform.localPosition = _initialSunPosition;
            _sun.intensity = _daylightIntensity;
        }

        private void OnDestroy()
        {
            if (_projection.IsCreated) _projection.Dispose();
            if (_vertices.IsCreated) _vertices.Dispose();
            if (_colors.IsCreated) _colors.Dispose();
            if (_mesh != null) Destroy(_mesh);
            if (_materials == null) return;
            foreach (Material material in _materials)
                Destroy(material);
        }
    }
}
