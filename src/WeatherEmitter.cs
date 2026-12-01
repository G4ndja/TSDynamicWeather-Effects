using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class WeatherEmitter : IDisposable
    {
        private const int MaxSplashesPerTick = 4;
        private readonly WeatherKind _kind;
        private readonly float _cullInterval;
        private readonly GameObject _host;
        private readonly ParticleSystem _particles;
        private readonly ParticleSystemRenderer _renderer;
        private readonly Material _material;
        private readonly Texture2D _texture;
        private readonly GameObject _splashHost;
        private readonly ParticleSystem _splashes;
        private readonly Material _splashMaterial;
        private readonly Texture2D _splashTexture;
        private readonly PrecipitationMask _mask;
        private readonly ParticleSystem.Particle[] _visibleParticles;
        private readonly int _tintProperty;
        private readonly Color _baseTint;
        private readonly float _lightRate;
        private readonly Color32 _particleColor;
        private WindStrength _wind = (WindStrength)(-1);
        private float _rate = -1f;
        private float _nextCullTime;
        private int _splashStride;
        private Camera _camera;
        private Vector3 _box;

        public WeatherEmitter(Transform parent, WeatherKind kind, PrecipitationMask mask)
        {
            _kind = kind;
            _mask = mask;
            bool rain = kind == WeatherKind.Rain;
            // Throttle CPU particle readback/upload on high-refresh monitors (60 Hz for rain, 36 Hz for snow).
            _cullInterval = rain ? (1f / 60f) : (1f / 36f);
            _lightRate = WeatherPresets.Rate(kind, Intensity.Light);
            _particleColor = rain ? new Color(0.76f, 0.87f, 1f, 0.72f) : new Color(0.95f, 0.98f, 1f, 0.94f);
            int layer = ResolveDefaultLayer();
            _host = new GameObject("TSDynamicWeatherEffects." + kind)
            {
                layer = layer,
                hideFlags = HideFlags.DontSave
            };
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
                    new[]
                    {
                        new GradientAlphaKey(0f, 0f),
                        new GradientAlphaKey(1f, 0.08f),
                        new GradientAlphaKey(1f, 0.78f),
                        new GradientAlphaKey(0f, 1f)
                    });
                color.enabled = true;
                color.color = fade;

                Shader shader = FindParticleShader(_renderer.sharedMaterial);
                _material = new Material(shader) { name = "Weather particles", hideFlags = HideFlags.DontSave };
                _tintProperty = Shader.PropertyToID(_material.HasProperty("_TintColor") ? "_TintColor" : "_Color");
                _baseTint = _material.HasProperty(_tintProperty) ? _material.GetColor(_tintProperty) : Color.white;
                _texture = rain ? MakeRainStreakTexture() : MakeSnowflakeTexture();
                _material.mainTexture = _texture;
                ConfigureRenderer(_renderer, _material);

                _visibleParticles = new ParticleSystem.Particle[rain ? 1200 : 960];
                ConfigureEmitter(rain);
                ApplyWind(WindStrength.Breeze);

                if (rain)
                {
                    _splashHost = new GameObject("TSDynamicWeatherEffects.RainSplashes")
                    {
                        layer = layer,
                        hideFlags = HideFlags.DontSave
                    };
                    _splashHost.SetActive(false);
                    _splashHost.transform.SetParent(parent, false);
                    _splashes = _splashHost.AddComponent<ParticleSystem>();
                    var splashRenderer = _splashHost.GetComponent<ParticleSystemRenderer>();
                    _splashTexture = MakeSplashRingTexture();
                    _splashMaterial = new Material(shader)
                    {
                        name = "Rain ground splashes",
                        hideFlags = HideFlags.DontSave,
                        mainTexture = _splashTexture
                    };
                    ConfigureRenderer(splashRenderer, _splashMaterial);
                    splashRenderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                    ConfigureSplashes();
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static int ResolveDefaultLayer()
        {
            int fx = LayerMask.NameToLayer("TransparentFX");
            return fx >= 0 ? fx : 0;
        }

        private static void ConfigureRenderer(ParticleSystemRenderer renderer, Material material)
        {
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            renderer.sortMode = ParticleSystemSortMode.None;
            renderer.minParticleSize = 0f;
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

        private static Texture2D MakeRainStreakTexture()
        {
            const int width = 16, height = 64;
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                float head = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(v / 0.18f));
                float tail = Mathf.Pow(Mathf.Clamp01((1f - v) / 0.82f), 1.35f);
                float axial = head * tail;
                for (int x = 0; x < width; x++)
                {
                    float u = (2f * (x + 0.5f) / width) - 1f;
                    float radial = Mathf.Clamp01(1f - u * u);
                    float opacity = Mathf.Clamp01(radial * radial * axial * 1.15f);
                    pixels[y * width + x] = new Color32(255, 255, 255, (byte)(255f * opacity));
                }
            }
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, true)
            {
                name = "Rain streak",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static Texture2D MakeSnowflakeTexture()
        {
            const int side = 32;
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (2f * (x + 0.5f) / side) - 1f;
                float v = (2f * (y + 0.5f) / side) - 1f;
                float r2 = u * u + v * v;
                float angle = Mathf.Atan2(v, u);
                float arms = 0.88f + 0.12f * Mathf.Cos(6f * angle);
                float radial = Mathf.Clamp01((1f - r2 / (arms * arms)) * 1.28f);
                float opacity = Mathf.SmoothStep(0f, 1f, radial);
                pixels[y * side + x] = new Color32(255, 255, 255, (byte)(255f * opacity));
            }
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
            {
                name = "Snowflake crystal",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static Texture2D MakeSplashRingTexture()
        {
            const int side = 32;
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (2f * (x + 0.5f) / side) - 1f;
                float v = (2f * (y + 0.5f) / side) - 1f;
                float r = Mathf.Sqrt(u * u + v * v);
                float ring = Mathf.SmoothStep(0.32f, 0.72f, r) * (1f - Mathf.SmoothStep(0.74f, 1f, r));
                float core = (1f - Mathf.SmoothStep(0f, 0.30f, r)) * 0.35f;
                float opacity = Mathf.Clamp01(ring + core);
                pixels[y * side + x] = new Color32(225, 238, 255, (byte)(255f * opacity));
            }
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true)
            {
                name = "Rain splash ring",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private void ConfigureSplashes()
        {
            var main = _splashes.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 96;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.cullingMode = ParticleSystemCullingMode.Automatic;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.14f, 0.23f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new Color(0.82f, 0.90f, 1f, 0.52f);

            var emission = _splashes.emission;
            emission.enabled = false;

            var size = _splashes.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.38f, 1f, 1.35f));

            var color = _splashes.colorOverLifetime;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.55f, 0.45f), new GradientAlphaKey(0f, 1f) });
            color.enabled = true;
            color.color = fade;
        }

        public void Stop()
        {
            if (_camera == null && !_host.activeSelf) return;
            _particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            _host.SetActive(false);
            if (_splashHost != null)
            {
                _splashes.Clear(false);
                _splashHost.SetActive(false);
            }
            _camera = null;
            _nextCullTime = 0f;
        }

        private void SyncCameraLayer(int cullingMask)
        {
            if ((cullingMask & (1 << _host.layer)) != 0) return;
            int fallback = (cullingMask & 1) != 0 ? 0 : -1;
            if (fallback < 0) return;
            _host.layer = fallback;
            if (_splashHost != null) _splashHost.layer = fallback;
        }

        public void Show(Camera camera, float boardHeight, float rate, WindStrength wind, bool spawnSplashes, in BoardSlice slice)
        {
            if (rate <= 0f || camera == null || !camera.isActiveAndEnabled)
            {
                Stop();
                return;
            }
            SyncCameraLayer(camera.cullingMask);
            if ((camera.cullingMask & (1 << _host.layer)) == 0)
            {
                Stop();
                return;
            }
            if (_wind != wind) ApplyWind(wind);

            var view = camera.transform;
            Vector3 forward = view.forward;
            float focus = Mathf.Abs(forward.y) > 0.05f ? (boardHeight - view.position.y) / forward.y : 0f;
            float near = camera.nearClipPlane;
            float depth = Mathf.Clamp(focus > 0f ? focus * 0.60f : 6f, near + 0.75f, Mathf.Max(20f, near + 0.75f));
            depth = slice.ExtendEmissionDepth(view.position, forward, depth, camera.farClipPlane);
            float halfHeight = camera.orthographic ? camera.orthographicSize :
                depth * Mathf.Tan(0.5f * camera.fieldOfView * Mathf.Deg2Rad);
            float height = Mathf.Max(1f, halfHeight * 2f);
            float width = height * camera.aspect;
            float thickness = Mathf.Min(5.5f, (depth - near) * 0.82f);
            Vector3 screenUp = Vector3.up - forward * forward.y;
            Vector3 center = view.position + forward * depth + screenUp * (0.16f * height);
            Transform emitter = _host.transform;
            float travelSquared = (center - emitter.position).sqrMagnitude;
            bool restart = _camera != camera;
            bool jumped = !restart && (travelSquared > height * height || Vector3.Dot(forward, emitter.forward) < 0.5f);

            // At wide tactical zoom-out, gently reduce raw particle count while keeping full visual opacity.
            float zoomOut = focus > 0f ? Mathf.InverseLerp(18f, 52f, focus) : 0f;
            float effectiveRate = rate * Mathf.Lerp(1f, 0.70f, zoomOut);

            if (restart || jumped)
                _particles.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            if (Mathf.Abs(_rate - effectiveRate) > 0.25f)
            {
                var emission = _particles.emission;
                emission.rateOverTime = effectiveRate;
                if (_material.HasProperty(_tintProperty))
                {
                    Color tint = _baseTint;
                    tint.a *= Mathf.Clamp01(rate / _lightRate);
                    _material.SetColor(_tintProperty, tint);
                }
                _rate = effectiveRate;
            }
            if (restart || travelSquared > 0.000001f || emitter.rotation != view.rotation)
                emitter.SetPositionAndRotation(center, view.rotation);
            var box = new Vector3(width * 1.24f, height * 1.34f, thickness);
            if (restart || (box - _box).sqrMagnitude > 0.0004f * box.sqrMagnitude)
            {
                var shape = _particles.shape;
                shape.scale = box;
                _box = box;
            }
            _camera = camera;
            if (restart || jumped)
            {
                _host.SetActive(true);
                _particles.Play(false);
                _nextCullTime = 0f;
            }

            // Disable tiny ground splash rings when zoomed very far out (> 38m) where they are sub-pixel anyway.
            bool activeSplashes = spawnSplashes && focus < 38f;
            if (_splashHost != null && _splashHost.activeSelf != activeSplashes)
            {
                if (!activeSplashes) _splashes.Clear(false);
                _splashHost.SetActive(activeSplashes);
            }

            float now = Time.unscaledTime;
            if (now >= _nextCullTime)
            {
                _nextCullTime = now + _cullInterval;
                CullParticles(slice, activeSplashes && _splashes != null);
            }
        }

        private void CullParticles(in BoardSlice slice, bool spawnSplashes)
        {
            int count = _particles.GetParticles(_visibleParticles);
            int kept = 0;
            int splashesEmitted = 0;
            bool updated = false;
            _splashStride = (_splashStride + 3) & 7;

            for (int i = 0; i < count; i++)
            {
                var particle = _visibleParticles[i];
                Vector3 position = particle.position;
                if (slice.Hides(position)) continue;
                bool known = _mask.TrySampleColumn(position, out bool sheltered, out float roofHeight);
                if (sheltered)
                {
                    if (spawnSplashes &&
                        splashesEmitted < MaxSplashesPerTick &&
                        particle.startColor.a > 0 &&
                        ((i + _splashStride) & 3) == 0 &&
                        roofHeight - position.y <= 0.48f)
                    {
                        var splashPos = new Vector3(position.x, roofHeight + 0.025f, position.z);
                        if (!slice.Hides(splashPos))
                        {
                            var emit = new ParticleSystem.EmitParams { position = splashPos };
                            _splashes.Emit(emit, 1);
                            splashesEmitted++;
                        }
                    }
                    continue;
                }

                // Pending samples keep the particle alive but hidden until its column is known.
                byte alpha = known ? _particleColor.a : (byte)0;
                if (particle.startColor.a != alpha)
                {
                    particle.startColor = new Color32(_particleColor.r, _particleColor.g, _particleColor.b, alpha);
                    updated = true;
                }
                _visibleParticles[kept] = particle;
                kept++;
            }
            if (updated || kept != count) _particles.SetParticles(_visibleParticles, kept);
        }

        private void ConfigureEmitter(bool rain)
        {
            var main = _particles.main;
            main.maxParticles = _visibleParticles.Length;
            main.startLifetime = rain
                ? new ParticleSystem.MinMaxCurve(1.05f, 1.55f)
                : new ParticleSystem.MinMaxCurve(3.40f, 5.20f);
            main.startSize = rain
                ? new ParticleSystem.MinMaxCurve(0.012f, 0.022f)
                : new ParticleSystem.MinMaxCurve(0.022f, 0.052f);
            main.startColor = (Color)_particleColor;
            if (!rain)
            {
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                var rotation = _particles.rotationOverLifetime;
                rotation.enabled = true;
                rotation.z = new ParticleSystem.MinMaxCurve(-1.1f, 1.1f);

                var noise = _particles.noise;
                noise.enabled = true;
                noise.separateAxes = false;
                noise.damping = true;
                noise.quality = ParticleSystemNoiseQuality.Low;
                noise.scrollSpeed = 0.22f;
            }

            var emission = _particles.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;

            _renderer.renderMode = rain ? ParticleSystemRenderMode.Stretch : ParticleSystemRenderMode.Billboard;
            _renderer.lengthScale = rain ? 3.8f : 1f;
            _renderer.velocityScale = rain ? 0.011f : 0f;
        }

        private void ApplyWind(WindStrength wind)
        {
            _wind = wind;
            var velocity = _particles.velocityOverLifetime;
            if (_kind == WeatherKind.Rain)
            {
                switch (wind)
                {
                    case WindStrength.Calm:
                        velocity.x = new ParticleSystem.MinMaxCurve(-0.42f, -0.18f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-13.4f, -10.4f);
                        velocity.z = new ParticleSystem.MinMaxCurve(0.06f, 0.18f);
                        break;
                    case WindStrength.Gale:
                        velocity.x = new ParticleSystem.MinMaxCurve(-4.35f, -3.25f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-15.0f, -11.8f);
                        velocity.z = new ParticleSystem.MinMaxCurve(0.60f, 1.02f);
                        break;
                    default:
                        velocity.x = new ParticleSystem.MinMaxCurve(-1.95f, -1.45f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-13.8f, -10.6f);
                        velocity.z = new ParticleSystem.MinMaxCurve(0.24f, 0.42f);
                        break;
                }
            }
            else
            {
                var noise = _particles.noise;
                switch (wind)
                {
                    case WindStrength.Calm:
                        velocity.x = new ParticleSystem.MinMaxCurve(-0.22f, 0.22f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-1.45f, -0.82f);
                        velocity.z = new ParticleSystem.MinMaxCurve(-0.20f, 0.20f);
                        noise.strength = 0.22f;
                        noise.frequency = 0.34f;
                        break;
                    case WindStrength.Gale:
                        velocity.x = new ParticleSystem.MinMaxCurve(-2.30f, -1.05f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-2.15f, -1.25f);
                        velocity.z = new ParticleSystem.MinMaxCurve(0.20f, 0.80f);
                        noise.strength = 0.76f;
                        noise.frequency = 0.52f;
                        break;
                    default:
                        velocity.x = new ParticleSystem.MinMaxCurve(-0.72f, 0.16f);
                        velocity.y = new ParticleSystem.MinMaxCurve(-1.70f, -0.95f);
                        velocity.z = new ParticleSystem.MinMaxCurve(-0.24f, 0.38f);
                        noise.strength = 0.42f;
                        noise.frequency = 0.42f;
                        break;
                }
            }
        }

        public void Dispose()
        {
            if (_host != null) { _host.SetActive(false); Object.Destroy(_host); }
            if (_splashHost != null) { _splashHost.SetActive(false); Object.Destroy(_splashHost); }
            if (_material != null) Object.Destroy(_material);
            if (_texture != null) Object.Destroy(_texture);
            if (_splashMaterial != null) Object.Destroy(_splashMaterial);
            if (_splashTexture != null) Object.Destroy(_splashTexture);
        }
    }
}
