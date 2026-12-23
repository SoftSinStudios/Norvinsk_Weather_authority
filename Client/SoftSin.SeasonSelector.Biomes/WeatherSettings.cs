using System;
using System.IO;
using System.Linq;
using BepInEx.Configuration;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SoftSin.SeasonSelector.Biomes;

internal static class WeatherSettings
{
    private static readonly string[] Seasons = ["Summer","Autumn","Late Autumn","Winter","Early Spring","Spring"];
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };

    internal static bool? WinterFrostbite { get; private set; }
    internal static bool WinterFrostbiteDamage { get; private set; }

    internal static void Bind(ConfigFile config, string path, Action<string> warn)
    {
        JsonObject Read() => File.Exists(path)
            ? JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? throw new JsonException("Empty weather configuration.")
            : new JsonObject();
        var initial = Read();
        WinterFrostbite = initial["frostbite"]?.GetValue<bool>() ?? true;
        WinterFrostbiteDamage = initial["frostbiteDamage"]?.GetValue<bool>() ?? true;
        const string restart = " Restart the server and game to apply.";
        const string schedule = "1. Season (restart required)";
        const string rotation = "2. Rotation (real days)";
        const string winter = "3. Winter";
        string[] modes = ["LiveCalendar","Rotation",..Seasons,"As Online"];
        string[] weather = ["Natural","Snowfall","Storm"];
        string Choice(string key, string[] options)
        {
            string? value = initial[key]?.GetValue<string>().Trim().Replace(" ", "");
            if (key == "season" && string.Equals(value, "Automatic", StringComparison.OrdinalIgnoreCase)) return "As Online";
            return options.FirstOrDefault(x => x.Replace(" ", "").Equals(value, StringComparison.OrdinalIgnoreCase)) ?? options[0];
        }

        void Setting<T>(string group, string label, string key, T fallback, T current, string help,
            AcceptableValueBase? range = null) where T : notnull
        {
            var entry = config.Bind(group, label, fallback, new ConfigDescription(help + restart, range));
            // The JSON is authoritative even when BepInEx has cached a previous value.
            entry.Value = current;
            T saved = entry.Value;
            bool restoring = false;
            entry.SettingChanged += (_, _) =>
            {
                if (restoring || Equals(saved, entry.Value)) return;
                try
                {
                    var root = Read();
                    if (key == "season" && entry.Value is "As Online") root[key] = "Automatic";
                    else if (group != rotation) root[key] = JsonValue.Create(entry.Value);
                    if (group == rotation || (key == "season" && entry.Value.ToString() == "Rotation"))
                    {
                        var days = (root["rotation"] ??= new JsonObject()).AsObject();
                        foreach (string name in Seasons)
                        {
                            string field = name.Replace(" ", "");
                            days[field] ??= DefaultDays(name);
                        }
                        if (group == rotation) days[key] = JsonValue.Create(entry.Value);
                        if (!Seasons.Any(name => days[name.Replace(" ", "")]!.GetValue<int>() > 0))
                            throw new InvalidOperationException("Keep at least one season above zero days.");
                    }
                    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllText(temp, root.ToJsonString(Format) + Environment.NewLine);
                        File.Move(temp, path, true);
                        saved = entry.Value;
                    }
                    finally { if (File.Exists(temp)) File.Delete(temp); }
                }
                catch (Exception ex)
                {
                    restoring = true;
                    try { entry.Value = saved; }
                    finally { restoring = false; }
                    warn($"Could not save {label}. {ex.Message}");
                }
            };
        }

        Setting(schedule, "Season", "season", modes[0], Choice("season", modes),
            "LiveCalendar follows the 2024 calendar. Rotation uses the durations below. Pick a fixed season to keep it year-round. As Online uses the SPT season and forecast.",
            new AcceptableValueList<string>(modes));
        foreach (string name in Seasons)
        {
            string key = name.Replace(" ", "");
            int days = initial["rotation"]?[key]?.GetValue<int>() ?? DefaultDays(name);
            Setting(rotation, name, key, DefaultDays(name), days,
                "Only used in Rotation. Zero skips this season. Offline days count.",
                new AcceptableValueRange<int>(0, Math.Max(365, days)));
        }
        Setting(winter, "Weather", "winterWeather", weather[0], Choice("winterWeather", weather),
            "Natural uses the native forecast. Snowfall and Storm force winter precipitation.", new AcceptableValueList<string>(weather));
        Setting(winter, "Frostbite", "frostbite", true, WinterFrostbite.Value,
            "Enable native frostbite during winter.");
        Setting(winter, "Frostbite damage", "frostbiteDamage", true, WinterFrostbiteDamage,
            "Allow frostbite to damage health when frostbite is enabled.");
    }

    private static int DefaultDays(string name) => name is "Summer" or "Winter" ? 14 : 7;
}
