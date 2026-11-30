using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal readonly struct WeatherFrame
    {
        public Vector3 RainMix { get; }
        public float RainRate => Vector3.Dot(RainMix, new Vector3(180f, 420f, 800f));
        public float RainStrength => Vector3.Dot(RainMix, new Vector3(0.45f, 0.72f, 1f));
        public float SnowRate { get; }
        public float Puddles { get; }
        public bool HasEffects => RainRate > 0f || SnowRate > 0f || Puddles > 0f;

        public WeatherFrame(Vector4 weather, float puddles)
        {
            RainMix = new Vector3(weather.x, weather.y, weather.z);
            SnowRate = weather.w;
            Puddles = puddles;
        }
    }

    internal sealed class WeatherTransitions
    {
        private const double WeatherSeconds = 20;
        private const double PuddleSeconds = 60;
        private Vector4 _from, _target;
        private double _started;
        private float _puddlesFrom, _puddlesTarget;
        private double _puddlesStarted;

        public WeatherFrame Update(WeatherKind kind, Intensity tier, double now)
        {
            Vector4 target = default;
            if (kind == WeatherKind.Rain) target[(int)tier] = 1f;
            else if (kind == WeatherKind.Snow)
                target.w = tier == Intensity.Light ? 40f : tier == Intensity.Heavy ? 216f : 114f;

            var weather = Vector4.Lerp(_from, _target, Blend(now, _started, WeatherSeconds));
            if (!_target.Equals(target))
            {
                _from = weather;
                _target = target;
                _started = now;
            }

            float puddlesTarget = new WeatherFrame(target, 0f).RainStrength;
            float puddles = Mathf.Lerp(_puddlesFrom, _puddlesTarget, Blend(now, _puddlesStarted, PuddleSeconds));
            if (_puddlesTarget != puddlesTarget)
            {
                _puddlesFrom = puddles;
                _puddlesTarget = puddlesTarget;
                _puddlesStarted = now;
            }

            return new WeatherFrame(weather, puddles);
        }

        private static float Blend(double now, double started, double seconds)
        {
            float t = Mathf.Clamp01((float)((now - started) / seconds));
            return t * t * (3f - 2f * t);
        }

        public void Reset()
        {
            _from = _target = default;
            _puddlesFrom = _puddlesTarget = 0f;
        }
    }
}
