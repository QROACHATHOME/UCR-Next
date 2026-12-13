using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using UcrNext.Core;

namespace UcrNext.App;

/// <summary>
/// Draws a binding's response (input across the bottom, output up the side) exactly as the engine
/// computes it, and lets you change it by dragging: the deadzone edge, the sensitivity handle, or
/// the points of a custom curve. A dot shows where the control is right now.
/// </summary>
public sealed class CurveEditor : FrameworkElement
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target), typeof(BindingVm), typeof(CurveEditor),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Bind to the binding's SettingsVersion so outside edits redraw the curve.</summary>
    public static readonly DependencyProperty VersionProperty = DependencyProperty.Register(
        nameof(Version), typeof(int), typeof(CurveEditor),
        new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Small version for list rows: no axes, labels, handles or mouse editing.</summary>
    public static readonly DependencyProperty IsThumbnailProperty = DependencyProperty.Register(
        nameof(IsThumbnail), typeof(bool), typeof(CurveEditor),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public BindingVm? Target { get => (BindingVm?)GetValue(TargetProperty); set => SetValue(TargetProperty, value); }
    public int Version { get => (int)GetValue(VersionProperty); set => SetValue(VersionProperty, value); }
    public bool IsThumbnail { get => (bool)GetValue(IsThumbnailProperty); set => SetValue(IsThumbnailProperty, value); }

    private enum HandleKind { Deadzone, Sensitivity, Point }
    private readonly record struct Handle(HandleKind Kind, int Index, Point At);

    private const int MaxPoints = 12;
    private readonly List<Handle> _handles = new();
    private Handle? _drag;
    private Handle? _hover;
    private double? _liveIn, _liveOut;

    public CurveEditor()
    {
        Focusable = false;
        SnapsToDevicePixels = true;
    }

    /// <summary>Where the control is now (input -1..1) and what the engine sends (null = not known).</summary>
    public void SetLive(double? input, double? output)
    {
        static bool Same(double? a, double? b) => a is null ? b is null : b is not null && Math.Abs(a.Value - b.Value) < 0.002;
        if (Same(input, _liveIn) && Same(output, _liveOut)) return;
        _liveIn = input; _liveOut = output;
        InvalidateVisual();
    }

    // ------------------------------------------------------------------ geometry

    private AxisSettings? S => Target?.Model.Settings;
    private bool Trigger => Target?.ShowsTriggerRange == true;
    private bool FullRange => Target?.UsesFullRange == true;
    private double YMin => Trigger ? 0 : -1;
    private bool Editable => !IsThumbnail && S is { Half: AxisHalf.Full };

    private Rect Plot => IsThumbnail
        ? new Rect(1, 1, Math.Max(4, ActualWidth - 2), Math.Max(4, ActualHeight - 2))
        : new Rect(40, 8, Math.Max(10, ActualWidth - 40 - 10), Math.Max(10, ActualHeight - 8 - 30));

    private Point ToScreen(double x, double y)
    {
        var p = Plot;
        return new Point(p.Left + (x + 1) / 2 * p.Width, p.Bottom - (Math.Clamp(y, YMin, 1) - YMin) / (1 - YMin) * p.Height);
    }

    private (double X, double Y) FromScreen(Point pt)
    {
        var p = Plot;
        return (Math.Clamp((pt.X - p.Left) / p.Width * 2 - 1, -1, 1),
                Math.Clamp(YMin + (p.Bottom - pt.Y) / p.Height * (1 - YMin), YMin, 1));
    }

    /// <summary>What the binding outputs for input <paramref name="raw"/>, as shown on the graph.</summary>
    private double Out(double raw, AxisSettings s)
    {
        double v = AxisProcessor.DirectAxis(raw, s, FullRange, out _);
        return Trigger ? Math.Max(0, v) : Math.Clamp(v, -1, 1);
    }

    /// <summary>A post-deadzone curve value (0..1) as an output on the graph.</summary>
    private double CurveToOut(double y, AxisSettings s)
    {
        double adz = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        double v = adz + (1 - adz) * y;
        if (s.Invert) v = -v;
        if (FullRange) v = (v + 1) / 2;
        return Trigger ? Math.Max(0, v) : v;
    }

    /// <summary>The reverse of <see cref="CurveToOut"/>: an output on the graph → curve value 0..1.</summary>
    private double OutToCurve(double o, AxisSettings s)
    {
        double adz = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        double v = FullRange ? 2 * o - 1 : o;
        if (s.Invert) v = -v;
        return Math.Clamp((v - adz) / (1 - adz), 0, 1);
    }

    /// <summary>The negative half mirrors the positive one: a point there → the matching output on the positive side.</summary>
    private double Mirror(double x, double y) => x >= 0 ? y : FullRange ? 1 - y : -y;

    /// <summary>A pedal (whole axis → trigger) with a custom curve: the curve runs over the travel.</summary>
    private bool PedalMode => FullRange && S is { } s && AxisProcessor.HasCurve(s);

    /// <summary>Pedal travel 0..1 → the axis value.</summary>
    private static double FromTravel(double t, AxisSettings s) => s.Invert ? 1 - 2 * t : 2 * t - 1;

    private Point PointAt(CurvePoint c, AxisSettings s)
    {
        if (!PedalMode) return ToScreen(RawAt(c.X, s), CurveToOut(c.Y, s));
        double dz = Math.Clamp(s.Deadzone, 0, 0.95), adz = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        return ToScreen(FromTravel(dz + c.X * (1 - dz), s), adz + (1 - adz) * c.Y);
    }

    /// <summary>A graph position → curve point (x, y both 0..1), or null inside the deadzone.</summary>
    private (double X, double Y)? CurveAt(double x, double y, AxisSettings s)
    {
        double dz = Math.Clamp(s.Deadzone, 0, 0.95), adz = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        if (PedalMode)
        {
            double tr = AxisProcessor.Travel(x, s);
            if (tr <= dz) return null;
            return ((tr - dz) / (1 - dz), Math.Clamp((y - adz) / (1 - adz), 0, 1));
        }
        if (Math.Abs(x) <= dz) return null;
        return ((Math.Abs(x) - dz) / (1 - dz), OutToCurve(Mirror(x, y), s));
    }

    /// <summary>Starts a custom curve that gives the same response as now.</summary>
    private void StartCurve(AxisSettings s)
    {
        if (!FullRange) { s.Curve = CurvePresets.FromSensitivity(s); return; }
        // Pedal: sample the current response over the travel; deadzones are then part of the curve.
        var pts = new List<CurvePoint>();
        for (int i = 0; i <= 8; i++)
        {
            double tr = i / 8.0;
            pts.Add(new CurvePoint(tr, Math.Round(Math.Clamp(Out(FromTravel(tr, s), s), 0, 1), 3)));
        }
        s.Deadzone = 0;
        s.AntiDeadzone = 0;
        s.Curve = pts;
    }

    private static double RawAt(double x, AxisSettings s)
    {
        double dz = Math.Clamp(s.Deadzone, 0, 0.95);
        return dz + x * (1 - dz);
    }

    // ------------------------------------------------------------------ drawing

    private Brush Res(string key, Color fallback) => TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    protected override void OnRender(DrawingContext dc)
    {
        _handles.Clear();
        var p = Plot;
        var bg = Res("ControlFillColorDefaultBrush", Color.FromArgb(0x10, 0x80, 0x80, 0x80));
        var stroke = Res("ControlStrokeColorDefaultBrush", Color.FromArgb(0x30, 0x80, 0x80, 0x80));
        var faint = Res("TextFillColorTertiaryBrush", Colors.Gray);
        var text = Res("TextFillColorSecondaryBrush", Colors.Gray);
        var accent = Res("AccentFillColorDefaultBrush", Colors.DodgerBlue);
        var caution = Res("SystemFillColorCautionBrush", Colors.Orange);
        var strong = Res("TextFillColorPrimaryBrush", Colors.White);

        dc.DrawRoundedRectangle(bg, new Pen(stroke, 1), p, IsThumbnail ? 3 : 6, IsThumbnail ? 3 : 6);
        var s = S;
        if (s is null) return;

        var grid = new Pen(stroke, 1);
        if (!IsThumbnail)
        {
            for (int i = 1; i < 4; i++)
            {
                double x = p.Left + p.Width * i / 4, y = p.Top + p.Height * i / 4;
                dc.DrawLine(grid, new Point(x, p.Top), new Point(x, p.Bottom));
                dc.DrawLine(grid, new Point(p.Left, y), new Point(p.Right, y));
            }
        }

        // Deadzone band.
        double dz = Math.Clamp(s.Deadzone, 0, 0.95);
        if (dz > 0)
        {
            var band = caution.Clone(); band.Opacity = 0.18;
            var a = PedalMode ? ToScreen(FromTravel(0, s), 1) : ToScreen(-dz, 1);
            var b = PedalMode ? ToScreen(FromTravel(dz, s), YMin) : ToScreen(dz, YMin);
            dc.DrawRectangle(band, null, new Rect(a, b));
        }

        // Straight-through reference.
        var reference = new AxisSettings { TriggerFullRange = s.TriggerFullRange };
        var refPen = new Pen(faint, 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
        DrawCurve(dc, raw => Out(raw, reference), refPen, IsThumbnail ? 24 : 80);

        // The response itself.
        DrawCurve(dc, raw => Out(raw, s), new Pen(accent, IsThumbnail ? 1.6 : 2.5) { LineJoin = PenLineJoin.Round }, IsThumbnail ? 48 : 240);

        if (IsThumbnail) return;

        DrawLabels(dc, text);

        if (Editable)
        {
            // Deadzone grip on the bottom edge.
            double dzRaw = PedalMode ? FromTravel(dz, s) : dz;
            var dzTop = ToScreen(dzRaw, 1); var dzBottom = ToScreen(dzRaw, YMin);
            dc.DrawLine(new Pen(caution, 1) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) }, dzTop, dzBottom);
            var grip = new Point(dzBottom.X, p.Bottom);
            Add(dc, new Handle(HandleKind.Deadzone, 0, grip), caution, strong, square: true);

            if (AxisProcessor.HasCurve(s))
            {
                for (int i = 0; i < s.Curve!.Count; i++)
                {
                    var c = s.Curve[i];
                    Add(dc, new Handle(HandleKind.Point, i, PointAt(c, s)), accent, strong, square: false);
                }
            }
            else
            {
                double raw = RawAt(0.5, s);
                Add(dc, new Handle(HandleKind.Sensitivity, 0, ToScreen(raw, Out(raw, s))), accent, strong, square: false);
            }
        }

        // Live position.
        if (_liveIn is { } li)
        {
            double lo = _liveOut ?? Out(li, s);
            var at = ToScreen(li, lo);
            var guide = new Pen(strong, 1) { DashStyle = new DashStyle(new double[] { 1, 3 }, 0) };
            guide.Brush = guide.Brush.Clone(); guide.Brush.Opacity = 0.5;
            dc.DrawLine(guide, new Point(at.X, p.Bottom), at);
            dc.DrawLine(guide, new Point(p.Left, at.Y), at);
            dc.DrawEllipse(strong, new Pen(accent, 3), at, 6, 6);
            Text(dc, $"in {li * 100:+0;-0;0}%  →  out {lo * 100:+0;-0;0}%", new Point(p.Left + 6, p.Top + 4), strong, 12, bold: true);
        }
    }

    private void DrawCurve(DrawingContext dc, Func<double, double> f, Pen pen, int steps)
    {
        var geo = new StreamGeometry();
        using (var g = geo.Open())
        {
            for (int i = 0; i <= steps; i++)
            {
                double raw = -1 + 2.0 * i / steps;
                var pt = ToScreen(raw, f(raw));
                if (i == 0) g.BeginFigure(pt, false, false); else g.LineTo(pt, true, true);
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private void Add(DrawingContext dc, Handle h, Brush fill, Brush edge, bool square)
    {
        _handles.Add(h);
        bool hot = _drag is { } d ? d == h : _hover == h;
        double r = hot ? 7 : 5.5;
        var pen = new Pen(edge, 1.5);
        if (square) dc.DrawRoundedRectangle(fill, pen, new Rect(h.At.X - r, h.At.Y - r, 2 * r, 2 * r), 2, 2);
        else dc.DrawEllipse(fill, pen, h.At, r, r);
    }

    private void DrawLabels(DrawingContext dc, Brush brush)
    {
        var p = Plot;
        Text(dc, "-100%", new Point(p.Left, p.Bottom + 3), brush, 10);
        Text(dc, "0", new Point(p.Left + p.Width / 2 - 3, p.Bottom + 3), brush, 10);
        Text(dc, "+100%", new Point(p.Right - 30, p.Bottom + 3), brush, 10);
        Text(dc, "Input (how far you move it)", new Point(p.Left + p.Width / 2 - 70, p.Bottom + 15), brush, 10);
        Text(dc, "100%", new Point(4, p.Top - 2), brush, 10);
        Text(dc, Trigger ? "0%" : "0", new Point(Trigger ? 14 : 24, Trigger ? p.Bottom - 12 : p.Top + p.Height / 2 - 7), brush, 10);
        if (!Trigger) Text(dc, "-100%", new Point(2, p.Bottom - 12), brush, 10);
        Text(dc, "Output", new Point(2, p.Top + p.Height / 4 - 7), brush, 10);
    }

    private void Text(DrawingContext dc, string s, Point at, Brush brush, double size, bool bold = false)
    {
        var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(ft, at);
    }

    // ------------------------------------------------------------------ editing

    private Handle? HitTest(Point pt)
    {
        Handle? best = null; double bestD = 10;
        foreach (var h in _handles)
        {
            double d = (h.At - pt).Length;
            if (d < bestD) { best = h; bestD = d; }
        }
        return best;
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters p) =>
        IsThumbnail ? null : new PointHitTestResult(this, p.HitPoint); // the whole area takes the mouse

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!Editable || S is not { } s) return;
        var pt = e.GetPosition(this);
        var hit = HitTest(pt);
        if (hit is null)
        {
            if (!Plot.Contains(pt)) return;
            // Clicking the graph starts a custom curve (if needed) and adds a point there.
            var (x, y) = FromScreen(pt);
            if (CurveAt(x, y, s) is null) return;
            if (!AxisProcessor.HasCurve(s)) StartCurve(s);
            if (CurveAt(x, y, s) is not { } cp) return;
            var list = s.Curve!;
            if (list.Count >= MaxPoints || list.Any(c => Math.Abs(c.X - cp.X) < 0.04)) { Target!.ResponseEdited(); return; }
            int at = list.FindIndex(c => c.X > cp.X);
            if (at <= 0) return;
            list.Insert(at, new CurvePoint(Math.Round(cp.X, 3), Math.Round(cp.Y, 3)));
            hit = new Handle(HandleKind.Point, at, pt);
            Target!.ResponseEdited();
        }
        _drag = hit;
        CaptureMouse();
        e.Handled = true;
        InvalidateVisual();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = e.GetPosition(this);
        if (_drag is { } d && S is { } s && Target is { } t)
        {
            var (x, y) = FromScreen(pt);
            switch (d.Kind)
            {
                case HandleKind.Deadzone:
                    s.Deadzone = Math.Round(Math.Clamp(PedalMode ? AxisProcessor.Travel(x, s) : Math.Abs(x), 0, 0.9), 2);
                    break;
                case HandleKind.Sensitivity:
                    SetSensitivityFrom(Mirror(x, y), s);
                    break;
                case HandleKind.Point:
                {
                    var list = s.Curve!;
                    if (d.Index >= list.Count) break;
                    var c = list[d.Index];
                    var cp = CurveAt(x, y, s) ?? (0, c.Y);
                    if (d.Index > 0 && d.Index < list.Count - 1)
                        c.X = Math.Round(Math.Clamp(cp.X, list[d.Index - 1].X + 0.02, list[d.Index + 1].X - 0.02), 3);
                    c.Y = Math.Round(cp.Y, 3);
                    break;
                }
            }
            t.ResponseEdited();
            InvalidateVisual();
            return;
        }
        var hover = Editable ? HitTest(pt) : null;
        if (hover != _hover) { _hover = hover; InvalidateVisual(); }
        Cursor = hover is { Kind: HandleKind.Deadzone } ? Cursors.SizeWE
               : hover is { Kind: HandleKind.Sensitivity } ? Cursors.SizeNS
               : hover is not null ? Cursors.SizeAll
               : Editable && Plot.Contains(pt) ? Cursors.Cross : null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_drag is null) return;
        _drag = null;
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _drag = null;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover is not null) { _hover = null; InvalidateVisual(); }
    }

    /// <summary>Right-click a curve point (not the two ends) to remove it.</summary>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonUp(e);
        if (!Editable || S is not { } s || HitTest(e.GetPosition(this)) is not { Kind: HandleKind.Point } h) return;
        var list = s.Curve!;
        if (h.Index <= 0 || h.Index >= list.Count - 1) return;
        list.RemoveAt(h.Index);
        Target!.ResponseEdited();
        _hover = null;
        e.Handled = true;
        InvalidateVisual();
    }

    /// <summary>Sensitivity handle (at half travel past the deadzone) dragged to output <paramref name="o"/>.</summary>
    private void SetSensitivityFrom(double o, AxisSettings s)
    {
        double adz = Math.Clamp(s.AntiDeadzone, 0, 0.95);
        double v = FullRange ? 2 * o - 1 : o;
        if (s.Invert) v = -v;
        double mag = Math.Clamp(v, 0, 1);
        double u = adz + (1 - adz) * 0.5;
        if (s.NonLinearSensitivity)
        {
            double k = Math.Clamp((mag - u * u * u) / (u - u * u * u), 0, 1);
            s.Sensitivity = Math.Round(k * 100, 2);
        }
        else s.Sensitivity = Math.Round(Math.Clamp(mag / u, 0.05, 5), 2);
    }
}
