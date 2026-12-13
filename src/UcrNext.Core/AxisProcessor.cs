namespace UcrNext.Core;

public static class AxisProcessor
{
    /// <summary>Applies invert, deadzone (with rescale) and sensitivity, then clamps to -1..1.</summary>
    public static double Shape(double value, AxisSettings s)
    {
        double v = Math.Clamp(value, -1.0, 1.0);
        if (s.Invert) v = -v;

        double dz = Math.Clamp(s.Deadzone, 0.0, 0.95);
        double mag = Math.Abs(v);
        if (mag <= dz) return 0.0;
        // Rescale so output starts at 0 just outside the deadzone and still reaches 1.
        v = Math.Sign(v) * (mag - dz) / (1.0 - dz);

        double adz = Math.Clamp(s.AntiDeadzone, 0.0, 0.95);
        if (HasCurve(s))
        {
            // Custom curve: deadzone → curve → anti-deadzone (the smallest output stays where you set it).
            double sign = Math.Sign(v);
            double c = Math.Clamp(EvalCurve(s.Curve!, Math.Abs(v)), 0.0, 1.0);
            if (adz > 0) c = adz + (1.0 - adz) * c;
            return Math.Clamp(sign * c, -1.0, 1.0);
        }
        if (adz > 0) v = Math.Sign(v) * (adz + (1.0 - adz) * Math.Abs(v));

        return Math.Clamp(ApplySensitivity(v, s), -1.0, 1.0);
    }

    /// <summary>
    /// What a Direct binding with an analog input sends: deadzone, curve or sensitivity, invert,
    /// axis splitter and (for a pedal on a trigger) the whole travel. <paramref name="pressed"/> is
    /// the value as a button. Triggers are 0..1 after this (callers clamp negatives to 0).
    /// </summary>
    public static double DirectAxis(double raw, AxisSettings s, bool fullRangeTrigger, out bool pressed)
    {
        double v;
        if (s.Half != AxisHalf.Full)
        {
            v = Split(Deadzone(raw, s.Deadzone), s.Half);
            if (s.Invert) v = -v;
            pressed = v >= s.ButtonThreshold;
            return v;
        }
        if (fullRangeTrigger && HasCurve(s))
        {
            // A pedal with a custom curve: the curve runs over the whole travel (released → pressed)
            // and the deadzone is the start of the travel. Without a curve, UCR's maths (around the centre).
            double t = Travel(raw, s);
            double dz = Math.Clamp(s.Deadzone, 0.0, 0.95);
            if (t <= dz) v = 0;
            else
            {
                double c = Math.Clamp(EvalCurve(s.Curve!, (t - dz) / (1 - dz)), 0.0, 1.0);
                double adz = Math.Clamp(s.AntiDeadzone, 0.0, 0.95);
                v = adz > 0 ? adz + (1 - adz) * c : c;
            }
            pressed = v >= s.ButtonThreshold;
            return v;
        }
        v = Shape(raw, s);
        pressed = v >= s.ButtonThreshold;
        if (fullRangeTrigger) v = (v + 1) / 2;
        return v;
    }

    /// <summary>A full-range axis as pedal travel: 0 = released (-1, or +1 when inverted), 1 = fully pressed.</summary>
    public static double Travel(double raw, AxisSettings s)
    {
        double t = (Math.Clamp(raw, -1.0, 1.0) + 1) / 2;
        return s.Invert ? 1 - t : t;
    }

    /// <summary>True if <see cref="AxisSettings.Curve"/> is in use.</summary>
    public static bool HasCurve(AxisSettings s) => s.Curve is { Count: >= 2 };

    /// <summary>
    /// The custom curve at <paramref name="x"/> (0..1): a smooth line through the points that never
    /// overshoots them (monotone cubic, Fritsch–Carlson). Points must be sorted by X.
    /// </summary>
    public static double EvalCurve(IReadOnlyList<CurvePoint> pts, double x)
    {
        int n = pts.Count;
        if (n == 0) return x;
        if (n == 1 || x <= pts[0].X) return pts[0].Y;
        if (x >= pts[n - 1].X) return pts[n - 1].Y;

        int k = 0;
        while (k < n - 2 && x > pts[k + 1].X) k++;
        double h = pts[k + 1].X - pts[k].X;
        if (h <= 1e-9) return pts[k + 1].Y;

        double Secant(int i)
        {
            double dx = pts[i + 1].X - pts[i].X;
            return dx <= 1e-9 ? 0 : (pts[i + 1].Y - pts[i].Y) / dx;
        }
        double Tangent(int i)
        {
            if (i == 0) return Secant(0);
            if (i == n - 1) return Secant(n - 2);
            double a = Secant(i - 1), b = Secant(i);
            return a * b <= 0 ? 0 : (a + b) / 2;
        }

        double m = Secant(k), t0 = Tangent(k), t1 = Tangent(k + 1);
        if (m == 0) t0 = t1 = 0;
        else
        {
            double a = t0 / m, b = t1 / m, sq = a * a + b * b;
            if (sq > 9) { double tau = 3 / Math.Sqrt(sq); t0 = tau * a * m; t1 = tau * b * m; }
            if (a < 0) t0 = 0;
            if (b < 0) t1 = 0;
        }

        double t = (x - pts[k].X) / h, t2 = t * t, t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * pts[k].Y + (t3 - 2 * t2 + t) * h * t0
             + (-2 * t3 + 3 * t2) * pts[k + 1].Y + (t3 - t2) * h * t1;
    }

    /// <summary>
    /// Linear: v × sensitivity. Non-linear (UCR's curve): s·v + (1-s)·v³ with s = percentage/10000,
    /// i.e. mostly cubic — exactly what UCR's SensitivityHelper does.
    /// </summary>
    public static double ApplySensitivity(double v, AxisSettings s)
    {
        if (HasCurve(s)) return Math.Sign(v) * EvalCurve(s.Curve!, Math.Min(1.0, Math.Abs(v)));
        if (!s.NonLinearSensitivity) return v * s.Sensitivity;
        double k = s.Sensitivity / 100.0; // Sensitivity is stored as percentage / 100
        return k * v + (1 - k) * v * v * v;
    }

    /// <summary>Per-axis deadzone with rescale (UCR DeadZoneHelper).</summary>
    public static double Deadzone(double v, double dz)
    {
        dz = Math.Clamp(dz, 0.0, 0.95);
        double mag = Math.Abs(v);
        return mag <= dz ? 0.0 : Math.Sign(v) * (mag - dz) / (1.0 - dz);
    }

    /// <summary>Radial deadzone with rescale (UCR CircularDeadZoneHelper).</summary>
    public static (double X, double Y) CircularDeadzone(double x, double y, double dz)
    {
        dz = Math.Clamp(dz, 0.0, 0.95);
        double len = Math.Sqrt(x * x + y * y);
        if (len <= dz || len == 0) return (0, 0);
        double scale = (len - dz) / (1 - dz) / len;
        return (Math.Clamp(x * scale, -1, 1), Math.Clamp(y * scale, -1, 1));
    }

    /// <summary>Axis splitter half: High maps 0..1 → -1..1 (negative input = -1); Low maps 0..-1 → -1..1.</summary>
    public static double Split(double v, AxisHalf half) => half switch
    {
        AxisHalf.High => v <= 0 ? -1 : Math.Clamp(v * 2 - 1, -1, 1),
        AxisHalf.Low => v >= 0 ? -1 : Math.Clamp(-v * 2 - 1, -1, 1),
        _ => v,
    };

    /// <summary>Converts a stick value -1..1 to the signed 16-bit range used by XInput/ViGEm.</summary>
    public static short ToStick(double v)
    {
        v = Math.Clamp(v, -1.0, 1.0);
        return (short)Math.Round(v >= 0 ? v * short.MaxValue : v * -(double)short.MinValue);
    }

    /// <summary>Converts a trigger value 0..1 to 0..255.</summary>
    public static byte ToTrigger(double v) => (byte)Math.Round(Math.Clamp(v, 0.0, 1.0) * 255.0);
}
