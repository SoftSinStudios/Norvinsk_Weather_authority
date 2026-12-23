using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using EFT.Weather;
using HarmonyLib;
using JBooth.MicroSplat;
using JBooth.MicroSplat.EFT;
using RenderStackStructure.PrecipitationOcclusionStructure;
using RenderStackStructure.ImpostorsStructure;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SoftSin.SeasonSelector.Biomes;

[BepInPlugin("com.krieggeist.norvinskweatherauthority", "Norvinsk_Weather_Authority", "1.0.0")]
[BepInIncompatibility("com.softsin.seasonselector.summerpoc")]
[BepInIncompatibility("com.softsin.seasonselector.winterpoc")]
public sealed class Plugin : BasePlugin
{
	private const string Id = "com.krieggeist.norvinskweatherauthority";

	private static ManualLogSource? log;

	private static Session? active;

    private static void OnImpostorRegistered(ImpostorType __0) => active?.RegisterImpostor(__0);

    internal static void UpdateDistantFoliage() => active?.UpdateDistantFoliage();

	public override void Load()
	{
		log = Log;
        AddComponent<DistantFoliageUpdate>();
		startupSeason = LoadStartupSeason();
		bool isEnabled;
		try
		{
			SnowCoverage.BindCoverage(Config);
		}
		catch (Exception ex)
		{
			ManualLogSource manualLogSource = Log;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(33, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Early Spring slider unavailable. ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		try
		{
			string text = Path.Combine(Path.GetDirectoryName(Application.dataPath), "SPT_Runtime", "user", "mods", "Norvinsk_Weather_Authority");
			if (Directory.Exists(text))
			{
				WeatherSettings.Bind(Config, Path.Combine(text, "config.json"), (string message) =>
				{
					Log.LogWarning(message);
				});
			}
		}
		catch (Exception ex2)
		{
			ManualLogSource manualLogSource2 = Log;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(30, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Weather settings unavailable. ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			manualLogSource2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
		}
		RaidWeatherMenu.Install(Log);
		Harmony harmony = new Harmony("com.krieggeist.norvinskweatherauthority");
		try
		{
			MethodInfo methodInfo = AccessTools.DeclaredMethod(typeof(SeasonsMaterialsTerrain), "Apply", new Type[1] { typeof(ESeason) }) ?? throw new MissingMethodException("SeasonsMaterialsTerrain.Apply(ESeason)");
			if (!methodInfo.IsStatic)
			{
				throw new InvalidOperationException("Unexpected terrain Apply signature.");
			}
			SceneManager.sceneUnloaded += OnSceneUnloaded;
            var register = AccessTools.DeclaredMethod(typeof(ImpostorTypes), nameof(ImpostorTypes.Add), [typeof(ImpostorType)]);
            harmony.Patch(register, postfix: new HarmonyMethod(typeof(Plugin), nameof(OnImpostorRegistered)));
			harmony.Patch(methodInfo, new HarmonyMethod(typeof(Plugin), "BeforeApply"), new HarmonyMethod(typeof(Plugin), "AfterApply"), null, new HarmonyMethod(typeof(Plugin), "FinalizeApply"), null);
			MethodInfo original = AccessTools.DeclaredMethod(typeof(SeasonsController), "Run", new Type[3]
			{
				typeof(ESeason),
				typeof(SeasonsSettings),
				typeof(bool)
			}) ?? throw new MissingMethodException("SeasonsController.Run");
			harmony.Patch(original, new HarmonyMethod(typeof(Plugin), "BeforeSeasonRun"), new HarmonyMethod(typeof(Plugin), "AfterSeasonRun"));
			try
			{
				GroundFoliage.Install(harmony, Log, () => active?.Season ?? ReadSelection(ESeason.Autumn));
			}
			catch (Exception t)
			{
				ManualLogSource manualLogSource3 = Log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(46, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("RenderStack ground foliage hooks unavailable: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			try
			{
				SnowCoverage.Install(harmony, Log, () => active?.Season ?? ReadSelection(ESeason.Autumn));
			}
			catch (Exception t2)
			{
				ManualLogSource manualLogSource4 = Log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(40, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Native snow coverage hooks unavailable: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t2);
				}
				manualLogSource4.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			try
			{
				SnowWeather.Install(harmony, Log);
			}
			catch (Exception t3)
			{
				ManualLogSource manualLogSource5 = Log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(37, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Winter weather controls unavailable: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t3);
				}
				manualLogSource5.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			Log.LogInfo("Norvinsk_Weather_Authority ready: all six seasons and Automatic, with native terrain, seasonal foliage, snow coverage.");
		}
		catch (Exception t4)
		{
			harmony.UnpatchSelf();
			ManualLogSource manualLogSource6 = Log;
			BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(21, 1, out isEnabled);
			if (isEnabled)
			{
				bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Terrain unavailable: ");
				bepInExErrorLogInterpolatedStringHandler.AppendFormatted(t4);
			}
			manualLogSource6.LogError(bepInExErrorLogInterpolatedStringHandler);
		}
	}

	internal static bool WinterWeatherSelected => (active?.Season ?? ReadSelection(ESeason.Autumn)) == ESeason.Winter;

	private static ESeason ReadSelection(ESeason incoming)
	{
		return RaidWeatherMenu.SelectedSeason ?? ConfiguredSeason(incoming);
	}

	private static ESeason? startupSeason;

	internal static ESeason ConfiguredSeason(ESeason incoming)
	{
		return startupSeason ?? incoming;
	}

    private static ESeason? LoadStartupSeason()
    {
        try
        {
            string root=Path.GetDirectoryName(Application.dataPath)!;
            string folder=Path.Combine(root,"SPT_Runtime","user","mods","Norvinsk_Weather_Authority");
            string path=Path.Combine(folder,"active-season.txt");
            if(!File.Exists(path)) return null;
            return File.ReadAllText(path).Trim() switch
            {
                "SUMMER"=>ESeason.Summer,
                "AUTUMN"=>ESeason.Autumn,
                "AUTUMN_LATE"=>ESeason.AutumnLate,
                "WINTER"=>ESeason.Winter,
                "SPRING_EARLY"=>ESeason.SpringEarly,
                "SPRING"=>ESeason.Spring,
                _=>null
            };
        }
        catch(Exception error) when(error is IOException or UnauthorizedAccessException)
        {
            log?.LogWarning($"Cannot read startup season, using session season. {error.Message}");
            return null;
        }
    }

	private static MicroSplatTerrain[] GetCompatibleTerrains()
	{
		MicroSplatTerrain[] array = (from t in UnityEngine.Object.FindObjectsByType<MicroSplatTerrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)
			where t != null
			select t).ToArray();
		if (array.Length == 0)
		{
			return Array.Empty<MicroSplatTerrain>();
		}
		SeasonsMaterialsTerrain[] array2 = (from c in UnityEngine.Object.FindObjectsByType<SeasonsMaterialsTerrain>(FindObjectsInactive.Include, FindObjectsSortMode.None)
			where c != null
			select c).ToArray();
		HashSet<int> hashSet = array.Select((MicroSplatTerrain t) => t.GetInstanceID()).ToHashSet();
		HashSet<int> hashSet2 = new HashSet<int>();
		SeasonsMaterialsTerrain[] array3 = array2;
		foreach (SeasonsMaterialsTerrain obj in array3)
		{
			if (obj._terrains == null)
			{
				throw new InvalidOperationException("Native terrain controller has no terrain list.");
			}
			foreach (MicroSplatTerrain terrain in obj._terrains)
			{
				if (terrain == null)
				{
					throw new InvalidOperationException("Native terrain controller has a null terrain.");
				}
				hashSet2.Add(terrain.GetInstanceID());
			}
		}
		if (!hashSet.SetEquals(hashSet2))
		{
			throw new InvalidOperationException("Native terrain controller topology differs from the active terrain set.");
		}
		MicroSplatTerrain[] array4 = array;
		for (int num = 0; num < array4.Length; num++)
		{
			ValidateOriginal(array4[num].SeasonsMaterials);
		}
		return array;
	}

	private static Session? PrepareSession(ESeason incoming, LevelSettings? level = null)
	{
		ESeason eSeason = active?.Season ?? ReadSelection(incoming);
		if (!Enum.IsDefined(eSeason))
		{
			return null;
		}
		MicroSplatTerrain[] compatibleTerrains = GetCompatibleTerrains();
		if (active != null && !active.Matches(compatibleTerrains))
		{
			throw new InvalidOperationException("Previous compatible terrain session is still active.");
		}
		if (compatibleTerrains.Length == 0)
		{
			if (active != null)
			{
				return active;
			}
			if (level == null || !level._useTimeOfYear)
			{
				return null;
			}
			if (!UnityEngine.Object.FindObjectsByType<PrecipitationObstacleGroup>(FindObjectsInactive.Include, FindObjectsSortMode.None).Any((PrecipitationObstacleGroup group) => group != null && group.gameObject.scene.handle.Equals(level.gameObject.scene.handle)))
			{
				return null;
			}
			Session session = new Session(compatibleTerrains, eSeason, log);
			session.SetLevelSeason(level);
			active = session;
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(88, 2, out var isEnabled);
				if (isEnabled)
				{
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain scene-only session: requested=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(eSeason);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", level=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(level.name);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", native precipitation geometry available.");
				}
				manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			}
			return session;
		}
		SeasonsMaterialsTerrain.UpdateCurrentQuality();
		MicroSplatObject.QUALITY currentQuality = MicroSplatObject.currentQuality;
		if (!Enum.IsDefined(currentQuality))
		{
			throw new InvalidOperationException($"Unknown native texture quality {currentQuality}.");
		}
		if (active != null)
		{
			if ((eSeason != ESeason.Autumn && eSeason != ESeason.SpringEarly) || 1 == 0)
			{
				active.GetInputs(compatibleTerrains[0].SeasonsMaterials.AutumnMaterials.Get(currentQuality), currentQuality);
			}
			return active;
		}
		Session session2 = new Session(compatibleTerrains, eSeason, log);
		try
		{
			bool isEnabled = ((eSeason == ESeason.Autumn || eSeason == ESeason.SpringEarly) ? true : false);
			if (!isEnabled)
			{
				session2.GetInputs(compatibleTerrains[0].SeasonsMaterials.AutumnMaterials.Get(currentQuality), currentQuality);
			}
			active = session2;
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(68, 4, out isEnabled);
				if (isEnabled)
				{
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain session: requested=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(eSeason);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", compatibleTerrains=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(compatibleTerrains.Length);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", quality=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(currentQuality);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", scenes=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(string.Join(", ", compatibleTerrains.Select((MicroSplatTerrain t) => t.gameObject.scene.name).Distinct()));
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
				}
				manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			}
			return session2;
		}
		catch
		{
			session2.Dispose();
			throw;
		}
	}

	private static void BeforeSeasonRun(ref ESeason __0, SeasonsSettings? __1, bool __2)
	{
		bool isEnabled;
		try
		{
			LevelSettings[] array = (from l in UnityEngine.Object.FindObjectsByType<LevelSettings>(FindObjectsInactive.Include, FindObjectsSortMode.None)
				where l != null
				select l).ToArray();
			Session session = PrepareSession(__0, (array.Length == 1) ? array[0] : null);
			if (session == null)
			{
				return;
			}
			ManualLogSource manualLogSource;
			if (array.Length == 1)
			{
				session.SetLevelSeason(array[0]);
				__0 = session.Season;
				manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(47, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain native scene season selected: ");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(session.Season);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", level=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(array[0].name);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
					}
					manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
				}
				return;
			}
			manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(99, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain scene season override skipped: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(array.Length);
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" level settings; using scoped terrain and foliage selection.");
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		catch (Exception t)
		{
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(25, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain scene preflight: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

	private static void BeforeApply(ref ESeason __0, out Transaction? __state)
	{
		__state = null;
		Transaction transaction = null;
		bool isEnabled;
		try
		{
			Session session = PrepareSession(__0);
			if (session == null || session.Terrains.Length == 0)
			{
				return;
			}
			if (session.Season == ESeason.SpringEarly)
			{
				__0 = ESeason.SpringEarly;
				return;
			}
			if (session.Season == ESeason.Autumn)
			{
				__0 = ESeason.Autumn;
				return;
			}
			BiomeAssets inputs = session.GetInputs(session.Terrains[0].SeasonsMaterials.AutumnMaterials.Get(MicroSplatObject.currentQuality), MicroSplatObject.currentQuality);
			transaction = new Transaction(session, inputs);
			MicroSplatTerrain[] terrains = session.Terrains;
			foreach (MicroSplatTerrain microSplatTerrain in terrains)
			{
				MicroSplatSeasons seasonsMaterials = microSplatTerrain.SeasonsMaterials;
				TerrainData terrainData = ((microSplatTerrain.terrain == null) ? null : microSplatTerrain.terrain.terrainData);
				if (terrainData == null || terrainData.alphamapTextures == null)
				{
					throw new InvalidOperationException("Native terrain data/control textures unavailable.");
				}
				MicroSplatSeasons reconstructed = MakeGraph(seasonsMaterials, inputs, transaction);
				transaction.Entries.Add(new Entry(microSplatTerrain, seasonsMaterials, reconstructed, terrainData.GetInstanceID(), terrainData.alphamapTextures.Select((Texture2D texture2D) => (!(texture2D == null)) ? texture2D.GetInstanceID() : 0).ToArray()));
			}
			foreach (Entry entry in transaction.Entries)
			{
				entry.Terrain.SeasonsMaterials = entry.Reconstructed;
			}
			__state = transaction;
			ESeason t = __0;
			__0 = session.Season;
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(53, 5, out isEnabled);
				if (isEnabled)
				{
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain PREPARED: ");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(transaction.Entries.Count);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" independent graphs, ");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(t);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("->");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(__0);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", ");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(inputs.Quality);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", source=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(inputs.Source);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
				}
				manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			}
		}
		catch (Exception t2)
		{
			transaction?.RestoreRoots();
			transaction?.DestroyGraph();
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(17, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain SKIPPED: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t2);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

    private static void ValidateOriginal(MicroSplatSeasons original)
    {
        if(original==null || original.name!="AllSeasonsMaterials")
            throw new InvalidOperationException("Expected audited AllSeasonsMaterials root.");
        var autumn=original.AutumnMaterials;
        if(autumn==null || autumn.name!="Autumn")
            throw new InvalidOperationException("Expected native Autumn quality set.");
        foreach(var set in new[]{original.SummerMaterials,original.AutumnLateMaterials,original.WinterMaterials,
            original.SpringEarlyMaterials,original.SpringMaterials})
            if(set==null || set.GetInstanceID()!=autumn.GetInstanceID())
                throw new InvalidOperationException("Native season root differs from audited six-slot Autumn alias.");
        foreach(var w in new[]{autumn.HighQuality,autumn.MediumQuality,autumn.LowQuality})
            if(w==null || w.Material==null || w.Keywords==null || w.PropData==null ||
                w.Material.shader==null || w.Material.shader.name!="MicroSplat/Slice_1_1")
                throw new InvalidOperationException("Native Autumn wrapper or shader differs from audit.");
        if(autumn.HighQuality.Material.name!="MicroSplat_HQ_autumn")
            throw new InvalidOperationException("Native HQ material name differs from audit.");
    }

    private static MicroSplatSeasons MakeGraph(MicroSplatSeasons original,BiomeAssets inputs,Transaction owner)
    {
        var root=owner.Create<MicroSplatSeasons>("SoftSin seasonal root");
        var autumn=original.AutumnMaterials;
        root._summerMaterials=MakeQuality(autumn,inputs,owner,ESeason.Summer);
        root._autumnMaterials=MakeQuality(autumn,inputs,owner,ESeason.Autumn);
        root._autumnLateMaterials=MakeQuality(autumn,inputs,owner,ESeason.AutumnLate);
        root._winterMaterials=MakeQuality(autumn,inputs,owner,ESeason.Winter);
        root._springEarlyMaterials=MakeQuality(autumn,inputs,owner,ESeason.SpringEarly);
        root._springMaterials=MakeQuality(autumn,inputs,owner,ESeason.Spring);
        return root;
    }

    private static MicroSplatSeasonsMaterials MakeQuality(MicroSplatSeasonsMaterials autumn,
        BiomeAssets inputs,Transaction owner,ESeason season)
    {
        var table=owner.Create<MicroSplatSeasonsMaterials>($"SoftSin {season} set");
        table._highQuality=At(MicroSplatObject.QUALITY.HIGH,autumn.HighQuality);
        table._medQuality=At(MicroSplatObject.QUALITY.NORMAL,autumn.MediumQuality);
        table._lowQuality=At(MicroSplatObject.QUALITY.LOW,autumn.LowQuality);
        return table;

        MicroSplatSeasonMaterial At(MicroSplatObject.QUALITY quality,MicroSplatSeasonMaterial original)
        {
            var wrapper=owner.Create<MicroSplatSeasonMaterial>($"SoftSin {season} {quality}");
            bool selected=season==inputs.Season && quality==inputs.Quality;
            wrapper._material=selected?inputs.Material:original.Material;
            wrapper._keywords=selected?inputs.Keywords:original.Keywords;
            wrapper._propData=selected?inputs.PropData:original.PropData;
            return wrapper;
        }
    }

	private static void AfterApply(Transaction? __state)
	{
		if (__state == null)
		{
			Session? session = active;
			if (session != null && session.Season == ESeason.SpringEarly)
			{
				active.ApplyFoliage();
				return;
			}
			Session? session2 = active;
			if (session2 != null && session2.Season == ESeason.Autumn)
			{
				active.TerrainVerified = MicroSplatObject.currentSeason == TextureArrayConfig.Season.Autumn;
				if (active.TerrainVerified)
				{
					log?.LogDebug("Terrain NATIVE BASELINE PASS: Autumn.");
					active.ApplyFoliage();
				}
			}
			return;
		}
		bool isEnabled;
		try
		{
			BiomeAssets inputs = __state.Inputs;
			bool flag = MicroSplatObject.currentQuality == inputs.Quality && MicroSplatObject.currentSeason.ToString() == inputs.Season.ToString();
			ManualLogSource manualLogSource;
			foreach (Entry entry in __state.Entries)
			{
				MicroSplatTerrain terrain = entry.Terrain;
				Material templateMaterial = terrain.templateMaterial;
				Material matInstance = terrain.matInstance;
				bool flag2 = templateMaterial != null && templateMaterial.GetInstanceID() == inputs.Material.GetInstanceID();
				bool flag3 = matInstance != null && matInstance.shader != null && matInstance.shader.GetInstanceID() == inputs.Material.shader.GetInstanceID() && Same(matInstance.GetTexture("_Diffuse"), inputs.Diffuse) && Same(matInstance.GetTexture("_NormalSAO"), inputs.Normal) && terrain.propData != null && Same(matInstance.GetTexture("_PerTexProps"), terrain.propData.propTex);
				Terrain terrain2 = terrain.terrain;
				TerrainData terrainData = ((terrain2 == null) ? null : terrain2.terrainData);
				bool flag4 = terrain2 != null && Same(terrain2.materialTemplate, matInstance);
				bool flag5 = terrainData != null && terrainData.GetInstanceID() == entry.DataId && terrainData.alphamapTextures != null && entry.Controls.SequenceEqual(terrainData.alphamapTextures.Select((Texture2D x) => (!(x == null)) ? x.GetInstanceID() : 0));
				flag &= flag2 & flag3 & flag4 & flag5;
				manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(103, 7, out isEnabled);
					if (isEnabled)
					{
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain terrain=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(terrain.name);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(": selected=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(flag2);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", bindings=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(flag3);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", assigned=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(flag4);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", geometryAndControlMapsPreserved=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(flag5);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", diffuse=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(matInstance?.GetTexture("_Diffuse")?.name);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", normal=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(matInstance?.GetTexture("_NormalSAO")?.name);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
					}
					manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
				}
			}
			__state.Session.TerrainVerified = flag;
			manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(28, 3, out isEnabled);
				if (isEnabled)
				{
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain ");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(flag ? "NATIVE BINDINGS PASS" : "NATIVE BINDINGS FAIL");
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(": season=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(MicroSplatObject.currentSeason);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", quality=");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(MicroSplatObject.currentQuality);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
				}
				manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			}
			if (flag)
			{
				__state.Session.ApplyFoliage();
			}
		}
		catch (Exception t)
		{
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(36, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain output verification failed: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		finally
		{
			__state.RestoreRoots();
			__state.DestroyGraph();
		}
	}

	private static bool Same(UnityEngine.Object? a, UnityEngine.Object? b)
	{
		if (a != null && b != null)
		{
			return a.GetInstanceID() == b.GetInstanceID();
		}
		return false;
	}

	private static Exception? FinalizeApply(Exception? __exception, Transaction? __state)
	{
		if (__state != null)
		{
			__state.RestoreRoots();
			__state.DestroyGraph();
		}
		if (__exception != null)
		{
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExErrorLogInterpolatedStringHandler bepInExErrorLogInterpolatedStringHandler = new BepInExErrorLogInterpolatedStringHandler(28, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExErrorLogInterpolatedStringHandler.AppendLiteral("Terrain native Apply threw: ");
					bepInExErrorLogInterpolatedStringHandler.AppendFormatted(__exception);
				}
				manualLogSource.LogError(bepInExErrorLogInterpolatedStringHandler);
			}
		}
		return __exception;
	}

	private static void AfterSeasonRun(SeasonsController __instance)
	{
		Session? session = active;
		bool isEnabled;
		if (session != null && session.Season == ESeason.SpringEarly && __instance.Season == ESeason.SpringEarly)
		{
			try
			{
				Session session2 = active;
				session2.TerrainVerified = session2.Terrains.Length != 0 && session2.Terrains.All((MicroSplatTerrain microSplatTerrain) =>
				{
					Material matInstance = microSplatTerrain.matInstance;
					Material templateMaterial = microSplatTerrain.templateMaterial;
					return matInstance != null && templateMaterial != null && templateMaterial.name.EndsWith("_autumn", StringComparison.OrdinalIgnoreCase) && Same(matInstance.GetTexture("_Diffuse"), templateMaterial.GetTexture("_Diffuse")) && Same(matInstance.GetTexture("_NormalSAO"), templateMaterial.GetTexture("_NormalSAO"));
				});
				ManualLogSource manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(60, 3, out isEnabled);
					if (isEnabled)
					{
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Early Spring active: terrain=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(MicroSplatObject.currentSeason);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" native Autumn verified=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(session2.TerrainVerified);
						bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" count=");
						bepInExDebugLogInterpolatedStringHandler.AppendFormatted(session2.Terrains.Length);
					}
					manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
				}
			}
			catch (Exception t)
			{
				ManualLogSource manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(28, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Early Spring terrain check: ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
					}
					manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
		}
		Session session3 = active;
		if (session3 == null)
		{
			return;
		}
		if (session3.Terrains.Length == 0)
		{
			ManualLogSource manualLogSource;
			if (__instance.Season != session3.Season)
			{
				manualLogSource = log;
				if (manualLogSource != null)
				{
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(61, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain mesh-map native season mismatch: requested=");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(session3.Season);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(", actual=");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(__instance.Season);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(".");
					}
					manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
				return;
			}
			manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(46, 2, out isEnabled);
				if (isEnabled)
				{
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Terrain mesh-map native season initialized: ");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(__instance.Season);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral("/");
					bepInExDebugLogInterpolatedStringHandler.AppendFormatted(__instance.Status);
					bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
				}
				manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			}
			session3.ApplyFoliage();
		}
		else if (session3.TerrainVerified)
		{
			session3.ApplyFoliage();
		}
	}

	private static void OnSceneUnloaded(Scene scene)
	{
		if (active != null && active.RemoveScene(scene.handle) && !active.HasScenes)
		{
			active.Dispose();
			active = null;
			log?.LogDebug("Terrain scene unloaded; seasonal assets and temporary scene settings released.");
		}
	}

	private sealed class Session(MicroSplatTerrain[] terrains, ESeason season, ManualLogSource logger) : IDisposable
	{
		private readonly int[] ids = terrains.Select((MicroSplatTerrain t) => t.GetInstanceID()).Order().ToArray();

		private readonly HashSet<SceneHandle> scenes = terrains.Select((MicroSplatTerrain t) => t.gameObject.scene.handle).ToHashSet();

		private readonly Dictionary<MicroSplatObject.QUALITY, BiomeAssets> assets = new Dictionary<MicroSplatObject.QUALITY, BiomeAssets>();

		private readonly List<(LevelSettings Level, ESeason Season, bool Fixed)> levels = new List<(LevelSettings, ESeason, bool)>();

		private FoliageSession? foliage;
        private DistantFoliage? distant;
        public void UpdateDistantFoliage() => distant?.Tick();
        public void RegisterImpostor(ImpostorType type) => distant?.Register(type);

		private int foliagePasses;

		public MicroSplatTerrain[] Terrains { get; } = terrains;

		public ESeason Season { get; } = season;

		public bool TerrainVerified { get; set; }

		public bool HasScenes => scenes.Count > 0;

		public bool RemoveScene(SceneHandle handle)
		{
			return scenes.Remove(handle);
		}

		public bool Matches(MicroSplatTerrain[] current)
		{
			return ids.SequenceEqual(current.Select((MicroSplatTerrain t) => t.GetInstanceID()).Order());
		}

		public BiomeAssets GetInputs(MicroSplatSeasonMaterial original, MicroSplatObject.QUALITY quality)
		{
			if (assets.TryGetValue(quality, out BiomeAssets value))
			{
				return value;
			}
			value = BiomeAssets.Acquire(original, Season, quality, logger);
			assets.Add(quality, value);
			return value;
		}

		public void SetLevelSeason(LevelSettings level)
		{
			if (Terrains.Length == 0)
			{
				scenes.Add(level.gameObject.scene.handle);
			}
			if (!levels.Any(((LevelSettings Level, ESeason Season, bool Fixed) x) => Same(x.Level, level)))
			{
				levels.Add((level, level._timeOfYear, level._useTimeOfYear));
			}
			level._timeOfYear = Season;
			level._useTimeOfYear = true;
		}

		public void ApplyFoliage()
		{
			if (foliagePasses >= 2)
			{
				return;
			}
			foliagePasses++;
			try
			{
				if (foliage == null)
				{
					foliage = new FoliageSession(logger, Season);
				}
				foliage.Apply();
                if (Season != ESeason.Autumn) distant ??= new DistantFoliage(Season, logger);
			}
			catch (Exception t)
			{
				ManualLogSource manualLogSource = logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(22, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Terrain foliage pass: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}

		public void Dispose()
		{
			bool isEnabled;
			try
			{
				distant?.Dispose();
                distant = null;
                foliage?.Dispose();
			}
			catch (Exception ex)
			{
				ManualLogSource manualLogSource = logger;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(23, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome foliage cleanup: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
			foreach (var level in levels)
			{
				try
				{
					if (level.Level != null)
					{
						level.Level._timeOfYear = level.Season;
						level.Level._useTimeOfYear = level.Fixed;
					}
				}
				catch (Exception ex2)
				{
					ManualLogSource manualLogSource2 = logger;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(29, 1, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome scene setting cleanup: ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
					}
					manualLogSource2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
			foreach (BiomeAssets value in assets.Values)
			{
				value.Dispose();
			}
			assets.Clear();
		}
	}

	private sealed record Entry(MicroSplatTerrain Terrain, MicroSplatSeasons Original, MicroSplatSeasons Reconstructed, int DataId, int[] Controls);

	private sealed class Transaction(Session session, BiomeAssets inputs)
	{
		private bool restored;

		public Session Session { get; } = session;

		public BiomeAssets Inputs { get; } = inputs;

		public List<Entry> Entries { get; } = new List<Entry>();

		private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

		public T Create<T>(string name) where T : ScriptableObject
		{
			T val = ScriptableObject.CreateInstance<T>();
			if (val == null)
			{
				throw new InvalidOperationException("Could not create " + typeof(T).Name + ".");
			}
			owned.Add(val);
			val.name = name;
			return val;
		}

		public void RestoreRoots()
		{
			if (restored)
			{
				return;
			}
			restored = true;
			foreach (Entry entry in Entries)
			{
				try
				{
					if (!(entry.Terrain == null))
					{
						MicroSplatSeasons seasonsMaterials = entry.Terrain.SeasonsMaterials;
						if (seasonsMaterials == null || Same(seasonsMaterials, entry.Reconstructed))
						{
							entry.Terrain.SeasonsMaterials = entry.Original;
						}
					}
				}
				catch (Exception ex)
				{
					ManualLogSource log = Plugin.log;
					if (log != null)
					{
						BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(20, 1, out var isEnabled);
						if (isEnabled)
						{
							bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome restore root: ");
							bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
						}
						log.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					}
				}
			}
		}

		public void DestroyGraph()
		{
			foreach (UnityEngine.Object item in owned)
			{
				if (!(item != null))
				{
					continue;
				}
				try
				{
					UnityEngine.Object.Destroy(item);
				}
				catch (Exception ex)
				{
					ManualLogSource log = Plugin.log;
					if (log != null)
					{
						BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(21, 1, out var isEnabled);
						if (isEnabled)
						{
							bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome graph cleanup: ");
							bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
						}
						log.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					}
				}
			}
			owned.Clear();
		}
	}
}
