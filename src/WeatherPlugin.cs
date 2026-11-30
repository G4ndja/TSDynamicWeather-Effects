using System;
using BepInEx;
using BepInEx.Configuration;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    [BepInPlugin("com.g4ndja.talespire.dynamicweather", "TSDynamicWeatherEffects", "0.2.0")]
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
                if (_shelter == null) _shelter = new TaleSpireShelter();
                if (!_shelter.BeginFrame()) { StopWeather(); return; }
                if (_emitter == null) _emitter = new WeatherEmitter(transform, _shelter);
                _emitter.Show(camera, CameraController.CameraPlaneHeight, _weather.Value, _intensity.Value,
                    TaleSpireShelter.ReadSlice());
                if (_weather.Value == WeatherKind.Rain) _lighting.Apply(_intensity.Value);
                else _lighting.Restore();
            }
            catch (Exception error)
            {
                _lighting.Restore();
                _emitter?.Dispose();
                _emitter = null;
                _failed = true;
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

        private void StopWeather()
        {
            _lighting.Restore();
            _emitter?.Stop();
        }

        private void OnDisable()
        {
            StopWeather();
            _board = Guid.Empty;
            useGUILayout = false;
            _failed = false;
        }

        private void OnDestroy() => _emitter?.Dispose();
    }
}
