using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using GPUInstancer;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace SoftSin.SeasonSelector.Biomes;

internal sealed class FoliageSession : IDisposable
{
	private readonly ManualLogSource log;

	private readonly FoliageManifest manifest;

	private readonly ESeason season;

	private readonly Dictionary<string, Texture> cache = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> unavailable = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();

	private readonly List<MaterialSwap> materialSwaps = new List<MaterialSwap>();

	private readonly Dictionary<int, RoadEmissionSwap> roadEmissionSwaps = new Dictionary<int, RoadEmissionSwap>();

	private readonly List<PrototypeSwap> prototypeSwaps = new List<PrototypeSwap>();

	private readonly HashSet<(int, string)> changedSlots = new HashSet<(int, string)>();

	private readonly HashSet<int> changedPrototypes = new HashSet<int>();

	private static readonly string[] SeasonalSlots = new string[13]
	{
		"_MainTex", "_BumpMap", "_DetailTex", "_NormalMap", "_Splat0", "_MainTex0", "_MainTex1", "_MainTex2", "_BumpMap0", "_BumpMap1",
		"_BumpMap2", "_TopNormalMap", "_TopAlbedoASmoothness"
	};

	private readonly HashSet<string> reportedMaterialErrors = new HashSet<string>(StringComparer.Ordinal);

	private readonly HashSet<string> reportedFoliageBindings = new HashSet<string>(StringComparer.Ordinal);

	public FoliageSession(ManualLogSource log, ESeason season)
	{
		this.log = log;
		this.season = season;
		AllFoliage allFoliage = JsonSerializer.Deserialize<AllFoliage>(File.ReadAllText(Path.Combine(BiomeFiles.AssetDirectory, "foliage-manifest.json"))) ?? throw new InvalidDataException("Seasonal foliage manifest is empty.");
		manifest = allFoliage.Seasons[season.ToString()];
        if (UsesFoliageColors)
        {
            using var stream = typeof(FoliageSession).Assembly.GetManifestResourceStream("FoliageMappings.json");
            var additions = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, TextureRecord>>>(stream!);
            foreach (var entry in additions![season.ToString()])
                manifest.Textures.TryAdd(entry.Key, entry.Value);
        }
	}

	internal bool UsesFoliageColors => season is ESeason.Summer or ESeason.Spring or ESeason.AutumnLate;
    internal bool IsMapped(string key) => manifest.Textures.ContainsKey(key);
    private readonly List<(Material Material,string Property,Color Original,Color Applied)> foliageColors = [];

    private void ApplyLeafColors(Material material, string key)
    {
        if (!UsesFoliageColors || !IsMapped(key) || key.StartsWith("ravine_", StringComparison.Ordinal) || key == "detail_mosswrap_01") return;
        if (material.HasProperty("_Color"))
        {
            var original = material.GetColor("_Color");
            if (SeasonColors.Leaves(season, key, material.name, original, out var color))
                SetFoliageColor(material, "_Color", original, color);
        }
        if (material.HasProperty("_HueVariation"))
        {
            var original = material.GetColor("_HueVariation");
            var limited = original;
            limited.a = Mathf.Min(original.a, season == ESeason.Summer ? 0.1f : season == ESeason.Spring ? 0f : 1f);
            SetFoliageColor(material, "_HueVariation", original, limited);
        }
    }

    private void SetFoliageColor(Material material, string property, Color original, Color applied)
    {
        if (original == applied) return;
        material.SetColor(property, applied);
        foliageColors.Add((material,property,original,applied));
    }

    public void Apply()
	{
		int count = materialSwaps.Count;
		int count2 = prototypeSwaps.Count;
		Dictionary<string, Texture2D[]> loaded = (from t in Resources.FindObjectsOfTypeAll<Texture2D>()
			where t != null
			select t).GroupBy((Texture2D t) => t.name, StringComparer.OrdinalIgnoreCase).ToDictionary((IGrouping<string, Texture2D> g) => g.Key, (IGrouping<string, Texture2D> g) => g.ToArray(), StringComparer.OrdinalIgnoreCase);
		Dictionary<string, Texture2DArray[]> loadedArrays = (from t in Resources.FindObjectsOfTypeAll<Texture2DArray>()
			where t != null
			select t).GroupBy((Texture2DArray t) => t.name, StringComparer.OrdinalIgnoreCase).ToDictionary((IGrouping<string, Texture2DArray> g) => g.Key, (IGrouping<string, Texture2DArray> g) => g.ToArray(), StringComparer.OrdinalIgnoreCase);
		bool isEnabled;
		foreach (Material item in Resources.FindObjectsOfTypeAll<Material>())
		{
			if (item == null || item.shader == null || item.shader.name.StartsWith("Hidden/", StringComparison.Ordinal) || item.name.StartsWith("Hidden/", StringComparison.Ordinal))
			{
				continue;
			}
			try
			{
				ApplyRoadEmission(item);
				ApplyFoliageArrayPair(item, loadedArrays);
				string[] seasonalSlots = SeasonalSlots;
				foreach (string text in seasonalSlots)
				{
					if (!item.HasProperty(text))
					{
						continue;
					}
					Texture2D texture2D = item.GetTexture(text)?.TryCast<Texture2D>();
					if ((object)texture2D != null && !changedSlots.Contains((item.GetInstanceID(), text)))
					{
						Texture2D seasonTexture = GetSeasonTexture(texture2D, loaded);
						if (seasonTexture != null)
						{
							SwapMaterial(item, text, texture2D, seasonTexture);
						}
						if (text == "_MainTex" && (seasonTexture != null || !HasGroundReplacement(texture2D)))
                            ApplyLeafColors(item, SeasonStem(texture2D.name));
                        ReportFoliageBinding(item, text, seasonTexture ?? texture2D);
					}
				}
			}
			catch (Exception ex)
			{
				if (reportedMaterialErrors.Add(ex.Message))
				{
					ManualLogSource manualLogSource = log;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(60, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal foliage material API error (first occurrence at ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(item.name);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("): ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
					}
					manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
		}
		foreach (GPUInstancerDetailPrototype item2 in Resources.FindObjectsOfTypeAll<GPUInstancerDetailPrototype>())
		{
			if (item2 == null || item2.prototypeTexture == null || changedPrototypes.Contains(item2.GetInstanceID()))
			{
				continue;
			}
			try
			{
				Texture2D prototypeTexture = item2.prototypeTexture;
				Texture2D seasonTexture2 = GetSeasonTexture(prototypeTexture, loaded);
				if (!(seasonTexture2 == null))
				{
					item2.prototypeTexture = seasonTexture2;
					prototypeSwaps.Add(new PrototypeSwap(item2, prototypeTexture, seasonTexture2));
					changedPrototypes.Add(item2.GetInstanceID());
				}
			}
			catch (Exception ex2)
			{
				if (reportedMaterialErrors.Add(ex2.Message))
				{
					ManualLogSource manualLogSource2 = log;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(59, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal grass prototype API error (first occurrence at ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(item2.name);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("): ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
					}
					manualLogSource2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
				}
			}
		}
		ManualLogSource manualLogSource3 = log;
		BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(112, 7, out isEnabled);
		if (isEnabled)
		{
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Seasonal FOLIAGE ");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(season);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral(": material slots=");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(materialSwaps.Count);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" (+");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(materialSwaps.Count - count);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral("), grass prototypes=");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(prototypeSwaps.Count);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" (+");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(prototypeSwaps.Count - count2);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral("), resolved seasonal textures/arrays=");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(cache.Count);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", unavailable=");
			bepInExDebugLogInterpolatedStringHandler.AppendFormatted(unavailable.Count);
			bepInExDebugLogInterpolatedStringHandler.AppendLiteral(".");
		}
		manualLogSource3.LogDebug(bepInExDebugLogInterpolatedStringHandler);
	}

	private void ApplyRoadEmission(Material material)
	{
		if (season != ESeason.Winter || material.shader.name != "Decal/Ultra Deferred Decal Of God 3000")
		{
			return;
		}
		string text = material.name;
		if (text.EndsWith(" (Instance)", StringComparison.Ordinal))
		{
			string text2 = text;
			text = text2.Substring(0, text2.Length - 11);
		}
		bool isEnabled;
		switch (text)
		{
		case "line01":
		case "line02":
		case "line03":
			isEnabled = true;
			break;
		default:
			isEnabled = false;
			break;
		}
		if (!isEnabled || !material.HasProperty("_EmissionColor"))
		{
			return;
		}
		int instanceID = material.GetInstanceID();
		if (roadEmissionSwaps.ContainsKey(instanceID))
		{
			return;
		}
		Color color = material.GetColor("_EmissionColor");
		if (!(color.a <= 0f))
		{
			Color color2 = color;
			color2.a = 0f;
			material.SetColor("_EmissionColor", color2);
			roadEmissionSwaps.Add(instanceID, new RoadEmissionSwap(material, color, color2));
			ManualLogSource manualLogSource = log;
			BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(68, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Winter road-line emission: ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(material.name);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(", alpha ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(color.a, "F3");
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" -> 0; diffuse marking preserved.");
			}
			manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
		}
	}

	private void ReportFoliageBinding(Material material, string property, Texture2D texture)
	{
		if (season != ESeason.Winter || reportedFoliageBindings.Count >= 160)
		{
			return;
		}
		string name = material.shader.name;
		string text = $"{material.name} {name} {texture.name}".ToLowerInvariant();
		if (!text.Contains("foliage") && !text.Contains("grass") && !text.Contains("tree") && !text.Contains("bush") && !text.Contains("leaf") && !text.Contains("leaves") && !text.Contains("holly") && !text.Contains("birch") && !text.Contains("privet") && !text.Contains("ash01") && !text.Contains("pine01") && !text.Contains("greenash"))
		{
			return;
		}
		string value = (manifest.Textures.TryGetValue(SeasonStem(texture.name), out TextureRecord value2) ? value2.Name : "no seasonal mapping");
		string text2 = $"{material.name} [{name}] {property}={texture.name}; winter={value}";
		if (reportedFoliageBindings.Add(text2))
		{
			ManualLogSource manualLogSource = log;
			BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(23, 1, out var isEnabled);
			if (isEnabled)
			{
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("WINTER FOLIAGE BINDING ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(text2);
			}
			manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
		}
	}

    private void ApplyFoliageArrayPair(Material material,Dictionary<string,Texture2DArray[]> loadedArrays)
    {
        if(!material.HasProperty("_MainTexArray") || !material.HasProperty("_NormalMapArray") ||
            changedSlots.Contains((material.GetInstanceID(),"_MainTexArray")))return;
        var diffuse=material.GetTexture("_MainTexArray")?.TryCast<Texture2DArray>();
        var normal=material.GetTexture("_NormalMapArray")?.TryCast<Texture2DArray>();
        if(diffuse==null || normal==null)return;
        bool expected=diffuse.name.StartsWith("GrassTexArray",StringComparison.OrdinalIgnoreCase) &&
            normal.name.StartsWith("GrassNormalArray",StringComparison.OrdinalIgnoreCase) &&
            diffuse.depth==5 && normal.depth==5;
        if(!expected)return;
        var desiredDiffuse=manifest.Arrays["Diffuse"];
        var desiredNormal=manifest.Arrays["Normal"];
        if(diffuse.name==desiredDiffuse.Name && normal.name==desiredNormal.Name)return;
        var winDiffuse=GetSeasonArray(diffuse,desiredDiffuse,loadedArrays);
        var winNormal=GetSeasonArray(normal,desiredNormal,loadedArrays);
        if(winDiffuse==null || winNormal==null)return;
        // Acquire and validate both before changing either array property.
        SwapMaterial(material,"_MainTexArray",diffuse,winDiffuse);
        try { SwapMaterial(material,"_NormalMapArray",normal,winNormal); }
        catch
        {
            material.SetTexture("_MainTexArray",diffuse);
            materialSwaps.RemoveAt(materialSwaps.Count-1);
            changedSlots.Remove((material.GetInstanceID(),"_MainTexArray"));
            throw;
        }
    }

	private Texture2DArray? GetSeasonArray(Texture2DArray reference, ArrayRecord spec, Dictionary<string, Texture2DArray[]> loaded)
	{
		if (cache.TryGetValue(spec.Name, out Texture value))
		{
			return value.TryCast<Texture2DArray>();
		}
		if (unavailable.Contains(spec.Name))
		{
			return null;
		}
		bool isEnabled;
		try
		{
			if (reference.width != spec.Width || reference.height != spec.Height || reference.depth != spec.Layers || reference.mipmapCount != spec.Mips || reference.graphicsFormat != (GraphicsFormat)spec.GraphicsFormat)
			{
				throw new InvalidOperationException("Foliage array layout is incompatible.");
			}
			Texture2DArray texture2DArray = null;
			if (loaded.TryGetValue(spec.Name, out Texture2DArray[] value2))
			{
				texture2DArray = value2.FirstOrDefault((Texture2DArray t) => t != null && t.width == spec.Width && t.height == spec.Height && t.depth == spec.Layers && t.mipmapCount == spec.Mips && t.graphicsFormat == (GraphicsFormat)spec.GraphicsFormat);
			}
			if (texture2DArray == null)
			{
				byte[] bytes = BiomeFiles.ReadVerified(DataPath(spec.File), spec.Offset, spec.Bytes, spec.SHA256);
				texture2DArray = BiomeFiles.CreateArray(reference, bytes, spec.Name, spec.Width, spec.Layers, spec.Mips, spec.Bytes / spec.Layers);
				owned.Add(texture2DArray);
			}
			cache.Add(spec.Name, texture2DArray);
			ManualLogSource manualLogSource = log;
			BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(48, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Seasonal native foliage array ready: ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(spec.Name);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" (");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(spec.Layers);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" layers).");
			}
			manualLogSource.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			return texture2DArray;
		}
		catch (Exception ex)
		{
			unavailable.Add(spec.Name);
			ManualLogSource manualLogSource2 = log;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(37, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal foliage array ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(spec.Name);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" unavailable: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
			}
			manualLogSource2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			return null;
		}
	}

	internal Texture2D? ResolveGroundTexture(Texture2D source, Dictionary<string, Texture2D[]> loaded)
	{
		return GetSeasonTexture(source, loaded);
	}

	internal bool HasGroundReplacement(Texture2D source)
	{
		if (manifest.Textures.TryGetValue(SeasonStem(source.name), out TextureRecord value))
		{
			return !source.name.Equals(value.Name, StringComparison.OrdinalIgnoreCase);
		}
		return false;
	}

    internal static string SeasonStem(string stem)
    {
        if(string.IsNullOrEmpty(stem))
            return "";
        foreach(string suffix in new[] {"_autumn_late","_spring_early","_autumn","_spring","_summer","_winter"})
        {
            if(!stem.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))continue;
            stem=stem[..^suffix.Length];
            break;
        }
        return stem.ToLowerInvariant();
    }

	private Texture2D? GetSeasonTexture(Texture2D source, Dictionary<string, Texture2D[]> loaded)
	{
		if (!manifest.Textures.TryGetValue(SeasonStem(source.name), out TextureRecord spec) || source.name.Equals(spec.Name, StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (cache.TryGetValue(spec.Name, out Texture value))
		{
			return value.TryCast<Texture2D>();
		}
		if (unavailable.Contains(spec.Name))
		{
			return null;
		}
		bool isEnabled;
		try
		{
			Texture2D texture2D = null;
			if (loaded.TryGetValue(spec.Name, out Texture2D[] value2))
			{
				texture2D = value2.FirstOrDefault((Texture2D t) => t != null && (spec.Kind == "bundle" || (t.width == spec.Width && t.height == spec.Height && t.mipmapCount == spec.Mips && t.format == (TextureFormat)spec.Format)));
			}
			if (texture2D == null)
			{
				if (spec.Kind == "stream")
				{
					texture2D = CreateTexture(source, spec, cached: false);
				}
				else
				{
					try
					{
						texture2D = LoadBundleTexture(spec);
					}
					catch (Exception ex)
					{
						if (spec.CacheBytes <= 0)
						{
							throw;
						}
						ManualLogSource manualLogSource = log;
						BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(67, 2, out isEnabled);
						if (isEnabled)
						{
							bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome native bundle load failed for ");
							bepInExWarningLogInterpolatedStringHandler.AppendFormatted(spec.Name);
							bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
							bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
							bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; using verified local cache.");
						}
						manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
						texture2D = CreateTexture(source, spec, cached: true);
					}
				}
			}
			cache.Add(spec.Name, texture2D);
			ManualLogSource manualLogSource2 = log;
			BepInExDebugLogInterpolatedStringHandler bepInExDebugLogInterpolatedStringHandler = new BepInExDebugLogInterpolatedStringHandler(41, 4, out isEnabled);
			if (isEnabled)
			{
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("Seasonal foliage texture ready: ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(source.name);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" -> ");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(texture2D.name);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(" (");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(texture2D.width);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral("x");
				bepInExDebugLogInterpolatedStringHandler.AppendFormatted(texture2D.height);
				bepInExDebugLogInterpolatedStringHandler.AppendLiteral(").");
			}
			manualLogSource2.LogDebug(bepInExDebugLogInterpolatedStringHandler);
			return texture2D;
		}
		catch (Exception ex2)
		{
			unavailable.Add(spec.Name);
			ManualLogSource manualLogSource3 = log;
			BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(39, 2, out isEnabled);
			if (isEnabled)
			{
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal foliage texture ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(spec.Name);
				bepInExWarningLogInterpolatedStringHandler.AppendLiteral(" unavailable: ");
				bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
			}
			manualLogSource3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			return null;
		}
	}

	private Texture2D CreateTexture(Texture2D source, TextureRecord spec, bool cached)
	{
		bool isEnabled;
		switch (spec.Format)
		{
		case 10:
		case 12:
		case 25:
		case 27:
			isEnabled = true;
			break;
		default:
			isEnabled = false;
			break;
		}
		if (!isEnabled || spec.Width <= 0 || spec.Height <= 0 || spec.Mips <= 0)
		{
			throw new InvalidDataException("Unsupported native seasonal texture format.");
		}
		byte[] array = (cached ? BiomeFiles.ReadVerified(Path.Combine(BiomeFiles.AssetDirectory, "foliage-bundle-cache.bin"), spec.CacheOffset, spec.CacheBytes, spec.CacheSHA256) : BiomeFiles.ReadVerified(DataPath(spec.File), spec.Offset, spec.Bytes, spec.SHA256));
		bool linear = !source.graphicsFormat.ToString().Contains("SRGB", StringComparison.OrdinalIgnoreCase);
		Texture2D texture2D = new Texture2D(spec.Width, spec.Height, (TextureFormat)spec.Format, spec.Mips, linear);
		if (texture2D == null)
		{
			throw new InvalidOperationException("Unity texture allocation failed.");
		}
		try
		{
			texture2D.name = spec.Name;
			texture2D.filterMode = source.filterMode;
			texture2D.wrapMode = source.wrapMode;
			texture2D.anisoLevel = source.anisoLevel;
			texture2D.mipMapBias = source.mipMapBias;
			if (texture2D.width != spec.Width || texture2D.height != spec.Height || texture2D.format != (TextureFormat)spec.Format || texture2D.mipmapCount != spec.Mips)
			{
				throw new InvalidOperationException("Native seasonal texture format/mip allocation differs.");
			}
			GCHandle gCHandle = GCHandle.Alloc(array, GCHandleType.Pinned);
			try
			{
				try
				{
					texture2D.LoadRawTextureData(gCHandle.AddrOfPinnedObject(), array.Length);
				}
				catch (Exception ex)
				{
					ManualLogSource manualLogSource = log;
					BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(64, 2, out isEnabled);
					if (isEnabled)
					{
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome pointer texture upload failed for ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(spec.Name);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral(": ");
						bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
						bepInExWarningLogInterpolatedStringHandler.AppendLiteral("; trying array upload.");
					}
					manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
					Il2CppStructArray<byte> data = new Il2CppStructArray<byte>(array);
					texture2D.LoadRawTextureData(data);
				}
				texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: true);
			}
			finally
			{
				gCHandle.Free();
			}
			owned.Add(texture2D);
			return texture2D;
		}
		catch
		{
			UnityEngine.Object.Destroy(texture2D);
			throw;
		}
	}

	private Texture2D LoadBundleTexture(TextureRecord spec)
	{
		string text = DataPath(spec.File);
		if (!BiomeFiles.GetHash(text).Equals(spec.SHA256, StringComparison.OrdinalIgnoreCase))
		{
			throw new InvalidDataException("Native vegetation bundle hash mismatch.");
		}
		AssetBundle assetBundle = AssetBundle.LoadFromFile(text);
		if (assetBundle == null)
		{
			throw new InvalidOperationException("Could not load native Winter bundle.");
		}
		try
		{
			Texture2D texture2D = (from o in assetBundle.LoadAllAssets()
				select (!(o == null)) ? o.TryCast<Texture2D>() : null).SingleOrDefault((Texture2D o) => o != null && o.name.Equals(spec.Name, StringComparison.OrdinalIgnoreCase));
			if (texture2D == null)
			{
				throw new InvalidOperationException("Expected Winter Texture2D absent from bundle.");
			}
			owned.Add(texture2D);
			return texture2D;
		}
		finally
		{
			assetBundle.Unload(unloadAllLoadedObjects: false);
		}
	}

    private void SwapMaterial(Material material,string property,Texture original,Texture replacement)
    {
        material.SetTexture(property,replacement);
        materialSwaps.Add(new MaterialSwap(material,property,original,replacement));
        changedSlots.Add((material.GetInstanceID(),property));
    }

    private static string DataPath(string relative)
    {
        string root=Path.GetFullPath(Application.dataPath);
        string path=Path.GetFullPath(Path.Combine(root,relative));
        if(!path.StartsWith(root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Foliage source path is outside the installed data folder.");
        return path;
    }

	public void Dispose()
	{
		bool isEnabled;
		for (int index = foliageColors.Count - 1; index >= 0; index--)
        {
            var entry = foliageColors[index];
            if (entry.Material != null && entry.Material.GetColor(entry.Property) == entry.Applied)
                entry.Material.SetColor(entry.Property, entry.Original);
        }
        foliageColors.Clear();
        foreach (RoadEmissionSwap value in roadEmissionSwaps.Values)
		{
			try
			{
				if (value.Material != null && value.Material.GetColor("_EmissionColor") == value.Replacement)
				{
					value.Material.SetColor("_EmissionColor", value.Original);
				}
			}
			catch (Exception ex)
			{
				ManualLogSource manualLogSource = log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(39, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Winter road-line emission restoration: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		roadEmissionSwaps.Clear();
		foreach (MaterialSwap materialSwap in materialSwaps)
		{
			try
			{
				if (materialSwap.Material != null && materialSwap.Original != null)
				{
					Texture texture = materialSwap.Material.GetTexture(materialSwap.Property);
					if ((object)texture != null && texture != null && texture.GetInstanceID() == materialSwap.Replacement.GetInstanceID())
					{
						materialSwap.Material.SetTexture(materialSwap.Property, materialSwap.Original);
					}
				}
			}
			catch (Exception ex2)
			{
				ManualLogSource manualLogSource2 = log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(31, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal material restoration: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex2.Message);
				}
				manualLogSource2.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		foreach (PrototypeSwap prototypeSwap in prototypeSwaps)
		{
			try
			{
				if (prototypeSwap.Prototype != null && prototypeSwap.Original != null && prototypeSwap.Prototype.prototypeTexture != null && prototypeSwap.Prototype.prototypeTexture.GetInstanceID() == prototypeSwap.Replacement.GetInstanceID())
				{
					prototypeSwap.Prototype.prototypeTexture = prototypeSwap.Original;
				}
			}
			catch (Exception ex3)
			{
				ManualLogSource manualLogSource3 = log;
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(32, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Seasonal prototype restoration: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex3.Message);
				}
				manualLogSource3.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		foreach (UnityEngine.Object item in owned)
		{
			if (item != null)
			{
				UnityEngine.Object.Destroy(item);
			}
		}
		materialSwaps.Clear();
		prototypeSwaps.Clear();
		owned.Clear();
		cache.Clear();
	}

	private sealed record RoadEmissionSwap(Material Material, Color Original, Color Replacement);

	private sealed record MaterialSwap(Material Material, string Property, Texture Original, Texture Replacement);

	private sealed record PrototypeSwap(GPUInstancerDetailPrototype Prototype, Texture2D Original, Texture2D Replacement);

	private sealed class AllFoliage
	{
		public Dictionary<string, FoliageManifest> Seasons { get; init; } = new Dictionary<string, FoliageManifest>();
	}

	private sealed class FoliageManifest
	{
		public Dictionary<string, TextureRecord> Textures { get; init; } = new Dictionary<string, TextureRecord>();

		public Dictionary<string, ArrayRecord> Arrays { get; init; } = new Dictionary<string, ArrayRecord>();
	}

	private sealed class TextureRecord
	{
		public string Name { get; init; } = "";

		public string Kind { get; init; } = "";

		public string File { get; init; } = "";

		public long Offset { get; init; }

		public int Bytes { get; init; }

		public string SHA256 { get; init; } = "";

		public int Width { get; init; }

		public int Height { get; init; }

		public int Format { get; init; }

		public int Mips { get; init; }

		public long CacheOffset { get; init; }

		public int CacheBytes { get; init; }

		public string CacheSHA256 { get; init; } = "";
	}

	private sealed class ArrayRecord
	{
		public string Name { get; init; } = "";

		public string File { get; init; } = "";

		public long Offset { get; init; }

		public int Bytes { get; init; }

		public string SHA256 { get; init; } = "";

		public int Width { get; init; }

		public int Height { get; init; }

		public int Layers { get; init; }

		public int Mips { get; init; }

		public int GraphicsFormat { get; init; }
	}
}
