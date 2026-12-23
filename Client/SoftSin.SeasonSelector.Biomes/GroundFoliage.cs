using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using EFT.Weather;
using HarmonyLib;
using RenderStackStructure.DetailsStructure;
using UnityEngine;

namespace SoftSin.SeasonSelector.Biomes;

// RenderStack uploads detail textures and tint parameters during layout construction.
// Override the inputs only for that call; geometry, positions and native collection identity stay intact.
internal static class GroundFoliage
{
    private static readonly Dictionary<nint, GroundInputs> layouts = [];
    private static ManualLogSource? log;
    private static Func<ESeason>? select;

    public static void Install(Harmony harmony, ManualLogSource logger, Func<ESeason> selection)
    {
        log = logger;
        select = selection;
        var constructor = AccessTools.DeclaredConstructor(typeof(DetailDrawLayout),
            [typeof(DetailCollection), typeof(bool), typeof(bool)])
            ?? throw new MissingMethodException("DetailDrawLayout(DetailCollection,bool,bool)");
        var dispose = AccessTools.DeclaredMethod(typeof(DetailDrawLayout), nameof(DetailDrawLayout.Dispose))
            ?? throw new MissingMethodException("DetailDrawLayout.Dispose");
        harmony.Patch(dispose, postfix: new HarmonyMethod(typeof(GroundFoliage), nameof(AfterDispose)));
        harmony.Patch(constructor,
            prefix: new HarmonyMethod(typeof(GroundFoliage), nameof(BeforeLayout)),
            finalizer: new HarmonyMethod(typeof(GroundFoliage), nameof(AfterLayout)));
        logger.LogInfo("RenderStack ground foliage hooks ready.");
    }

    private static void BeforeLayout(DetailCollection __0, out GroundInputs? __state)
    {
        __state = null;
        GroundInputs? inputs = null;
        try
        {
            if (__0 == null || __0._prototypes == null) return;
            var season = select!();
            if (season == ESeason.Autumn) return;
            inputs = new GroundInputs(log!, season);
            foreach (var asset in __0._prototypes)
            {
                if (asset == null || asset.TryCast<DetailFoliagePrototype>() is not { } prototype ||
                    prototype.Albedo == null) continue;
                inputs.Prepare(prototype);
            }
            if (inputs.Count == 0)
            {
                inputs.Dispose();
                return;
            }
            __state = inputs;
        }
        catch (Exception error)
        {
            inputs?.Dispose();
            log?.LogWarning($"RenderStack ground foliage preflight failed: {error}");
        }
    }

    private static Exception? AfterLayout(DetailDrawLayout __instance, GroundInputs? __state, Exception? __exception)
    {
        if (__state == null) return __exception;
        try
        {
            __state.Restore();
            if (__exception != null)
            {
                __state.Dispose();
                log?.LogWarning($"RenderStack native layout failed: {__exception.Message}");
            }
            else
            {
                layouts.Add(__instance.Pointer, __state);
                log?.LogInfo($"RenderStack ground foliage layout ready: {__state.Season}, {__state.Count} prototypes, " +
                    $"native GPU draws={__instance.DrawCount}. Original prototype fields restored.");
            }
        }
        catch (Exception error)
        {
            log?.LogWarning($"RenderStack foliage layout bookkeeping failed: {error}");
        }
        return __exception;
    }

    private static void AfterDispose(DetailDrawLayout __instance)
    {
        if (layouts.Remove(__instance.Pointer, out var inputs))
        {
            inputs.Dispose();
            log?.LogInfo("RenderStack ground foliage layout released.");
        }
    }

    private sealed class GroundInputs : IDisposable
    {
        private readonly FoliageSession textures;
        private readonly List<Swap> swaps = [];
        private readonly Dictionary<string, Texture2D[]> loaded;
        private readonly HashSet<int> processed = [];
        private bool restored;

        public ESeason Season { get; }
        public int Count => swaps.Count;

        public GroundInputs(ManualLogSource logger, ESeason season)
        {
            Season = season;
            textures = new FoliageSession(logger, season);
            loaded = Resources.FindObjectsOfTypeAll<Texture2D>()
                .Where(t => t != null).GroupBy(t => t.name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);
        }

        public void Prepare(DetailFoliagePrototype prototype)
        {
            if (!processed.Add(prototype.GetInstanceID())) return;
            var albedo = prototype.Albedo;
            var normal = prototype.NormalMap;
            if (albedo == null) return;
            var newAlbedo = textures.ResolveGroundTexture(albedo, loaded);
            var key = FoliageSession.SeasonStem(albedo.name);
            if (newAlbedo == null && (!textures.UsesFoliageColors || !textures.IsMapped(key) || textures.HasGroundReplacement(albedo))) return;
            var newNormal = normal == null ? null : textures.ResolveGroundTexture(normal, loaded);
            // Native normal maps can be shared across seasons. Retain the original only
            // when no replacement was authored; an unavailable mapped texture aborts this prototype.
            if (normal != null && newNormal == null && textures.HasGroundReplacement(normal)) return;
            var swap = new Swap(prototype, albedo, normal, prototype.HealthyColor,
                prototype.DryColor, prototype.WindWaveTintColor);
            swaps.Add(swap);
            prototype._albedo = newAlbedo ?? albedo;
            if (newNormal != null) prototype._normalMap = newNormal;
            if (textures.UsesFoliageColors)
            {
                var (healthy, dry, wind) = (swap.Healthy, swap.Dry, swap.Wind);
                SeasonColors.Ground(Season, key, ref healthy, ref dry, ref wind);
                prototype._healthyColor = healthy;
                prototype._dryColor = dry;
                prototype._windWaveTintColor = wind;
            }
            else if (Season == ESeason.Winter)
            {
                // Winter atlases already contain the authored sparse alpha and neutral
                // snow/dry vegetation colors. Remove the serialized Autumn tint bias.
                prototype._healthyColor = Neutral(swap.Healthy);
                prototype._dryColor = Neutral(swap.Dry);
                prototype._windWaveTintColor = Neutral(swap.Wind);
            }
        }

        private static Color Neutral(Color color)
        {
            float value = Mathf.Max(color.r, Mathf.Max(color.g, color.b));
            return new Color(value, value, value, color.a);
        }

        public void Restore()
        {
            if (restored) return;
            restored = true;
            foreach (var swap in swaps)
            {
                if (swap.Prototype == null) continue;
                swap.Prototype._albedo = swap.Albedo;
                swap.Prototype._normalMap = swap.Normal!;
                swap.Prototype._healthyColor = swap.Healthy;
                swap.Prototype._dryColor = swap.Dry;
                swap.Prototype._windWaveTintColor = swap.Wind;
            }
        }

        public void Dispose()
        {
            Restore();
            textures.Dispose();
        }

        private sealed record Swap(DetailFoliagePrototype Prototype, Texture2D Albedo, Texture2D? Normal,
            Color Healthy, Color Dry, Color Wind);
    }
}
