using HarmonyLib;
using SPTarkov.Server.Core.Generators.Weather;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Eft.Weather;
using SPTarkov.Server.Core.Models.Enums;

namespace SoftSin.SeasonSelector;

internal static class WinterTemperature
{
    private const string PatchId = "com.krieggeist.norvinskweatherauthority.temperature";
    private static WeightedRandomHelper sampler = null!;
    private static Dictionary<int, double> weights = null!;

    internal static void Install(WeightedRandomHelper weightedRandom, string mode)
    {
        sampler = weightedRandom;
        weights = mode switch
        {
            "Storm" => new() { [-12] = 1, [-8] = 2, [-5] = 1 },
            "Snowfall" => new() { [-4] = 1, [-2] = 2, [0] = 1 },
            _ => new() { [-12] = 1, [-8] = 2, [-5] = 1, [-4] = 1, [-2] = 2, [0] = 1 }
        };
        var target = AccessTools.DeclaredMethod(typeof(WeatherGenerator), nameof(WeatherGenerator.GenerateWeather));
        if (Harmony.GetPatchInfo(target)?.Owners.Contains(PatchId) != true)
            new Harmony(PatchId).Patch(target, postfix: new HarmonyMethod(typeof(WinterTemperature), nameof(Apply)));
    }

    // Both new and continued forecasts return through this method. Use the season
    // from the generation request so non-Winter calls retain the native hourly curve.
    private static void Apply(Season __0, Weather __result)
    {
        if (__0 == Season.WINTER)
            __result.Temperature = sampler.GetWeightedValue(weights);
    }
}
