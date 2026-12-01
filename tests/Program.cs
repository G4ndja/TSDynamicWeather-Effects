using System;
using TSDynamicWeatherEffects;
using UnityEngine;

namespace Weather.Tests
{
    internal static class Program
    {
        private sealed class FakeRoofSampler : IRoofSampler
        {
            public float Height;
            public int Calls;

            public float SampleRoof(float x, float z)
            {
                Calls++;
                return Height;
            }
        }

        private static void Check(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static bool Near(float a, float b, float eps = 0.01f) => Math.Abs(a - b) <= eps;

        private static void Main()
        {
            TestTransitions();
            TestTrackMatching();
            TestLoginModListFormatter();
            TestPrecipitationMaskAndSlice();
            Console.WriteLine("PASS weather transitions, track names, login badge formatter, and flat shelter cache");
        }

        private static void TestTransitions()
        {
            var weather = new WeatherTransitions();
            const double time = 1000000;
            weather.Snap(WeatherKind.Rain, Intensity.Heavy);
            var saved = weather.Update(WeatherKind.Rain, Intensity.Heavy, time);
            Check(Near(saved.RainRate, 820f) && Near(saved.RainStrength, 1f) && Near(saved.Puddles, 1f),
                "Saved rain must be fully active on a new board.");
            Check(!weather.IsTransitioning, "Snapped weather must not report IsTransitioning.");

            var start = weather.Update(WeatherKind.Snow, Intensity.Moderate, time);
            Check(weather.IsTransitioning, "Mode switch must report IsTransitioning.");
            var half = weather.Update(WeatherKind.Snow, Intensity.Moderate, time + 10);
            Check(Near(start.RainRate, saved.RainRate) && Near(start.SnowRate, 0f),
                "Changing modes must preserve the current frame.");
            Check(Near(half.RainRate, 410f) && Near(half.SnowRate, 60f) && half.Puddles > 0.9f,
                "Rain/snow and puddle timings diverged.");

            var interrupt = weather.Update(WeatherKind.Rain, Intensity.Light, time + 10);
            Check(Near(interrupt.RainRate, half.RainRate) && Near(interrupt.SnowRate, half.SnowRate) &&
                  Near(interrupt.Puddles, half.Puddles), "Interrupted transition jumped.");
            var light = weather.Update(WeatherKind.Rain, Intensity.Light, time + 30);
            Check(Near(light.RainRate, 190f) && Near(light.SnowRate, 0f) && Near(light.RainStrength, 0.45f),
                "Preset must settle after 20 seconds.");
            var settledPuddles = weather.Update(WeatherKind.Rain, Intensity.Light, time + 70);
            Check(Near(settledPuddles.Puddles, 0.45f) && !weather.IsTransitioning,
                "Puddles must settle after 60 seconds and clear IsTransitioning.");

            weather.Update(WeatherKind.Off, Intensity.Light, time + 71);
            var drying = weather.Update(WeatherKind.Off, Intensity.Light, time + 91);
            Check(Near(drying.RainRate, 0f) && drying.Puddles > 0f && weather.IsTransitioning,
                "Puddles must outlast normal weather.");
            weather.Update(WeatherKind.Off, Intensity.Heavy, time + 100);
            Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 131).HasEffects,
                "Changing an inactive intensity prolonged drying.");

            weather.Snap(WeatherKind.Snow, Intensity.Heavy);
            var snow = weather.Update(WeatherKind.Snow, Intensity.Heavy, time + 150);
            Check(Near(snow.RainRate, 0f) && Near(snow.SnowRate, 230f) && Near(snow.SnowStrength, 1f) && Near(snow.Puddles, 0f),
                "Saved snow must not inherit rain.");
            weather.Snap(WeatherKind.Off, Intensity.Heavy);
            Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 160).HasEffects,
                "Dry board retained a weather effect.");
        }

        private static void TestTrackMatching()
        {
            foreach (var (name, tier) in new (string, int)[]
            {
                ("Rain, Medium", 1), ("  RAIN  ", 1), ("Rain, Light", 0), ("Rain, Low", 0),
                ("Rain, HIGH", 2), ("Rain, Heavy", 2), ("Thunder", -1), ("Light rain", -1), (null, -1)
            })
                Check(WeatherPresets.RainTrackTier(name) == tier, $"Unexpected rain track match for {name}.");
        }

        private static void TestLoginModListFormatter()
        {
            string baseText = "TaleSpire Copyright Bouncyrock";
            string first = LoginModListFormatter.Append(baseText, "TSDynamicWeatherEffects", "0.5.0",
                out bool addedHeader, out bool modified);
            Check(addedHeader && modified, "First mod should add Installed Mods header.");
            Check(first.Contains("Installed Mods:") && first.Contains("<indent=5%>TSDynamicWeatherEffects - 0.5.0</indent>"),
                "Formatted badge missing.");

            string duplicate = LoginModListFormatter.Append(first, "TSDynamicWeatherEffects", "0.5.0",
                out _, out bool dupModified);
            Check(!dupModified && duplicate == first, "Duplicate badge should not be appended.");

            string withSecondMod = first + "\n<indent=5%>TSDynamicLights - 0.2.3</indent>";
            string removedShared = LoginModListFormatter.Remove(withSecondMod, "TSDynamicWeatherEffects", "0.5.0", true);
            Check(removedShared.Contains("Installed Mods:") && removedShared.Contains("TSDynamicLights - 0.2.3") &&
                  !removedShared.Contains("TSDynamicWeatherEffects"), "Removing one mod must keep shared header.");

            string cleanedAll = LoginModListFormatter.Remove(first, "TSDynamicWeatherEffects", "0.5.0", addedHeader);
            Check(cleanedAll == baseText, "Removing sole mod must restore original login text.");
        }

        private static void TestPrecipitationMaskAndSlice()
        {
            var sampler = new FakeRoofSampler { Height = 4.5f };
            var mask = new PrecipitationMask(sampler);
            mask.BeginFrame(10f);

            Check(mask.TrySampleColumn(new Vector3(0.2f, 2f, 0.2f), out bool sheltered, out float roofHeight),
                "First column sample should succeed within budget.");
            Check(sheltered && Near(roofHeight, 4.5f), "Point below roof must be sheltered and report roof height.");
            Check(mask.TrySampleColumn(new Vector3(0.3f, 6f, 0.3f), out bool aboveSheltered, out _) && !aboveSheltered,
                "Point above roof in same cell must be exposed.");
            Check(sampler.Calls == 1, "Same half-tile cell must hit flat cache.");

            sampler.Height = 1f;
            mask.BeginFrame(10.6f);
            Check(mask.TrySampleColumn(new Vector3(0.2f, 2f, 0.2f), out bool refreshedSheltered, out float refreshedHeight),
                "Expired column should refresh.");
            Check(!refreshedSheltered && Near(refreshedHeight, 1f), "Refreshed roof height not applied.");

            var hide = new Bounds(new Vector3(0f, 5f, 0f), new Vector3(10f, 4f, 10f));
            var cut = new Bounds(new Vector3(20f, 2f, 0f), new Vector3(4f, 4f, 4f));
            var slice = new BoardSlice(hide, cut);
            Check(slice.Hides(new Vector3(0f, 5f, 0f)) && slice.Hides(new Vector3(20f, 2f, 0f)) &&
                  !slice.Hides(new Vector3(0f, 2f, 0f)), "Inline BoardSlice AABB culling mismatch.");
            Check(Near(slice.ExtendEmissionDepth(new Vector3(0f, 10f, 0f), Vector3.down, 4f, 100f), 7.65f),
                "BoardSlice emission depth extension mismatch.");
        }
    }
}
