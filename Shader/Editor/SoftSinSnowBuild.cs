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
        if (shader.passCount != 3)
            throw new InvalidOperationException("Snow shader requires exactly three passes.");
        const string materialPath = "Assets/SurfaceSnowMaterial.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(materialPath) == null)
        {
            var material = new Material(shader) { name = "SoftSin Surface Snow Material" };
            AssetDatabase.CreateAsset(material, materialPath);
            AssetDatabase.SaveAssets();
        }
        var output = Path.GetFullPath("SnowBundleSeparateMask");
        Directory.CreateDirectory(output);
        var manifest = BuildPipeline.BuildAssetBundles(output,
            new[] { new AssetBundleBuild {
                assetBundleName = "softsin-surface-snow",
                assetNames = new[] { path, materialPath, "Assets/CharacterSnowMask.shader" }
            }}, BuildAssetBundleOptions.ChunkBasedCompression |
                BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle, BuildTarget.StandaloneWindows64);
        if (manifest == null || !File.Exists(Path.Combine(output, "softsin-surface-snow")))
            throw new InvalidOperationException("Snow shader bundle build failed.");
        var bundlePath = Path.Combine(output, "softsin-surface-snow");
        var loadedBundle = AssetBundle.LoadFromFile(bundlePath);
        if (loadedBundle == null) throw new InvalidOperationException("Built bundle cannot be loaded by the exact-version editor.");
        try
        {
            foreach (var asset in loadedBundle.LoadAllAssets()) Debug.Log("SOFTSIN BUNDLE ASSET: " + asset.name + " " + asset.GetType().Name);
            var characterShader = loadedBundle.LoadAsset<Shader>("Assets/CharacterSnowMask.shader");
            if (characterShader == null || !characterShader.isSupported || characterShader.passCount != 2)
                throw new InvalidOperationException("Character protection shader failed bundle load verification.");
            var loadedMaterial = loadedBundle.LoadAsset<Material>(materialPath);
            if (loadedMaterial == null || loadedMaterial.shader == null || loadedMaterial.passCount != 3)
                throw new InvalidOperationException("Material and shader failed bundle load verification.");
        }
        finally { loadedBundle.Unload(true); }
        Debug.Log("SOFTSIN SNOW BUILD PASS: three passes, Windows x64 D3D11, " + Application.unityVersion);
    }
}
