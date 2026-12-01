using System.Reflection;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainLighting
    {
        private const float Tolerance = 0.0005f;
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

        public void Apply(float rainWeight, float snowWeight, bool enabled)
        {
            if (!enabled || (rainWeight <= 0f && snowWeight <= 0f))
            {
                Restore();
                return;
            }
            if (_sun == null && Time.unscaledTime >= _nextSunSearch)
            {
                _nextSunSearch = Time.unscaledTime + 1f;
                var atmosphere = Object.FindObjectOfType<AtmosphereApplier>();
                _sun = atmosphere != null ? AtmosphereSun?.GetValue(atmosphere) as Light : null;
                if (_sun == null) _sun = RenderSettings.sun;
                _hasSun = false;
            }

            float ambientDim = Mathf.Clamp01(0.12f * rainWeight + 0.05f * snowWeight);
            float skyMute = Mathf.Clamp01(0.30f * rainWeight + 0.20f * snowWeight);
            float directDim = Mathf.Clamp01(0.40f * rainWeight + 0.18f * snowWeight);
            float shadowSoften = Mathf.Clamp01(0.45f * rainWeight + 0.24f * snowWeight);
            float sunMute = Mathf.Clamp01(0.28f * rainWeight + 0.16f * snowWeight);

            float ambient = RenderSettings.ambientIntensity;
            Color sky = RenderSettings.ambientSkyColor;
            if (!_hasAmbient || !Near(ambient, _lastAmbient)) _ambient = ambient;
            if (!_hasAmbient || !NearColor(sky, _lastSky)) _sky = sky;
            float targetAmbient = _ambient * (1f - ambientDim);
            Color targetSky = Mute(_sky, skyMute);
            if (!Near(ambient, targetAmbient)) RenderSettings.ambientIntensity = targetAmbient;
            if (!NearColor(sky, targetSky)) RenderSettings.ambientSkyColor = targetSky;
            _lastAmbient = RenderSettings.ambientIntensity;
            _lastSky = RenderSettings.ambientSkyColor;
            _hasAmbient = true;

            if (_sun == null || _sun.type != LightType.Directional) return;
            float direct = _sun.intensity;
            float shadows = _sun.shadowStrength;
            Color sunColor = _sun.color;
            if (!_hasSun || !Near(direct, _lastDirect)) _direct = direct;
            if (!_hasSun || !Near(shadows, _lastShadows)) _shadows = shadows;
            if (!_hasSun || !NearColor(sunColor, _lastSunColor)) _sunColor = sunColor;
            float targetDirect = _direct * (1f - directDim);
            float targetShadows = _shadows * (1f - shadowSoften);
            Color targetSunColor = Mute(_sunColor, sunMute);
            if (!Near(direct, targetDirect)) _sun.intensity = targetDirect;
            if (!Near(shadows, targetShadows)) _sun.shadowStrength = targetShadows;
            if (!NearColor(sunColor, targetSunColor)) _sun.color = targetSunColor;
            _lastDirect = _sun.intensity;
            _lastShadows = _sun.shadowStrength;
            _lastSunColor = _sun.color;
            _hasSun = true;
        }

        private static bool Near(float a, float b) => Mathf.Abs(a - b) <= Tolerance;

        private static bool NearColor(Color a, Color b) =>
            Near(a.r, b.r) && Near(a.g, b.g) && Near(a.b, b.b) && Near(a.a, b.a);

        private static Color Mute(Color color, float amount)
        {
            float gray = color.grayscale;
            return Color.Lerp(color, new Color(gray * 0.96f, gray * 0.99f, Mathf.Min(1f, gray * 1.04f), color.a), amount);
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
                if (Near(RenderSettings.ambientIntensity, _lastAmbient)) RenderSettings.ambientIntensity = _ambient;
                if (NearColor(RenderSettings.ambientSkyColor, _lastSky)) RenderSettings.ambientSkyColor = _sky;
                _hasAmbient = false;
            }
            if (_hasSun && _sun != null)
            {
                if (Near(_sun.intensity, _lastDirect)) _sun.intensity = _direct;
                if (Near(_sun.shadowStrength, _lastShadows)) _sun.shadowStrength = _shadows;
                if (NearColor(_sun.color, _lastSunColor)) _sun.color = _sunColor;
            }
            _hasSun = false;
        }
    }
}
