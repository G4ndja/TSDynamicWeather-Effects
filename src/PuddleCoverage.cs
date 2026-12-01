using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class PuddleCoverage : IDisposable
    {
        public static readonly Vector2 NoSurface = new Vector2(-1000000f, -1000000f);
        private const int Side = 48;
        private const int SamplesPerFrame = 32;
        private const int InitialSamples = 160;
        private const int AnchorStep = 4;
        private const float Expiry = 2.5f;

        private struct Cell
        {
            public Vector2Int Position;
            public Vector2 Heights;
            public float Expires;
        }

        private readonly Cell[] _cache = new Cell[Side * Side];
        private readonly Vector2[] _pixels = new Vector2[Side * Side];
        private readonly Vector2Int[] _scanOrder = MakeScanOrder();
        private Vector2Int _origin;
        private Vector2Int _anchor;
        private int _cursor;
        private float _nextUpload;
        private bool _placed;
        private bool _dirty;

        public Texture2D Texture { get; }
        public Vector4 Region => new Vector4(_origin.x, _origin.y, Side, 1f / Side);

        public PuddleCoverage()
        {
            if (!SystemInfo.SupportsTextureFormat(TextureFormat.RGFloat)) return;
            Texture = new Texture2D(Side, Side, TextureFormat.RGFloat, false, true)
            {
                name = "Rain exposed tiles",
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

        public void Update(Vector3 focus, Func<float, float, Vector2> sample)
        {
            if (Texture == null) return;
            float now = Time.unscaledTime;
            var anchor = new Vector2Int(Mathf.FloorToInt(focus.x / AnchorStep) * AnchorStep,
                Mathf.FloorToInt(focus.z / AnchorStep) * AnchorStep);
            bool initial = !_placed;
            bool moved = initial || anchor != _anchor;
            if (moved)
            {
                _anchor = anchor;
                _origin = anchor - new Vector2Int(Side / 2, Side / 2);
                _cursor = 0;
                _placed = true;
            }

            int budget = initial ? InitialSamples : SamplesPerFrame;
            int samples = 0;
            for (int visited = 0; visited < _scanOrder.Length && samples < budget; visited++)
            {
                Vector2Int position = _origin + _scanOrder[_cursor];
                _cursor = (_cursor + 1) % _scanOrder.Length;
                ref Cell cell = ref At(position);
                if (cell.Expires > now && cell.Position == position) continue;
                cell = new Cell
                {
                    Position = position,
                    Heights = sample(position.x + 0.5f, position.y + 0.5f),
                    Expires = now + Expiry
                };
                samples++;
            }
            _dirty |= samples > 0;
            if (!moved && (!_dirty || now < _nextUpload)) return;

            for (int i = 0; i < _pixels.Length; i++)
            {
                Vector2Int pos = _origin + new Vector2Int(i % Side, i / Side);
                ref Cell cell = ref At(pos);
                _pixels[i] = cell.Expires > 0f && cell.Position == pos ? cell.Heights : NoSurface;
            }
            Texture.SetPixelData(_pixels, 0);
            Texture.Apply(false, false);
            _nextUpload = now + 0.12f;
            _dirty = false;
        }

        public void Clear()
        {
            if (!_placed) return;
            Array.Clear(_cache, 0, _cache.Length);
            _placed = false;
        }

        public void Dispose()
        {
            if (Texture != null) Object.Destroy(Texture);
        }
    }
}
