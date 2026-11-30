using System;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    [BepInPlugin("com.g4ndja.talespire.dynamicweather", "TSDynamicWeatherEffects", "0.4.7")]
    [DefaultExecutionOrder(-1000)]
    public sealed class WeatherPlugin : BaseUnityPlugin
    {
        private static readonly string[] WeatherLabels = { "Выкл.", "Дождь", "Снег" };
        private static readonly string[] IntensityLabels = { "Слабая", "Средняя", "Сильная" };
        private ConfigEntry<KeyboardShortcut> _shortcut;
        private ConfigEntry<WeatherKind> _weather;
        private ConfigEntry<Intensity> _intensity;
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
        private bool _drawWetSurfaces = true;
        private bool _drawDrops = true;
        private Guid _board;
        private bool _failed;
        private bool _menuOpen;
        private WeatherKind _selection;
        private Intensity _tier;
        private Rect _window = new Rect(32f, 80f, 320f, 160f);

        private void Awake()
        {
            SetMenuOpen(false);
            AppStateManager.UsingCodeInjection = true;
            _shortcut = Config.Bind("Controls", "Menu", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl),
                "Toggle the weather window on a board.");
            _weather = Config.Bind("Weather", "Mode", WeatherKind.Off, "Local precipitation.");
            _intensity = Config.Bind("Weather", "Intensity", Intensity.Moderate, "Local precipitation intensity.");
        }

        private void Update() => _lighting.RestoreBeforeAtmosphere();

        private void SetMenuOpen(bool open)
        {
            _menuOpen = open;
            useGUILayout = open;
        }

        private void LateUpdate()
        {
            if (_shortcut.Value.IsDown()) SetMenuOpen(!_menuOpen);
            if (!_menuOpen && _weather.Value == WeatherKind.Off && _board == Guid.Empty) return;
            WeatherKind selected = _weather.Value;
            Intensity tier = _intensity.Value;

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
            if (board == Guid.Empty) { SetMenuOpen(false); return; }
            if (selected != _selection || tier != _tier)
            {
                _failed = _audioFailed = _surfaceFailed = false;
                _rainAudio?.AllowRetry();
                _selection = selected;
                _tier = tier;
            }
            WeatherFrame frame = _transitions.Update(selected, tier, Time.unscaledTimeAsDouble);
            if (selected == WeatherKind.Off && (_failed || !frame.HasEffects))
            {
                StopWeather();
                _failed = false;
                if (!_menuOpen) _board = Guid.Empty;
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
                float rainRate = frame.RainRate;
                if (rainRate > 0f && _rainEmitter == null)
                    _rainEmitter = new WeatherEmitter(transform, WeatherKind.Rain, _precipitation);
                if (frame.SnowRate > 0f && _snowEmitter == null)
                    _snowEmitter = new WeatherEmitter(transform, WeatherKind.Snow, _precipitation);
                _rainEmitter?.Show(camera, height, rainRate, slice);
                _snowEmitter?.Show(camera, height, frame.SnowRate, slice);

                if (selected == WeatherKind.Rain || rainRate > 0f || frame.Puddles > 0f)
                    UpdateRain(camera, frame, selected == WeatherKind.Rain ? (int)tier : -1);
                else StopRain();
            }
            catch (Exception error)
            {
                StopWeather();
                _rainEmitter?.Dispose();
                _snowEmitter?.Dispose();
                _rainEmitter = _snowEmitter = null;
                _failed = true;
                Logger.LogError(error);
            }
        }

        private void UpdateRain(Camera camera, in WeatherFrame frame, int targetTier)
        {
            float rain = frame.RainStrength;
            _lighting.Apply(rain);
            Ray view = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            float height = CameraController.CameraPlaneHeight;
            float distance = Mathf.Abs(view.direction.y) > 0.05f ? (height - view.origin.y) / view.direction.y : -1f;
            Vector3 focus = view.GetPoint(distance > 0f ? distance : 8f);
            if ((targetTier >= 0 || rain > 0f) && Time.unscaledTime >= _nextCoverCheck)
            {
                _indoors = _shelter.SampleRoof(focus.x, focus.z) > height + 0.65f;
                _nextCoverCheck = Time.unscaledTime + 0.18f;
            }

            if (targetTier < 0 && rain <= 0f) _rainAudio?.Stop();
            else if (!_audioFailed)
            {
                try
                {
                    if (_rainAudio == null) _rainAudio = new RainAudio(gameObject);
                    _rainAudio.Update(frame, targetTier, _indoors);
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
                    _drawWetSurfaces, _drawDrops);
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
            if (!_menuOpen) return;
            _window = GUILayout.Window(GetInstanceID(), _window, DrawWindow, "Погода");
            _window.x = Mathf.Clamp(_window.x, 0f, Mathf.Max(0f, Screen.width - _window.width));
            _window.y = Mathf.Clamp(_window.y, 0f, Mathf.Max(0f, Screen.height - _window.height));
        }

        private void DrawWindow(int id)
        {
            GUILayout.Label("Осадки");
            int weather = GUILayout.Toolbar((int)_weather.Value, WeatherLabels);
            if (weather != (int)_weather.Value) _weather.Value = (WeatherKind)weather;
            GUILayout.Space(5f);
            GUILayout.Label("Интенсивность");
            int intensity = GUILayout.Toolbar((int)_intensity.Value, IntensityLabels);
            if (intensity != (int)_intensity.Value) _intensity.Value = (Intensity)intensity;
            if (weather == (int)WeatherKind.Rain)
            {
                GUILayout.Space(5f);
                _drawWetSurfaces = GUILayout.Toggle(_drawWetSurfaces, "Лужи и намокание");
                _drawDrops = GUILayout.Toggle(_drawDrops, "Капли на экране");
            }
            if (_failed) GUILayout.Label("Не удалось включить эффект. Подробности в логе BepInEx.");
            GUILayout.Space(6f);
            if (GUILayout.Button("Закрыть")) SetMenuOpen(false);
            GUI.DragWindow(new Rect(0f, 0f, _window.width, 22f));
        }

        private void StopRain()
        {
            _lighting.Restore();
            _rainAudio?.Stop();
            _rainSurface?.Stop();
            _nextCoverCheck = 0f;
            _audioFailed = _surfaceFailed = false;
        }

        private void StopWeather()
        {
            StopRain();
            _rainEmitter?.Stop();
            _snowEmitter?.Stop();
            _precipitation?.Clear();
        }

        private void OnDisable()
        {
            StopWeather();
            _board = Guid.Empty;
            SetMenuOpen(false);
            _failed = false;
        }

        private void OnDestroy()
        {
            _rainSurface?.Dispose();
            _rainEmitter?.Dispose();
            _snowEmitter?.Dispose();
        }
    }
}
