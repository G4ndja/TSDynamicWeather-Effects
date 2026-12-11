using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class PuddleCoverage : IDisposable
    {
        public static readonly Vector3 NoSurface = new Vector3(-1000000f, -1000000f, -1000000f);
        private const int Side = 48;
        private const int FillSamplesPerFrame = 12;
        private const int TrickleVerifyPerFrame = 2;
        private const int AnchorStep = 4;
        private const float UploadInterval = 0.16f;

        private struct Cell
        {
            public Vector2Int Position;
            public Vector3 Heights;
            public float SampledAt;
            public bool Sampled;
        }

        private readonly Cell[] _cache = new Cell[Side * Side];
        private readonly Vector4[] _pixels = new Vector4[Side * Side];
        private readonly Vector2Int[] _scanOrder = MakeScanOrder();
        private Vector2Int _origin;
        private Vector2Int _anchor;
        private int _fillCursor;
        private int _verifyCursor;
        private float _nextUpload;
        private bool _placed;
        private bool _dirty;

        public Texture2D Texture { get; }
        public Vector4 Region => new Vector4(_origin.x, _origin.y, Side, 1f / Side);
        public Vector4 SnowFocus { get; private set; }

        public PuddleCoverage()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat)) return;
            Texture = new Texture2D(Side, Side, TextureFormat.RGBAFloat, false, true)
            {
                name = "Weather surface heights",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        private static Vector2Int[] MakeScanOrder()
        {
            var samples = new Vector2Int[Side * Side];
            for (int i = 0; i < samples.Length; i++)
                samples[i] = new Vector2Int(i % Side, i / Side);
            Array.Sort(samples, (a, b) =>
                (a - new Vector2Int(Side / 2, Side / 2)).sqrMagnitude.CompareTo(
                    (b - new Vector2Int(Side / 2, Side / 2)).sqrMagnitude));
            return samples;
        }

        private static int Modulo(int value) => (value % Side + Side) % Side;

        private ref Cell At(Vector2Int position) =>
            ref _cache[Modulo(position.y) * Side + Modulo(position.x)];

        public void Update(Vector3 focus, Func<float, float, Vector3> sample)
        {
            if (Texture == null) return;
            float now = Time.unscaledTime;
            // Only unconfirmed openings below a slice need the conservative distance limit.
            const float outer = Side / 2 - AnchorStep - 1;
            SnowFocus = new Vector4(focus.x, focus.z, outer - 3f, outer);
            var anchor = new Vector2Int(Mathf.FloorToInt(focus.x / AnchorStep) * AnchorStep,
                Mathf.FloorToInt(focus.z / AnchorStep) * AnchorStep);
            bool moved = !_placed || anchor != _anchor;
            if (moved)
            {
                _anchor = anchor;
                _origin = anchor - new Vector2Int(Side / 2, Side / 2);
                _fillCursor = 0;
                _placed = true;
                _dirty = true;
            }

            // Each position maps to a unique cache slot until the anchor moves. Scan the window just once.
            int filled = 0;
            while (_fillCursor < _scanOrder.Length && filled < FillSamplesPerFrame)
            {
                Vector2Int position = _origin + _scanOrder[_fillCursor++];
                ref Cell cell = ref At(position);
                if (cell.Sampled && cell.Position == position) continue;
                Vector3 heights = sample(position.x + 0.5f, position.y + 0.5f);
                cell = new Cell { Position = position, Heights = heights, SampledAt = now, Sampled = true };
                _dirty = true;
                filled++;
            }

            // When all cells in the window are already known, verify only 2 cells/frame for live board edits
            // and mark dirty ONLY if tile/roof height actually changed (zero GPU uploads on static boards).
            if (filled == 0)
            {
                for (int i = 0; i < TrickleVerifyPerFrame; i++)
                {
                    Vector2Int position = _origin + _scanOrder[_verifyCursor];
                    _verifyCursor = (_verifyCursor + 1) % _scanOrder.Length;
                    ref Cell cell = ref At(position);
                    Vector3 heights = sample(position.x + 0.5f, position.y + 0.5f);
                    if (!cell.Sampled || cell.Position != position || !SameHeights(cell.Heights, heights))
                    {
                        cell = new Cell { Position = position, Heights = heights, Sampled = true,
                            SampledAt = cell.Sampled && cell.Position == position ? cell.SampledAt : now };
                        _dirty = true;
                    }
                }
            }

            if (!_dirty || (!moved && now < _nextUpload)) return;

            for (int i = 0; i < _pixels.Length; i++)
            {
                Vector2Int pos = _origin + new Vector2Int(i % Side, i / Side);
                ref Cell cell = ref At(pos);
                bool known = cell.Sampled && cell.Position == pos;
                Vector3 heights = known ? cell.Heights : NoSurface;
                // A checked column with no tile is open sky. An unvisited column is still unknown.
                _pixels[i] = new Vector4(heights.x, heights.y, heights.z, known ? cell.SampledAt : -1f);
            }
            Texture.SetPixelData(_pixels, 0);
            Texture.Apply(false, false);
            _nextUpload = now + UploadInterval;
            _dirty = false;
        }

        private static bool SameHeights(Vector3 a, Vector3 b) =>
            Mathf.Abs(a.x - b.x) <= 0.002f && Mathf.Abs(a.y - b.y) <= 0.002f && Mathf.Abs(a.z - b.z) <= 0.002f;

        public void Clear()
        {
            if (!_placed) return;
            Array.Clear(_cache, 0, _cache.Length);
            _placed = false;
            _dirty = false;
        }

        public void Dispose()
        {
            if (Texture != null) Object.Destroy(Texture);
        }
    }
}
