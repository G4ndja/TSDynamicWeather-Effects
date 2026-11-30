using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class ScreenDroplets : IDisposable
    {
        private const int Capacity = 8;
        private const float VisibleRain = 0.002f;
        private readonly System.Random _random;
        private readonly Drop[] _drops = new Drop[Capacity];
        private readonly Vector3[] _vertices = new Vector3[Capacity * 4];
        private readonly Vector4[] _shape = new Vector4[Capacity * 4];
        private int _count;
        private int _meshCount;
        private float _untilSpawn = 0.4f;

        public Mesh Mesh { get; }

        private struct Drop
        {
            public Vector2 Origin;
            public float Age, Life, Radius, Stretch, Hold, Speed, Drift;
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
            float rainOpacity = Mathf.Sqrt(rain);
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
                float travel = slide * (0.35f + 0.65f * Mathf.Clamp01(slide / 2.5f));
                var center = drop.Origin + new Vector2(slide * drop.Drift, -travel * drop.Speed);
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(drop.Age / 0.3f));
                float disappear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((drop.Life - drop.Age) / 0.85f));
                float opacity = rainOpacity * grow * disappear;
                if (opacity > 0.001f)
                    WriteQuad(visible++, center, drop.Radius * Mathf.Lerp(0.72f, 1f, grow),
                        drop.Stretch + 0.22f * Mathf.Clamp01(slide / 2.5f), opacity, aspect);
                i++;
            }

            _untilSpawn -= seconds * rain;
            if (_untilSpawn <= 0f)
            {
                if (_count < Capacity) _drops[_count++] = NewDrop();
                _untilSpawn = Range(1.35f, 2.35f);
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

        private Drop NewDrop() => new Drop
        {
            Origin = new Vector2(Range(0.045f, 0.955f), Range(0.15f, 0.92f)),
            Life = Range(3.4f, 5.6f),
            Radius = Range(0.0042f, 0.0094f),
            Stretch = Range(0.95f, 1.32f),
            Hold = Range(0.35f, 1.15f),
            Speed = Range(0.007f, 0.018f),
            Drift = Range(-0.0015f, 0.0015f)
        };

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
            _untilSpawn = 0.4f;
            SetVisibleCount(0);
        }

        public void Dispose() => Object.Destroy(Mesh);
    }
}
