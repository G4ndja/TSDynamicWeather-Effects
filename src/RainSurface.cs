using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainSurface : IDisposable
    {
        private const CameraEvent Pass = CameraEvent.AfterForwardAlpha;
        private static readonly int SceneCopy = Shader.PropertyToID("_TSWeatherSceneCopy");
        private static readonly int Region = Shader.PropertyToID("_WeatherRegion");
        private static readonly int Params = Shader.PropertyToID("_WeatherParams");
        private static readonly int Puddles = Shader.PropertyToID("_WeatherPuddles");
        private static readonly int Projection = Shader.PropertyToID("_WeatherInvProjection");
        private static readonly int CameraToWorld = Shader.PropertyToID("_WeatherCameraToWorld");
        private readonly CommandBuffer _commands = new CommandBuffer { name = "TaleSpire rain surfaces and droplets" };
        private readonly PuddleCoverage _coverage = new PuddleCoverage();
        private readonly Stream _bundleStream;
        private readonly AssetBundle _bundle;
        private readonly Material _material;
        private readonly Texture2D _noise;
        private Camera _camera;
        private bool _requestedDepth;
        private bool _hdr;
        private bool _deferred;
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

        public void Update(Camera camera, Vector3 focus, Func<float, float, float> sampleSurface,
            float rainStrength, float puddles, bool sheltered)
        {
            _coverage.Update(focus, sampleSurface);
            _wetness = rainStrength;
            _puddles = puddles;
            _openSky = Mathf.MoveTowards(_openSky, sheltered ? 0f : 1f, Time.unscaledDeltaTime * 2.2f);
            _drops = 0.58f * rainStrength * _openSky;
            bool deferred = camera.actualRenderingPath == RenderingPath.DeferredShading;
            if (_camera == camera && _hdr == camera.allowHDR && _deferred == deferred) return;
            Detach();
            _camera = camera;
            _hdr = camera.allowHDR;
            _deferred = deferred;
            // Deferred cameras already have the scene depth buffer.
            _requestedDepth = !_deferred && (camera.depthTextureMode & DepthTextureMode.Depth) == 0;
            if (_requestedDepth) camera.depthTextureMode |= DepthTextureMode.Depth;
            _commands.Clear();
            _commands.GetTemporaryRT(SceneCopy, -1, -1, 0, FilterMode.Bilinear,
                _hdr ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default);
            _commands.Blit(BuiltinRenderTextureType.CameraTarget, SceneCopy);
            _commands.Blit(SceneCopy, BuiltinRenderTextureType.CameraTarget, _material);
            _commands.ReleaseTemporaryRT(SceneCopy);
            _camera.AddCommandBuffer(Pass, _commands);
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
            if (_camera != null)
            {
                _camera.RemoveCommandBuffer(Pass, _commands);
                if (_requestedDepth) _camera.depthTextureMode &= ~DepthTextureMode.Depth;
            }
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
            _commands.Release();
            _coverage.Dispose();
            if (_material != null) Object.Destroy(_material);
            if (_noise != null) Object.Destroy(_noise);
            if (_bundle != null) _bundle.Unload(true);
            _bundleStream?.Dispose();
        }
    }
}
