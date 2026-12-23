using System;
using System.Linq;
using System.Collections.Generic;
using BepInEx.Logging;
using EFT;
using EFT.UI;
using EFT.UI.Matchmaker;
using EFT.Weather;
using HarmonyLib;
using JsonType;
using UnityEngine;
using Labels = Il2CppSystem.Collections.Generic.IEnumerable<string>;

namespace SoftSin.SeasonSelector.Biomes;

internal static class RaidWeatherMenu
{
    private static readonly ESeason?[] Seasons = [null,ESeason.Summer,ESeason.Autumn,ESeason.AutumnLate,ESeason.Winter,ESeason.SpringEarly,ESeason.Spring];
    private static readonly string[][] Options = [
        RaidSeasonChoice.Labels,
        ["No precipitation","Light","Medium","Hard","Heavy"],
        ["No wind","Light","Medium","High"],
        ["No fog","Light fog","Heavy fog"]
    ];
    private readonly record struct Selection(int Season,int Rain,int Wind,int Fog,bool Random);
    private static Selection? selected;
    private static bool ready;
    private static ManualLogSource log = null!;
    internal static ESeason? SelectedSeason => selected is {} s ? Seasons[s.Season] : null;

    internal static float? ManualPrecipitation => selected is {} s && RaidSeasonChoice.ManualWeather(s.Season, s.Random) ? s.Rain / 4f : null;

    internal static void Install(ManualLogSource logger)
    {
        log=logger;
        var h=new Harmony("com.krieggeist.norvinskweatherauthority.raidweather");
        void Hook(Type type,string name,string? before=null,string? after=null, Type[]? args=null)
        {
            var target=AccessTools.DeclaredMethod(type,name,args) ?? throw new MissingMethodException(name);
            h.Patch(target,before==null?null:new HarmonyMethod(typeof(RaidWeatherMenu),before),
                after==null?null:new HarmonyMethod(typeof(RaidWeatherMenu),after));
        }
        try
        {
            var panel=typeof(RaidSettingsWindow);
            Hook(typeof(MatchmakerOfflineRaidScreen),"Show",nameof(Reset),args:[typeof(ProfileInfo),typeof(RaidSettings),typeof(RaidSettings)]);
            Hook(panel,"Show",nameof(Begin),nameof(Opened));
            Hook(panel,"InitDropdown",nameof(Populate));
            foreach(var name in new[]{"SetLocalGame","SetTimeAndWeather","SetOnlinePveMode"})
                Hook(panel,name,after:nameof(Refresh));
            Hook(panel,"UpdateRaidSettings",nameof(Remember),nameof(Changed));
            Hook(typeof(LocalGame),"Spawn",after:nameof(Apply));
            Hook(typeof(LocalGame),"CleanUp",after:nameof(Reset));
            var cold = AccessTools.DeclaredConstructor(typeof(KolotunController),
                [typeof(KolotunGlobalSettings), typeof(LocationSettings.Location), typeof(LocationSettings)])
                ?? throw new MissingMethodException("KolotunController settings constructor");
            h.Patch(cold, prefix: new HarmonyMethod(typeof(RaidWeatherMenu), nameof(ConfigureCold)),
                postfix: new HarmonyMethod(typeof(RaidWeatherMenu), nameof(ReportCold)));
            log.LogInfo("Raid weather menu hooks ready.");
        }
        catch(Exception ex) { h.UnpatchSelf(); log.LogError($"Raid weather menu unavailable: {ex}"); }
    }

    private static void Reset() { selected=null; ready=false; }
    private static void Begin() => ready=false;
    private static DropDownBox[] Boxes(RaidSettingsWindow w) =>
        [w._cloudinessDropdown,w._rainDropdown,w._windSpeedDropdown,w._fogDropdown];

    // Let EFT build the native rows and retain its selection callbacks.
    private static void Populate(RaidSettingsWindow __instance,DropDownBox __0,ref Labels __1,ref int __2)
    {
        try
        {
            var column=Array.FindIndex(Boxes(__instance),b=>b && b.Pointer==__0.Pointer);
            if(column<0) return;
            var items=new Il2CppSystem.Collections.Generic.List<string>();
            foreach(var label in Options[column]) items.Add(label);
            var initial=selected ?? new Selection(RaidSeasonChoice.AsOnline,0,1,0,false);
            int index=column switch { 0=>initial.Season,1=>initial.Rain,2=>initial.Wind,_=>initial.Fog };
            __1=items.Cast<Labels>();
            __2=index;
        }
        catch(Exception ex) { log.LogError(ex); }
    }

    private static void Opened(RaidSettingsWindow __instance)
    {
        try
        {
            var boxes=Boxes(__instance);
            for(int i=0;i<4;i++)
                if(boxes[i]._values.Count!=Options[i].Length || boxes[i]._values[0].Label!=Options[i][0])
                {
                    Reset();
                    log.LogWarning($"Weather column {i} did not initialize.");
                    return;
                }
            ready=true;
            Capture(__instance);
        }
        catch(Exception ex) { Reset(); log.LogError(ex); }
    }

    // Avoid forwarding a season index as cloud cover or a shortened list as native wind/fog.
    private static void Remember(RaidSettingsWindow __instance,out TimeAndWeatherSettings __state)
    {
        __state=ready && __instance._raidSettings!=null ? __instance._raidSettings.TimeAndWeatherSettings : default;
    }
    private static void Changed(RaidSettingsWindow __instance,TimeAndWeatherSettings __state)
    {
        if(!ready) return;
        try
        {
            var raid=__instance._raidSettings;
            var now=raid.TimeAndWeatherSettings;
            now.CloudinessType=__state.CloudinessType;
            now.RainType=__state.RainType;
            now.WindType=__state.WindType;
            now.FogType=__state.FogType;
            raid.TimeAndWeatherSettings=now;
            Capture(__instance);
        }
        catch(Exception ex) { log.LogError(ex); }
    }

    private static void Capture(RaidSettingsWindow w)
    {
        var b=Boxes(w);
        for(int i=0;i<4;i++) if((uint)b[i].CurrentIndex>=Options[i].Length) return;
        var current=new Selection(b[0].CurrentIndex,b[1].CurrentIndex,b[2].CurrentIndex,b[3].CurrentIndex,w._randomWeatherToggle.CurrentValue());
        if(selected!=current) log.LogInfo($"Raid weather: {RaidSeasonChoice.Labels[current.Season]}, {current}");
        selected=current;
        Refresh(w);
    }

    private static void Refresh(RaidSettingsWindow __instance)
    {
        if(!ready) return;
        try
        {
            var groups=__instance._weatherCanvasGroups;
            for(int i=0;i<groups.Count;i++)
            {
                var g=groups[i];
                if(!g) continue;
                g.interactable=g.blocksRaycasts=true;
                g.alpha=1;
            }
            var boxes=Boxes(__instance);
            bool manual=RaidSeasonChoice.ManualWeather(boxes[0].CurrentIndex,__instance._randomWeatherToggle.CurrentValue());
            for(int i=0;i<4;i++) boxes[i].Interactable=i==0 || manual;
        }
        catch(Exception ex) { log.LogError(ex); }
    }

    private static void ConfigureCold(ref KolotunGlobalSettings __0)
    {
        // As Online inherits the server policy. Explicit seasons own this raid's cold effects.
        if (SelectedSeason is not { } season || __0 == null) return;
        if (season == ESeason.Winter && WeatherSettings.WinterFrostbite == null) return;
        bool active = season == ESeason.Winter && WeatherSettings.WinterFrostbite == true;
        bool damage = active && WeatherSettings.WinterFrostbiteDamage;
        if (__0.active == active && __0.enableDamage == damage) return;
        var settings = __0.MemberwiseClone().Cast<KolotunGlobalSettings>();
        settings.active = active;
        settings.enableDamage = damage;
        __0 = settings;
    }

    private static void ReportCold(KolotunController __instance)
    {
        var settings = __instance.Settings;
        if (settings != null)
            log.LogInfo($"Raid frostbite: selection={SelectedSeason?.ToString() ?? "As Online"}, enabled={settings.active}, active={__instance.IsActive}, damage enabled={settings.enableDamage}.");
    }

    private static AnimationCurve Constant(float value) => AnimationCurve.Linear(0, value, 1, value);
    private static Vector2 Direction(Vector2 wind) => wind.sqrMagnitude>0.0001f ? wind.normalized : Vector2.right;

    private static void Apply()
    {
        if(selected is not {} s || !RaidSeasonChoice.ManualWeather(s.Season,s.Random)) return;
        try
        {
            var curve=WeatherController.Instance?.WeatherCurve?.TryCast<WeatherCurveBase>();
            if(curve==null) { log.LogWarning("No compatible raid weather curve at spawn."); return; }
            var rain=Constant(s.Rain/4f);
            var fog=Constant(FogTypeExtensions.ToValue(s.Fog switch {1=>EFogType.Faint,2=>EFogType.Heavy,_=>EFogType.NoFog}));
            float speed=s.Wind==0 ? 0 : WindSpeedExtensions.ToValue((EWindSpeed)(s.Wind-1));
            var wind=Direction(curve.Wind)*speed;
            var top=Direction(curve.TopWind)*speed;
            var x=Constant(wind.x); var y=Constant(wind.y);
            var tx=Constant(top.x); var ty=Constant(top.y);
            curve.rainCurve=rain;
            curve.fogCurve=fog;
            curve.windXCurve=x; curve.windYCurve=y;
            curve.topWindXCurve=tx; curve.topWindYCurve=ty;
            log.LogInfo($"Manual weather at spawn: season={SelectedSeason}, rain={curve.Rain}, wind={curve.Wind.magnitude}, fog={curve.Fog}");
        }
        catch(Exception ex) { log.LogError(ex); }
    }
}
