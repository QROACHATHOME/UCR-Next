using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using UcrNext.Core;
using TextBlock = System.Windows.Controls.TextBlock;

namespace UcrNext.App;

/// <summary>
/// Live view: what the active profiles are doing right now. The virtual controllers UCR-Next
/// creates (Xbox / DualShock 4 pictures with moving sticks and triggers, vJoy axis bars) and every
/// active binding as "input bar → output bar". A binding whose input moves smoothly but whose
/// output only jumps between two values is flagged as "on/off only" (an analog control that
/// became digital). The engine only records values while this window is open.
/// </summary>
public sealed class LiveWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _timer;
    private readonly TextBlock _header = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _subHeader = new() { Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _devices = new();
    private readonly StackPanel _rows = new();
    private readonly TextBlock _devicesEmpty;
    private string _rowsKey = "\0", _devicesKey = "\0";
    private readonly Dictionary<Guid, Row> _rowVisuals = new();
    private readonly List<Action<LiveSnapshot>> _deviceUpdaters = new();
    private readonly Dictionary<Guid, LevelTracker> _trackers = new();
    private readonly CheckBox _onlyMoving = new() { Content = "Only show bindings that moved", VerticalAlignment = VerticalAlignment.Center };

    public LiveWindow(MainViewModel vm)
    {
        _vm = vm;
        Theming.Prepare(this);
        Title = "Live view";
        Width = 1180;
        Height = 760;
        MinWidth = 640;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _subHeader.SetResourceReference(StyleProperty, "Muted");
        _devicesEmpty = new TextBlock
        {
            Text = "No virtual controller is plugged in right now. Xbox, DualShock 4 and vJoy outputs appear here while a profile uses them.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4),
        };
        _devicesEmpty.SetResourceReference(StyleProperty, "Muted");

        var reset = new Button { Content = "Reset the on/off checks", Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Forget the values seen so far, e.g. after changing a binding's settings." };
        reset.Click += (_, _) => { _trackers.Clear(); foreach (var r in _rowVisuals.Values) r.Reset(); };
        _onlyMoving.Click += (_, _) => _rowsKey = "\0";

        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        tools.Children.Add(_onlyMoving);
        tools.Children.Add(reset);
        DockPanel.SetDock(tools, Dock.Right);
        top.Children.Add(tools);
        top.Children.Add(new StackPanel { Children = { _header, _subHeader } });

        var devicesCard = Card(new StackPanel { Children = { Title2("Virtual controllers (what games see)"), _devicesEmpty, _devices } });
        var rowsCard = Card(new DockPanel
        {
            Children =
            {
                Docked(Title2("Active bindings: input → output"), Dock.Top),
                Docked(Hint("Move a stick, pedal or button: its bars follow. \"On/off only\" means the input moves smoothly but the output only jumps between two values."), Dock.Top),
                new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 6, 0, 0) },
            },
        });

        var grid = new Grid { Margin = new Thickness(14) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(devicesCard, 1);
        Grid.SetRow(rowsCard, 2);
        devicesCard.Margin = new Thickness(0, 0, 0, 10);
        grid.Children.Add(top);
        grid.Children.Add(devicesCard);
        grid.Children.Add(rowsCard);
        Content = grid;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (_, _) => Update(), Dispatcher);
        IsVisibleChanged += (_, _) => SetRunning(IsVisible);
        Closed += (_, _) => SetRunning(false);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private void SetRunning(bool on)
    {
        _vm.Services.Engine.SetLiveViewer(this, on);
        if (on) { _timer.Start(); Update(); }
        else _timer.Stop();
    }

    // ------------------------------------------------------------------ update

    private void Update()
    {
        LiveSnapshot snap;
        try { snap = _vm.Services.Engine.GetLiveSnapshot(); }
        catch { return; }

        if (!snap.MappingOn)
        {
            _header.Text = "Mapping is off";
            _subHeader.Text = "Turn mapping on (the switch in the main window) to see the bindings at work.";
        }
        else if (snap.ActiveProfiles.Count == 0)
        {
            _header.Text = "Mapping is on, but no profile is active";
            _subHeader.Text = "A profile is active when it is switched on and its program is in front (or it has no programs listed).";
        }
        else
        {
            _header.Text = (snap.ActiveProfiles.Count == 1 ? "Active profile: " : "Active profiles: ") + string.Join(", ", snap.ActiveProfiles);
            _subHeader.Text = KeysText(snap);
        }

        UpdateDevices(snap);
        UpdateRows(snap);
    }

    private static string KeysText(LiveSnapshot snap)
    {
        var parts = new List<string>();
        if (snap.KeysDown.Count > 0) parts.Add("Keys held: " + string.Join(", ", snap.KeysDown.Select(VirtualKeys.Name)));
        if (snap.MouseDown.Count > 0) parts.Add("Mouse buttons held: " + string.Join(", ", snap.MouseDown));
        return parts.Count == 0 ? "Keyboard and mouse output: nothing held." : string.Join("    ", parts);
    }

    private void UpdateDevices(LiveSnapshot snap)
    {
        string key = string.Join(",", snap.XboxPads.Keys.Order().Select(k => "x" + k)
            .Concat(snap.Ds4Pads.Keys.Order().Select(k => "d" + k))
            .Concat(snap.VJoy.Keys.Order().Select(k => "v" + k)));
        if (key != _devicesKey)
        {
            _devicesKey = key;
            _devices.Children.Clear();
            _deviceUpdaters.Clear();
            foreach (var k in snap.XboxPads.Keys.Order()) AddDevice(PadView.Create($"Xbox 360 pad {k + 1}", false, s => s.XboxPads.GetValueOrDefault(k)));
            foreach (var k in snap.Ds4Pads.Keys.Order()) AddDevice(PadView.Create($"DualShock 4 #{k + 1}", true, s => s.Ds4Pads.GetValueOrDefault(k)));
            foreach (var k in snap.VJoy.Keys.Order()) AddDevice(VJoyView(k));
            _devicesEmpty.Visibility = key.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        foreach (var u in _deviceUpdaters) u(snap);
    }

    private void AddDevice((FrameworkElement View, Action<LiveSnapshot> Update) d)
    {
        d.View.Margin = new Thickness(0, 6, 18, 6);
        _devices.Children.Add(d.View);
        _deviceUpdaters.Add(d.Update);
    }

    private void UpdateRows(LiveSnapshot snap)
    {
        foreach (var b in snap.Bindings)
        {
            if (!b.Valid) continue;
            if (!_trackers.TryGetValue(b.BindingId, out var t)) _trackers[b.BindingId] = t = new LevelTracker();
            t.Add(b.InputValue, b.OutputValue);
        }

        var shown = snap.Bindings.Where(b => b.Output is not null && b.Input is not null)
            .Where(b => !_onlyMoving.IsChecked.GetValueOrDefault() || (_trackers.TryGetValue(b.BindingId, out var t) && t.Moved))
            .ToList();
        string key = string.Join("|", shown.Select(b => b.BindingId));
        if (key != _rowsKey)
        {
            _rowsKey = key;
            _rows.Children.Clear();
            _rowVisuals.Clear();
            if (shown.Count == 0)
            {
                var none = new TextBlock { Text = snap.MappingOn ? "No active bindings to show." : "—", Margin = new Thickness(4, 8, 4, 8) };
                none.SetResourceReference(StyleProperty, "Muted");
                _rows.Children.Add(none);
            }
            foreach (var group in shown.GroupBy(b => b.Profile))
            {
                var head = new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(2, 10, 0, 4) };
                _rows.Children.Add(head);
                foreach (var b in group)
                {
                    var row = new Row(b);
                    _rowVisuals[b.BindingId] = row;
                    _rows.Children.Add(row.Root);
                }
            }
        }
        foreach (var b in shown)
            if (_rowVisuals.TryGetValue(b.BindingId, out var row))
                row.Update(b, _trackers.GetValueOrDefault(b.BindingId));
    }

    // ------------------------------------------------------------------ binding rows

    /// <summary>Remembers which value levels an input and its output have shown (20 steps each way).</summary>
    private sealed class LevelTracker
    {
        private readonly HashSet<int> _in = new(), _out = new();
        public void Add(double input, double output)
        {
            _in.Add((int)Math.Round(input * 20));
            _out.Add((int)Math.Round(output * 20));
        }
        public bool Moved => _in.Count > 1 || _out.Count > 1;
        /// <summary>The input went through many levels but the output only showed one or two.</summary>
        public bool OnOffOnly => _in.Count >= 8 && _out.Count <= 2;
        public bool LooksAnalog => _in.Count >= 8 && _out.Count >= 6;
    }

    private sealed class Row
    {
        public readonly Border Root;
        private readonly Meter _in, _out;
        private readonly TextBlock _badge = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        private readonly bool _analogPair;

        public Row(LiveBinding b)
        {
            _in = Meter.ForInput(b.Input!);
            _out = Meter.ForOutput(b.Output!);
            _analogPair = b.Input!.Kind is InputKind.Axis or InputKind.Trigger && b.Output!.Kind == OutputKind.Axis;

            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            foreach (var w in new[] { 190.0, 1, 26, 1, 140 })
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = w == 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(w) });
            var name = new TextBlock { Text = b.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = $"{b.Name} ({ModeName(b.Mode)})" };
            var arrow = new TextBlock { Text = "→", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            arrow.SetResourceReference(StyleProperty, "Muted");
            Place(grid, name, 0);
            Place(grid, Labelled(b.Input!.ToString(), _in.View), 1);
            Place(grid, arrow, 2);
            Place(grid, Labelled(OutputNames.Describe(b.Output!), _out.View), 3);
            Place(grid, _badge, 4);
            Root = new Border { Child = grid, Padding = new Thickness(4, 2, 4, 2) };
            Root.SetResourceReference(StyleProperty, "Row");
        }

        public void Reset() { _badge.Text = ""; _badge.ToolTip = null; }

        public void Update(LiveBinding b, LevelTracker? t)
        {
            Root.Opacity = b.Allowed ? 1 : 0.5;
            if (!b.Valid)
            {
                _in.Set(0, false, false);
                _out.Set(0, false, false);
                _badge.Text = "input not available";
                _badge.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
                _badge.ToolTip = "The device for this input isn't connected or can't be read.";
                return;
            }
            _in.Set(b.InputValue, b.InputValue >= 0.5, true);
            _out.Set(b.OutputValue, b.Pressed, true);
            if (!b.Allowed) { _badge.Text = "waiting for its state"; _badge.ClearValue(TextBlock.ForegroundProperty); _badge.ToolTip = "Its \"only while states\" conditions don't hold right now."; return; }
            if (_analogPair && t?.OnOffOnly == true)
            {
                _badge.Text = "⚠ on/off only";
                _badge.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorCautionBrush");
                _badge.ToolTip = "The input moved through many positions but the output only jumped between two values. " +
                                 "Check the binding's mode (Increment and button modes are not smooth), its sensitivity and deadzone.";
            }
            else if (_analogPair && t?.LooksAnalog == true)
            {
                _badge.Text = "✓ analog";
                _badge.SetResourceReference(TextBlock.ForegroundProperty, "SystemFillColorSuccessBrush");
                _badge.ToolTip = "The output follows the input smoothly.";
            }
            else { _badge.Text = ""; _badge.ToolTip = null; }
        }

        private static FrameworkElement Labelled(string text, FrameworkElement meter)
        {
            var label = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), ToolTip = text };
            label.SetResourceReference(StyleProperty, "Muted");
            var dp = new DockPanel();
            DockPanel.SetDock(meter, Dock.Left);
            dp.Children.Add(meter);
            dp.Children.Add(label);
            return dp;
        }

        private static void Place(Grid g, UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }
    }

    private static string ModeName(BindingMode m) => m == BindingMode.Direct ? "direct" : m.ToString();

    /// <summary>A small bar (axis: centred, trigger: filling from the left) or a lamp (buttons).</summary>
    private sealed class Meter
    {
        private enum Shape { Centered, Fill, Lamp }
        private const double W = 120, H = 12;
        public readonly FrameworkElement View;
        private readonly Shape _shape;
        private readonly Rectangle? _bar;
        private readonly Ellipse? _lamp;
        private readonly TextBlock? _value;

        private Meter(Shape shape)
        {
            _shape = shape;
            if (shape == Shape.Lamp)
            {
                _lamp = new Ellipse { Width = H, Height = H, StrokeThickness = 1 };
                _lamp.SetResourceReference(Shape_.StrokeProperty, "ControlStrokeColorDefaultBrush");
                var holder = new Grid { Width = W + 40, VerticalAlignment = VerticalAlignment.Center };
                _lamp.HorizontalAlignment = HorizontalAlignment.Left;
                holder.Children.Add(_lamp);
                View = holder;
                return;
            }
            var track = new Border { Width = W, Height = H, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1) };
            track.SetResourceReference(Border.BackgroundProperty, "ControlFillColorSecondaryBrush");
            track.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
            var canvas = new Canvas { Width = W, Height = H, ClipToBounds = true };
            _bar = new Rectangle { Height = H - 2 };
            _bar.SetResourceReference(Shape_.FillProperty, "AccentFillColorDefaultBrush");
            Canvas.SetTop(_bar, 0);
            canvas.Children.Add(_bar);
            if (shape == Shape.Centered)
            {
                var mid = new Rectangle { Width = 1, Height = H };
                mid.SetResourceReference(Shape_.FillProperty, "ControlStrokeColorDefaultBrush");
                Canvas.SetLeft(mid, W / 2);
                canvas.Children.Add(mid);
            }
            track.Child = canvas;
            _value = new TextBlock { Width = 40, FontSize = 11, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontFamily = new FontFamily("Consolas") };
            _value.SetResourceReference(StyleProperty, "Faint");
            View = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { track, _value } };
        }

        public static Meter ForInput(InputRef i) => new(i.Kind switch
        {
            InputKind.Button => Shape.Lamp,
            InputKind.Trigger => Shape.Fill,
            _ => Shape.Centered,
        });

        public static Meter ForOutput(OutputRef o) => new(o.Kind == OutputKind.Axis ? (o.IsTrigger ? Shape.Fill : Shape.Centered) : Shape.Lamp);

        public void Set(double v, bool pressed, bool valid)
        {
            if (_lamp is not null)
            {
                if (pressed && valid) _lamp.SetResourceReference(Shape_.FillProperty, "AccentFillColorDefaultBrush");
                else _lamp.SetResourceReference(Shape_.FillProperty, "ControlFillColorSecondaryBrush");
                return;
            }
            v = valid ? Math.Clamp(v, -1, 1) : 0;
            if (_shape == Shape.Fill)
            {
                v = Math.Clamp(v, 0, 1);
                Canvas.SetLeft(_bar!, 0);
                _bar!.Width = v * (W - 2);
                _value!.Text = valid ? $"{v * 100:0}%" : "";
            }
            else
            {
                double half = (W - 2) / 2;
                _bar!.Width = Math.Abs(v) * half;
                Canvas.SetLeft(_bar, v >= 0 ? half : half - _bar.Width);
                _value!.Text = valid ? $"{v * 100:+0;-0;0}%" : "";
            }
        }
    }

    // ------------------------------------------------------------------ vJoy

    private static (FrameworkElement, Action<LiveSnapshot>) VJoyView(int device)
    {
        var panel = new StackPanel { Width = 300 };
        panel.Children.Add(new TextBlock { Text = $"vJoy device {device}", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        var meters = new Meter[Enum.GetValues<VJoyAxis>().Length];
        string[] names = { "X", "Y", "Z", "Rx", "Ry", "Rz", "Slider 1", "Slider 2" };
        for (int a = 0; a < meters.Length; a++)
        {
            meters[a] = Meter.ForOutput(OutputRef.VJoy(device, (VJoyAxis)a));
            var label = new TextBlock { Text = names[a], Width = 60, VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(StyleProperty, "Muted");
            panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1), Children = { label, meters[a].View } });
        }
        var buttons = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        buttons.SetResourceReference(StyleProperty, "Muted");
        panel.Children.Add(buttons);
        return (panel, snap =>
        {
            if (!snap.VJoy.TryGetValue(device, out var st)) return;
            for (int a = 0; a < meters.Length; a++) meters[a].Set(st.Axes[a], false, true);
            var down = st.Buttons.Select((on, i) => (on, i)).Where(x => x.on).Select(x => (x.i + 1).ToString()).ToList();
            var pov = st.Pov.Select((on, i) => (on, i)).Where(x => x.on).Select(x => $"POV {x.i / 4 + 1} {"↑→↓←"[x.i % 4]}").ToList();
            buttons.Text = "Buttons: " + (down.Count == 0 ? "none" : string.Join(", ", down)) + (pov.Count > 0 ? "    " + string.Join(", ", pov) : "");
        });
    }

    // ------------------------------------------------------------------ helpers

    private static Border Card(UIElement child)
    {
        var b = new Border { Child = child, Padding = new Thickness(12) };
        b.SetResourceReference(StyleProperty, "Card");
        return b;
    }

    private static TextBlock Title2(string text)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(0, 0, 0, 2) };
        t.SetResourceReference(StyleProperty, "SectionTitle");
        return t;
    }

    private static TextBlock Hint(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(StyleProperty, "Faint");
        return t;
    }

    private static UIElement Docked(UIElement e, Dock d) { DockPanel.SetDock(e, d); return e; }
}

/// <summary>Alias so <c>Shape.FillProperty</c> doesn't clash with the meter's private Shape enum.</summary>
internal static class Shape_
{
    public static readonly DependencyProperty FillProperty = System.Windows.Shapes.Shape.FillProperty;
    public static readonly DependencyProperty StrokeProperty = System.Windows.Shapes.Shape.StrokeProperty;
}
