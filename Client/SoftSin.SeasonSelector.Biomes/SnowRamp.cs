using System;
namespace SoftSin.SeasonSelector.Biomes;

internal static class SnowRamp
{
    public static int Stage(double elapsedSeconds, double durationSeconds, int steps)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0) return 0;
        if (elapsedSeconds >= durationSeconds) return steps;
        return Math.Clamp((int)Math.Floor(elapsedSeconds * steps / durationSeconds), 0, steps);
    }

    public static float Intensity(double elapsedSeconds, double durationSeconds, int steps) =>
        (float)Stage(elapsedSeconds, durationSeconds, steps) / steps;
}
