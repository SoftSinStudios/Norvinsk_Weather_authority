using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using BepInEx.Logging;
using RenderStackStructure.ImpostorsStructure;
using UnityEngine;

namespace SoftSin.SeasonSelector.Biomes;

// Keep native object access on the Unity thread. Only the byte conversion runs on a worker.
internal sealed class DistantFoliage(ESeason season, ManualLogSource log) : IDisposable
{
    private sealed class Picture(Task<DistantFoliageTextures.Made> job)
    {
        public Task<DistantFoliageTextures.Made>? Job = job;
        public Texture2D? Texture;
    }

    private sealed record Binding(ImpostorType Type, Texture2D Original, Texture2D Applied, Color Hue, Color AppliedHue);
    private readonly Dictionary<string, Picture> pictures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Binding> bindings = [];
    private readonly HashSet<string> ignored = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource stop = new();
    private static readonly SemaphoreSlim workers = new(2);
    private readonly Queue<ImpostorType> pendingTypes = new();
    private readonly HashSet<int> queued = [];
    private bool seeded;

    public void Register(ImpostorType type)
    {
        if (type == null) return;
        int id = type.GetInstanceID();
        if (!bindings.ContainsKey(id) && queued.Add(id)) pendingTypes.Enqueue(type);
    }

    public void Tick()
    {
        if (!seeded)
        {
            seeded = true;
            foreach (var type in Resources.FindObjectsOfTypeAll<ImpostorType>()) Register(type);
        }
        if (!pendingTypes.TryDequeue(out var next)) return;
        if (next == null) return;
        queued.Remove(next.GetInstanceID());
        Process(next);
    }

    private void Process(ImpostorType type)
    {
        var original = type._albedo;
        if (original == null) return;
        string name = original.name;
        if (ignored.Contains(name) || bindings.ContainsKey(type.GetInstanceID())) return;
        try
        {
            if (!pictures.TryGetValue(name, out var picture))
            {
                var make = DistantFoliageTextures.Tree(Application.dataPath, name, season);
                if (make == null) { ignored.Add(name); return; }
                var token = stop.Token;
                var job = Task.Run(async () =>
                {
                    await workers.WaitAsync(token).ConfigureAwait(false);
                    try { token.ThrowIfCancellationRequested(); return make(); }
                    finally { workers.Release(); }
                }, token);
                pictures.Add(name, new Picture(job));
                Register(type);
                return;
            }
            if (picture.Job is { } pending)
            {
                if (!pending.IsCompleted) { Register(type); return; }
                var made = pending.GetAwaiter().GetResult();
                picture.Job = null;
                if (original.width != made.Width || original.height != made.Height || original.mipmapCount != made.Mips)
                    throw new InvalidOperationException("Native distant foliage atlas dimensions differ");
                var replacement = new Texture2D(made.Width, made.Height, (TextureFormat)made.Format, made.Mips,
                    !original.graphicsFormat.ToString().Contains("SRGB", StringComparison.OrdinalIgnoreCase));
                picture.Texture = replacement;
                if (replacement.graphicsFormat != original.graphicsFormat)
                    throw new InvalidOperationException("Native distant foliage atlas format differs");
                replacement.LoadRawTextureData(made.Data);
                replacement.Apply(false, true);
                replacement.name = name + " NWA " + season;
                replacement.hideFlags = HideFlags.DontUnloadUnusedAsset;
                replacement.filterMode = original.filterMode;
                replacement.wrapMode = original.wrapMode;
                replacement.anisoLevel = original.anisoLevel;
                replacement.mipMapBias = original.mipMapBias;
            }
            var texture = picture.Texture!;
            if (original.graphicsFormat != texture.graphicsFormat || original.width != texture.width ||
                original.height != texture.height || original.mipmapCount != texture.mipmapCount) return;
            var hue = type._hueVariation;
            var applied = hue;
            applied.a = Mathf.Min(hue.a, season == ESeason.AutumnLate ? 1f : season == ESeason.Summer ? 0.1f : 0f);
            var binding = new Binding(type, original, texture, hue, applied);
            bindings.Add(type.GetInstanceID(), binding);
            try
            {
                type._albedo = texture;
                type._hueVariation = applied;
                type.Refresh(ImpostorTypeChange.Bake);
            }
            catch
            {
                Restore(binding);
                throw;
            }
        }
        catch (Exception error)
        {
            ignored.Add(name);
            log.LogWarning($"Distant foliage {season}, {name}: {error.Message}");
        }
    }

    private static void Restore(Binding b)
    {
        if (b.Type == null || b.Type._albedo != b.Applied) return;
        b.Type._albedo = b.Original;
        if (b.Type._hueVariation == b.AppliedHue) b.Type._hueVariation = b.Hue;
        b.Type.Refresh(ImpostorTypeChange.Bake);
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var binding in bindings.Values)
        {
            try { Restore(binding); }
            catch (Exception error) { log.LogWarning($"Distant foliage restore: {error.Message}"); }
        }
        foreach (var picture in pictures.Values)
            if (picture.Texture != null) UnityEngine.Object.Destroy(picture.Texture);
        bindings.Clear();
        pictures.Clear();
        stop.Dispose();
    }
}

public sealed class DistantFoliageUpdate(IntPtr pointer) : MonoBehaviour(pointer)
{
    public void Update() => Plugin.UpdateDistantFoliage();
}
