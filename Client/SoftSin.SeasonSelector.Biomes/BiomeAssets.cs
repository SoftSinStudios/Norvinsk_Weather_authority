using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BepInEx.Core.Logging.Interpolation;
using BepInEx.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSystem.Collections.Generic;
using JBooth.MicroSplat;
using JBooth.MicroSplat.EFT;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

namespace SoftSin.SeasonSelector.Biomes;

internal sealed class BiomeAssets : IDisposable
{
	private sealed class TerrainManifest
	{
		public System.Collections.Generic.Dictionary<string, QualityRecord> qualities { get; init; } = new System.Collections.Generic.Dictionary<string, QualityRecord>();
	}

	private sealed class QualityRecord
	{
		public System.Collections.Generic.Dictionary<string, TextureSpec> Diffuses { get; init; } = new System.Collections.Generic.Dictionary<string, TextureSpec>();

		public TextureSpec SummerNormal { get; init; } = new TextureSpec();
	}

	private sealed class TextureSpec
	{
		public string File { get; init; } = "";

		public string SHA256 { get; init; } = "";

		public int Width { get; init; }

		public int Mips { get; init; }

		public int SliceBytes { get; init; }

		public int Bytes { get; init; }

		public bool SummerNormal { get; init; }

		public string Source { get; init; } = "";
	}

	private const string SummerPropertyHash = "D4016A34C6E3FF72D6586F97B7811A5D7111E3DEC8A047D0053E97408832165F";

	private readonly System.Collections.Generic.List<UnityEngine.Object> owned = new System.Collections.Generic.List<UnityEngine.Object>();

	public Material Material { get; private set; }

	public MicroSplatKeywords Keywords { get; private set; }

	public MicroSplatPropData PropData { get; private set; }

	public Texture2DArray Diffuse { get; private set; }

	public Texture2DArray Normal { get; private set; }

	public MicroSplatObject.QUALITY Quality { get; private set; }

	public ESeason Season { get; private set; }

	public string Source { get; private set; } = "";

    public static BiomeAssets Acquire(MicroSplatSeasonMaterial original, ESeason season,
        MicroSplatObject.QUALITY quality, ManualLogSource log)
    {
        var assets=new BiomeAssets();
        try{assets.Prepare(original,season,quality,log);return assets;}
        catch{assets.Dispose();throw;}
    }

	private void Prepare(MicroSplatSeasonMaterial autumn, ESeason season, MicroSplatObject.QUALITY quality, ManualLogSource log)
	{
		Quality = quality;
		Season = season;
		Texture2DArray texture2DArray = autumn.Material.GetTexture("_Diffuse")?.TryCast<Texture2DArray>();
		Texture2DArray texture2DArray2 = autumn.Material.GetTexture("_NormalSAO")?.TryCast<Texture2DArray>();
		if (texture2DArray == null || texture2DArray2 == null || texture2DArray.graphicsFormat != GraphicsFormat.RGBA_DXT5_UNorm || texture2DArray.depth != 12)
		{
			throw new InvalidOperationException("Native Autumn terrain array layout differs from the audit.");
		}
		QualityRecord qualityRecord = (JsonSerializer.Deserialize<TerrainManifest>(File.ReadAllText(Path.Combine(BiomeFiles.AssetDirectory, "terrain-manifest.json"))) ?? throw new InvalidDataException("Missing terrain manifest.")).qualities[quality.ToString()];
		TextureSpec textureSpec = qualityRecord.Diffuses[season.ToString()];
		if (textureSpec.Width != texture2DArray.width || textureSpec.Mips != texture2DArray.mipmapCount || textureSpec.Bytes != 12 * textureSpec.SliceBytes)
		{
			throw new InvalidOperationException("Selected biome diffuse layout differs from the native quality.");
		}
		Material material = null;
		MicroSplatKeywords microSplatKeywords = null;
		MicroSplatPropData microSplatPropData = null;
		Texture2DArray texture2DArray3 = null;
		Texture2DArray texture2DArray4 = null;
		bool isEnabled;
		if (textureSpec.SummerNormal)
		{
			try
			{
				material = FindUnique<Material>("MicroSplat_HQ_summer");
				microSplatKeywords = FindUnique<MicroSplatKeywords>("MicroSplat_HQ_summer_keywords");
				microSplatPropData = FindUnique<MicroSplatPropData>("MicroSplat_HQ_summer_propdata");
				if (material != null && material.shader != null && material.shader.GetInstanceID() == autumn.Material.shader.GetInstanceID())
				{
					texture2DArray3 = material.GetTexture("_Diffuse")?.TryCast<Texture2DArray>();
					texture2DArray4 = material.GetTexture("_NormalSAO")?.TryCast<Texture2DArray>();
				}
				if (microSplatPropData == null || microSplatPropData.values == null || microSplatPropData.values.Length != 1024 || microSplatPropData.propTex == null || PropertyHash(microSplatPropData.values) != "D4016A34C6E3FF72D6586F97B7811A5D7111E3DEC8A047D0053E97408832165F")
				{
					microSplatPropData = null;
				}
			}
			catch (Exception ex)
			{
				BepInExWarningLogInterpolatedStringHandler bepInExWarningLogInterpolatedStringHandler = new BepInExWarningLogInterpolatedStringHandler(34, 1, out isEnabled);
				if (isEnabled)
				{
					bepInExWarningLogInterpolatedStringHandler.AppendLiteral("Biome native Summer assets query: ");
					bepInExWarningLogInterpolatedStringHandler.AppendFormatted(ex.Message);
				}
				log.LogWarning(bepInExWarningLogInterpolatedStringHandler);
			}
		}
		Material source = autumn.Material;
		if (season == ESeason.Summer && quality == MicroSplatObject.QUALITY.HIGH && material != null && texture2DArray3 != null && texture2DArray4 != null && texture2DArray3.name == "MicroSplatConfig_summer_diff_tarray" && texture2DArray4.name == "MicroSplatConfig_summer_normSAO_tarray" && texture2DArray3.width == textureSpec.Width && texture2DArray3.mipmapCount == textureSpec.Mips && texture2DArray3.depth == 12 && texture2DArray4.width == textureSpec.Width)
		{
			source = material;
			Diffuse = texture2DArray3;
			Normal = texture2DArray4;
			Source = "native loaded Summer HQ material inputs";
		}
		else
		{
			byte[] bytes = BiomeFiles.ReadVerified(Path.Combine(BiomeFiles.AssetDirectory, textureSpec.File), 0L, textureSpec.Bytes, textureSpec.SHA256);
			Diffuse = Own(BiomeFiles.CreateArray(texture2DArray, bytes, $"SoftSin {season} diffuse {quality}", textureSpec.Width, 12, textureSpec.Mips, textureSpec.SliceBytes));
			Normal = texture2DArray2;
			if (textureSpec.SummerNormal)
			{
				if (texture2DArray4 != null && texture2DArray4.name == "MicroSplatConfig_summer_normSAO_tarray" && texture2DArray4.width == textureSpec.Width && texture2DArray4.mipmapCount == textureSpec.Mips && texture2DArray4.depth == 12)
				{
					Normal = texture2DArray4;
				}
				else
				{
					TextureSpec summerNormal = qualityRecord.SummerNormal;
					byte[] bytes2 = BiomeFiles.ReadVerified(Path.Combine(BiomeFiles.AssetDirectory, summerNormal.File), 0L, summerNormal.Bytes, summerNormal.SHA256);
					Normal = Own(BiomeFiles.CreateArray(texture2DArray2, bytes2, $"SoftSin {season} native Summer normal {quality}", summerNormal.Width, 12, summerNormal.Mips, summerNormal.SliceBytes));
				}
			}
			Source = textureSpec.Source;
		}
		Material = Own(new Material(source));
		Material.name = $"SoftSin MicroSplat_{season}_{quality}";
		Material.SetTexture("_Diffuse", Diffuse);
		Material.SetTexture("_NormalSAO", Normal);
		MicroSplatKeywords microSplatKeywords2 = ((textureSpec.SummerNormal && microSplatKeywords != null) ? microSplatKeywords : autumn.Keywords);
		Keywords = Own(ScriptableObject.CreateInstance<MicroSplatKeywords>());
		Keywords.name = $"SoftSin {season} keywords";
		Keywords.keywords = new Il2CppSystem.Collections.Generic.List<string>();
		foreach (string keyword in microSplatKeywords2.keywords)
		{
			Keywords.keywords.Add(keyword);
		}
		MicroSplatPropData microSplatPropData2 = ((textureSpec.SummerNormal && microSplatPropData != null) ? microSplatPropData : autumn.PropData);
		PropData = Own(UnityEngine.Object.Instantiate(microSplatPropData2));
		PropData.name = $"SoftSin {season} propdata";
		Il2CppStructArray<Color> il2CppStructArray = new Il2CppStructArray<Color>(microSplatPropData2.values.Length);
		for (int i = 0; i < il2CppStructArray.Length; i++)
		{
			il2CppStructArray[i] = microSplatPropData2.values[i];
		}
		Texture2D texture2D = microSplatPropData2.propTex;
		if (textureSpec.SummerNormal && microSplatPropData == null)
		{
			byte[] value = BiomeFiles.ReadVerified(Path.Combine(Application.dataPath, "sharedassets17.assets"), 82936L, 16384, "D4016A34C6E3FF72D6586F97B7811A5D7111E3DEC8A047D0053E97408832165F");
			for (int j = 0; j < il2CppStructArray.Length; j++)
			{
				int num = j * 16;
				il2CppStructArray[j] = new Color(BitConverter.ToSingle(value, num), BitConverter.ToSingle(value, num + 4), BitConverter.ToSingle(value, num + 8), BitConverter.ToSingle(value, num + 12));
			}
			if (PropertyHash(il2CppStructArray) != "D4016A34C6E3FF72D6586F97B7811A5D7111E3DEC8A047D0053E97408832165F")
			{
				throw new InvalidOperationException("Summer property data lost exact values.");
			}
			texture2D = Own(new Texture2D(32, 32, TextureFormat.RGBAFloat, mipChain: false, linear: true));
			texture2D.name = "SoftSin exact Summer PropTex";
			texture2D.filterMode = microSplatPropData2.propTex.filterMode;
			texture2D.wrapMode = microSplatPropData2.propTex.wrapMode;
			texture2D.SetPixels(il2CppStructArray);
			texture2D.Apply(updateMipmaps: false, makeNoLongerReadable: false);
		}
		PropData.values = il2CppStructArray;
		PropData.propTex = texture2D;
		Material.SetTexture("_PerTexProps", texture2D);
		if (PropData.maxTextures != 32 || PropData.propTex == null || Material.shader == null || Material.shader.GetInstanceID() != autumn.Material.shader.GetInstanceID())
		{
			throw new InvalidOperationException("Invalid reconstructed native material property state.");
		}
		BepInExInfoLogInterpolatedStringHandler bepInExInfoLogInterpolatedStringHandler = new BepInExInfoLogInterpolatedStringHandler(35, 7, out isEnabled);
		if (isEnabled)
		{
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("Biome inputs ready: ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(season);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("/");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(quality);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("; ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Source);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("; ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Diffuse.width);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("x");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Diffuse.height);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral("x");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Diffuse.depth);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(", ");
			bepInExInfoLogInterpolatedStringHandler.AppendFormatted(Diffuse.mipmapCount);
			bepInExInfoLogInterpolatedStringHandler.AppendLiteral(" mips.");
		}
		log.LogInfo(bepInExInfoLogInterpolatedStringHandler);
	}

	private static T? FindUnique<T>(string name) where T : UnityEngine.Object
	{
		T val = null;
		foreach (T item in Resources.FindObjectsOfTypeAll<T>())
		{
			if (!(item == null) && !(item.name != name))
			{
				if (val != null && item.GetInstanceID() != val.GetInstanceID())
				{
					return null;
				}
				val = item;
			}
		}
		return val;
	}

    private static string PropertyHash(Il2CppStructArray<Color> values)
    {
        byte[] bytes=new byte[values.Length*16];
        for(int i=0;i<values.Length;i++)
        {
            Color c=values[i];int o=i*16;
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(o,4),c.r);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(o+4,4),c.g);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(o+8,4),c.b);
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(o+12,4),c.a);
        }
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

	private T Own<T>(T item) where T : UnityEngine.Object
	{
		if (item == null)
		{
			throw new InvalidOperationException("Could not create " + typeof(T).Name + ".");
		}
		owned.Add(item);
		return item;
	}

	public void Dispose()
	{
		for (int num = owned.Count - 1; num >= 0; num--)
		{
			if (owned[num] != null)
			{
				UnityEngine.Object.Destroy(owned[num]);
			}
		}
		owned.Clear();
	}
}
