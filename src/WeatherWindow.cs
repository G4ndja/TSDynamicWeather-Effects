using System;
using BepInEx.Configuration;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class WeatherWindow : IDisposable
    {
        private static readonly string[] ModeLabels = { "Off", "Rain", "Snow" };
        private static readonly string[] IntensityLabels = { "Light", "Moderate", "Heavy" };
        private static readonly string[] WindLabels = { "Calm", "Breeze", "Gale" };
        private static readonly string[] PercentLabels = BuildPercentLabels();

        private readonly int _windowId = "TSDynamicWeatherEffects.Window".GetHashCode();
        private readonly ConfigEntry<WeatherKind> _weather;
        private readonly ConfigEntry<Intensity> _intensity;
        private readonly ConfigEntry<WindStrength> _wind;
        private readonly ConfigEntry<float> _rainVolume;
        private readonly ConfigEntry<bool> _overcastLighting;
        private readonly ConfigEntry<bool> _wetSurfaces;
        private readonly ConfigEntry<bool> _splashesAndRipples;
        private readonly ConfigEntry<bool> _lensDroplets;
        private readonly Action _onSkipTransition;

        private Rect _rect = new Rect(28f, 84f, 344f, 360f);
        private Font _font;
        private Texture2D _panelTex, _cardTex, _accentTex, _hoverTex;
        private GUIStyle _windowStyle, _cardStyle, _titleStyle, _versionStyle, _sectionStyle;
        private GUIStyle _bodyStyle, _mutedStyle, _errorStyle, _buttonStyle, _selectedButtonStyle, _closeButtonStyle;

        public WeatherWindow(
            ConfigEntry<WeatherKind> weather,
            ConfigEntry<Intensity> intensity,
            ConfigEntry<WindStrength> wind,
            ConfigEntry<float> rainVolume,
            ConfigEntry<bool> overcastLighting,
            ConfigEntry<bool> wetSurfaces,
            ConfigEntry<bool> splashesAndRipples,
            ConfigEntry<bool> lensDroplets,
            Action onSkipTransition)
        {
            _weather = weather;
            _intensity = intensity;
            _wind = wind;
            _rainVolume = rainVolume;
            _overcastLighting = overcastLighting;
            _wetSurfaces = wetSurfaces;
            _splashesAndRipples = splashesAndRipples;
            _lensDroplets = lensDroplets;
            _onSkipTransition = onSkipTransition;
        }

        public bool IsOpen { get; private set; }
        public bool IsTransitioning { get; set; }
        public bool HasError { get; set; }

        public void SetOpen(bool open) => IsOpen = open;

        private static string[] BuildPercentLabels()
        {
            var labels = new string[151];
            for (int i = 0; i < labels.Length; i++) labels[i] = i + "%";
            return labels;
        }

        public void Draw()
        {
            if (!IsOpen) return;
            EnsureStyles();
            _rect = GUILayout.Window(_windowId, _rect, DrawContents, GUIContent.none, _windowStyle, GUILayout.Width(344f));
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        private void DrawContents(int id)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Dynamic Weather", _titleStyle);
            GUILayout.Label("v" + WeatherPlugin.PluginVersion, _versionStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("×", _closeButtonStyle, GUILayout.Width(26f), GUILayout.Height(24f)))
                IsOpen = false;
            GUILayout.EndHorizontal();

            GUILayout.Space(8f);

            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label("Precipitation", _sectionStyle);
            int mode = SegmentedRow((int)_weather.Value, ModeLabels);
            if (mode != (int)_weather.Value) _weather.Value = (WeatherKind)mode;

            GUILayout.Space(6f);
            GUILayout.Label("Intensity", _sectionStyle);
            int tier = SegmentedRow((int)_intensity.Value, IntensityLabels);
            if (tier != (int)_intensity.Value) _intensity.Value = (Intensity)tier;

            GUILayout.Space(6f);
            GUILayout.Label("Wind", _sectionStyle);
            int wind = SegmentedRow((int)_wind.Value, WindLabels);
            if (wind != (int)_wind.Value) _wind.Value = (WindStrength)wind;
            GUILayout.EndVertical();

            GUILayout.Space(6f);

            GUILayout.BeginVertical(_cardStyle);
            GUILayout.Label("Effects & Audio", _sectionStyle);
            DrawToggle(_overcastLighting, "Overcast Sky & Shadows");
            DrawToggle(_wetSurfaces, "Wet Surfaces & Puddles");
            DrawToggle(_splashesAndRipples, "Ground Splashes & Ripples");
            DrawToggle(_lensDroplets, "Camera Lens Droplets");

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            GUILayout.Label("Rain Volume", _bodyStyle, GUILayout.Width(104f));
            float rawVolume = Mathf.Clamp(_rainVolume.Value, 0f, 1.5f);
            float nextVolume = GUILayout.HorizontalSlider(rawVolume, 0f, 1.5f);
            int pct = Mathf.Clamp(Mathf.RoundToInt(nextVolume * 100f), 0, 150);
            if (Mathf.Abs(nextVolume - rawVolume) > 0.004f)
                _rainVolume.Value = pct * 0.01f;
            GUILayout.Label(PercentLabels[pct], _mutedStyle, GUILayout.Width(42f));
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();

            if (IsTransitioning)
            {
                GUILayout.Space(6f);
                if (GUILayout.Button("Apply Weather Immediately", _buttonStyle))
                    _onSkipTransition?.Invoke();
            }

            if (HasError)
            {
                GUILayout.Space(6f);
                GUILayout.Label("Could not activate weather effect. Check BepInEx LogOutput.log.", _errorStyle);
            }

            GUI.DragWindow(new Rect(0f, 0f, _rect.width - 34f, 34f));
        }

        private int SegmentedRow(int current, string[] labels)
        {
            int selected = current;
            GUILayout.BeginHorizontal();
            for (int i = 0; i < labels.Length; i++)
            {
                GUIStyle style = i == current ? _selectedButtonStyle : _buttonStyle;
                if (GUILayout.Button(labels[i], style)) selected = i;
                if (i + 1 < labels.Length) GUILayout.Space(4f);
            }
            GUILayout.EndHorizontal();
            return selected;
        }

        private void DrawToggle(ConfigEntry<bool> entry, string label)
        {
            bool current = entry.Value;
            bool updated = GUILayout.Toggle(current, " " + label);
            if (updated != current) entry.Value = updated;
        }

        private void EnsureStyles()
        {
            if (_windowStyle != null) return;
            _font = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 13);
            _panelTex = SolidTexture(new Color32(19, 25, 35, 248));
            _cardTex = SolidTexture(new Color32(29, 38, 51, 255));
            _accentTex = SolidTexture(new Color32(47, 99, 146, 255));
            _hoverTex = SolidTexture(new Color32(43, 56, 74, 255));

            _windowStyle = new GUIStyle(GUI.skin.window)
            {
                normal = { background = _panelTex, textColor = Color.white },
                onNormal = { background = _panelTex, textColor = Color.white },
                padding = new RectOffset(12, 12, 10, 12)
            };
            _cardStyle = new GUIStyle
            {
                normal = { background = _cardTex },
                padding = new RectOffset(10, 10, 8, 9)
            };
            _titleStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(238, 244, 252, 255) }
            };
            _versionStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 11,
                alignment = TextAnchor.LowerLeft,
                padding = new RectOffset(4, 0, 5, 0),
                normal = { textColor = new Color32(132, 156, 184, 255) }
            };
            _sectionStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = new Color32(158, 184, 212, 255) }
            };
            _bodyStyle = new GUIStyle(GUI.skin.label)
            {
                font = _font,
                fontSize = 12,
                normal = { textColor = new Color32(226, 234, 244, 255) }
            };
            _mutedStyle = new GUIStyle(_bodyStyle)
            {
                alignment = TextAnchor.MiddleRight,
                normal = { textColor = new Color32(168, 188, 210, 255) }
            };
            _errorStyle = new GUIStyle(_bodyStyle)
            {
                wordWrap = true,
                normal = { textColor = new Color32(242, 132, 132, 255) }
            };
            _buttonStyle = new GUIStyle(GUI.skin.button)
            {
                font = _font,
                fontSize = 12,
                fixedHeight = 26f,
                normal = { background = _panelTex, textColor = new Color32(216, 228, 242, 255) },
                hover = { background = _hoverTex, textColor = Color.white },
                active = { background = _accentTex, textColor = Color.white }
            };
            _selectedButtonStyle = new GUIStyle(_buttonStyle)
            {
                fontStyle = FontStyle.Bold,
                normal = { background = _accentTex, textColor = Color.white }
            };
            _closeButtonStyle = new GUIStyle(_buttonStyle)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold,
                fixedHeight = 24f
            };
        }

        private static Texture2D SolidTexture(Color32 color)
        {
            var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(false, true);
            return tex;
        }

        public void Dispose()
        {
            IsOpen = false;
            if (_font != null) Object.Destroy(_font);
            if (_panelTex != null) Object.Destroy(_panelTex);
            if (_cardTex != null) Object.Destroy(_cardTex);
            if (_accentTex != null) Object.Destroy(_accentTex);
            if (_hoverTex != null) Object.Destroy(_hoverTex);
        }
    }
}
