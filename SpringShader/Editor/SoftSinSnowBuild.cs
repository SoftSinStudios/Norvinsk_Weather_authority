using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class SoftSinSnowBuild
{
    public static void Build()
    {
        const string path = "Assets/SurfaceSnow.shader";
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
            new[] { GraphicsDeviceType.Direct3D11 });
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
        if (shader == null) throw new InvalidOperationException("Snow shader did not import.");
        foreach (var message in ShaderUtil.GetShaderMessages(shader)) Debug.Log(message.message);
        if (ShaderUtil.ShaderHasError(shader)) throw new InvalidOperationException("Snow shader compilation failed.");
        if (shader.passCount != 2)
            throw new InvalidOperationException("Snow shader requires exactly two passes.");
        const string materialPath = "Assets/SurfaceSnowMaterial.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(materialPath) == null)
        {
            var material = new Material(shader) { name = "SoftSin Surface Snow Material" };
            AssetDatabase.CreateAsset(material, materialPath);
            AssetDatabase.SaveAssets();
        }
        const string noisePath = "Assets/NWA_SpringNoise2048.asset";
        var tex = new Texture2D(2048, 2048, TextureFormat.R8, false, true) {
            name = "NWA_SpringNoise2048", wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear, anisoLevel = 0 };
        var pixels = new byte[2048*2048];
        uint seed = 40743;
        for (int i=0; i<pixels.Length; i++) {
            seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
            pixels[i] = (byte)(seed >> 24);
        }
        tex.LoadRawTextureData(pixels);
        tex.Apply(false, false);
        AssetDatabase.CreateAsset(tex, noisePath);
        AssetDatabase.SaveAssets();
        var output = Path.GetFullPath("SnowBundleSeparateMask");
        Directory.CreateDirectory(output);
        var manifest = BuildPipeline.BuildAssetBundles(output,
            new[] { new AssetBundleBuild {
                assetBundleName = "nwa-early-spring",
                assetNames = new[] { path, materialPath, noisePath, "Assets/CharacterSnowMask.shader" }
            }}, BuildAssetBundleOptions.ChunkBasedCompression |
                BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null || !File.Exists(Path.Combine(output, "nwa-early-spring")))
            throw new InvalidOperationException("Snow shader bundle build failed.");
        var bundlePath = Path.Combine(output, "nwa-early-spring");
        var loadedBundle = AssetBundle.LoadFromFile(bundlePath);
        if (loadedBundle == null) throw new InvalidOperationException("Built bundle cannot be loaded by the exact-version editor.");
        try
        {
            foreach (var asset in loadedBundle.LoadAllAssets()) Debug.Log("SOFTSIN BUNDLE ASSET: " + asset.name + " " + asset.GetType().Name);
            var characterShader = loadedBundle.LoadAsset<Shader>("Assets/CharacterSnowMask.shader");
            if (characterShader == null || !characterShader.isSupported || characterShader.passCount != 2)
                throw new InvalidOperationException("Character protection shader failed bundle load verification.");
            var lut = loadedBundle.LoadAsset<Texture2D>(noisePath);
            if (!lut || lut.width != 2048 || lut.height != 2048 || lut.format != TextureFormat.R8 ||
                lut.filterMode != FilterMode.Bilinear || lut.wrapMode != TextureWrapMode.Repeat ||
                lut.mipmapCount != 1 || lut.name != "NWA_SpringNoise2048")
                throw new InvalidOperationException("Noise asset verification failed");
            var loadedMaterial = loadedBundle.LoadAsset<Material>(materialPath);
            if (loadedMaterial == null || loadedMaterial.shader == null || loadedMaterial.passCount != 2 || !loadedMaterial.HasProperty("_NwaNoise"))
                throw new InvalidOperationException("Material and shader failed bundle load verification.");
        }
        finally { loadedBundle.Unload(true); }
        Debug.Log("SOFTSIN SNOW BUILD PASS: two passes, Windows x64 D3D11, " + Application.unityVersion);
    }
}
