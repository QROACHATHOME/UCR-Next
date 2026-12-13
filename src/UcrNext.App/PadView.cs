using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using UcrNext.Core;
using TextBlock = System.Windows.Controls.TextBlock;

namespace UcrNext.App;

/// <summary>
/// A drawn game pad for the live view: sticks with a moving dot, trigger bars that fill,
/// buttons that light up. Used for the virtual Xbox 360 and DualShock 4 outputs.
/// </summary>
internal static class PadView
{
    private const double W = 320, H = 190;

    private sealed record Btn(int Index, string Label, double X, double Y, double Width = 22, double Height = 22, bool Round = true);

    // Positions on the 320 × 190 drawing (centre of each button).
    private static readonly Btn[] Xbox =
    {
        new((int)XboxButton.A, "A", 252, 92), new((int)XboxButton.B, "B", 276, 68),
        new((int)XboxButton.X, "X", 228, 68), new((int)XboxButton.Y, "Y", 252, 44),
        new((int)XboxButton.LeftShoulder, "LB", 72, 14, 58, 14, false), new((int)XboxButton.RightShoulder, "RB", 248, 14, 58, 14, false),
        new((int)XboxButton.Back, "Back", 134, 66, 30, 14, false), new((int)XboxButton.Start, "Start", 186, 66, 30, 14, false),
        new((int)XboxButton.Guide, "", 160, 40, 20, 20),
        new((int)XboxButton.DPadUp, "", 112, 108, 16, 16, false), new((int)XboxButton.DPadDown, "", 112, 140, 16, 16, false),
        new((int)XboxButton.DPadLeft, "", 96, 124, 16, 16, false), new((int)XboxButton.DPadRight, "", 128, 124, 16, 16, false),
    };

    private static readonly Btn[] Ds4 =
    {
        new((int)Ds4Button.Cross, "✕", 252, 92), new((int)Ds4Button.Circle, "○", 276, 68),
        new((int)Ds4Button.Square, "□", 228, 68), new((int)Ds4Button.Triangle, "△", 252, 44),
        new((int)Ds4Button.L1, "L1", 72, 14, 58, 14, false), new((int)Ds4Button.R1, "R1", 248, 14, 58, 14, false),
        new((int)Ds4Button.Share, "Share", 112, 50, 30, 14, false), new((int)Ds4Button.Options, "Opt", 208, 50, 30, 14, false),
        new((int)Ds4Button.PS, "", 160, 108, 18, 18), new((int)Ds4Button.Touchpad, "Touchpad", 160, 62, 64, 34, false),
        new((int)Ds4Button.DPadUp, "", 72, 50, 16, 16, false), new((int)Ds4Button.DPadDown, "", 72, 82, 16, 16, false),
        new((int)Ds4Button.DPadLeft, "", 56, 66, 16, 16, false), new((int)Ds4Button.DPadRight, "", 88, 66, 16, 16, false),
    };

    public static (FrameworkElement View, Action<LiveSnapshot> Update) Create(string title, bool ds4, Func<LiveSnapshot, PadState?> pick)
    {
        var canvas = new Canvas { Width = W, Height = H };

        var body = new Rectangle { Width = W - 40, Height = H - 50, RadiusX = 40, RadiusY = 40, StrokeThickness = 1 };
        body.SetResourceReference(Shape.FillProperty, "ControlFillColorSecondaryBrush");
        body.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
        Canvas.SetLeft(body, 20); Canvas.SetTop(body, 26);
        canvas.Children.Add(body);

        // Sticks: Xbox left stick up-left, DS4 both low.
        var left = Stick(canvas, ds4 ? 116 : 72, ds4 ? 140 : 68, ds4 ? "L3" : "LS");
        var right = Stick(canvas, ds4 ? 204 : 204, ds4 ? 140 : 132, ds4 ? "R3" : "RS");
        int leftClick = ds4 ? (int)Ds4Button.L3 : (int)XboxButton.LeftThumb;
        int rightClick = ds4 ? (int)Ds4Button.R3 : (int)XboxButton.RightThumb;

        // Triggers: vertical bars at the far left and right.
        var lt = Trigger(canvas, 2, ds4 ? "L2" : "LT");
        var rt = Trigger(canvas, W - 14, ds4 ? "R2" : "RT");

        var buttons = new List<(Btn Spec, Shape Shape)>();
        foreach (var spec in ds4 ? Ds4 : Xbox)
        {
            Shape s = spec.Round
                ? new Ellipse { Width = spec.Width, Height = spec.Height, StrokeThickness = 1 }
                : new Rectangle { Width = spec.Width, Height = spec.Height, RadiusX = 4, RadiusY = 4, StrokeThickness = 1 };
            s.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
            Canvas.SetLeft(s, spec.X - spec.Width / 2); Canvas.SetTop(s, spec.Y - spec.Height / 2);
            canvas.Children.Add(s);
            if (spec.Label.Length > 0)
            {
                var t = new TextBlock { Text = spec.Label, FontSize = 10, Width = spec.Width + 20, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
                Canvas.SetLeft(t, spec.X - spec.Width / 2 - 10); Canvas.SetTop(t, spec.Y - 7);
                canvas.Children.Add(t);
            }
            buttons.Add((spec, s));
        }

        var header = new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var view = new StackPanel { Children = { header, canvas } };

        return (view, snap =>
        {
            var st = pick(snap);
            if (st is null) return;
            left(st.Axes[(int)XboxAxis.LeftX], st.Axes[(int)XboxAxis.LeftY], On(st, leftClick));
            right(st.Axes[(int)XboxAxis.RightX], st.Axes[(int)XboxAxis.RightY], On(st, rightClick));
            lt(st.Axes[(int)XboxAxis.LeftTrigger]);
            rt(st.Axes[(int)XboxAxis.RightTrigger]);
            foreach (var (spec, shape) in buttons)
                shape.SetResourceReference(Shape.FillProperty, On(st, spec.Index) ? "AccentFillColorDefaultBrush" : "ControlFillColorDefaultBrush");
        });
    }

    private static bool On(PadState st, int i) => i >= 0 && i < st.Buttons.Length && st.Buttons[i];

    /// <summary>A stick: a ring with a dot at the deflection (up = positive). Returns its updater.</summary>
    private static Action<double, double, bool> Stick(Canvas c, double cx, double cy, string label)
    {
        const double R = 24, Dot = 12;
        var ring = new Ellipse { Width = R * 2, Height = R * 2, StrokeThickness = 2 };
        ring.SetResourceReference(Shape.FillProperty, "ControlFillColorDefaultBrush");
        ring.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
        Canvas.SetLeft(ring, cx - R); Canvas.SetTop(ring, cy - R);
        var dot = new Ellipse { Width = Dot, Height = Dot };
        dot.SetResourceReference(Shape.FillProperty, "AccentFillColorDefaultBrush");
        var text = new TextBlock { Text = label, FontSize = 9, Opacity = 0.7, IsHitTestVisible = false };
        Canvas.SetLeft(text, cx - R); Canvas.SetTop(text, cy + R - 2);
        c.Children.Add(ring); c.Children.Add(dot); c.Children.Add(text);
        return (x, y, pressed) =>
        {
            x = Math.Clamp(x, -1, 1); y = Math.Clamp(y, -1, 1);
            Canvas.SetLeft(dot, cx + x * (R - Dot / 2) - Dot / 2);
            Canvas.SetTop(dot, cy - y * (R - Dot / 2) - Dot / 2);
            ring.SetResourceReference(Shape.StrokeProperty, pressed ? "AccentFillColorDefaultBrush" : "ControlStrokeColorDefaultBrush");
        };
    }

    /// <summary>A trigger: a vertical bar that fills from the bottom (0..1). Returns its updater.</summary>
    private static Action<double> Trigger(Canvas c, double x, string label)
    {
        const double Top = 30, Height = 110, Width = 12;
        var track = new Rectangle { Width = Width, Height = Height, RadiusX = 3, RadiusY = 3, StrokeThickness = 1 };
        track.SetResourceReference(Shape.FillProperty, "ControlFillColorDefaultBrush");
        track.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
        Canvas.SetLeft(track, x); Canvas.SetTop(track, Top);
        var fill = new Rectangle { Width = Width - 2, RadiusX = 2, RadiusY = 2 };
        fill.SetResourceReference(Shape.FillProperty, "AccentFillColorDefaultBrush");
        Canvas.SetLeft(fill, x + 1);
        var text = new TextBlock { Text = label, FontSize = 9, Width = 24, TextAlignment = TextAlignment.Center, IsHitTestVisible = false };
        Canvas.SetLeft(text, x + Width / 2 - 12); Canvas.SetTop(text, Top + Height + 2);
        var pct = new TextBlock { FontSize = 9, Width = 30, TextAlignment = TextAlignment.Center, Opacity = 0.7, IsHitTestVisible = false };
        Canvas.SetLeft(pct, x + Width / 2 - 15); Canvas.SetTop(pct, Top + Height + 14);
        c.Children.Add(track); c.Children.Add(fill); c.Children.Add(text); c.Children.Add(pct);
        return v =>
        {
            v = Math.Clamp(v, 0, 1);
            fill.Height = v * (Height - 2);
            Canvas.SetTop(fill, Top + 1 + (Height - 2) * (1 - v));
            pct.Text = $"{v * 100:0}%";
        };
    }
}
