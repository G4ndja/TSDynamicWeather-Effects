using System;
using System.Collections.Generic;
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
        private static readonly int SnowLayer = Shader.PropertyToID("_TSWeatherSnowLayer");
        private static readonly int RoofGrid = Shader.PropertyToID("_WeatherRoofGrid");
        private static readonly int RoofMap = Shader.PropertyToID("_WeatherRoofs");
        private static readonly int Deferred = Shader.PropertyToID("_WeatherDeferred");
        private static readonly int BaseAlbedo = Shader.PropertyToID("_TSWeatherBaseAlbedo");
        private static readonly int Indirect = Shader.PropertyToID("_TSWeatherIndirect");
        private static readonly int DropsCopy = Shader.PropertyToID("_TSWeatherDropsCopy");
        private static readonly int Region = Shader.PropertyToID("_WeatherRegion");
        private static readonly int Params = Shader.PropertyToID("_WeatherParams");
        private static readonly int DepthStep = Shader.PropertyToID("_WeatherDepthStep");
        private static readonly int Puddles = Shader.PropertyToID("_WeatherPuddles");
        private static readonly int Projection = Shader.PropertyToID("_WeatherInvProjection");
        private static readonly int CameraToWorld = Shader.PropertyToID("_WeatherCameraToWorld");
        private static readonly int DropAspect = Shader.PropertyToID("_WeatherDropInvAspect");
        private readonly CommandBuffer _surfaces = new CommandBuffer { name = "TaleSpire weather on opaque surfaces" };
        private readonly CommandBuffer _snow = new CommandBuffer { name = "TaleSpire snow on board materials" };
        private readonly CommandBuffer _droplets = new CommandBuffer { name = "TaleSpire screen droplets" };
        private readonly PuddleCoverage _coverage = new PuddleCoverage();
        private readonly ScreenDroplets _screenDrops = new ScreenDroplets();
        private readonly Stream _bundleStream;
        private readonly AssetBundle _bundle;
        private readonly Material _material;
        private readonly Texture2D _noise;
        private Texture2D _roofs;
        private readonly Func<List<Renderer>> _collectMiniatures;
        private readonly Plane[] _planes = new Plane[6];
        private Camera _camera;
        private CameraEvent _snowEvent;
        private bool _snowAttached;
        private bool _snowFailed;
        private bool _surfaceHdr;
        private bool _surfaceAttached;
        private bool _dropsAttached;
        private float _wetness, _ripples, _puddles, _snowCover, _openSky;
        private int _dropWidth, _dropHeight;
        private GraphicsFormat _dropFormat;

        public WeatherSurface(Func<List<Renderer>> collectMiniatures)
        {
            _collectMiniatures = collectMiniatures;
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

        public void SetSnowRoofs(SnowRoofMap map)
        {
            bool resize = _roofs == null || _roofs.width != map.Width || _roofs.height != map.Height;
            var texture = resize
                ? new Texture2D(map.Width, map.Height, TextureFormat.RFloat, false, true)
                    {
                        name = "Snow shelter on loaded tiles", hideFlags = HideFlags.DontSave,
                        filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
                    }
                : _roofs;
            try
            {
                texture.SetPixelData(map.Heights, 0);
                texture.Apply(false, false);
                if (resize) _material.SetTexture(RoofMap, texture);
                _material.SetVector(RoofGrid, new Vector4(map.MinX, map.MinZ, map.CellsPerUnit, 0f));
            }
            catch
            {
                if (resize) Object.Destroy(texture);
                throw;
            }
            if (resize && _roofs != null) Object.Destroy(_roofs);
            _roofs = texture;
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
            bool deferred = camera.actualRenderingPath == RenderingPath.DeferredShading;
            CameraEvent snowEvent = deferred ? CameraEvent.BeforeLighting : SurfaceEvent;
            if (_camera != camera || _surfaceHdr != camera.allowHDR || _snowEvent != snowEvent)
            {
                Detach();
                _camera = camera;
                _surfaceHdr = camera.allowHDR;
                _snowEvent = snowEvent;
                _material.SetFloat(Deferred, deferred ? (_surfaceHdr ? 2f : 1f) : 0f);
                RecordSurfacePass();
                _dropWidth = _dropHeight = 0;
            }
            bool hasDepth = deferred || (camera.depthTextureMode & DepthTextureMode.Depth) != 0;
            bool rain = hasDepth && _coverage.Texture != null && (_wetness > 0f || _puddles > 0f);
            if (_snowCover <= 0f) _snowFailed = false;
            bool snow = hasDepth && _snowCover > 0f && !_snowFailed;
            if (rain) _coverage.Update(focus, sampleSurface);
            SetPass(_snowEvent, _snow, snow, ref _snowAttached);
            SetPass(SurfaceEvent, _surfaces, rain, ref _surfaceAttached);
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

        private void RecordSnowPass()
        {
            _snow.Clear();
            bool deferred = _snowEvent == CameraEvent.BeforeLighting;
            _snow.GetTemporaryRT(SnowLayer, -1, -1, 0, FilterMode.Point, RenderTextureFormat.ARGB32,
                RenderTextureReadWrite.Linear);
            if (deferred)
            {
                if (_surfaceHdr)
                {
                    _snow.SetGlobalTexture(BaseAlbedo, BuiltinRenderTextureType.GBuffer0);
                    _snow.SetGlobalTexture(Indirect, BuiltinRenderTextureType.CameraTarget);
                }
                _snow.Blit(BuiltinRenderTextureType.GBuffer2, SnowLayer, _material, 2);
            }
            else
                _snow.Blit(BuiltinRenderTextureType.CameraTarget, SnowLayer, _material, 2);
            _snow.SetRenderTarget(SnowLayer);
            MaskMiniatures();
            // HDR stores indirect diffuse in the camera target before the deferred light pass.
            if (deferred && _surfaceHdr) _snow.Blit(SnowLayer, BuiltinRenderTextureType.CameraTarget, _material, 6);
            // Preserve the game's occlusion, lighting and normal maps. Only shallow grooves
            // bridged by snow need a replacement normal.
            _snow.Blit(SnowLayer, deferred ? BuiltinRenderTextureType.GBuffer0 : BuiltinRenderTextureType.CameraTarget, _material, 4);
            if (deferred) _snow.Blit(SnowLayer, BuiltinRenderTextureType.GBuffer2, _material, 5);
            _snow.ReleaseTemporaryRT(SnowLayer);
        }

        private void MaskMiniatures()
        {
            var renderers = _collectMiniatures();
            if (renderers.Count == 0) return;
            GeometryUtility.CalculateFrustumPlanes(_camera, _planes);
            foreach (var renderer in renderers)
            {
                if (renderer == null || !renderer.enabled || renderer.forceRenderingOff ||
                    !renderer.gameObject.activeInHierarchy || (_camera.cullingMask & (1 << renderer.gameObject.layer)) == 0 ||
                    !GeometryUtility.TestPlanesAABB(_planes, renderer.bounds)) continue;

                Mesh mesh;
                if (renderer is SkinnedMeshRenderer skin) mesh = skin.sharedMesh;
                else if (renderer is MeshRenderer && renderer.TryGetComponent(out MeshFilter filter)) mesh = filter.sharedMesh;
                else continue;
                if (mesh == null) continue;

                int count = mesh.subMeshCount;
                for (int submesh = 0; submesh < count; ++submesh)
                    _snow.DrawRenderer(renderer, _material, submesh, 3);
            }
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
            if (_surfaceAttached || _snowAttached)
            {
                _material.SetMatrix(Projection, GL.GetGPUProjectionMatrix(camera.projectionMatrix, false).inverse);
                _material.SetMatrix(CameraToWorld, camera.cameraToWorldMatrix);
                _material.SetVector(Region, _coverage.Texture == null ? Vector4.zero : _coverage.Region);
                _material.SetVector(Params, new Vector4(_wetness, _ripples, Time.unscaledTime, _snowCover));
                float pixelX = 1f / Mathf.Max(1, camera.scaledPixelWidth);
                float pixelY = 1f / Mathf.Max(1, camera.scaledPixelHeight);
                _material.SetVector(DepthStep, new Vector4(2.5f * pixelX, 2.5f * pixelY, pixelX, pixelY));
                _material.SetFloat(Puddles, _puddles);
                // Revisit moving, newly loaded and polymorphed figures just before the board camera renders.
                if (_snowAttached)
                {
                    try { RecordSnowPass(); }
                    catch (Exception error)
                    {
                        // This callback runs outside LateUpdate. Discard the partial buffer before
                        // Unity executes it and keep rain and lens droplets running independently.
                        _snow.Clear();
                        SetPass(_snowEvent, _snow, false, ref _snowAttached);
                        _snowFailed = true;
                        Debug.LogException(error);
                    }
                }
            }
            if (_dropsAttached)
                _material.SetFloat(DropAspect, 1f / Mathf.Max(0.01f, camera.aspect));
        }

        private void Detach()
        {
            SetPass(_snowEvent, _snow, false, ref _snowAttached);
            SetPass(SurfaceEvent, _surfaces, false, ref _surfaceAttached);
            SetPass(DropsEvent, _droplets, false, ref _dropsAttached);
            _camera = null;
        }

        public void Stop()
        {
            Detach();
            _surfaces.Clear();
            _snow.Clear();
            _snowFailed = false;
            if (_roofs != null)
            {
                _material.SetVector(RoofGrid, Vector4.zero);
                _material.SetTexture(RoofMap, null);
                Object.Destroy(_roofs);
                _roofs = null;
            }
            _coverage.Clear();
            _screenDrops.ClearImmediate();
            _wetness = _ripples = _puddles = _snowCover = _openSky = 0f;
        }

        public void Dispose()
        {
            Camera.onPreRender -= PrepareCamera;
            Detach();
            _surfaces.Release();
            _snow.Release();
            _droplets.Release();
            _screenDrops.Dispose();
            _coverage.Dispose();
            if (_material != null) Object.Destroy(_material);
            if (_noise != null) Object.Destroy(_noise);
            if (_roofs != null) Object.Destroy(_roofs);
            if (_bundle != null) _bundle.Unload(true);
            _bundleStream?.Dispose();
        }
    }
}
