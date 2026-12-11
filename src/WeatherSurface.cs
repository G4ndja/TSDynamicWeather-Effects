using System;
using System.IO;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class WeatherSurface : IDisposable
    {
        private const CameraEvent SurfaceEvent = CameraEvent.BeforeForwardAlpha;
        private const CameraEvent DropsEvent = CameraEvent.AfterImageEffects;
        private static readonly int SurfaceCopy = Shader.PropertyToID("_TSWeatherOpaqueCopy");
        private static readonly int DropsCopy = Shader.PropertyToID("_TSWeatherDropsCopy");
        private static readonly int Region = Shader.PropertyToID("_WeatherRegion");
        private static readonly int Params = Shader.PropertyToID("_WeatherParams");
        private static readonly int DepthStep = Shader.PropertyToID("_WeatherDepthStep");
        private static readonly int Puddles = Shader.PropertyToID("_WeatherPuddles");
        private static readonly int Projection = Shader.PropertyToID("_WeatherInvProjection");
        private static readonly int CameraToWorld = Shader.PropertyToID("_WeatherCameraToWorld");
        private static readonly int DropAspect = Shader.PropertyToID("_WeatherDropInvAspect");
        private readonly CommandBuffer _surfaces = new CommandBuffer { name = "TaleSpire weather on opaque surfaces" };
        private readonly CommandBuffer _droplets = new CommandBuffer { name = "TaleSpire screen droplets" };
        private readonly PuddleCoverage _coverage = new PuddleCoverage();
        private readonly ScreenDroplets _screenDrops = new ScreenDroplets();
        private readonly Stream _bundleStream;
        private readonly AssetBundle _bundle;
        private readonly Material _material;
        private readonly Texture2D _noise;
        private Camera _camera;
        private bool _surfaceHdr;
        private bool _surfaceAttached;
        private bool _dropsAttached;
        private float _wetness, _ripples, _puddles, _snowCover, _openSky;
        private int _dropWidth, _dropHeight;
        private GraphicsFormat _dropFormat;

        public WeatherSurface()
        {
            try
            {
                _bundleStream = typeof(WeatherSurface).Assembly.GetManifestResourceStream("TSDynamicWeather.Shader");
                if (_bundleStream == null) throw new InvalidOperationException("Weather shader resource is missing.");
                _bundle = AssetBundle.LoadFromStream(_bundleStream);
                var shader = _bundle != null ? _bundle.LoadAsset<Shader>("Assets/WeatherSurface.shader") : null;
                if (shader == null || !shader.isSupported)
                    throw new InvalidOperationException("Weather surface shader is unsupported.");
                _material = new Material(shader) { hideFlags = HideFlags.DontSave };
                // The bundle editor and the running game can use different color spaces.
                _material.SetFloat("_WeatherSnowLightScale", QualitySettings.activeColorSpace == ColorSpace.Linear ? 8f : 3.2f);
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
                name = "Weather surface Perlin noise", hideFlags = HideFlags.DontSave,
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
            in WeatherFrame frame, bool sheltered, in WeatherState state)
        {
            float rainStrength = frame.RainStrength;
            _wetness = state.WetSurfaces ? rainStrength : 0f;
            _ripples = state.SplashesAndRipples ? _wetness : 0f;
            _puddles = state.WetSurfaces ? frame.Puddles : 0f;
            _snowCover = frame.SnowCover;
            if (_camera == null) _openSky = sheltered ? 0f : 1f;
            _openSky = Mathf.MoveTowards(_openSky, sheltered ? 0f : 1f, Time.unscaledDeltaTime * 0.9f);
            if (_camera != camera || _surfaceHdr != camera.allowHDR)
            {
                Detach();
                _camera = camera;
                _surfaceHdr = camera.allowHDR;
                RecordSurfacePass();
                _dropWidth = _dropHeight = 0;
            }
            bool hasDepth = camera.actualRenderingPath == RenderingPath.DeferredShading ||
                (camera.depthTextureMode & DepthTextureMode.Depth) != 0;
            bool needsSurface = hasDepth && _coverage.Texture != null && (_wetness > 0f || _puddles > 0f || _snowCover > 0f);
            if (needsSurface) _coverage.Update(focus, sampleSurface);
            SetPass(SurfaceEvent, _surfaces, needsSurface, ref _surfaceAttached);
            float spawnDrops = (state.LensDroplets && !sheltered) ? rainStrength * _openSky : 0f;
            bool visibleDrops = _screenDrops.Update(Time.unscaledDeltaTime, spawnDrops, Mathf.Max(0.01f, camera.aspect));
            if (visibleDrops) PrepareDropsPass(camera);
            SetPass(DropsEvent, _droplets, visibleDrops, ref _dropsAttached);
        }

        private void RecordSurfacePass()
        {
            _surfaces.Clear();
            _surfaces.GetTemporaryRT(SurfaceCopy, -1, -1, 0, FilterMode.Bilinear,
                _surfaceHdr ? RenderTextureFormat.DefaultHDR : RenderTextureFormat.Default);
            _surfaces.Blit(BuiltinRenderTextureType.CameraTarget, SurfaceCopy);
            _surfaces.Blit(SurfaceCopy, BuiltinRenderTextureType.CameraTarget, _material, 0);
            _surfaces.ReleaseTemporaryRT(SurfaceCopy);
        }

        private void PrepareDropsPass(Camera camera)
        {
            int width = Mathf.Max(1, camera.scaledPixelWidth);
            int height = Mathf.Max(1, camera.scaledPixelHeight);
            var target = camera.targetTexture;
            var format = target != null ? target.graphicsFormat : SystemInfo.GetGraphicsFormat(DefaultFormat.LDR);
            if (_dropWidth == width && _dropHeight == height && _dropFormat == format) return;
            _dropWidth = width;
            _dropHeight = height;
            _dropFormat = format;
            _droplets.Clear();
            // Sample the full-size, post-processed scene. Only the droplet mesh writes back to the camera.
            _droplets.GetTemporaryRT(DropsCopy, width, height, 0, FilterMode.Bilinear, format);
            _droplets.Blit(BuiltinRenderTextureType.CameraTarget, DropsCopy);
            _droplets.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _droplets.DrawMesh(_screenDrops.Mesh, Matrix4x4.identity, _material, 0, 1);
            _droplets.ReleaseTemporaryRT(DropsCopy);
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
            if (_surfaceAttached)
            {
                _material.SetMatrix(Projection, GL.GetGPUProjectionMatrix(camera.projectionMatrix, false).inverse);
                _material.SetMatrix(CameraToWorld, camera.cameraToWorldMatrix);
                _material.SetVector(Region, _coverage.Texture == null ? Vector4.zero : _coverage.Region);
                _material.SetVector(Params, new Vector4(_wetness, _ripples, Time.unscaledTime, _snowCover));
                float stepX = 2.5f / Mathf.Max(1, camera.scaledPixelWidth);
                float stepY = 2.5f / Mathf.Max(1, camera.scaledPixelHeight);
                _material.SetVector(DepthStep, new Vector4(stepX, stepY, 0f, 0f));
                _material.SetFloat(Puddles, _puddles);
            }
            if (_dropsAttached)
                _material.SetFloat(DropAspect, 1f / Mathf.Max(0.01f, camera.aspect));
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
            _screenDrops.ClearImmediate();
            _wetness = _ripples = _puddles = _snowCover = _openSky = 0f;
        }

        public void Dispose()
        {
            Camera.onPreRender -= PrepareCamera;
            Detach();
            _surfaces.Release();
            _droplets.Release();
            _screenDrops.Dispose();
            _coverage.Dispose();
            if (_material != null) Object.Destroy(_material);
            if (_noise != null) Object.Destroy(_noise);
            if (_bundle != null) _bundle.Unload(true);
            _bundleStream?.Dispose();
        }
    }
}
