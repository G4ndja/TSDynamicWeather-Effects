using System;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    [BepInPlugin("com.g4ndja.talespire.dynamicweather", "TSDynamicWeatherEffects", "0.3.0")]
    public sealed class WeatherPlugin : BaseUnityPlugin
    {
        private static readonly string[] WeatherLabels = { "Выкл.", "Дождь", "Снег" };
        private static readonly string[] IntensityLabels = { "Слабая", "Средняя", "Сильная" };
        private ConfigEntry<KeyboardShortcut> _shortcut;
        private ConfigEntry<WeatherKind> _weather;
        private ConfigEntry<Intensity> _intensity;
        private WeatherEmitter _emitter;
        private TaleSpireShelter _shelter;
        private readonly RainLighting _lighting = new RainLighting();
        private Func<float, float, float> _puddleSampler;
        private RainAudio _rainAudio;
        private RainSurface _rainSurface;
        private float _nextCoverCheck;
        private bool _indoors;
        private bool _audioFailed;
        private bool _surfaceFailed;
        private Guid _board;
        private bool _failed;
        private Rect _window = new Rect(32f, 80f, 320f, 160f);

        private void Awake()
        {
            useGUILayout = false;
            AppStateManager.UsingCodeInjection = true;
            _shortcut = Config.Bind("Controls", "Menu", new KeyboardShortcut(KeyCode.F10, KeyCode.LeftControl),
                "Toggle the weather window on a board.");
            _weather = Config.Bind("Weather", "Mode", WeatherKind.Off, "Local precipitation.");
            _intensity = Config.Bind("Weather", "Intensity", Intensity.Moderate, "Local precipitation intensity.");
        }

        private void LateUpdate()
        {
            if (_shortcut.Value.IsDown()) useGUILayout = !useGUILayout;
            if (!useGUILayout && _weather.Value == WeatherKind.Off && _board == Guid.Empty) return;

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
            }
            if (board == Guid.Empty) { useGUILayout = false; return; }
            if (_weather.Value == WeatherKind.Off)
            {
                StopWeather();
                _failed = false;
                if (!useGUILayout) _board = Guid.Empty;
                return;
            }
            if (_failed) return;
            try
            {
                if (_shelter == null)
                {
                    _shelter = new TaleSpireShelter();
                    _puddleSampler = _shelter.SamplePuddleSurface;
                }
                if (!_shelter.BeginFrame()) { StopWeather(); return; }
                if (_emitter == null) _emitter = new WeatherEmitter(transform, _shelter);
                _emitter.Show(camera, CameraController.CameraPlaneHeight, _weather.Value, _intensity.Value,
                    TaleSpireShelter.ReadSlice());
                if (_weather.Value == WeatherKind.Rain) UpdateRain(camera);
                else StopRain();
            }
            catch (Exception error)
            {
                StopRain();
                _emitter?.Dispose();
                _emitter = null;
                _failed = true;
                Logger.LogError(error);
            }
        }

        private void UpdateRain(Camera camera)
        {
            Intensity level = _intensity.Value;
            _lighting.Apply(level);
            Ray view = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            float height = CameraController.CameraPlaneHeight;
            float distance = Mathf.Abs(view.direction.y) > 0.05f ? (height - view.origin.y) / view.direction.y : -1f;
            Vector3 focus = view.GetPoint(distance > 0f ? distance : 8f);
            if (Time.unscaledTime >= _nextCoverCheck)
            {
                _indoors = _shelter.SampleRoof(focus.x, focus.z) > height + 0.65f;
                _nextCoverCheck = Time.unscaledTime + 0.18f;
            }

            if (!_audioFailed)
            {
                try
                {
                    if (_rainAudio == null) _rainAudio = new RainAudio(gameObject);
                    _rainAudio.Update(level, _indoors);
                }
                catch (Exception error)
                {
                    _rainAudio?.Stop();
                    _audioFailed = true;
                    Logger.LogError(error);
                }
            }
            if (_surfaceFailed) return;
            try
            {
                if (_rainSurface == null) _rainSurface = new RainSurface();
                _rainSurface.Update(camera, focus, _puddleSampler, level, _indoors);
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
            if (!useGUILayout) return;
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
            if (_failed) GUILayout.Label("Не удалось включить эффект. Подробности в логе BepInEx.");
            GUILayout.Space(6f);
            if (GUILayout.Button("Закрыть")) useGUILayout = false;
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
            _emitter?.Stop();
        }

        private void OnDisable()
        {
            StopWeather();
            _board = Guid.Empty;
            useGUILayout = false;
            _failed = false;
        }

        private void OnDestroy()
        {
            _rainSurface?.Dispose();
            _emitter?.Dispose();
        }
    }
}
