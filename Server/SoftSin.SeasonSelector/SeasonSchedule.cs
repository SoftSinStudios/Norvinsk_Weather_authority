using System.Globalization;
using System.Text.Json;
using SPTarkov.Server.Core.Models.Enums;

namespace SoftSin.SeasonSelector;

internal static class SeasonSchedule
{
    private static readonly (string Name, Season Value)[] Order =
    [
        ("Summer", Season.SUMMER), ("Autumn", Season.AUTUMN),
        ("LateAutumn", Season.AUTUMN_LATE), ("Winter", Season.WINTER),
        ("EarlySpring", Season.SPRING_EARLY), ("Spring", Season.SPRING)
    ];

    // Recurring month/day boundaries from the reconstructed 2024 calendar.
    internal static Season Calendar(DateOnly today) => (today.Month * 100 + today.Day) switch
    {
        < 403 => Season.WINTER,
        < 425 => Season.SPRING_EARLY,
        < 820 => Season.SPRING,
        < 1031 => Season.SUMMER,
        < 1111 => Season.AUTUMN,
        < 1226 => Season.AUTUMN_LATE,
        _ => Season.WINTER
    };

    internal static Season? Resolve(JsonElement root, DateOnly today, string directory)
    {
        if (!root.TryGetProperty("season", out var value)) return Calendar(today);
        if (value.ValueKind != JsonValueKind.String) throw new FormatException("Expected a season string.");
        var mode = value.GetString()!.Trim();
        if (mode.Equals("LiveCalendar", StringComparison.OrdinalIgnoreCase)) return Calendar(today);
        if (mode.Equals("Automatic", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var entry in Order)
            if (entry.Name.Equals(mode.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)) return entry.Value;
        if (!mode.Equals("Rotation", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Choose LiveCalendar, Rotation, Automatic or a fixed season.");
        if (!root.TryGetProperty("rotation", out var rotation) || rotation.ValueKind != JsonValueKind.Object)
            throw new FormatException("Rotation requires a rotation object.");
        var days = new int[Order.Length];
        long total = 0;
        for (int i = 0; i < Order.Length; i++)
        {
            if (!rotation.TryGetProperty(Order[i].Name, out var length) ||
                length.ValueKind != JsonValueKind.Number || !length.TryGetInt32(out days[i]) || days[i] < 0)
                throw new FormatException($"Set rotation.{Order[i].Name} to a nonnegative whole number of days.");
            total += days[i];
        }
        if (total == 0) throw new FormatException("At least one season must have a positive duration.");

        // Persist just the anchor. A restart after multiple cycles is still a single calculation.
        var path = Path.Combine(directory, "rotation-start.txt");
        var start = today;
        if (File.Exists(path))
        {
            if (!DateOnly.TryParseExact(File.ReadAllText(path).Trim(), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out start) || start > today)
                throw new FormatException("Check rotation-start.txt for an invalid or future date.");
        }
        else File.WriteAllText(path, today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));

        long offset = (today.DayNumber - start.DayNumber) % total;
        for (int i = 0; i < days.Length; i++)
        {
            if (offset < days[i]) return Order[i].Value;
            offset -= days[i];
        }
        throw new InvalidOperationException("Rotation index outside cycle.");
    }
}
