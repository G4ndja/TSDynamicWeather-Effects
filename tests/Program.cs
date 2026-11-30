using System;
using TSDynamicWeatherEffects;

static void Check(bool condition, string failure)
{
    if (!condition) throw new InvalidOperationException(failure);
}

var weather = new WeatherTransitions();
const double time = 1000000;
weather.Snap(WeatherKind.Rain, Intensity.Heavy);
var saved = weather.Update(WeatherKind.Rain, Intensity.Heavy, time);
Check(saved.RainRate == 800f && saved.RainStrength == 1f && saved.Puddles == 1f, "Saved rain must be fully active on a new board.");

var start = weather.Update(WeatherKind.Snow, Intensity.Moderate, time);
var half = weather.Update(WeatherKind.Snow, Intensity.Moderate, time + 10);
Check(start.RainRate == saved.RainRate && start.SnowRate == 0f, "Changing modes must preserve the current frame.");
Check(half.RainRate == 400f && half.SnowRate == 57f && half.Puddles > 0.9f, "Rain/snow and puddle timings diverged.");

var interrupt = weather.Update(WeatherKind.Rain, Intensity.Light, time + 10);
Check(interrupt.RainRate == half.RainRate && interrupt.SnowRate == half.SnowRate &&
      interrupt.Puddles == half.Puddles, "Interrupted transition jumped.");
var light = weather.Update(WeatherKind.Rain, Intensity.Light, time + 30);
Check(light.RainRate == 180f && light.SnowRate == 0f && light.RainStrength == 0.45f, "Preset must settle after 20 seconds.");
Check(weather.Update(WeatherKind.Rain, Intensity.Light, time + 70).Puddles == 0.45f, "Puddles must settle after 60 seconds.");

weather.Update(WeatherKind.Off, Intensity.Light, time + 71);
var drying = weather.Update(WeatherKind.Off, Intensity.Light, time + 91);
Check(drying.RainRate == 0f && drying.Puddles > 0f, "Puddles must outlast normal weather.");
weather.Update(WeatherKind.Off, Intensity.Heavy, time + 100);
Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 131).HasEffects, "Changing an inactive intensity prolonged drying.");
weather.Snap(WeatherKind.Snow, Intensity.Heavy);
var snow = weather.Update(WeatherKind.Snow, Intensity.Heavy, time + 150);
Check(snow.RainRate == 0f && snow.SnowRate == 216f && snow.Puddles == 0f, "Saved snow must not inherit rain.");
weather.Snap(WeatherKind.Off, Intensity.Heavy);
Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 160).HasEffects, "Dry board retained a weather effect.");

foreach (var (name, tier) in new (string, int)[]
{
    ("Rain, Medium", 1), ("  RAIN  ", 1), ("Rain, Light", 0), ("Rain, Low", 0),
    ("Rain, HIGH", 2), ("Rain, Heavy", 2), ("Thunder", -1), ("Light rain", -1), (null, -1)
})
    Check(WeatherPresets.RainTrackTier(name) == tier, $"Unexpected rain track match for {name}.");

Console.WriteLine("PASS weather startup, transitions, and rain track names");
