using System;
using System.Runtime.CompilerServices;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class ScreenDroplets : IDisposable
    {
        private const int Capacity = 22;
        private const float SpawnThreshold = 0.005f;
        private readonly System.Random _random;
        private readonly Drop[] _drops = new Drop[Capacity];
        private readonly Vector3[] _vertices = new Vector3[Capacity * 4];
        private readonly Vector4[] _shape = new Vector4[Capacity * 4];
        private int _count;
        private int _meshCount;
        private float _untilSpawn = 0.22f;
        private float _presence;

        public Mesh Mesh { get; private set; }
        public int ActiveCount => _count;

        private struct Drop
        {
            public Vector2 Origin;
            public float Age, Life, Radius, Stretch, Hold, Speed, Drift, WobblePhase;
        }

        public ScreenDroplets(System.Random random = null, bool createMesh = true)
        {
            _random = random ?? new System.Random();
            if (createMesh) InitMesh();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void InitMesh()
        {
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

        public bool Update(float seconds, float spawnRain, float aspect)
        {
            bool spawning = spawnRain > SpawnThreshold;
            float targetPresence = spawning ? Mathf.Clamp01(Mathf.Sqrt(spawnRain)) : 0f;
            // Fade in briskly outdoors; fade out gently (~2.4s) when entering shelter or turning off droplets.
            float fadeSpeed = targetPresence > _presence ? 1.8f : 0.42f;
            _presence = Mathf.MoveTowards(_presence, targetPresence, seconds * fadeSpeed);

            if (!spawning && (_count == 0 || _presence <= 0.001f))
            {
                ClearImmediate();
                return false;
            }

            if (spawning)
            {
                _untilSpawn -= seconds * Mathf.Lerp(0.45f, 1.15f, Mathf.Clamp01(spawnRain));
                while (_untilSpawn <= 0f)
                {
                    if (_count < Capacity) _drops[_count++] = NewDrop();
                    _untilSpawn += Range(0.28f, 0.62f);
                }
            }

            int visible = 0;
            // Evaporate existing drops slightly faster when under shelter so they dry naturally.
            float ageRate = spawning ? 1f : 1.55f;
            for (int i = 0; i < _count;)
            {
                ref Drop drop = ref _drops[i];
                drop.Age += seconds * ageRate;
                if (drop.Age >= drop.Life)
                {
                    _drops[i] = _drops[--_count];
                    continue;
                }

                float slide = Mathf.Max(0f, drop.Age - drop.Hold);
                float travel = slide * (0.38f + 0.62f * Mathf.Clamp01(slide / 2.2f));
                float wobble = slide > 0f ? Mathf.Sin(slide * 5.0f + drop.WobblePhase) * 0.0011f : 0f;
                var center = drop.Origin + new Vector2(slide * drop.Drift + wobble, -travel * drop.Speed);
                float grow = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(drop.Age / 0.25f));
                float disappear = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((drop.Life - drop.Age) / 1.10f));
                float opacity = _presence * grow * disappear;
                if (opacity > 0.002f && center.y > -0.04f)
                {
                    float dynamicStretch = drop.Stretch + 0.16f * Mathf.Clamp01(slide / 2.0f);
                    WriteQuad(visible++, center, drop.Radius * Mathf.Lerp(0.78f, 1f, grow),
                        dynamicStretch, opacity, aspect);
                }
                i++;
            }

            if (visible > 0 && !ReferenceEquals(Mesh, null))
            {
                UploadMeshChannels();
            }
            SetVisibleCount(visible);
            return visible > 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void UploadMeshChannels()
        {
            // Keep buffer sizes fixed so existing indices remain valid while updating channels.
            Mesh.SetVertices(_vertices, 0, _vertices.Length, MeshUpdateFlags.DontRecalculateBounds);
            Mesh.SetUVs(0, _shape, 0, _shape.Length, MeshUpdateFlags.DontRecalculateBounds);
        }

        private void SetVisibleCount(int count)
        {
            if (_meshCount == count || ReferenceEquals(Mesh, null)) return;
            ApplySubMesh(count);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void ApplySubMesh(int count)
        {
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
            bool larger = _random.NextDouble() < 0.24;
            return new Drop
            {
                Origin = new Vector2(Range(0.04f, 0.96f), Range(0.14f, 0.95f)),
                Life = larger ? Range(3.8f, 5.6f) : Range(2.8f, 4.6f),
                Radius = larger ? Range(0.0072f, 0.0104f) : Range(0.0038f, 0.0068f),
                Stretch = larger ? Range(1.04f, 1.24f) : Range(0.96f, 1.14f),
                Hold = larger ? Range(0.35f, 0.95f) : Range(0.55f, 1.45f),
                Speed = larger ? Range(0.016f, 0.034f) : Range(0.006f, 0.016f),
                Drift = Range(-0.0018f, 0.0018f),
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

        public void ClearImmediate()
        {
            _count = 0;
            _presence = 0f;
            _untilSpawn = 0.22f;
            SetVisibleCount(0);
        }

        public void Dispose()
        {
            if (Mesh != null) Object.Destroy(Mesh);
        }
    }
}
