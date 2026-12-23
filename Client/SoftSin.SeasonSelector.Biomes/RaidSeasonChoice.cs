namespace SoftSin.SeasonSelector.Biomes;

internal static class RaidSeasonChoice
{
    internal const int AsOnline = 0;
    internal static readonly string[] Labels = ["As Online","Summer","Autumn","Late Autumn","Winter","Early Spring","Spring"];
    internal static bool ManualWeather(int index, bool random) =>
        !random && index > AsOnline && index < Labels.Length;
}
