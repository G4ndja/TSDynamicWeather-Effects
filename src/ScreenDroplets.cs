using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class ScreenDroplets : IDisposable
    {
        private const int Capacity = 28;
        private const float VisibleRain = 0.002f;
        private readonly System.Random _random;
        private readonly Drop[] _drops = new Drop[Capacity];
        private readonly Vector3[] _vertices = new Vector3[Capacity * 4];
        private readonly Vector4[] _shape = new Vector4[Capacity * 4];
        private int _count;
        private int _meshCount;
        private float _untilSpawn = 0.18f;

        public Mesh Mesh { get; }

        private struct Drop
        {
            public Vector2 Origin;
            public float Age, Life, Radius, Stretch, Hold, Speed, Drift, WobblePhase;
        }

        public ScreenDroplets(System.Random random = null)
        {
            _random = random ?? new System.Random();
            Mesh = new Mesh { name = "TaleSpire screen droplets", hideFlags = HideFlags.DontSave };
            Mesh.MarkDynamic();
            Mesh.bounds = new Bounds(Vector3.zero, new Vector3(2f, 2f, 1f));
            var triangles = new int[Capacity * 6];
            for (int i = 0; i < Capacity; i++)
            {
                int v = 4 * i;
                int t = 6 * i;
                triangles[t] = v;
                triangles[t + 1] = v + 2;
                triangles[t + 2] = v + 1;
                triangles[t + 3] = v + 1;
                triangles[t + 4] = v + 2;
                triangles[t + 5] = v + 3;
            }
            Mesh.SetVertices(_vertices, 0, _vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            Mesh.SetUVs(0, _shape, 0, _shape.Length, MeshUpdateFlags.DontRecalculateBounds);
            Mesh.SetTriangles(triangles, 0, false);
            _meshCount = Capacity;
            SetVisibleCount(0);
        }

        public bool Update(float seconds, float rain, float aspect)
        {
            if (rain <= VisibleRain)
            {
                Reset();
                return false;
            }

            int visible = 0;
            float rainOpacity = Mathf.Clamp01(0.42f + 0.58f * Mathf.Sqrt(rain));
            for (int i = 0; i < _count;)
            {
                ref Drop drop = ref _drops[i];
                drop.Age += seconds;
                if (drop.Age >= drop.Life)
                {
                    _drops[i] = _drops[--_count];
                    continue;
                }

                float slide = Mathf.Max(0f, drop.Age - drop.Hold);
                float travel = slide * (0.40f + 0.60f * Mathf.Clamp01(slide / 2.2f));
                float wobble = slide > 0f ? Mathf.Sin(slide * 5.2f + drop.WobblePhase) * 0.0022f : 0f;
                var center = drop.Origin + new Vector2(slide * drop.Drift + wobble, -travel * drop.Speed);
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(drop.Age / 0.24f));
                float disappear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((drop.Life - drop.Age) / 0.90f));
                float opacity = rainOpacity * grow * disappear;
                if (opacity > 0.002f && center.y > -0.06f)
                {
                    float dynamicStretch = drop.Stretch + 0.30f * Mathf.Clamp01(slide / 1.8f);
                    WriteQuad(visible++, center, drop.Radius * Mathf.Lerp(0.76f, 1f, grow),
                        dynamicStretch, opacity, aspect);
                }
                i++;
            }

            _untilSpawn -= seconds * Mathf.Lerp(0.55f, 1.35f, Mathf.Clamp01(rain));
            while (_untilSpawn <= 0f)
            {
                if (_count < Capacity) _drops[_count++] = NewDrop();
                _untilSpawn += Range(0.24f, 0.52f);
            }
            if (visible > 0)
            {
                // Keep buffer sizes fixed so existing indices remain valid while updating channels.
                Mesh.SetVertices(_vertices, 0, _vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
                Mesh.SetUVs(0, _shape, 0, _shape.Length, MeshUpdateFlags.DontRecalculateBounds);
            }
            SetVisibleCount(visible);
            return visible > 0;
        }

        private void SetVisibleCount(int count)
        {
            if (_meshCount == count) return;
            var subMesh = new SubMeshDescriptor(0, count * 6)
            {
                bounds = Mesh.bounds,
                vertexCount = count * 4
            };
            Mesh.SetSubMesh(0, subMesh, MeshUpdateFlags.DontRecalculateBounds);
            _meshCount = count;
        }

        private Drop NewDrop()
        {
            bool large = _random.NextDouble() < 0.32;
            return new Drop
            {
                Origin = new Vector2(Range(0.035f, 0.965f), Range(0.14f, 0.96f)),
                Life = large ? Range(4.2f, 6.4f) : Range(3.2f, 5.2f),
                Radius = large ? Range(0.019f, 0.029f) : Range(0.010f, 0.018f),
                Stretch = large ? Range(1.08f, 1.42f) : Range(0.98f, 1.24f),
                Hold = large ? Range(0.25f, 0.85f) : Range(0.45f, 1.35f),
                Speed = large ? Range(0.022f, 0.048f) : Range(0.008f, 0.022f),
                Drift = Range(-0.003f, 0.003f),
                WobblePhase = Range(0f, Mathf.PI * 2f)
            };
        }

        private float Range(float from, float to) => from + (to - from) * (float)_random.NextDouble();

        private void WriteQuad(int index, Vector2 center, float radius, float stretch, float opacity, float aspect)
        {
            Vector2 size = new Vector2(radius / aspect, radius * stretch);
            int start = index * 4;
            SetCorner(start, center, size, -1f, -1f, opacity);
            SetCorner(start + 1, center, size, 1f, -1f, opacity);
            SetCorner(start + 2, center, size, -1f, 1f, opacity);
            SetCorner(start + 3, center, size, 1f, 1f, opacity);
        }

        private void SetCorner(int index, Vector2 center, Vector2 size, float x, float y, float opacity)
        {
            _vertices[index] = new Vector3(2f * (center.x + x * size.x) - 1f,
                2f * (center.y + y * size.y) - 1f, 0f);
            _shape[index] = new Vector4(x, y, size.y, opacity);
        }

        public void Reset()
        {
            _count = 0;
            _untilSpawn = 0.18f;
            SetVisibleCount(0);
        }

        public void Dispose() => Object.Destroy(Mesh);
    }
}
