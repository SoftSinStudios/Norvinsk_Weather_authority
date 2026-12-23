using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Comfort.Common;
using EFT;
using EFT.CameraControl;
using EFT.Weather;
using HarmonyLib;
using RenderStackStructure.RainfallDropsStructure;
using UnityEngine;

namespace SoftSin.SeasonSelector.Biomes;

internal static class SnowWeather
{
	private static ManualLogSource? log;

	private static bool reportedError;

	private static SnowFlakes? flakes;

	private static bool originalFlakesEnabled;

	private static bool originalFlakesActive;

	private static bool nativeWeather;

	private static bool storm;

	private static bool blizzard;

	private static bool rampEnabled;

	private static int rampSteps = 4;

	private static double rampSeconds = 300.0;

	private static float rampIntensity;

	private static int lastRampStage = -1;

	private static long nextRampCheck;

	private static bool rampAwaitingRaid;

	private static bool rampTimeErrorLogged;

	private static long nextBlizzardCheck;

	private static bool blizzardConfigError;

	private static readonly string BlizzardFile = Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "snow-weather.json");

	private static bool BlizzardActive
	{
		get
		{
			if (SnowCoverage.WinterActive)
			{
				return blizzard;
			}
			return false;
		}
	}

	private static float BlizzardStrength
	{
		get
		{
			if (!rampEnabled)
			{
				return 1f;
			}
			return rampIntensity;
		}
	}

	public static void Install(Harmony harmony, ManualLogSource logger)
	{
		log = logger;
		nativeWeather = ReadNativeWeatherMode();
		MethodInfo original = AccessTools.DeclaredMethod(typeof(PrecipitationController), "ControlSnow", new Type[1] { typeof(float) }) ?? throw new MissingMethodException("PrecipitationController.ControlSnow(float)");
		harmony.Patch(original, new HarmonyMethod(typeof(SnowWeather), "BeforeControlSnow"));
		MethodInfo original2 = AccessTools.DeclaredMethod(typeof(PrecipitationController), "ApplyRain", new Type[1] { typeof(RainfallSettings) }) ?? throw new MissingMethodException("PrecipitationController.ApplyRain");
		harmony.Patch(original2, new HarmonyMethod(typeof(SnowWeather), "BeforeApplyRain"));
		MethodInfo original3 = AccessTools.DeclaredMethod(typeof(PrecipitationController), "SetWetting", new Type[4]
		{
			typeof(float),
			typeof(float),
			typeof(Vector2),
			typeof(float)
		}) ?? throw new MissingMethodException("PrecipitationController.SetWetting");
		harmony.Patch(original3, new HarmonyMethod(typeof(SnowWeather), "BeforeWetting"));
		MethodInfo original4 = AccessTools.DeclaredMethod(typeof(RainfallDrops), "Draw", new Type[1] { typeof(Camera) }) ?? throw new MissingMethodException("RainfallDrops.Draw(Camera)");
		harmony.Patch(original4, new HarmonyMethod(typeof(SnowWeather), "BeforeDrawRain"));
		PatchWeatherCurve(harmony, "Cloudiness", nameof(SnowClouds));
		if (nativeWeather)
		{
			logger.LogInfo("Native winter weather flow ready; forecast drives precipitation, clouds, fog and wind.");
			return;
		}
		try
		{
			PatchWeatherCurve(harmony, "Fog", "BlizzardFog");
			PatchWeatherCurve(harmony, "Rain", "BlizzardRain");
			PatchWeatherCurve(harmony, "Wind", "BlizzardWind");
			PatchWeatherCurve(harmony, "TopWind", "BlizzardWind");
			logger.LogInfo("Live blizzard weather controls ready.");
		}
		catch (Exception ex)
		{
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(77, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Blizzard weather curve hooks unavailable: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; native snowfall control retained.");
			}
			logger.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		logger.LogInfo("Native winter precipitation hooks ready.");
	}

	private static bool ReadNativeWeatherMode()
	{
		if (!File.Exists(BlizzardFile))
		{
			return true;
		}
		try
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(BlizzardFile));
			JsonElement value;
			return jsonDocument.RootElement.TryGetProperty("NativeWeather", out value) && value.GetBoolean();
		}
		catch (Exception ex)
		{
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(56, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Winter weather mode unavailable: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; using native weather.");
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			return true;
		}
	}

    private static void PatchWeatherCurve(Harmony harmony, string property, string postfix)
    {
        var getter = AccessTools.PropertyGetter(typeof(WeatherCurveBase), property)
            ?? throw new MissingMethodException(typeof(WeatherCurveBase).FullName, property);
        harmony.Patch(getter, postfix: new HarmonyMethod(typeof(SnowWeather), postfix));
    }

    private static float SnowIntensity(float forecastRain)
    {
        return Math.Clamp(RaidWeatherMenu.ManualPrecipitation ?? forecastRain, 0f, 1f);
    }

    internal static float WithSnowClouds(float forecastClouds, float snowfall)
    {
        if (!(snowfall > 0f)) return forecastClouds;
        // Native cloudiness uses -1 (clear) through 1 (overcast).
        // The Storm preset starts at 0.85 precipitation.
        float minimum = Math.Min(1f, 0.35f + snowfall * (0.65f / 0.85f));
        return Math.Max(forecastClouds, minimum);
    }

    private static void SnowClouds(WeatherCurveBase __instance, ref float __result)
    {
        if (Plugin.WinterWeatherSelected)
            __result = WithSnowClouds(__result, SnowIntensity(__instance.Rain));
    }

    private static void BlizzardFog(ref float __result)
    {
        if (BlizzardActive) __result = Mathf.Lerp(__result, Mathf.Max(__result, 0.035f), BlizzardStrength);
    }

    private static void BlizzardRain(ref float __result)
    {
        if (!SnowCoverage.WinterActive) return;
        ReadBlizzardSetting();
        UpdateRamp();
        if (rampEnabled) __result = rampIntensity;
        else if (BlizzardActive) __result = Mathf.Max(__result, 1f);
    }

    private static void BlizzardWind(ref Vector2 __result)
    {
        if (BlizzardActive) __result *= Mathf.Lerp(1f, 1.35f, BlizzardStrength);
    }

    private static void ReadBlizzardSetting()
    {
        long now = Environment.TickCount64;
        if (now < nextBlizzardCheck) return;
        nextBlizzardCheck = now + 1000;
        try
        {
            bool next = false, nextRamp = false;
            int nextSteps = 4;
            double nextSeconds = 300;
            if (File.Exists(BlizzardFile))
            {
                using var document = JsonDocument.Parse(File.ReadAllText(BlizzardFile));
                var root = document.RootElement;
                next = root.TryGetProperty("Blizzard", out var value) && value.ValueKind == JsonValueKind.True;
                nextRamp = root.TryGetProperty("RampEnabled", out var ramp) && ramp.ValueKind == JsonValueKind.True;
                if (root.TryGetProperty("RampSteps", out var steps)) nextSteps = steps.GetInt32();
                if (root.TryGetProperty("RampSeconds", out var seconds)) nextSeconds = seconds.GetDouble();
                if (nextSteps < 1 || nextSteps > 20 || !double.IsFinite(nextSeconds) || nextSeconds < 5 || nextSeconds > 3600)
                    throw new FormatException("Snow ramp requires 1â€“20 steps and a duration from 5 to 3600 seconds.");
            }
            if (next != blizzard) log?.LogInfo($"Live blizzard: {(next ? "enabled" : "disabled")}; enhanced fog and wind.");
            if (nextRamp != rampEnabled || nextSeconds != rampSeconds || nextSteps != rampSteps)
            {
                rampEnabled = nextRamp;
                rampSeconds = nextSeconds;
                rampSteps = nextSteps;
                lastRampStage = -1;
                nextRampCheck = 0;
                rampIntensity = 0;
                rampAwaitingRaid = false;
                log?.LogInfo($"Snowfall raid timer: enabled={rampEnabled}, duration={rampSeconds:F0}s, steps={rampSteps}.");
            }
            blizzard = next;
            blizzardConfigError = false;
        }
        catch (Exception error)
        {
            if (!blizzardConfigError) log?.LogWarning($"Blizzard setting unavailable: {error.Message}");
            blizzardConfigError = true;
        }
    }

	private static void UpdateRamp()
	{
		if (!rampEnabled)
		{
			return;
		}
		long tickCount = Environment.TickCount64;
		if (tickCount < nextRampCheck)
		{
			return;
		}
		nextRampCheck = tickCount + 250;
		bool isEnabled;
		try
		{
			AbstractGame abstractGame = (Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null);
			GameTimer gameTimer = ((abstractGame != null && abstractGame.Status == GameStatus.Started) ? abstractGame.GameTimer : null);
			if (gameTimer == null || gameTimer.Status != GameTimer.EGameTimerStatus.Started)
			{
				rampIntensity = 0f;
				if (!rampAwaitingRaid)
				{
					log?.LogInfo("Snowfall timer waiting for actual raid start at 0%.");
				}
				rampAwaitingRaid = true;
				return;
			}
			double totalSeconds = gameTimer.GetPastTime().TotalSeconds;
			if (!double.IsFinite(totalSeconds) || totalSeconds < 0.0)
			{
				return;
			}
			rampAwaitingRaid = false;
			int num = SnowRamp.Stage(totalSeconds, rampSeconds, rampSteps);
			rampIntensity = SnowRamp.Intensity(totalSeconds, rampSeconds, rampSteps);
			if (num == lastRampStage)
			{
				return;
			}
			lastRampStage = num;
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(54, 5, out isEnabled);
				if (isEnabled)
				{
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Snowfall timer stage ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(num);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("/");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(rampSteps);
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(": ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(rampIntensity, "P0");
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" at raid elapsed ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted(totalSeconds, "F1");
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("s (target ");
					bepInExInfoLogInterpolatedStringHandler.AppendFormatted((double)num * rampSeconds / (double)rampSteps, "F0");
					bepInExInfoLogInterpolatedStringHandler.AppendLiteral("s).");
				}
				manualLogSource.LogInfo(bepInExInfoLogInterpolatedStringHandler);
			}
		}
		catch (Exception ex)
		{
			if (!rampTimeErrorLogged)
			{
				ManualLogSource manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(53, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Snowfall timer could not read the native raid clock: ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
					}
					manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
			rampTimeErrorLogged = true;
		}
	}

	private static bool BeforeDrawRain()
	{
		return !SnowCoverage.WinterActive;
	}

    private static void BeforeWetting(ref float __0)
    {
        if (SnowCoverage.WinterActive) __0 = 0f;
    }

    private static void BeforeApplyRain(ref RainfallSettings __0)
    {
        if (SnowCoverage.WinterActive) __0.Intensity = 0f;
    }

	private static void BeforeControlSnow(PrecipitationController __instance, ref float __0)
	{
		if (!Plugin.WinterWeatherSelected) return;
		try
		{
			SnowFlakes snowFlakes = __instance._snowFlakes;
			if (snowFlakes == null)
			{
				return;
			}
			if (flakes == null || flakes.Pointer != snowFlakes.Pointer)
			{
				Reset();
				flakes = snowFlakes;
				originalFlakesEnabled = flakes.enabled;
				originalFlakesActive = flakes.gameObject.activeSelf;
				__instance.ApplySurfaceSnow(winter: true);
				if (!nativeWeather)
                    storm = IsStorm();
			}
            if (!nativeWeather)
            {
                ReadBlizzardSetting();
                UpdateRamp();
            }
            var curve = WeatherController.Instance?.WeatherCurve?.TryCast<WeatherCurveBase>();
            __0 = SnowIntensity(curve == null ? __0 : curve.Rain);
            bool falling = __0 > 0f;
            if (falling && !flakes.gameObject.activeSelf) flakes.gameObject.SetActive(true);
            if (!falling) flakes.Intensity = 0f;
            if (flakes.enabled != falling) flakes.enabled = falling;
		}
		catch (Exception t)
		{
			if (reportedError)
			{
				return;
			}
			reportedError = true;
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(44, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Winter precipitation initialization failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

	private static bool IsStorm()
	{
		string directoryName = Path.GetDirectoryName(Application.dataPath);
		string path = Path.Combine(directoryName, "SPT_Runtime", "user", "mods", "Norvinsk_Weather_Authority", "config.json");
		if (!File.Exists(path))
		{
			return false;
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllText(path));
		JsonElement value;
		return jsonDocument.RootElement.TryGetProperty("winterWeather", out value) && value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "Storm", StringComparison.OrdinalIgnoreCase);
	}

	public static void Reset()
	{
		try
		{
			if (flakes != null)
			{
				flakes.enabled = originalFlakesEnabled;
				if (flakes.gameObject.activeSelf != originalFlakesActive)
				{
					flakes.gameObject.SetActive(originalFlakesActive);
				}
			}
		}
		catch (Exception ex)
		{
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(30, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Winter precipitation cleanup: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		finally
		{
			flakes = null;
			reportedError = false;
			storm = false;
			blizzard = false;
			rampEnabled = false;
			rampIntensity = 0f;
			lastRampStage = -1;
			nextRampCheck = 0L;
			rampAwaitingRaid = false;
			rampTimeErrorLogged = false;
			nextBlizzardCheck = 0L;
			blizzardConfigError = false;
		}
	}
}
