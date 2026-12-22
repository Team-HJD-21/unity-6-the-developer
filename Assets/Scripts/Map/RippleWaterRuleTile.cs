using UnityEngine;
using UnityEngine.Tilemaps;

namespace Map
{
    public sealed class RippleWaterRuleTile : RuleTile
    {
        [SerializeField] private Sprite calmWater;
        [SerializeField] private Sprite[] rippleFrames;
        [SerializeField] private Sprite[] leftBankFrames;
        [SerializeField] private Sprite[] rightBankFrames;
        [SerializeField] private RectInt[] downstreamAreas;
        [SerializeField] private RectInt pondArea;
        [SerializeField, Min(1)] private int seaRippleSpacing = 1;

        private const int Frames = 4;
        private const int Cycle = 28;
        private Sprite[][] cycles;

        private Sprite[][] leftCycles, rightCycles;

        private void OnValidate() => cycles = leftCycles = rightCycles = null;

        private static void ApplyBank(Sprite[] frames, ref Sprite[][] cache, uint seed, ref TileAnimationData data)
        {
            cache ??= new Sprite[frames.Length][];
            int index = (int)(seed % frames.Length);
            if (cache[index] == null)
            {
                var sequence = new Sprite[Frames];
                int first = index / Frames * Frames;
                for (int i = 0; i < Frames; i++)
                    sequence[i] = frames[first + (index + i) % Frames];
                cache[index] = sequence;
            }
            data.animatedSprites = cache[index];
        }

        private bool FlowsDown(Vector3Int position)
        {
            if (downstreamAreas == null) return false;
            foreach (var area in downstreamAreas)
                if (area.Contains((Vector2Int)position)) return true;
            return false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void RegisterWaterRefresh()
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= RefreshWater;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += RefreshWater;
        }

        private static void RefreshWater(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            foreach (var root in scene.GetRootGameObjects())
            foreach (var map in root.GetComponentsInChildren<Tilemap>(true))
            {
                var tiles = new TileBase[map.GetUsedTilesCount()];
                map.GetUsedTilesNonAlloc(tiles);
                foreach (var tile in tiles)
                {
                    if (!(tile is RippleWaterRuleTile)) continue;
                    map.RefreshAllTiles();
                    break;
                }
            }
        }

        private static uint RippleSeed(Vector3Int position)
        {
            uint seed = unchecked((uint)position.x * 0x9e3779b1u + (uint)position.y * 0x85ebca77u);
            seed = unchecked((seed ^ (seed >> 16)) * 0x7feb352du);
            return seed ^ (seed >> 15);
        }

        private bool IsCalmSea(Vector3Int position) =>
            seaRippleSpacing > 1 && !pondArea.Contains((Vector2Int)position) &&
            !FlowsDown(position) && RippleSeed(position) % seaRippleSpacing != 0;

        public override void GetTileData(Vector3Int position, ITilemap tilemap, ref TileData data)
        {
            base.GetTileData(position, tilemap, ref data);
            if (!calmWater || !IsCalmSea(position)) return;
            var bank = new TileAnimationData();
            if (!base.GetTileAnimationData(position, tilemap, ref bank)) data.sprite = calmWater;
        }

        public override bool GetTileAnimationData(Vector3Int position, ITilemap tilemap, ref TileAnimationData data)
        {
            if (!Application.isPlaying) return false; // 편집 중에는 RuleTile의 기본 스프라이트만 저장한다.
            uint seed = RippleSeed(position);
            if (base.GetTileAnimationData(position, tilemap, ref data))
            {
                var first = data.animatedSprites[0];
                if (leftBankFrames is { Length: >= Frames } && leftBankFrames.Length % Frames == 0 && first == leftBankFrames[0])
                    ApplyBank(leftBankFrames, ref leftCycles, seed, ref data);
                else if (rightBankFrames is { Length: >= Frames } && rightBankFrames.Length % Frames == 0 && first == rightBankFrames[0])
                    ApplyBank(rightBankFrames, ref rightCycles, seed, ref data);
                return true;
            }
            if (IsCalmSea(position) || !calmWater || rippleFrames == null || rippleFrames.Length < Frames) return false;

            // 같은 시작점의 칸끼리 잔잔한 구간을 포함한 프레임을 공유한다.
            int variants = rippleFrames.Length / Frames;
            cycles ??= new Sprite[variants * Cycle][];
            int index = (int)(seed % cycles.Length);
            bool downstream = FlowsDown(position);
            if (downstream)
            {
                // 위쪽 칸이 먼저 재생되도록 하고 가로로 긴 띠가 생기지 않게 시차를 둔다.
                int phase = position.y + Mathf.RoundToInt(3f * Mathf.Sin(position.x * 0.55f)) + (int)(seed & 1u);
                index = index / Cycle * Cycle + (phase % Cycle + Cycle) % Cycle;
            }
            if (cycles[index] == null)
            {
                var sequence = new Sprite[Cycle];
                int first = index / Cycle * Frames;
                for (int i = 0; i < Cycle; i++)
                {
                    int frame = (i + index) % Cycle;
                    sequence[i] = frame < Frames * 2 ? rippleFrames[first + frame % Frames] : calmWater;
                }
                cycles[index] = sequence;
            }
            data.animatedSprites = cycles[index];
            data.animationSpeed = downstream ? 2.75f : 2.25f + (seed >> 16) * (1f / 65535f);
            return true;
        }
    }
}
