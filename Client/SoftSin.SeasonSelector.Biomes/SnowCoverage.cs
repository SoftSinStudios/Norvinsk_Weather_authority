using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using RenderStackStructure.Core;
using RenderStackStructure.Data;
using RenderStackStructure.PrecipitationOcclusionStructure;
using RenderStackStructure.SnowStructure;
using RenderStackStructure.Volumes;
using RenderStackStructure.WettingStructure;
using UnityEngine;
using UnityEngine.Rendering;

namespace SoftSin.SeasonSelector.Biomes;

internal static class SnowCoverage
{
	private sealed class InstalledProfile(Profile original, SnowProfile snow, Material material, ESeason season) : IDisposable
	{
		public ESeason Season => season;

		public Texture2D? Noise { get; set; }

		public bool Owns(SnowProfile profile)
		{
			if (profile != null && snow != null)
			{
				return profile.Pointer == snow.Pointer;
			}
			return false;
		}

		public void Dispose()
		{
			if (original != null && snow != null)
			{
				original.RemoveFeature(snow);
			}
			if (material != null)
			{
				UnityEngine.Object.Destroy(material);
			}
			if (snow != null)
			{
				UnityEngine.Object.Destroy(snow);
			}
			if (Noise != null)
			{
				UnityEngine.Object.Destroy(Noise);
			}
		}
	}

	private static int springIntensityId;

	private const string BundleName = "softsin-surface-snow";

	private const string CompatibleUnity = "6000.5.7f1";

	private const string BundleSha256 = "224587F26B1BF07952AC172808884DA25FCEAF5D0C463A71EAEE9826D75C3CB4";

	private const string ThawHash = "691B57F3380487B1B92F1A669168AEF0F3CE682CFB7D2B9AA86739AC1131354C";

	private static ManualLogSource? log;

	private static Func<ESeason>? select;

	private static readonly Dictionary<nint, InstalledProfile> active = new Dictionary<nint, InstalledProfile>();

	private static float SpringAmount => 0.85f;

	internal static void BindCoverage(ConfigFile config)
	{
		springIntensityId = Shader.PropertyToID("_SurfaceSnowIntensity");
	}

	internal static bool WinterActive => active.Values.Any((InstalledProfile profile) => profile.Season == ESeason.Winter);

	public static void Install(Harmony harmony, ManualLogSource logger, Func<ESeason> selection)
	{
		log = logger;
		select = selection;
		MethodInfo original = AccessTools.DeclaredMethod(typeof(RenderStackInstance), "Initialize", new Type[2]
		{
			typeof(Profile),
			typeof(RenderStackVolumeSystem)
		}) ?? throw new MissingMethodException("RenderStackInstance.Initialize");
		MethodInfo original2 = AccessTools.DeclaredMethod(typeof(RenderStack), "Dispose") ?? throw new MissingMethodException("RenderStack.Dispose");
		MethodInfo original3 = AccessTools.DeclaredMethod(typeof(RenderStackStructure.SnowStructure.SnowRenderer), "Render") ?? throw new MissingMethodException("SnowRenderer.Render");
		harmony.Patch(original2, null, new HarmonyMethod(typeof(SnowCoverage), "AfterStackDispose"));
		MethodInfo original4 = AccessTools.DeclaredMethod(typeof(RenderStackStructure.SnowStructure.SnowRenderer), "UpdateTargets") ?? throw new MissingMethodException("SnowRenderer.UpdateTargets");
		harmony.Patch(original4, null, new HarmonyMethod(typeof(SnowCoverage), "AfterUpdateTargets"));
		harmony.Patch(original3, null, new HarmonyMethod(typeof(SnowCoverage), "AfterSnowRender"));
		harmony.Patch(original, new HarmonyMethod(typeof(SnowCoverage), "BeforeStackInitialize"), null, null, new HarmonyMethod(typeof(SnowCoverage), "AfterStackInitialize"), null);
	}

	private static void BeforeStackInitialize(Profile __0, out InstalledProfile? __state)
	{
		__state = null;
		InstalledProfile installedProfile = null;
		bool isEnabled;
		try
		{
			ESeason eSeason = select();
			isEnabled = ((eSeason == ESeason.Winter || eSeason == ESeason.SpringEarly) ? true : false);
			if (!isEnabled || __0 == null || RenderStackInstance.IsInitialized || __0._features == null)
			{
				return;
			}
			WettingProfile wettingProfile = null;
			bool flag = false;
			foreach (FeatureProfileBase feature in __0._features)
			{
				if (!(feature == null))
				{
					if (feature.TryCast<SnowProfile>() != null)
					{
						return;
					}
					if (feature.TryCast<PrecipitationOcclusionProfile>() != null)
					{
						flag = true;
					}
					if ((object)wettingProfile == null)
					{
						wettingProfile = feature.TryCast<WettingProfile>();
					}
				}
			}
			if (!flag || wettingProfile == null || wettingProfile.CameraPurpose == null)
			{
				return;
			}
			RenderOrderProfile renderOrder = __0.RenderOrder;
			if (renderOrder == null || renderOrder._collections == null)
			{
				return;
			}
			Dictionary<string, InjectionPoint> dictionary = new Dictionary<string, InjectionPoint>(StringComparer.Ordinal);
			foreach (InjectionEventData collection in renderOrder._collections)
			{
				if (collection == null || collection._points == null)
				{
					continue;
				}
				foreach (InjectionPoint point in collection._points)
				{
					if (point != null)
					{
						dictionary.TryAdd(point.name, point);
					}
				}
			}
			if (!dictionary.TryGetValue("SnowPrepare", out var value) || !dictionary.TryGetValue("SnowGeometryEnd", out var value2) || !dictionary.TryGetValue("Snow", out var value3))
			{
				return;
			}
			if (Application.unityVersion != "6000.5.7f1" || SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
			{
				log?.LogWarning("Snow coverage requires the audited Unity 6000.5.7f1 D3D11 renderer.");
				return;
			}
			bool flag2 = eSeason == ESeason.SpringEarly;
			string text = Path.Combine(BiomeFiles.AssetDirectory, flag2 ? "nwa-early-spring" : "softsin-surface-snow");
			if (!File.Exists(text))
			{
				log?.LogWarning("Snow coverage bundle unavailable; retaining native stack.");
				return;
			}
			if (!BiomeFiles.GetHash(text).Equals(flag2 ? "691B57F3380487B1B92F1A669168AEF0F3CE682CFB7D2B9AA86739AC1131354C" : "224587F26B1BF07952AC172808884DA25FCEAF5D0C463A71EAEE9826D75C3CB4", StringComparison.OrdinalIgnoreCase))
			{
				throw new InvalidDataException("Exact-engine snow bundle hash mismatch.");
			}
			AssetBundle assetBundle = AssetBundle.LoadFromFile(text);
			if (assetBundle == null)
			{
				throw new InvalidOperationException("Unity could not load the snow shader asset bundle.");
			}
			Texture2D texture2D = null;
			Shader shader;
			try
			{
				Il2CppReferenceArray<UnityEngine.Object> source = assetBundle.LoadAllAssets();
				if (flag2)
				{
					texture2D = source.SingleOrDefault((UnityEngine.Object a) => a != null && a.name == "NWA_SpringNoise2048")?.TryCast<Texture2D>();
					if (texture2D == null)
					{
						throw new InvalidDataException("Missing Early Spring noise texture.");
					}
				}
				shader = source.Select((UnityEngine.Object asset) => (!(asset == null)) ? asset.TryCast<Shader>() : null).ToArray().SingleOrDefault((Shader asset) => asset != null && asset.name == "SoftSin/SurfaceSnowCoverage");
			}
			finally
			{
				assetBundle.Unload(unloadAllLoadedObjects: false);
			}
			if (shader == null || !shader.isSupported)
			{
				throw new InvalidOperationException("Snow coverage shader unavailable or unsupported.");
			}
			Material material = new Material(shader)
			{
				name = "SoftSin Surface Snow"
			};
			SnowProfile snowProfile = ScriptableObject.CreateInstance<SnowProfile>();
			installedProfile = new InstalledProfile(__0, snowProfile, material, eSeason);
			if (snowProfile == null)
			{
				throw new InvalidOperationException("Could not create native SnowProfile.");
			}
			float value4 = ((eSeason == ESeason.Winter) ? 1f : SpringAmount);
			material.SetFloat("_SurfaceSnowIntensity", value4);
			if (flag2)
			{
				installedProfile.Noise = texture2D;
				material.SetTexture("_NwaNoise", texture2D);
			}
			snowProfile.name = "SoftSin Snow";
			snowProfile._cameraPurpose = wettingProfile.CameraPurpose;
			snowProfile._material = material;
			snowProfile._preparePoint = value;
			snowProfile._geometryEndPoint = value2;
			snowProfile._injectionPoint = ((__0.name == "Dynamic Sky" && dictionary.TryGetValue("BeforeLighting", out var value5)) ? value5 : value3);
			__0.AddFeature(snowProfile);
			__state = installedProfile;
		}
		catch (Exception t)
		{
			installedProfile?.Dispose();
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(33, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Snow coverage preflight skipped: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

	private static Exception? AfterStackInitialize(InstalledProfile? __state, Exception? __exception)
	{
		if (__state == null)
		{
			return __exception;
		}
		if (__exception != null || !RenderStackInstance.IsInitialized || RenderStackInstance.Instance == null)
		{
			__state.Dispose();
			log?.LogWarning("Native render stack did not initialize with the snow profile.");
		}
		else
		{
			RenderStack instance = RenderStackInstance.Instance;
			active.Add(instance.Pointer, __state);
		}
		return __exception;
	}

	private static void AfterStackDispose(RenderStack __instance)
	{
		if (active.Remove(__instance.Pointer, out InstalledProfile value))
		{
			value.Dispose();
			if (!WinterActive)
			{
				SnowWeather.Reset();
			}
		}
	}

	private static void AfterUpdateTargets(RenderStackStructure.SnowStructure.SnowRenderer __instance)
	{
		if (__instance._profile == null || __instance._profile.name != "SoftSin Snow")
		{
			return;
		}
		try
		{
			FeatureContext context = __instance._context;
			InjectionPoint injectionPoint = __instance._profile.InjectionPoint;
			Vector2Int outputSize = context.GetOutputSize(injectionPoint);
			Vector2Int inputSize = context.GetInputSize();
			if (outputSize.x > 0 && outputSize.y > 0 && !(__instance._targets == null) && __instance._targets.Length == 4 && !(__instance._draw == null))
			{
				RenderTargetIdentifier cameraTarget = context.GetCameraTarget(injectionPoint);
				Material material = __instance._material;
				if (!(material == null) && !(__instance._mask == null))
				{
					int nameID = Shader.PropertyToID("_SoftSinSnowCapture" + __instance._context.Camera.GetInstanceID());
					int nameID2 = Shader.PropertyToID("_SoftSinCameraDepth");
					int nameID3 = Shader.PropertyToID("_SoftSinCameraNormals");
					int nameID4 = Shader.PropertyToID("_SnowNormalCopy");
					RenderTargetIdentifier renderTargetIdentifier = new RenderTargetIdentifier(nameID);
					RenderTargetIdentifier value = new RenderTargetIdentifier(Texture2D.blackTexture);
					CommandBuffer draw = __instance._draw;
					draw.Clear();
					draw.GetTemporaryRT(nameID, outputSize.x, outputSize.y, 0, FilterMode.Point, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
					draw.SetGlobalTexture(nameID2, cameraTarget, RenderTextureSubElement.Depth);
					draw.SetGlobalTexture(nameID3, __instance._targets[2]);
					draw.SetRenderTarget(renderTargetIdentifier);
					draw.DrawProcedural(Matrix4x4.identity, material, 0, MeshTopology.Triangles, 3, 1);
					draw.SetGlobalTexture(nameID2, value);
					draw.SetGlobalTexture(nameID3, value);
					draw.SetGlobalTexture(nameID4, renderTargetIdentifier);
					material.SetFloat("_SnowRenderProjection", 1f);
					material.SetVector("_SnowActiveSize", new Vector4(inputSize.x, inputSize.y, 0f, 0f));
					material.SetTexture("_DisableSnowMask", __instance._mask);
					material.SetTexture("_swampSnowIgnoreMask", __instance._mask);
					material.SetTexture("_SoftSinCharacterMask", Texture2D.blackTexture);
					draw.SetRenderTarget(__instance._targets, cameraTarget);
					draw.DrawProcedural(Matrix4x4.identity, material, 1, MeshTopology.Triangles, 3, 1);
					draw.SetGlobalTexture(nameID4, value);
					draw.ReleaseTemporaryRT(nameID);
					draw.SetRenderTarget(cameraTarget);
					draw.SetGlobalTexture(Shader.PropertyToID("_DisableSnowMask"), value);
					draw.SetGlobalTexture(Shader.PropertyToID("_swampSnowIgnoreMask"), value);
				}
			}
		}
		catch (Exception t)
		{
			__instance._draw?.Clear();
			ManualLogSource manualLogSource = log;
			if (manualLogSource != null)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(67, 1, out var isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Camera-local snow setup failed; disabled coverage for this camera: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(t);
				}
				manualLogSource.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
	}

	private static void AfterSnowRender(RenderStackStructure.SnowStructure.SnowRenderer __instance)
	{
		if (active.Count == 0)
		{
			return;
		}
		foreach (InstalledProfile value in active.Values)
		{
			if (!value.Owns(__instance._profile))
			{
				continue;
			}
			if (value.Season == ESeason.SpringEarly)
			{
				Material material = __instance._material;
				float springAmount = SpringAmount;
				if (material != null && material.GetFloat(springIntensityId) != springAmount)
				{
					material.SetFloat(springIntensityId, springAmount);
				}
			}
			break;
		}
	}
}
