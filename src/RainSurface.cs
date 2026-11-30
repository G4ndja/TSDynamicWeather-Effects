using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainSurface : IDisposable
    {
        private const CameraEvent SurfaceEvent = CameraEvent.BeforeForwardAlpha;
        private const CameraEvent DropsEvent = CameraEvent.AfterForwardAlpha;
        private static readonly int Region = Shader.PropertyToID("_WeatherRegion");
        private static readonly int Params = Shader.PropertyToID("_WeatherParams");
        private static readonly int Puddles = Shader.PropertyToID("_WeatherPuddles");
        private static readonly int Projection = Shader.PropertyToID("_WeatherInvProjection");
        private static readonly int CameraToWorld = Shader.PropertyToID("_WeatherCameraToWorld");
        private readonly CommandBuffer _surfaces = new CommandBuffer { name = "TaleSpire wet opaque surfaces" };
        private readonly CommandBuffer _droplets = new CommandBuffer { name = "TaleSpire screen droplets" };
        private readonly PuddleCoverage _coverage = new PuddleCoverage();
        private readonly Stream _bundleStream;
        private readonly AssetBundle _bundle;
        private readonly Material _material;
        private readonly Texture2D _noise;
        private Camera _camera;
        private bool _hdr;
        private bool _surfaceAttached;
        private bool _dropsAttached;
        private float _wetness, _drops, _puddles, _openSky;

        public RainSurface()
        {
            try
            {
                _bundleStream = typeof(RainSurface).Assembly.GetManifestResourceStream("TSDynamicWeather.Shader");
                if (_bundleStream == null) throw new InvalidOperationException("Weather shader resource is missing.");
                _bundle = AssetBundle.LoadFromStream(_bundleStream);
                var shader = _bundle != null ? _bundle.LoadAsset<Shader>("Assets/WeatherSurface.shader") : null;
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("Weather surface shader is unsupported.");
                _material = new Material(shader) { hideFlags = HideFlags.DontSave };
                _noise = MakeNoise();
                _material.SetTexture("_WeatherNoise", _noise);
                if (_coverage.Texture != null) _material.SetTexture("_WeatherCover", _coverage.Texture);
                Camera.onPreRender += PrepareCamera;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private static Texture2D MakeNoise()
        {
            const int side = 128;
            var pixels = new Color32[side * side];
            for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                float u = (x + 0.5f) / side, v = (y + 0.5f) / side;
                float noise = 0.76f * TileNoise(u, v, 9f) + 0.24f * TileNoise(u, v, 25f);
                byte value = (byte)(Mathf.Clamp01(noise) * 255f);
                pixels[y * side + x] = new Color32(value, value, value, 255);
            }
            var texture = new Texture2D(side, side, TextureFormat.RGBA32, true, true)
            {
                name = "Rain puddle Perlin noise", hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }

        private static float TileNoise(float u, float v, float span)
        {
            float x = 18.7f + u * span, y = 42.4f + v * span;
            float blendU = Mathf.SmoothStep(0f, 1f, u), blendV = Mathf.SmoothStep(0f, 1f, v);
            return Mathf.Lerp(
                Mathf.Lerp(Mathf.PerlinNoise(x, y), Mathf.PerlinNoise(x - span, y), blendU),
                Mathf.Lerp(Mathf.PerlinNoise(x, y - span), Mathf.PerlinNoise(x - span, y - span), blendU), blendV);
        }

        public void Update(Camera camera, Vector3 focus, Func<float, float, Vector2> sampleSurface,
            float rainStrength, float puddles, bool sheltered)
        {
            _wetness = rainStrength;
            _puddles = puddles;
            if (_camera == null) _openSky = sheltered ? 0f : 1f;
            _openSky = Mathf.MoveTowards(_openSky, sheltered ? 0f : 1f, Time.unscaledDeltaTime * 2.2f);
            _drops = 0.58f * rainStrength * _openSky;
            if (_camera != camera || _hdr != camera.allowHDR)
            {
                Detach();
                _camera = camera;
                _hdr = camera.allowHDR;
                RecordPass(_surfaces, "_TSWeatherOpaqueCopy", 0);
                RecordPass(_droplets, "_TSWeatherDropsCopy", 1);
            }
            bool hasDepth = camera.actualRenderingPath == RenderingPath.DeferredShading ||
                (camera.depthTextureMode & DepthTextureMode.Depth) != 0;
            bool needsSurface = hasDepth && _coverage.Texture != null && (rainStrength > 0f || puddles > 0f);
            if (needsSurface) _coverage.Update(focus, sampleSurface);
            SetPass(SurfaceEvent, _surfaces, needsSurface, ref _surfaceAttached);
            SetPass(DropsEvent, _droplets, _drops > 0f, ref _dropsAttached);
        }

        private void RecordPass(CommandBuffer buffer, string copyName, int pass)
        {
            int copy = Shader.PropertyToID(copyName);
            buffer.Clear();
            buffer.GetTemporaryRT(copy, -1, -1, 0, FilterMode.Bilinear,
                _hdr ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default);
            buffer.Blit(BuiltinRenderTextureType.CameraTarget, copy);
            buffer.Blit(copy, BuiltinRenderTextureType.CameraTarget, _material, pass);
            buffer.ReleaseTemporaryRT(copy);
        }

        private void SetPass(CameraEvent stage, CommandBuffer buffer, bool active, ref bool attached)
        {
            if (active == attached) return;
            if (_camera != null)
            {
                if (active) _camera.AddCommandBuffer(stage, buffer);
                else _camera.RemoveCommandBuffer(stage, buffer);
            }
            attached = active;
        }

        private void PrepareCamera(Camera camera)
        {
            if (camera != _camera) return;
            _material.SetMatrix(Projection, GL.GetGPUProjectionMatrix(camera.projectionMatrix, false).inverse);
            _material.SetMatrix(CameraToWorld, camera.cameraToWorldMatrix);
            _material.SetVector(Region, _coverage.Texture == null ? Vector4.zero : _coverage.Region);
            _material.SetVector(Params, new Vector4(_wetness, _drops, Time.unscaledTime, camera.aspect));
            _material.SetFloat(Puddles, _puddles);
        }

        private void Detach()
        {
            SetPass(SurfaceEvent, _surfaces, false, ref _surfaceAttached);
            SetPass(DropsEvent, _droplets, false, ref _dropsAttached);
            _camera = null;
        }

        public void Stop()
        {
            Detach();
            _coverage.Clear();
            _wetness = _drops = _puddles = _openSky = 0f;
        }

        public void Dispose()
        {
            Camera.onPreRender -= PrepareCamera;
            Detach();
            _surfaces.Release();
            _droplets.Release();
            _coverage.Dispose();
            if (_material != null) Object.Destroy(_material);
            if (_noise != null) Object.Destroy(_noise);
            if (_bundle != null) _bundle.Unload(true);
            _bundleStream?.Dispose();
        }
    }
}
