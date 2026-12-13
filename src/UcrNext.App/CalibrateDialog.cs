using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using UcrNext.Core;

namespace UcrNext.App;

/// <summary>
/// Calibrates analog parts of a panel control: you move it through its whole range, let go,
/// and press Done. Records the smallest and largest value seen and where it rests.
/// </summary>
public sealed class CalibrateDialog : Window
{
    private sealed class Row
    {
        public required PanelLink Link;
        public required InputRef Read;
        public double Min = double.MaxValue, Max = double.MinValue, Now;
        public required Rectangle Range, Marker;
        public required TextBlock Text;
    }

    private readonly List<Row> _rows = new();
    private readonly IInputSource _inputs;
    private readonly DispatcherTimer _timer;
    private const double BarWidth = 300;

    /// <param name="links">The parts to calibrate, with the input to read for each (slots already resolved).</param>
    public CalibrateDialog(string title, string instructions, IEnumerable<(string Name, PanelLink Link, InputRef Read)> links, IInputSource inputs)
    {
        _inputs = inputs;
        Theming.Prepare(this);
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var stack = new StackPanel { Margin = new Thickness(16), MinWidth = 420 };
        stack.Children.Add(new TextBlock { Text = instructions, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 0, 0, 12) });

        foreach (var (name, link, read) in links)
        {
            var track = new Border { Width = BarWidth, Height = 18, CornerRadius = new CornerRadius(4) };
            track.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
            var range = new Rectangle { Height = 18, HorizontalAlignment = HorizontalAlignment.Left, Width = 0, RadiusX = 4, RadiusY = 4 };
            range.SetResourceReference(Shape.FillProperty, "AccentFillColorDefaultBrush");
            range.Opacity = 0.45;
            var marker = new Rectangle { Width = 4, Height = 24, HorizontalAlignment = HorizontalAlignment.Left, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1 };
            var bar = new Grid { Width = BarWidth, Margin = new Thickness(0, 2, 0, 0) };
            bar.Children.Add(track);
            bar.Children.Add(range);
            bar.Children.Add(marker);
            var text = new TextBlock { FontSize = 12, Margin = new Thickness(0, 2, 0, 10) };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            stack.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold });
            stack.Children.Add(bar);
            stack.Children.Add(text);
            _rows.Add(new Row { Link = link, Read = read, Range = range, Marker = marker, Text = text });
        }

        var done = new Button { Content = "Done", IsDefault = true, MinWidth = 90 };
        done.Click += (_, _) => { Apply(); DialogResult = true; };
        var reset = new Button { Content = "Start over", MinWidth = 90, Margin = new Thickness(6, 0, 0, 0) };
        reset.Click += (_, _) => { foreach (var r in _rows) { r.Min = double.MaxValue; r.Max = double.MinValue; } };
        var skip = new Button { Content = "Skip", IsCancel = true, MinWidth = 90, Margin = new Thickness(6, 0, 0, 0), ToolTip = "Keep the control without calibration (it is drawn using the full range)" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(done);
        buttons.Children.Add(reset);
        buttons.Children.Add(skip);
        stack.Children.Add(buttons);
        Content = stack;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(20), DispatcherPriority.Render, (_, _) => Tick(), Dispatcher);
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private static double X(double v) => (Math.Clamp(v, -1, 1) + 1) / 2 * BarWidth;

    private void Tick()
    {
        foreach (var r in _rows)
        {
            if (!_inputs.TryRead(r.Read, out var v)) { r.Text.Text = "Can't read this input — is the device connected?"; continue; }
            r.Now = v;
            r.Min = Math.Min(r.Min, v);
            r.Max = Math.Max(r.Max, v);
            r.Range.Margin = new Thickness(X(r.Min), 0, 0, 0);
            r.Range.Width = Math.Max(0, X(r.Max) - X(r.Min));
            r.Marker.Margin = new Thickness(X(v) - 2, -3, 0, -3);
            double used = (r.Max - r.Min) / 2;
            r.Text.Text = $"now {v * 100:+0;-0;0}%   ·   range {r.Min * 100:+0;-0;0}% … {r.Max * 100:+0;-0;0}%   ({used:P0} of the full travel)";
        }
    }

    /// <summary>Stores what was seen; nothing changes for a part that didn't move.</summary>
    private void Apply()
    {
        foreach (var r in _rows)
        {
            if (r.Max - r.Min < 0.1) continue;
            r.Link.Min = Math.Round(r.Min, 4);
            r.Link.Max = Math.Round(r.Max, 4);
            r.Link.Rest = Math.Round(r.Now, 4);
        }
    }
}
