namespace UcrNext.Core;

/// <summary>
/// Windows' pointer speed slider (Mouse Properties → Pointer Options). Relative mouse moves sent by
/// UCR-Next are scaled by it, like those of a real mouse.
/// </summary>
public static class PointerSpeed
{
    /// <summary>Windows' default slider position (the middle notch): moves are not scaled.</summary>
    public const int Default = 10;

    // Scale for slider positions 1..20, without "Enhance pointer precision" (Windows' documented table).
    private static readonly double[] Table =
    {
        1 / 32.0, 1 / 16.0, 1 / 8.0, 2 / 8.0, 3 / 8.0, 4 / 8.0, 5 / 8.0, 6 / 8.0, 7 / 8.0, 1.0,
        1.25, 1.5, 1.75, 2.0, 2.25, 2.5, 2.75, 3.0, 3.25, 3.5,
    };

    /// <summary>How much Windows scales a move at slider position <paramref name="speed"/> (1..20).</summary>
    public static double Multiplier(int speed) => Table[Math.Clamp(speed, 1, 20) - 1];

    /// <summary>
    /// Scale UCR-Next applies to its own moves: 1, or the inverse of Windows' scale when
    /// <paramref name="ignoreWindowsSpeed"/> is on, so the moves come out as if the slider were in the middle.
    /// </summary>
    public static double Compensation(int speed, bool ignoreWindowsSpeed) => ignoreWindowsSpeed ? 1 / Multiplier(speed) : 1;

    /// <summary>Mouse speed in pixels per second on screen for one binding: <paramref name="ucrPixelsPerSecond"/> as UCR-Next sends it.</summary>
    public static double OnScreen(double ucrPixelsPerSecond, int speed, bool ignoreWindowsSpeed) =>
        ucrPixelsPerSecond * Compensation(speed, ignoreWindowsSpeed) * Multiplier(speed);

    /// <summary>"×2" / "×0.5" style text for a multiplier.</summary>
    public static string Format(double m) => m >= 1 ? $"×{m:0.##}" : $"×{m:0.###}";
}
