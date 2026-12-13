using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using UcrNext.Core;
using UcrNext.Devices;

namespace UcrNext.App;

/// <summary>
/// Controller health check: what UCR-Next and Windows know right now (read rate, USB errors,
/// disconnects), plus a guided test — leave everything alone, then move everything — that measures
/// each device's USB report rate, stick noise and drift, range and button chatter.
/// </summary>
public sealed class HealthWindow : Window
{
    private const double RestSeconds = 4, MoveSeconds = 30;

    private readonly MainViewModel _vm;
    private readonly AppServices _s;
    private readonly StackPanel _now = new();
    private readonly StackPanel _results = new();
    private readonly TextBlock _status = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _live = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly ProgressBar _progress = new() { Height = 6, Margin = new Thickness(0, 8, 0, 0), Maximum = 1, Visibility = Visibility.Collapsed };
    private readonly Button _start = new() { Content = "Start the test", MinWidth = 130 };
    private readonly Button _finish = new() { Content = "Finish", MinWidth = 90, Margin = new Thickness(6, 0, 0, 0), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _timer;
    private readonly IInputProvider[] _controllerProviders;
    private HealthRecorder? _rec;
    private DateTime _phaseStart;
    private List<HealthDevice> _lastResults = new();
    private List<HealthDevice> _lastNow = new();

    public HealthWindow(MainViewModel vm)
    {
        _vm = vm;
        _s = vm.Services;
        _controllerProviders = _s.Inputs.Providers
            .Where(p => p is not RawInputProvider and not KeyboardMouseHookProvider and not InterceptionProvider).ToArray();
        Theming.Prepare(this);
        Title = "Controller health check";
        Width = 720; Height = 780; MinWidth = 520; MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var stack = new StackPanel { Margin = new Thickness(18, 14, 18, 18) };
        stack.Children.Add(Heading("Right now"));
        stack.Children.Add(_now);
        var again = new Button { Content = "Check again", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0) };
        again.Click += (_, _) => RefreshNow();
        stack.Children.Add(again);

        stack.Children.Add(Heading("Test your controls"));
        stack.Children.Add(Faint("About 30 seconds. First leave everything alone for a moment; then move every stick, pedal, wheel, spinner " +
                                 "and trackball all the way, and press every button a few times. You get the USB report rate of each device, " +
                                 "jitter and drift at rest, the range each axis reaches and switches that double-press. Mapping keeps running meanwhile."));
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        _start.Click += (_, _) => StartTest();
        _finish.Click += (_, _) => FinishTest();
        buttons.Children.Add(_start);
        buttons.Children.Add(_finish);
        stack.Children.Add(buttons);
        var statusBox = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        statusBox.Children.Add(_status);
        statusBox.Children.Add(_progress);
        statusBox.Children.Add(_live);
        stack.Children.Add(statusBox);
        stack.Children.Add(_results);

        var copy = new Button { Content = "Copy report", MinWidth = 110, ToolTip = "Copy all results as text, e.g. to paste into a support request" };
        copy.Click += (_, _) => CopyReport();
        var close = new Button { Content = "Close", IsCancel = true, MinWidth = 90, Margin = new Thickness(6, 0, 0, 0) };
        close.Click += (_, _) => Close();
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 8, 18, 14) };
        bottom.Children.Add(copy);
        bottom.Children.Add(close);

        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;

        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal, (_, _) => Tick(), Dispatcher);
        Loaded += (_, _) => { RefreshNow(); _timer.Start(); };
        Closed += (_, _) => StopRecording();
    }

    // ---------- right now ----------

    private void RefreshNow()
    {
        var cards = new List<HealthDevice>();

        var engine = new HealthDevice { Name = "UCR-Next" };
        var (avg, longest, _) = _s.Runner.LoopStats;
        engine.Findings.Add(HealthChecks.EngineRate(avg, longest, _s.Runner.PeriodMs, _s.Runner.TimerMethod));
        cards.Add(engine);

        var usb = new HealthDevice { Name = "Windows: USB and game devices" };
        try
        {
            foreach (var p in DeviceProblems.Find())
                usb.Findings.Add(new HealthFinding(p.Code == 43 || p.Code == 10 ? HealthLevel.Problem : HealthLevel.Warning, $"{p.Name}: {p.Meaning}", p.Advice));
        }
        catch (Exception ex) { usb.Findings.Add(new HealthFinding(HealthLevel.Info, "Couldn't read Device Manager: " + ex.Message)); }
        if (usb.Findings.Count == 0) usb.Findings.Add(new HealthFinding(HealthLevel.Good, "Windows reports no problems with connected USB or game devices."));
        cards.Add(usb);

        var conn = new HealthDevice { Name = "Connections since UCR-Next started" };
        conn.Findings.AddRange(HealthChecks.Disconnects(_s.Runner.DeviceLog));
        if (conn.Findings.Count == 0)
            conn.Findings.Add(new HealthFinding(HealthLevel.Good,
                $"No controller has disconnected since UCR-Next started ({_s.Runner.DeviceLog.Started:t}). Leave UCR-Next running while you play and check again to catch dropouts."));
        cards.Add(conn);

        _lastNow = cards;
        _now.Children.Clear();
        foreach (var c in cards) _now.Children.Add(Card(c));
    }

    // ---------- guided test ----------

    private void StartTest()
    {
        StopRecording();
        _rec = new HealthRecorder();
        _rec.SetPhase(HealthRecorder.Phase.Rest);
        var rec = _rec;
        _s.Runner.AfterPoll = t =>
        {
            var values = new List<(InputRef, double)>();
            foreach (var p in _controllerProviders) values.AddRange(p.ReadAll());
            rec.Sample(t, values);
        };
        _s.RawInput.ReportSeen += OnReport;
        _s.RawInput.CountControllerReports = true;
        _phaseStart = DateTime.Now;
        _results.Children.Clear();
        _lastResults.Clear();
        _start.IsEnabled = false;
        _finish.Visibility = Visibility.Visible;
        _progress.Visibility = Visibility.Visible;
        _live.Text = "";
    }

    private void OnReport(RawInputProvider.Report r) => _rec?.Report(r.DeviceId, r.Name, r.Count, r.TimeMs);

    private int _ticks;

    private void Tick()
    {
        _ticks++;
        if (_rec is null)
        {
            // Keep the read rate current while the window is open (once a second).
            if (_lastNow.Count > 0 && _now.Children.Count > 0 && _ticks % 4 == 0)
            {
                var (avg, longest, _) = _s.Runner.LoopStats;
                _lastNow[0].Findings.Clear();
                _lastNow[0].Findings.Add(HealthChecks.EngineRate(avg, longest, _s.Runner.PeriodMs, _s.Runner.TimerMethod));
                _now.Children.RemoveAt(0);
                _now.Children.Insert(0, Card(_lastNow[0]));
            }
            return;
        }
        double secs = (DateTime.Now - _phaseStart).TotalSeconds;
        if (_rec.Current == HealthRecorder.Phase.Rest)
        {
            _status.Text = $"Don't touch anything… {Math.Ceiling(RestSeconds - secs):0}";
            _progress.Value = secs / RestSeconds;
            if (secs >= RestSeconds)
            {
                _rec.SetPhase(HealthRecorder.Phase.Move);
                _phaseStart = DateTime.Now;
            }
            return;
        }
        _status.Text = "Now move everything all the way and press every button a few times. Move mice, spinners and trackballs quickly " +
                       "(they only report while moving). Press Finish when you're done.";
        _progress.Value = secs / MoveSeconds;
        var rates = _rec.LiveRates().Where(r => r.Rate > 0).OrderBy(r => r.Name).ToList();
        _live.Text = rates.Count == 0
            ? "Waiting for movement…"
            : "Reports per second: " + string.Join(" · ", rates.Select(r => $"{r.Name} {r.Rate:0}"));
        if (secs >= MoveSeconds) FinishTest();
    }

    private void FinishTest()
    {
        if (_rec is null) return;
        var rec = _rec;
        StopRecording();
        var names = _s.Inputs.Devices.GroupBy(d => d.DeviceId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => _vm.Catalog.Alias(g.Key) ?? g.First().Name, StringComparer.OrdinalIgnoreCase);
        _lastResults = rec.Analyse(names);
        _status.Text = _lastResults.Count == 0 ? "No game controllers were found." : "Results";
        _live.Text = "Mice, spinners and trackballs only show a report rate; keyboards aren't tested. Devices that send nothing while untouched show no rate if they weren't moved.";
        _progress.Visibility = Visibility.Collapsed;
        foreach (var c in _lastResults) _results.Children.Add(Card(c));
    }

    private void StopRecording()
    {
        _s.Runner.AfterPoll = null;
        _s.RawInput.ReportSeen -= OnReport;
        _s.RawInput.CountControllerReports = false;
        _rec?.SetPhase(HealthRecorder.Phase.Idle);
        _rec = null;
        _start.IsEnabled = true;
        _start.Content = "Test again";
        _finish.Visibility = Visibility.Collapsed;
    }

    private void CopyReport()
    {
        var v = typeof(HealthWindow).Assembly.GetName().Version;
        string text = HealthChecks.Report(_lastNow.Concat(_lastResults), v is null ? "?" : $"{v.Major}.{v.Minor}.{v.Build}");
        try { Clipboard.SetText(text); _status.Text = "Report copied to the clipboard."; }
        catch (Exception ex) { _status.Text = "Couldn't copy: " + ex.Message; }
    }

    // ---------- drawing ----------

    private static TextBlock Heading(string text) => new() { Text = text, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };

    private static TextBlock Faint(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    private static string BrushKey(HealthLevel level) => level switch
    {
        HealthLevel.Good => "SystemFillColorSuccessBrush",
        HealthLevel.Warning => "SystemFillColorCautionBrush",
        HealthLevel.Problem => "SystemFillColorCriticalBrush",
        _ => "AccentFillColorDefaultBrush",
    };

    private static UIElement Card(HealthDevice d)
    {
        var border = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 8) };
        border.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        var stack = new StackPanel();
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(Dot(d.Level, 10));
        head.Children.Add(new TextBlock { Text = d.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        stack.Children.Add(head);
        if (d.Findings.Count == 0) stack.Children.Add(Faint("Nothing unusual found."));
        foreach (var f in d.Findings)
        {
            var line = new DockPanel { Margin = new Thickness(18, 6, 0, 0) };
            var dot = Dot(f.Level, 7);
            dot.Margin = new Thickness(0, 6, 8, 0);
            dot.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(dot, Dock.Left);
            line.Children.Add(dot);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = f.Text, TextWrapping = TextWrapping.Wrap });
            if (f.Advice.Length > 0) { var a = Faint(f.Advice); a.Margin = new Thickness(0, 2, 0, 0); text.Children.Add(a); }
            line.Children.Add(text);
            stack.Children.Add(line);
        }
        border.Child = stack;
        return border;
    }

    private static Ellipse Dot(HealthLevel level, double size)
    {
        var e = new Ellipse { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
        e.SetResourceReference(Shape.FillProperty, BrushKey(level));
        return e;
    }
}
