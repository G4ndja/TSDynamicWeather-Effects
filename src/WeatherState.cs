using System;

namespace TSDynamicWeatherEffects
{
    internal readonly struct WeatherState : IEquatable<WeatherState>
    {
        public static readonly WeatherState Default = new WeatherState(
            WeatherKind.Off,
            Intensity.Moderate,
            WindStrength.Breeze,
            overcastLighting: true,
            wetSurfaces: true,
            splashesAndRipples: true,
            lensDroplets: true);

        public readonly WeatherKind Mode;
        public readonly Intensity Tier;
        public readonly WindStrength Wind;
        public readonly bool OvercastLighting;
        public readonly bool WetSurfaces;
        public readonly bool SplashesAndRipples;
        public readonly bool LensDroplets;

        public WeatherState(
            WeatherKind mode,
            Intensity tier,
            WindStrength wind,
            bool overcastLighting = true,
            bool wetSurfaces = true,
            bool splashesAndRipples = true,
            bool lensDroplets = true)
        {
            Mode = (uint)mode <= (uint)WeatherKind.Snow ? mode : WeatherKind.Off;
            Tier = (uint)tier <= (uint)Intensity.Heavy ? tier : Intensity.Moderate;
            Wind = (uint)wind <= (uint)WindStrength.Gale ? wind : WindStrength.Breeze;
            OvercastLighting = overcastLighting;
            WetSurfaces = wetSurfaces;
            SplashesAndRipples = splashesAndRipples;
            LensDroplets = lensDroplets;
        }

        public byte PackFlags()
        {
            byte flags = 0;
            if (OvercastLighting) flags |= 1;
            if (WetSurfaces) flags |= 2;
            if (SplashesAndRipples) flags |= 4;
            if (LensDroplets) flags |= 8;
            return flags;
        }

        public static WeatherState FromFlags(WeatherKind mode, Intensity tier, WindStrength wind, byte flags) =>
            new WeatherState(
                mode,
                tier,
                wind,
                (flags & 1) != 0,
                (flags & 2) != 0,
                (flags & 4) != 0,
                (flags & 8) != 0);

        public WeatherState WithMode(WeatherKind mode) =>
            new WeatherState(mode, Tier, Wind, OvercastLighting, WetSurfaces, SplashesAndRipples, LensDroplets);

        public WeatherState WithTier(Intensity tier) =>
            new WeatherState(Mode, tier, Wind, OvercastLighting, WetSurfaces, SplashesAndRipples, LensDroplets);

        public WeatherState WithWind(WindStrength wind) =>
            new WeatherState(Mode, Tier, wind, OvercastLighting, WetSurfaces, SplashesAndRipples, LensDroplets);

        public WeatherState WithOvercast(bool enabled) =>
            new WeatherState(Mode, Tier, Wind, enabled, WetSurfaces, SplashesAndRipples, LensDroplets);

        public WeatherState WithWetSurfaces(bool enabled) =>
            new WeatherState(Mode, Tier, Wind, OvercastLighting, enabled, SplashesAndRipples, LensDroplets);

        public WeatherState WithSplashesAndRipples(bool enabled) =>
            new WeatherState(Mode, Tier, Wind, OvercastLighting, WetSurfaces, enabled, LensDroplets);

        public WeatherState WithLensDroplets(bool enabled) =>
            new WeatherState(Mode, Tier, Wind, OvercastLighting, WetSurfaces, SplashesAndRipples, enabled);

        public string FormatSummary() =>
            Mode == WeatherKind.Off ? "Clear (Off)" : $"{Mode}  •  {Tier}  •  {Wind} Wind";

        public bool Equals(WeatherState other) =>
            Mode == other.Mode &&
            Tier == other.Tier &&
            Wind == other.Wind &&
            OvercastLighting == other.OvercastLighting &&
            WetSurfaces == other.WetSurfaces &&
            SplashesAndRipples == other.SplashesAndRipples &&
            LensDroplets == other.LensDroplets;

        public override bool Equals(object obj) => obj is WeatherState other && Equals(other);

        public override int GetHashCode() =>
            ((int)Mode) | ((int)Tier << 2) | ((int)Wind << 4) | (PackFlags() << 6);

        public static bool operator ==(WeatherState left, WeatherState right) => left.Equals(right);
        public static bool operator !=(WeatherState left, WeatherState right) => !left.Equals(right);
    }
}
