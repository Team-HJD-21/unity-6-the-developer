using UnityEngine;
using UnityEngine.Tilemaps;

namespace Map
{
    [RequireComponent(typeof(Tilemap), typeof(TilemapRenderer))]
    public sealed class Stage2WaterfallPresentation : MonoBehaviour
    {
        [SerializeField] private Tilemap water;
        [SerializeField] private Tilemap land;
        [SerializeField] private TileBase surface;
        private static readonly RectInt[] StillWater = {
            new RectInt(70, -55, 25, 28),
            new RectInt(-72, 63, 20, 25),
            new RectInt(-15, 138, 61, 28)
        };
        [SerializeField] private Vector3Int[] waterfallFeet;
        [SerializeField] private Texture2D mistSheet;

        private const int FrameCount = 30;
        private const int FrameWidth = 96;
        private const int FrameHeight = 48;
        private const int SheetColumns = 4;
        private Sprite[] frames;
        private SpriteRenderer[] mist;
        private Material mistMaterial;

        private void Start()
        {
            var falls = GetComponent<Tilemap>();
            waterfallFeet = FindWaterfallFeet(falls);
            BuildWaterOverlay(falls);

            if (!mistSheet) return;
            frames = new Sprite[FrameCount];
            for (int i = 0; i < frames.Length; i++)
            {
                var rect = new Rect(i % SheetColumns * FrameWidth,
                    mistSheet.height - (i / SheetColumns + 1) * FrameHeight, FrameWidth, FrameHeight);
                frames[i] = Sprite.Create(mistSheet, rect, new Vector2(0.5f, 14f / FrameHeight), 16f);
            }

            var unlit = Resources.Load<Shader>("Stage2WaterfallMist");
            if (unlit) mistMaterial = new Material(unlit);
            mist = new SpriteRenderer[waterfallFeet.Length];
            for (int i = 0; i < mist.Length; i++)
            {
                var puff = new GameObject("Waterfall Mist");
                puff.transform.SetParent(transform, false);
                puff.transform.position = falls.GetCellCenterWorld(waterfallFeet[i]) + new Vector3(0f, .55f, 0f);
                puff.transform.localScale = new Vector3(2.2f, 1.05f, 1f);
                mist[i] = puff.AddComponent<SpriteRenderer>();
                if (mistMaterial) mist[i].sharedMaterial = mistMaterial;
                mist[i].color = new Color(.88f, .96f, 1f, .88f);
                mist[i].sortingLayerName = "Default";

            }
            Update();
        }

        private void BuildWaterOverlay(Tilemap falls)
        {
            if (!water || !land || !surface || !Resources.Load<Shader>("Stage1ShoreWaves")) return;
            var plungeZones = new Vector4[waterfallFeet.Length];
            for (int i = 0; i < plungeZones.Length; i++)
            {
                var foot = waterfallFeet[i];
                int left = foot.x;
                int right = foot.x;
                while (falls.HasTile(new Vector3Int(left - 1, foot.y, foot.z))) left--;
                while (falls.HasTile(new Vector3Int(right + 1, foot.y, foot.z))) right++;
                int top = foot.y;
                while (falls.HasTile(new Vector3Int(foot.x, top + 1, foot.z))) top++;
                var origin = water.CellToLocal(water.cellBounds.min);
                var center = water.transform.InverseTransformPoint(falls.GetCellCenterWorld(foot)) - origin;
                float halfWidth = (right - left + 1) * .5f;
                plungeZones[i] = new Vector4(center.x, center.y, halfWidth, top - foot.y + 1f);
            }

            var renderer = water.GetComponent<Stage1WaterFlow>();
            if (!renderer) renderer = water.gameObject.AddComponent<Stage1WaterFlow>();
            int overlayOrder = Mathf.Max(falls.GetComponent<TilemapRenderer>().sortingOrder,
                water.GetComponent<TilemapRenderer>().sortingOrder) + 1;
            renderer.Configure(land, surface, Flows, Depth, plungeZones, overlayOrder);

            float Flows(Vector2Int cell)
            {
                float weight = 1f;
                foreach (var area in StillWater)
                {
                    var center = area.center;
                    var offset = (Vector2)cell + Vector2.one * .5f - center;
                    var halfSize = (Vector2)area.size * .5f;
                    var boundary = new Vector2(Mathf.Abs(offset.x), Mathf.Abs(offset.y)) - halfSize;
                    var outside = Vector2.Max(boundary, Vector2.zero);
                    float signedDistance = outside.magnitude + Mathf.Min(Mathf.Max(boundary.x, boundary.y), 0f);
                    float variation = (Mathf.PerlinNoise((cell.x + 211) * .19f, (cell.y + 137) * .19f) - .5f) * 2.6f;
                    float transition = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-5f, 5f, signedDistance + variation));
                    weight = Mathf.Min(weight, transition);
                }
                return weight;
            }

            float Depth(Vector2Int cell, float distance)
            {
                float depth = distance;
                float noise = Mathf.PerlinNoise((cell.x + 410) * .13f, (cell.y + 310) * .13f);
                depth += Flows(cell) * Mathf.SmoothStep(0f, 12f, Mathf.InverseLerp(.53f, .8f, noise));


                return Mathf.Min(48f, depth);
            }
        }

        private static Vector3Int[] FindWaterfallFeet(Tilemap falls)
        {
            var remaining = new System.Collections.Generic.HashSet<Vector3Int>();
            foreach (var cell in falls.cellBounds.allPositionsWithin)
                if (falls.HasTile(cell)) remaining.Add(cell);

            var feet = new System.Collections.Generic.List<Vector3Int>();
            var pending = new System.Collections.Generic.Queue<Vector3Int>();
            while (remaining.Count > 0)
            {
                var iterator = remaining.GetEnumerator();
                iterator.MoveNext();
                var first = iterator.Current;
                remaining.Remove(first);
                pending.Enqueue(first);
                int lowest = first.y;
                int left = first.x;
                int right = first.x;
                while (pending.Count > 0)
                {
                    var cell = pending.Dequeue();
                    if (cell.y < lowest)
                    {
                        lowest = cell.y;
                        left = right = cell.x;
                    }
                    else if (cell.y == lowest)
                    {
                        left = Mathf.Min(left, cell.x);
                        right = Mathf.Max(right, cell.x);
                    }

                    Visit(cell + Vector3Int.left);
                    Visit(cell + Vector3Int.right);
                    Visit(cell + Vector3Int.up);
                    Visit(cell + Vector3Int.down);
                }
                feet.Add(new Vector3Int((left + right) / 2, lowest, first.z));
            }
            return feet.ToArray();

            void Visit(Vector3Int cell)
            {
                if (remaining.Remove(cell)) pending.Enqueue(cell);
            }
        }

        private void Update()
        {
            if (mist == null) return;
            int frame = (int)(Time.timeAsDouble * 15 % FrameCount);
            for (int i = 0; i < mist.Length; i++)
                mist[i].sprite = frames[(frame + i * 11) % FrameCount];
        }

        private void OnDestroy()
        {
            if (mistMaterial) Destroy(mistMaterial);
            if (frames == null) return;
            foreach (var frame in frames) Destroy(frame);
        }
    }
}
