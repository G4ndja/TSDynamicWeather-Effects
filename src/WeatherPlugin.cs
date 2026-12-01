using System;
using System.IO;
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
        public const string PluginVersion = "0.6.2";

        private ConfigEntry<KeyboardShortcut> _shortcut;
        private ConfigEntry<float> _rainVolume;

        private LoginModBadge _loginBadge;
        private BoardWeatherStore _store;
        private WeatherSyncSession _session;
        private WeatherPhotonSync _photonSync;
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
        private WeatherState _appliedState = WeatherState.Default;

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
            _rainVolume = Config.Bind("Audio", "RainVolume", 1f,
                new ConfigDescription("Local rain audio volume multiplier relative to board Ambient volume.",
                    new AcceptableValueRange<float>(0f, 1.5f)));

            string boardsFile = Path.Combine(Paths.ConfigPath, PluginName, "boards.cfg");
            _store = new BoardWeatherStore(boardsFile, msg => Logger.LogWarning(msg));
            _session = new WeatherSyncSession(_store);
            _photonSync = new WeatherPhotonSync(_session, Logger);
            _window = new WeatherWindow(_session, _rainVolume);
        }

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
                _appliedState = WeatherState.Default;
            }

            if (board == Guid.Empty)
            {
                _photonSync.Tick(Time.unscaledTime, Guid.Empty, false);
                _transitions.Snap(WeatherKind.Off, Intensity.Moderate);
                SetMenuOpen(false);
                return;
            }

            bool isGm = WeatherPhotonSync.IsLocalUserGm();
            _photonSync.Tick(Time.unscaledTime, board, isGm);

            WeatherState state = _session.ActiveState;
            if (state != _appliedState)
            {
                _failed = _audioFailed = _surfaceFailed = false;
                _rainAudio?.AllowRetry();
                _appliedState = state;
            }
            if (_session.ConsumeSnapSignal())
            {
                _transitions.Snap(state.Mode, state.Tier);
            }

            WeatherFrame frame = _transitions.Update(state.Mode, state.Tier, Time.unscaledTimeAsDouble);
            _window.IsTransitioning = _transitions.IsTransitioning;
            _window.HasError = _failed;

            if (state.Mode == WeatherKind.Off && (_failed || !frame.HasEffects))
            {
                StopWeather();
                _failed = false;
                _window.IsTransitioning = false;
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
                _precipitation.BeginFrame(_shelter.MaxY);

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

                float rainRate = frame.RainRate;
                if (rainRate > 0f && _rainEmitter == null)
                    _rainEmitter = new WeatherEmitter(transform, WeatherKind.Rain, _precipitation);
                if (frame.SnowRate > 0f && _snowEmitter == null)
                    _snowEmitter = new WeatherEmitter(transform, WeatherKind.Snow, _precipitation);

                _rainEmitter?.Show(camera, height, rainRate, state.Wind, state.SplashesAndRipples, slice);
                _snowEmitter?.Show(camera, height, frame.SnowRate, state.Wind, false, slice);

                _lighting.Apply(frame.RainStrength, frame.SnowStrength, state.OvercastLighting);

                if (state.Mode == WeatherKind.Rain || rainRate > 0f || frame.Puddles > 0f)
                    UpdateRain(camera, focus, frame, state, state.Mode == WeatherKind.Rain ? (int)state.Tier : -1);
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

        private void UpdateRain(Camera camera, Vector3 focus, in WeatherFrame frame, WeatherState state, int targetTier)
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
                    state.WetSurfaces, state.SplashesAndRipples, state.LensDroplets);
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
            _shelter?.Invalidate();
            _rainEmitter?.Stop();
            _snowEmitter?.Stop();
            _precipitation?.Clear();
        }

        private void OnDisable()
        {
            StopWeather();
            _photonSync?.Dispose();
            _board = Guid.Empty;
            if (_window != null) SetMenuOpen(false);
            _failed = false;
        }

        private void OnDestroy()
        {
            _photonSync?.Dispose();
            _loginBadge?.Dispose();
            _window?.Dispose();
            _rainAudio?.Dispose();
            _rainSurface?.Dispose();
            _rainEmitter?.Dispose();
            _snowEmitter?.Dispose();
        }
    }
}
