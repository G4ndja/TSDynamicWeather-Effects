using System;

namespace TSDynamicWeatherEffects
{
    internal enum WeatherKind { Off, Rain, Snow }
    internal enum Intensity { Light, Moderate, Heavy }

    internal static class WeatherPresets
    {
        private static readonly (float Rain, float Snow, float Strength)[] Presets =
        {
            (180f, 40f, 0.45f), (420f, 114f, 0.72f), (800f, 216f, 1f)
        };

        public static (float Rain, float Snow, float Strength) Get(Intensity tier) => Presets[(int)tier];
        public static float Rate(WeatherKind kind, Intensity tier) =>
            kind == WeatherKind.Rain ? Get(tier).Rain : Get(tier).Snow;

        public static int RainTrackTier(string name)
        {
            switch (name?.Trim().ToLowerInvariant())
            {
                case "rain, light":
                case "rain, low": return 0;
                case "rain":
                case "rain, medium": return 1;
                case "rain, heavy":
                case "rain, high": return 2;
                default: return -1;
            }
        }
    }

    internal readonly struct WeatherFrame
    {
        public readonly float LightRain, ModerateRain, HeavyRain, SnowRate, Puddles;
        public float RainRate => LightRain * WeatherPresets.Get(Intensity.Light).Rain +
            ModerateRain * WeatherPresets.Get(Intensity.Moderate).Rain + HeavyRain * WeatherPresets.Get(Intensity.Heavy).Rain;
        public float RainStrength => RainVolume(Intensity.Light) + RainVolume(Intensity.Moderate) + RainVolume(Intensity.Heavy);
        public bool HasEffects => RainRate > 0f || SnowRate > 0f || Puddles > 0f;

        public WeatherFrame(float light, float moderate, float heavy, float snow, float puddles = 0f)
        {
            LightRain = light;
            ModerateRain = moderate;
            HeavyRain = heavy;
            SnowRate = snow;
            Puddles = puddles;
        }

        public float RainVolume(Intensity tier)
        {
            float weight = tier == Intensity.Light ? LightRain : tier == Intensity.Moderate ? ModerateRain : HeavyRain;
            return weight * WeatherPresets.Get(tier).Strength;
        }
    }

    internal sealed class WeatherTransitions
    {
        private const double WeatherSeconds = 20;
        private const double PuddleSeconds = 60;
        private WeatherFrame _from, _target;
        private WeatherKind _kind;
        private Intensity _tier;
        private double _started;
        private float _puddlesFrom, _puddlesTarget;
        private double _puddlesStarted;

        public WeatherFrame Update(WeatherKind kind, Intensity tier, double now)
        {
            float t = Blend(now, _started, WeatherSeconds);
            float puddles = Lerp(_puddlesFrom, _puddlesTarget, Blend(now, _puddlesStarted, PuddleSeconds));
            var current = new WeatherFrame(
                Lerp(_from.LightRain, _target.LightRain, t),
                Lerp(_from.ModerateRain, _target.ModerateRain, t),
                Lerp(_from.HeavyRain, _target.HeavyRain, t),
                Lerp(_from.SnowRate, _target.SnowRate, t), puddles);
            if (_kind != kind || (kind != WeatherKind.Off && _tier != tier))
            {
                _from = current;
                _target = Target(kind, tier);
                _kind = kind;
                _tier = tier;
                _started = now;
                float amount = _target.RainStrength;
                if (_puddlesTarget != amount)
                {
                    _puddlesFrom = puddles;
                    _puddlesTarget = amount;
                    _puddlesStarted = now;
                }
            }
            return current;
        }

        public void Snap(WeatherKind kind, Intensity tier)
        {
            _kind = kind;
            _tier = tier;
            _from = _target = Target(kind, tier);
            _puddlesFrom = _puddlesTarget = _target.RainStrength;
        }

        private static WeatherFrame Target(WeatherKind kind, Intensity tier)
        {
            if (kind == WeatherKind.Rain)
                return new WeatherFrame(tier == Intensity.Light ? 1f : 0f, tier == Intensity.Moderate ? 1f : 0f,
                    tier == Intensity.Heavy ? 1f : 0f, 0f);
            return new WeatherFrame(0f, 0f, 0f, kind == WeatherKind.Snow ? WeatherPresets.Get(tier).Snow : 0f);
        }

        private static float Lerp(float from, float to, float t) => t >= 1f ? to : from + (to - from) * t;

        private static float Blend(double now, double started, double seconds)
        {
            float t = (float)Math.Clamp((now - started) / seconds, 0, 1);
            return t * t * (3f - 2f * t);
        }
    }
}
