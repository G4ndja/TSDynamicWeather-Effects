using System;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [DefaultExecutionOrder(-1000)]
    public sealed class WeatherPlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.g4ndja.talespire.dynamicweather";
        public const string PluginName = "TSDynamicWeatherEffects";
        public const string PluginVersion = "0.5.0";

        private ConfigEntry<KeyboardShortcut> _shortcut;
        private ConfigEntry<WeatherKind> _weather;
        private ConfigEntry<Intensity> _intensity;
        private ConfigEntry<WindStrength> _wind;
        private ConfigEntry<float> _rainVolume;
        private ConfigEntry<bool> _overcastLighting;
        private ConfigEntry<bool> _wetSurfaces;
        private ConfigEntry<bool> _splashesAndRipples;
        private ConfigEntry<bool> _lensDroplets;

        private LoginModBadge _loginBadge;
        private WeatherWindow _window;
        private WeatherEmitter _rainEmitter, _snowEmitter;
        private TaleSpireShelter _shelter;
        private PrecipitationMask _precipitation;
        private readonly WeatherTransitions _transitions = new WeatherTransitions();
        private readonly RainLighting _lighting = new RainLighting();
        private Func<float, float, Vector2> _puddleSampler;
        private RainAudio _rainAudio;
        private RainSurface _rainSurface;
        private float _nextCoverCheck;
        private bool _indoors;
        private bool _audioFailed;
        private bool _surfaceFailed;
        private Guid _board;
        private bool _failed;
        private WeatherKind _selection;
        private Intensity _tier;

        private void Awake()
        {
            useGUILayout = false;
            try
            {
                AppStateManager.UsingCodeInjection = true;
            }
            catch (Exception error)
            {
                Logger.LogWarning($"Could not set UsingCodeInjection: {error.Message}");
            }

            _loginBadge = new LoginModBadge(PluginName, PluginVersion, Logger);
            _shortcut = Config.Bind("Controls", "Menu", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl),
                "Toggle the Dynamic Weather window while on a board.");
            _weather = Config.Bind("Weather", "Mode", WeatherKind.Off, "Active local precipitation mode.");
            _intensity = Config.Bind("Weather", "Intensity", Intensity.Moderate, "Local precipitation intensity.");
            _wind = Config.Bind("Weather", "Wind", WindStrength.Breeze, "Wind strength for rain slant and snow drift.");
            _rainVolume = Config.Bind("Audio", "RainVolume", 1f,
                new ConfigDescription("Rain audio volume multiplier relative to board Ambient volume.",
                    new AcceptableValueRange<float>(0f, 1.5f)));
            _overcastLighting = Config.Bind("Visuals", "OvercastLighting", true,
                "Dim direct sunlight and soften harsh shadows during rain and snow.");
            _wetSurfaces = Config.Bind("Visuals", "WetSurfaces", true,
                "Render wet surfaces and procedural Perlin puddles on exposed tiles.");
            _splashesAndRipples = Config.Bind("Visuals", "SplashesAndRipples", true,
                "Render rain ground splashes and animated puddle ripples.");
            _lensDroplets = Config.Bind("Visuals", "LensDroplets", true,
                "Render refractive water droplets on the camera lens outdoors.");

            _selection = _weather.Value;
            _tier = _intensity.Value;
            _transitions.Snap(_selection, _tier);
            _window = new WeatherWindow(_weather, _intensity, _wind, _rainVolume,
                _overcastLighting, _wetSurfaces, _splashesAndRipples, _lensDroplets, SkipTransition);
        }

        private void SkipTransition() => _transitions.Snap(_weather.Value, _intensity.Value);

        private void SetMenuOpen(bool open)
        {
            _window.SetOpen(open);
            useGUILayout = open;
        }

        private void Update() => _lighting.RestoreBeforeAtmosphere();

        private void LateUpdate()
        {
            if (_shortcut.Value.IsDown()) SetMenuOpen(!_window.IsOpen);
            if (_window.IsOpen && Input.GetKeyDown(KeyCode.Escape)) SetMenuOpen(false);
            useGUILayout = _window.IsOpen;

            WeatherKind selected = _weather.Value;
            Intensity tier = _intensity.Value;
            if (!_window.IsOpen && selected == WeatherKind.Off && _board == Guid.Empty) return;

            Camera camera = null;
            Guid board = Guid.Empty;
            if (BoardSessionManager.HasInstance && BoardSessionManager.InBoard && BoardSessionManager.BoardPresentation != null &&
                BoardSessionManager.CurrentBoardInfo.IsValid && CameraController.HasInstance)
            {
                camera = CameraController.GetCamera();
                if (camera != null) board = (Guid)BoardSessionManager.CurrentBoardInfo.Id.Value;
            }
            if (board != _board)
            {
                StopWeather();
                _failed = false;
                _board = board;
                _transitions.Snap(board == Guid.Empty ? WeatherKind.Off : selected, tier);
            }
            if (board == Guid.Empty)
            {
                SetMenuOpen(false);
                return;
            }
            if (selected != _selection || tier != _tier)
            {
                _failed = _audioFailed = _surfaceFailed = false;
                _rainAudio?.AllowRetry();
                _selection = selected;
                _tier = tier;
            }

            WeatherFrame frame = _transitions.Update(selected, tier, Time.unscaledTimeAsDouble);
            _window.IsTransitioning = _transitions.IsTransitioning;
            _window.HasError = _failed;

            if (selected == WeatherKind.Off && (_failed || !frame.HasEffects))
            {
                StopWeather();
                _failed = false;
                _window.IsTransitioning = false;
                if (!_window.IsOpen) _board = Guid.Empty;
                return;
            }
            if (_failed) return;

            try
            {
                if (_shelter == null)
                {
                    _shelter = new TaleSpireShelter();
                    _puddleSampler = _shelter.SampleSurface;
                    _precipitation = new PrecipitationMask(_shelter);
                }
                if (!_shelter.BeginFrame()) { StopWeather(); return; }
                _precipitation.BeginFrame();

                var slice = TaleSpireShelter.ReadSlice();
                float height = CameraController.CameraPlaneHeight;
                Ray view = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
                float distance = Mathf.Abs(view.direction.y) > 0.05f ? (height - view.origin.y) / view.direction.y : -1f;
                Vector3 focus = view.GetPoint(distance > 0f ? distance : 8f);
                if (Time.unscaledTime >= _nextCoverCheck)
                {
                    _indoors = _shelter.SampleRoof(focus.x, focus.z) > height + 0.65f;
                    _nextCoverCheck = Time.unscaledTime + 0.18f;
                }

                WindStrength wind = _wind.Value;
                bool splashes = _splashesAndRipples.Value;
                float rainRate = frame.RainRate;
                if (rainRate > 0f && _rainEmitter == null)
                    _rainEmitter = new WeatherEmitter(transform, WeatherKind.Rain, _precipitation);
                if (frame.SnowRate > 0f && _snowEmitter == null)
                    _snowEmitter = new WeatherEmitter(transform, WeatherKind.Snow, _precipitation);

                _rainEmitter?.Show(camera, height, rainRate, wind, splashes, slice);
                _snowEmitter?.Show(camera, height, frame.SnowRate, wind, false, slice);

                _lighting.Apply(frame.RainStrength, frame.SnowStrength, _overcastLighting.Value);

                if (selected == WeatherKind.Rain || rainRate > 0f || frame.Puddles > 0f)
                    UpdateRain(camera, focus, frame, selected == WeatherKind.Rain ? (int)tier : -1);
                else StopRainOnly();
            }
            catch (Exception error)
            {
                StopWeather();
                _rainEmitter?.Dispose();
                _snowEmitter?.Dispose();
                _rainEmitter = _snowEmitter = null;
                _failed = true;
                _window.HasError = true;
                Logger.LogError(error);
            }
        }

        private void UpdateRain(Camera camera, Vector3 focus, in WeatherFrame frame, int targetTier)
        {
            float rain = frame.RainStrength;
            if (targetTier < 0 && rain <= 0f) _rainAudio?.Stop();
            else if (!_audioFailed)
            {
                try
                {
                    if (_rainAudio == null) _rainAudio = new RainAudio(gameObject);
                    _rainAudio.Update(frame, targetTier, _indoors, _rainVolume.Value);
                }
                catch (Exception error)
                {
                    _rainAudio?.Stop();
                    _audioFailed = true;
                    Logger.LogError(error);
                }
            }
            if (_surfaceFailed || (rain <= 0f && frame.Puddles <= 0f)) return;
            try
            {
                if (_rainSurface == null) _rainSurface = new RainSurface();
                _rainSurface.Update(camera, focus, _puddleSampler, rain, frame.Puddles, _indoors,
                    _wetSurfaces.Value, _splashesAndRipples.Value, _lensDroplets.Value);
            }
            catch (Exception error)
            {
                _rainSurface?.Dispose();
                _rainSurface = null;
                _surfaceFailed = true;
                Logger.LogError(error);
            }
        }

        private void OnGUI()
        {
            if (_window == null || !_window.IsOpen) return;
            _window.Draw();
            if (!_window.IsOpen) useGUILayout = false;
        }

        private void StopRainOnly()
        {
            _rainAudio?.Stop();
            _rainSurface?.Stop();
            _audioFailed = _surfaceFailed = false;
        }

        private void StopWeather()
        {
            _lighting.Restore();
            StopRainOnly();
            _nextCoverCheck = 0f;
            _rainEmitter?.Stop();
            _snowEmitter?.Stop();
            _precipitation?.Clear();
        }

        private void OnDisable()
        {
            StopWeather();
            _board = Guid.Empty;
            if (_window != null) SetMenuOpen(false);
            _failed = false;
        }

        private void OnDestroy()
        {
            _loginBadge?.Dispose();
            _window?.Dispose();
            _rainAudio?.Dispose();
            _rainSurface?.Dispose();
            _rainEmitter?.Dispose();
            _snowEmitter?.Dispose();
        }
    }
}
