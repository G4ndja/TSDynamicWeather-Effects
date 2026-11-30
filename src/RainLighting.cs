using System.Reflection;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainLighting
    {
        private static readonly FieldInfo AtmosphereSun = typeof(AtmosphereApplier).GetField(
            "_sunLight", BindingFlags.Instance | BindingFlags.NonPublic);
        private Light _sun;
        private float _nextSunSearch;
        private bool _hasAmbient;
        private bool _hasSun;
        private float _ambient, _direct, _shadows;
        private Color _sky, _sunColor;
        private float _lastAmbient, _lastDirect, _lastShadows;
        private Color _lastSky, _lastSunColor;

        public void Apply(float weight)
        {
            if (weight <= 0f) { Restore(); return; }
            if (_sun == null && Time.unscaledTime >= _nextSunSearch)
            {
                _nextSunSearch = Time.unscaledTime + 1f;
                var atmosphere = Object.FindObjectOfType<AtmosphereApplier>();
                _sun = atmosphere != null ? AtmosphereSun?.GetValue(atmosphere) as Light : null;
                if (_sun == null) _sun = RenderSettings.sun;
                _hasSun = false;
            }

            float ambient = RenderSettings.ambientIntensity;
            Color sky = RenderSettings.ambientSkyColor;
            if (!_hasAmbient || ambient != _lastAmbient) _ambient = ambient;
            if (!_hasAmbient || !sky.Equals(_lastSky)) _sky = sky;
            _lastAmbient = _ambient * (1f - 0.12f * weight);
            _lastSky = Mute(_sky, 0.30f * weight);
            if (ambient != _lastAmbient) RenderSettings.ambientIntensity = _lastAmbient;
            if (!sky.Equals(_lastSky)) RenderSettings.ambientSkyColor = _lastSky;
            _hasAmbient = true;

            if (_sun == null || _sun.type != LightType.Directional) return;
            float direct = _sun.intensity;
            float shadows = _sun.shadowStrength;
            Color sunColor = _sun.color;
            if (!_hasSun || direct != _lastDirect) _direct = direct;
            if (!_hasSun || shadows != _lastShadows) _shadows = shadows;
            if (!_hasSun || !sunColor.Equals(_lastSunColor)) _sunColor = sunColor;
            _lastDirect = _direct * (1f - 0.40f * weight);
            _lastShadows = _shadows * (1f - 0.45f * weight);
            _lastSunColor = Mute(_sunColor, 0.28f * weight);
            if (direct != _lastDirect) _sun.intensity = _lastDirect;
            if (shadows != _lastShadows) _sun.shadowStrength = _lastShadows;
            if (!sunColor.Equals(_lastSunColor)) _sun.color = _lastSunColor;
            _hasSun = true;
        }

        private static Color Mute(Color color, float amount)
        {
            float gray = color.grayscale;
            return Color.Lerp(color, new Color(gray, gray, gray, color.a), amount);
        }

        public void Restore()
        {
            RestoreBeforeAtmosphere();
            _sun = null;
            _nextSunSearch = 0f;
        }

        public void RestoreBeforeAtmosphere()
        {
            // Leave any newer values written by the game's atmosphere in place.
            if (_hasAmbient)
            {
                if (RenderSettings.ambientIntensity == _lastAmbient) RenderSettings.ambientIntensity = _ambient;
                if (RenderSettings.ambientSkyColor.Equals(_lastSky)) RenderSettings.ambientSkyColor = _sky;
                _hasAmbient = false;
            }
            if (_hasSun && _sun != null)
            {
                if (_sun.intensity == _lastDirect) _sun.intensity = _direct;
                if (_sun.shadowStrength == _lastShadows) _sun.shadowStrength = _shadows;
                if (_sun.color.Equals(_lastSunColor)) _sun.color = _sunColor;
            }
            _hasSun = false;
        }
    }
}
