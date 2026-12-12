using System;

namespace TSDynamicWeatherEffects
{
    internal enum WeatherKind { Off, Rain, Snow }
    internal enum Intensity { Light, Moderate, Heavy }
    internal enum WindStrength { Calm, Breeze, Gale }

    internal static class WeatherPresets
    {
        private static readonly (float Rain, float Snow, float Strength)[] Presets =
        {
            (190f, 44f, 0.45f), (440f, 120f, 0.72f), (820f, 230f, 1f)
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
        public readonly float LightRain, ModerateRain, HeavyRain, SnowRate, Puddles, SnowCover;

        public float RainRate =>
            LightRain * WeatherPresets.Get(Intensity.Light).Rain +
            ModerateRain * WeatherPresets.Get(Intensity.Moderate).Rain +
            HeavyRain * WeatherPresets.Get(Intensity.Heavy).Rain;

        public float RainStrength =>
            RainVolume(Intensity.Light) + RainVolume(Intensity.Moderate) + RainVolume(Intensity.Heavy);

        public float SnowStrength => SnowRate / WeatherPresets.Get(Intensity.Heavy).Snow;

        public bool HasEffects => RainRate > 0f || SnowRate > 0f || Puddles > 0f || SnowCover > 0f;

        public WeatherFrame(float light, float moderate, float heavy, float snow, float puddles = 0f, float snowCover = 0f)
        {
            LightRain = light;
            ModerateRain = moderate;
            HeavyRain = heavy;
            SnowRate = snow;
            Puddles = puddles;
            SnowCover = snowCover;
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
        private const double HeavySnowSeconds = 60;
        private const double MeltSeconds = 90;
        private const double RainMeltSeconds = 30;
        private WeatherFrame _from, _target;
        private WeatherKind _kind;
        private Intensity _tier;
        private double _started;
        private float _puddlesFrom, _puddlesTarget;
        private double _puddlesStarted;

        public bool IsTransitioning { get; private set; }

        public WeatherFrame Update(WeatherKind kind, Intensity tier, double now)
        {
            float weatherT = Blend(now, _started, WeatherSeconds);
            float puddleT = Blend(now, _puddlesStarted, PuddleSeconds);
            float puddles = Lerp(_puddlesFrom, _puddlesTarget, puddleT);
            var current = new WeatherFrame(
                Lerp(_from.LightRain, _target.LightRain, weatherT),
                Lerp(_from.ModerateRain, _target.ModerateRain, weatherT),
                Lerp(_from.HeavyRain, _target.HeavyRain, weatherT),
                Lerp(_from.SnowRate, _target.SnowRate, weatherT), puddles, SnowCoverAt(now));

            if (_kind != kind || (kind != WeatherKind.Off && _tier != tier))
            {
                _from = current;
                _target = Target(kind, tier);
                _kind = kind;
                _tier = tier;
                _started = now;
                weatherT = 0f;
                float amount = _target.RainStrength;
                if (_puddlesTarget != amount)
                {
                    _puddlesFrom = puddles;
                    _puddlesTarget = amount;
                    _puddlesStarted = now;
                    puddleT = 0f;
                }
            }

            bool weatherActive = weatherT < 1f && (
                _from.LightRain != _target.LightRain ||
                _from.ModerateRain != _target.ModerateRain ||
                _from.HeavyRain != _target.HeavyRain ||
                _from.SnowRate != _target.SnowRate);
            bool puddlesActive = puddleT < 1f && _puddlesFrom != _puddlesTarget;
            IsTransitioning = weatherActive || puddlesActive || current.SnowCover != _target.SnowCover;
            return current;
        }

        public float SnowCoverAt(double now)
        {
            // Measure from the last weather change so frame rate and tier switches never reset the layer.
            double elapsed = Math.Max(0, now - _started);
            if (_kind == WeatherKind.Snow)
                return (float)Math.Min(1, _from.SnowCover + elapsed * WeatherPresets.Get(_tier).Strength / HeavySnowSeconds);

            double meltTime = _kind == WeatherKind.Rain ? RainMeltSeconds : MeltSeconds;
            return (float)Math.Max(0, _from.SnowCover - elapsed / meltTime);
        }

        public void Snap(WeatherKind kind, Intensity tier) => SnapWithSnow(kind, tier, 0, null);

        public void SnapWithSnow(WeatherKind kind, Intensity tier, double now, float? snowCover)
        {
            _started = now;
            _kind = kind;
            _tier = tier;
            _from = _target = Target(kind, tier);
            if (snowCover.HasValue)
                _from = new WeatherFrame(_target.LightRain, _target.ModerateRain, _target.HeavyRain,
                    _target.SnowRate, snowCover: snowCover.Value);
            _puddlesFrom = _puddlesTarget = _target.RainStrength;
            IsTransitioning = _from.SnowCover != _target.SnowCover;
        }

        private static WeatherFrame Target(WeatherKind kind, Intensity tier)
        {
            if (kind == WeatherKind.Rain)
                return new WeatherFrame(
                    tier == Intensity.Light ? 1f : 0f,
                    tier == Intensity.Moderate ? 1f : 0f,
                    tier == Intensity.Heavy ? 1f : 0f, 0f);
            return kind == WeatherKind.Snow
                ? new WeatherFrame(0f, 0f, 0f, WeatherPresets.Get(tier).Snow, snowCover: 1f)
                : default;
        }

        private static float Lerp(float from, float to, float t) => t >= 1f ? to : from + (to - from) * t;

        private static float Blend(double now, double started, double seconds)
        {
            float t = (float)Math.Clamp((now - started) / seconds, 0, 1);
            return t * t * (3f - 2f * t);
        }
    }
}
