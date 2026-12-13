namespace UcrNext.Core;

/// <summary>Ready-made response curves for the curve editor, and helpers to switch between curve and sensitivity.</summary>
public static class CurvePresets
{
    public sealed record Preset(string Name, string Description, double[] Ys);

    /// <summary>Output at input 0, 25, 50, 75 and 100 % (past the deadzone).</summary>
    public static IReadOnlyList<Preset> All { get; } = new[]
    {
        new Preset("Straight", "Output follows the input one to one", Array.Empty<double>()),
        new Preset("Precise", "Slow near the centre for fine aiming and steering, full speed at the end", new[] { 0, 0.07, 0.25, 0.56, 1.0 }),
        new Preset("Quick", "Reacts strongly to small movements", new[] { 0, 0.44, 0.75, 0.93, 1.0 }),
        new Preset("S-curve", "Gentle at both ends, quick through the middle", new[] { 0, 0.1, 0.5, 0.9, 1.0 }),
    };

    /// <summary>Applies a preset: "Straight" clears the curve and resets sensitivity to 1.</summary>
    public static void Apply(AxisSettings s, Preset p)
    {
        if (p.Ys.Length == 0)
        {
            s.Curve = null;
            s.Sensitivity = 1;
            s.NonLinearSensitivity = false;
            return;
        }
        s.Curve = p.Ys.Select((y, i) => new CurvePoint(i / (double)(p.Ys.Length - 1), y)).ToList();
    }

    /// <summary>
    /// A curve with the same shape as the current sensitivity setting (so switching to a custom
    /// curve changes nothing until a point is moved).
    /// </summary>
    public static List<CurvePoint> FromSensitivity(AxisSettings s, int points = 5)
    {
        double adz = Math.Clamp(s.AntiDeadzone, 0.0, 0.95);
        var list = new List<CurvePoint>();
        for (int i = 0; i < points; i++)
        {
            double x = i / (double)(points - 1);
            // Without a curve: anti-deadzone then sensitivity. With one: curve then anti-deadzone.
            double outMag = Math.Min(1.0, Math.Abs(AxisProcessor.ApplySensitivity(adz + (1 - adz) * x, WithoutCurve(s))));
            double y = adz >= 1 ? 0 : Math.Clamp((outMag - adz) / (1 - adz), 0, 1);
            list.Add(new CurvePoint(x, Math.Round(y, 3)));
        }
        return list;
    }

    private static AxisSettings WithoutCurve(AxisSettings s) => new()
    {
        Sensitivity = s.Sensitivity,
        NonLinearSensitivity = s.NonLinearSensitivity,
    };

    /// <summary>Short name of the binding's response: "Straight", "Sensitivity 1.5", "Custom curve"…</summary>
    public static string Describe(AxisSettings s)
    {
        if (AxisProcessor.HasCurve(s))
        {
            foreach (var p in All.Where(p => p.Ys.Length == s.Curve!.Count))
                if (s.Curve!.Select((c, i) => Math.Abs(c.Y - p.Ys[i]) < 1e-6 && Math.Abs(c.X - i / (double)(p.Ys.Length - 1)) < 1e-6).All(ok => ok))
                    return p.Name;
            return "Custom curve";
        }
        if (s.NonLinearSensitivity) return $"UCR curve {s.Sensitivity * 100:0}%";
        return Math.Abs(s.Sensitivity - 1) < 1e-9 ? "Straight" : $"Sensitivity {s.Sensitivity:0.##}×";
    }
}
