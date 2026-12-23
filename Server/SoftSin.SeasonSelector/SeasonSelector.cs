using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Server;

namespace SoftSin.SeasonSelector;

[Injectable(InjectionType.Singleton, 100001)]
public sealed class SeasonSelector(WeatherConfig weatherConfig, GlobalTable globalTable, SeasonalEventService seasonalEvents, WeightedRandomHelper weightedRandom, ISptLogger<SeasonSelector> logger) : IOnLoad
{
	public async Task OnLoadAsync(CancellationToken cancellationToken)
	{
		Season? season = null;
		string configPath = Path.Combine(Path.GetDirectoryName(typeof(SeasonSelector).Assembly.Location), "config.json");
		try
		{
			string json = File.Exists(configPath) ? await File.ReadAllTextAsync(configPath, cancellationToken) : "{}";
			using JsonDocument jsonDocument = JsonDocument.Parse(json);
			bool flag = ReadOptionalBoolean(jsonDocument.RootElement, "frostbite", defaultValue: true);
			bool flag2 = ReadOptionalBoolean(jsonDocument.RootElement, "frostbiteDamage", defaultValue: true);
			DateOnly dateOnly = DateOnly.FromDateTime(DateTime.Today);
			try
			{
				season = SeasonSchedule.Resolve(jsonDocument.RootElement, dateOnly, Path.GetDirectoryName(configPath));
			}
			catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
			{
				season = SeasonSchedule.Calendar(dateOnly);
				logger.Warning($"[Norvinsk_Weather_Authority] {ex.Message} Using LiveCalendar for {dateOnly:yyyy-MM-dd}.");
			}
			string text = ApplySelection(weatherConfig, jsonDocument.RootElement, season);
			WinterTemperature.Install(weightedRandom, text);
			Season activeWeatherSeason = seasonalEvents.GetActiveWeatherSeason();
			if (activeWeatherSeason == Season.WINTER)
			{
				KolotunSettings kolotunSettings = globalTable.Configuration.KolotunSettings;
				kolotunSettings.Active = flag;
				kolotunSettings.EnableDamage = flag & flag2;
				logger.Info($"[Norvinsk_Weather_Authority] Native frostbite active={kolotunSettings.Active}, damage={kolotunSettings.EnableDamage}, stage={kolotunSettings.EventStage}, exposure delay={kolotunSettings.InitialFrozenDelaySec}s, checks={kolotunSettings.ApplyFrozenEverySec}s, damage interval={kolotunSettings.DamageIntervalSec}s.");
			}
			logger.Info($"[Norvinsk_Weather_Authority] Season: {weatherConfig.OverrideSeason?.ToString() ?? "Automatic"}; effective season: {activeWeatherSeason}; winter weather: {text}");
		}
		catch (Exception ex2) when (ex2 is IOException or UnauthorizedAccessException or JsonException or FormatException)
		{
			season = null;
			logger.Warning("[Norvinsk_Weather_Authority] Invalid or unreadable config.json. Using the session season. " + ex2.Message);
		}
		try
		{
			await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(configPath), "active-season.txt"), season?.ToString() ?? "Automatic", cancellationToken);
		}
		catch (Exception ex3) when (ex3 is IOException or UnauthorizedAccessException)
		{
			logger.Warning("[Norvinsk_Weather_Authority] Cannot publish startup season. Check folder permissions. " + ex3.Message);
		}
	}

    private static bool ReadOptionalBoolean(JsonElement root, string name, bool defaultValue)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new FormatException("Expected a configuration object.");
        if (!root.TryGetProperty(name, out var value))
            return defaultValue;
        if (value.ValueKind != JsonValueKind.True && value.ValueKind != JsonValueKind.False)
            throw new FormatException($"Expected a boolean for {name}.");
        return value.GetBoolean();
    }

	internal static string ApplySelection(WeatherConfig config, JsonElement root, Season? selected)
	{
		string text = "Natural";
		if (root.TryGetProperty("winterWeather", out var value))
		{
			if (value.ValueKind != JsonValueKind.String)
			{
				throw new FormatException("Expected a winterWeather string.");
			}
			text = value.GetString().Trim().ToLowerInvariant() switch
			{
				"natural" => "Natural", 
				"snowfall" => "Snowfall", 
				"storm" => "Storm", 
				_ => throw new FormatException("Use Natural, Snowfall, or Storm for winterWeather."), 
			};
		}
		if (selected == Season.WINTER && text != "Natural")
		{
			WeatherValues weatherValues = config.Weather ?? throw new FormatException("Native weather configuration is unavailable.");
			Dictionary<string, PresetWeights> dictionary = weatherValues.PresetWeights ?? throw new FormatException("Native weather presets are unavailable.");
			PresetWeights presetWeights = dictionary["RAINY"];
			WeatherPreset weatherPreset = weatherValues.WeatherPresetWeight["WINTER"].Keys.Single(key => key.ToString() == "RAINY");
			bool flag = text == "Storm";
			PresetWeights value2 = presetWeights with
			{
				Clouds = (flag ? new Dictionary<string, double>
				{
					["0.90"] = 1.0,
					["0.95"] = 2.0,
					["1"] = 1.0
				} : new Dictionary<string, double>
				{
					["0.5"] = 1.0,
					["0.65"] = 2.0,
					["0.75"] = 1.0
				}),
				WindSpeed = (flag ? new Dictionary<string, double> { ["3"] = 1.0 } : new Dictionary<string, double>
				{
					["1"] = 1.0,
					["2"] = 2.0
				}),
				WindGustiness = (flag ? new MinMax<double>(0.65, 0.9) : new MinMax<double>(0.1, 0.4)),
				Rain = (flag ? new Dictionary<string, double> { ["3"] = 1.0 } : new Dictionary<string, double> { ["2"] = 1.0 }),
				RainIntensity = (flag ? new MinMax<double>(0.85, 1.0) : new MinMax<double>(0.25, 0.55)),
				Fog = (flag ? new Dictionary<string, double>
				{
					["0.014"] = 1.0,
					["0.016"] = 2.0,
					["0.017"] = 2.0
				} : new Dictionary<string, double>
				{
					["0.004"] = 1.0,
					["0.007"] = 2.0,
					["0.010"] = 1.0
				}),
				Pressure = (flag ? new MinMax<double>(745.0, 755.0) : new MinMax<double>(752.0, 765.0))
			};
			dictionary["RAINY"] = value2;
			weatherValues.WeatherPresetWeight["WINTER"] = new Dictionary<WeatherPreset, double> { [weatherPreset] = 1.0 };
		}
		config.OverrideSeason = selected;
		if (selected != Season.WINTER)
		{
			return "Natural";
		}
		return text;
	}
}
