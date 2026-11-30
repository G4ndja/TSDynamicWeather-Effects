using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal enum WeatherKind { Off, Rain, Snow }
    internal enum Intensity { Light, Moderate, Heavy }

    internal sealed class WeatherEmitter : IDisposable
    {
        private readonly GameObject _host;
        private readonly ParticleSystem _particles;
        private readonly ParticleSystemRenderer _renderer;
        private readonly Material _material;
        private readonly Texture2D _texture;
        private WeatherKind _kind;
        private Intensity _level;
        private Camera _camera;
        private Vector3 _box;

        public WeatherEmitter(Transform parent)
        {
            _host = new GameObject("TSDynamicWeatherEffects.Precipitation");
            _host.hideFlags = HideFlags.DontSave;
            _host.SetActive(false);
            _host.transform.SetParent(parent, false);
            try
            {
                _particles = _host.AddComponent<ParticleSystem>();
                _renderer = _host.GetComponent<ParticleSystemRenderer>();
                var main = _particles.main;
                main.playOnAwake = false;
                main.loop = true;
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                main.scalingMode = ParticleSystemScalingMode.Shape;
                main.cullingMode = ParticleSystemCullingMode.Automatic;
                main.startSpeed = 0f;

                var shape = _particles.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Box;
                var velocity = _particles.velocityOverLifetime;
                velocity.enabled = true;
                velocity.space = ParticleSystemSimulationSpace.World;
                var color = _particles.colorOverLifetime;
                var fade = new Gradient();
                fade.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.10f),
                            new GradientAlphaKey(1f, 0.76f), new GradientAlphaKey(0f, 1f) });
                color.enabled = true;
                color.color = fade;

                Shader shader = FindParticleShader(_renderer.sharedMaterial);
                _material = new Material(shader) { name = "Weather particles", hideFlags = HideFlags.DontSave };
                _texture = MakeParticleTexture();
                _material.mainTexture = _texture;
                _renderer.sharedMaterial = _material;
                _renderer.shadowCastingMode = ShadowCastingMode.Off;
                _renderer.receiveShadows = false;
                _renderer.lightProbeUsage = LightProbeUsage.Off;
                _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                _renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                _renderer.sortMode = ParticleSystemSortMode.None;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static Shader FindParticleShader(Material fallback)
        {
            foreach (string name in new[] { "Legacy Shaders/Particles/Alpha Blended", "Sprites/Default" })
            {
                Shader shader = Shader.Find(name);
                if (shader != null && shader.isSupported) return shader;
            }
            if (fallback != null && fallback.shader.isSupported && fallback.HasProperty("_MainTex"))
                return fallback.shader;
            throw new InvalidOperationException("No supported transparent particle shader available.");
        }

        private static Texture2D MakeParticleTexture()
        {
            const int side = 32;
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (2f * x + 1f) / side - 1f;
                float v = (2f * y + 1f) / side - 1f;
                float opacity = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - u * u - v * v) * 1.4f));
                pixels[y * side + x] = new Color32(255, 255, 255, (byte)(255f * opacity));
            }
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
            {
                name = "Weather falloff", hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        public void Stop()
        {
            if (_kind == WeatherKind.Off) return;
            _particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            _host.SetActive(false);
            _camera = null;
            _kind = WeatherKind.Off;
        }

        public void Show(Camera camera, float boardHeight, WeatherKind kind, Intensity level)
        {
            if (kind == WeatherKind.Off || camera == null || !camera.isActiveAndEnabled || camera.cullingMask == 0)
            {
                Stop();
                return;
            }
            var view = camera.transform;
            Vector3 forward = view.forward;
            float focus = Mathf.Abs(forward.y) > 0.05f ? (boardHeight - view.position.y) / forward.y : 0f;
            float near = camera.nearClipPlane;
            float depth = Mathf.Clamp(focus > 0f ? focus * 0.60f : 6f, near + 0.75f, Mathf.Max(20f, near + 0.75f));
            float halfHeight = camera.orthographic ? camera.orthographicSize :
                depth * Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad);
            float height = Mathf.Max(1f, halfHeight * 2f);
            float width = height * camera.aspect;
            float thickness = Mathf.Min(5f, (depth - near) * 0.8f);
            Vector3 screenUp = Vector3.up - forward * forward.y;
            Vector3 center = view.position + forward * depth + screenUp * (0.16f * height);
            Transform emitter = _host.transform;
            float travelSquared = (center - emitter.position).sqrMagnitude;
            bool restart = _camera != camera || _kind != kind || _level != level;
            bool jumped = !restart && (travelSquared > height * height || Vector3.Dot(forward, emitter.forward) < 0.5f);

            if (restart || jumped)
                _particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (_kind != kind || _level != level) Configure(kind, level);
            if ((camera.cullingMask & (1 << _host.layer)) == 0)
            {
                for (int layer = 0; layer < 32; layer++)
                    if ((camera.cullingMask & (1 << layer)) != 0) { _host.layer = layer; break; }
            }
            if (restart || travelSquared > 0.000001f || emitter.rotation != view.rotation)
                emitter.SetPositionAndRotation(center, view.rotation);
            var box = new Vector3(width * 1.22f, height * 1.32f, thickness);
            if (restart || (box - _box).sqrMagnitude > 0.0004f * box.sqrMagnitude)
            {
                var shape = _particles.shape;
                shape.scale = box;
                _box = box;
            }
            _camera = camera;
            _kind = kind;
            _level = level;
            if (restart || jumped)
            {
                _host.SetActive(true);
                _particles.Play(false);
            }
        }

        private void Configure(WeatherKind kind, Intensity level)
        {
            bool rain = kind == WeatherKind.Rain;
            int rate;
            int cap;
            switch (level)
            {
                case Intensity.Light: rate = rain ? 90 : 20; cap = rain ? 160 : 110; break;
                case Intensity.Heavy: rate = rain ? 400 : 108; cap = rain ? 680 : 550; break;
                default: rate = rain ? 210 : 57; cap = rain ? 360 : 300; break;
            }
            var main = _particles.main;
            main.maxParticles = cap;
            main.startLifetime = rain ? new ParticleSystem.MinMaxCurve(1.10f, 1.65f) :
                new ParticleSystem.MinMaxCurve(3.20f, 5f);
            main.startSize = rain ? new ParticleSystem.MinMaxCurve(0.022f, 0.038f) :
                new ParticleSystem.MinMaxCurve(0.045f, 0.095f);
            main.startColor = rain ? new Color(0.72f, 0.85f, 1f, 0.68f) : new Color(0.94f, 0.97f, 1f, 0.92f);
            var velocity = _particles.velocityOverLifetime;
            velocity.x = rain ? new ParticleSystem.MinMaxCurve(-1.9f, -1.5f) : new ParticleSystem.MinMaxCurve(-0.55f, 0.22f);
            velocity.y = rain ? new ParticleSystem.MinMaxCurve(-13f, -10f) : new ParticleSystem.MinMaxCurve(-1.7f, -0.9f);
            velocity.z = rain ? new ParticleSystem.MinMaxCurve(0.25f, 0.38f) : new ParticleSystem.MinMaxCurve(-0.24f, 0.38f);
            var emission = _particles.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;

            _renderer.renderMode = rain ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            _renderer.lengthScale = rain ? 3f : 1f;
            _renderer.velocityScale = rain ? 0.012f : 0f;
        }

        public void Dispose()
        {
            if (_host != null) { _host.SetActive(false); Object.Destroy(_host); }
            if (_material != null) Object.Destroy(_material);
            if (_texture != null) Object.Destroy(_texture);
        }
    }
}
