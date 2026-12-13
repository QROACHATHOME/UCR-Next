using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using UcrNext.Core;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace UcrNext.App;

/// <summary>
/// The arcade control panel as it really looks: a photo with the controls placed on it (or imported
/// from LED-Next). Each control is linked to the input it produces by pressing it, and lights up
/// on screen while it is pressed. Saved at once to %APPDATA%\UCR-Next\panel.json.
/// </summary>
public sealed class PanelWindow : Window
{
    private static readonly Brush[] PlayerBrushes =
    {
        new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80)), // shared
        new SolidColorBrush(Color.FromRgb(0xDC, 0x45, 0x45)),
        new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
        new SolidColorBrush(Color.FromRgb(0x22, 0xA0, 0x4B)),
        new SolidColorBrush(Color.FromRgb(0xE0, 0xB0, 0x20)),
    };
    private static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
    private static readonly Brush WarnBrush = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));

    private sealed class Visual
    {
        public required PanelControl Model;
        public required Grid Root;
        public required Shape Body;
        public required Shape Ring;
        public required Border Caption;
        public required TextBlock CaptionText;
        public required TextBlock IdText;
        public required Rectangle ResizeGrip;
        /// <summary>Stick ball / analog stick knob, moved to show where the stick is.</summary>
        public Ellipse? Knob;
        public TranslateTransform? KnobMove;
        /// <summary>Pedal: fills up as it is pressed.</summary>
        public Rectangle? Level;
        /// <summary>Wheel: the spoke turns with it.</summary>
        public RotateTransform? Spin;
        public long ActiveUntil;
        public (double X, double Y, double Z) Shown = (double.NaN, double.NaN, double.NaN);
    }

    private readonly MainViewModel _vm;
    private readonly string _path, _images;
    private PanelLayout _layout;
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly Image _photo = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly Dictionary<PanelControl, Visual> _visuals = new();
    private readonly StackPanel _props = new();
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _empty;
    private readonly Slider _opacity = new() { Minimum = 0, Maximum = 1, Width = 140, VerticalAlignment = VerticalAlignment.Center };
    private readonly Stack<string> _undo = new(), _redo = new();
    private readonly DispatcherTimer _live;
    private PanelControl? _selected;
    private string? _clipboard;
    private Point _dragStart;
    private (double X, double Y) _dragOrigin;
    private bool _dragging, _dragMoved, _resizing;
    private double _resizeOrigin;
    private readonly ComboBox _profileBox = new() { MinWidth = 220, DisplayMemberPath = "Name", VerticalAlignment = VerticalAlignment.Center };
    private ProfileVm? _profile;
    private bool _captionsPending;
    private Binding? _openAfterBuild;

    public PanelWindow(MainViewModel vm)
    {
        _vm = vm;
        var folder = PanelLayout.FolderFor(vm.Services.Store.Directory);
        _path = PanelLayout.PathIn(folder);
        _images = PanelLayout.ImagesIn(folder);
        _layout = PanelLayout.Load(_path);
        Theming.Prepare(this);
        Title = "Control layout";
        Width = 1280;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---- toolbar
        var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        Button Tool(string text, string tip, Action click)
        {
            var b = new Button { Content = text, ToolTip = tip, Margin = new Thickness(0, 0, 6, 4) };
            b.Click += (_, _) => click();
            bar.Children.Add(b);
            return b;
        }
        var profileRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 4) };
        profileRow.Children.Add(new TextBlock { Text = "Profile", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        profileRow.Children.Add(_profileBox);
        profileRow.ToolTip = "The profile shown on the panel: each control is labelled with what it outputs in this profile";
        bar.Children.Add(profileRow);
        _profileBox.ItemsSource = vm.Profiles;
        _profileBox.SelectionChanged += (_, _) =>
        {
            if (_profileBox.SelectedItem is ProfileVm p && !ReferenceEquals(p, _vm.Selected)) _vm.Selected = p;
            Watch(_profileBox.SelectedItem as ProfileVm);
        };
        var start = Tool("Start from…", "Replace the layout with a ready-made one: a game controller, arcade panels, a racing or flight cabinet", () => { });
        start.Click += (_, _) => ShowMenu(start, PanelTemplates.All.Select(tp => (tp.Name, tp.Description, (Action)(() => UseTemplate(tp)))));
        Tool("Import from LED-Next…", "Read the layout (positions, names, photo) from LED-Next's cabinet.json. Links you made here are kept for controls with the same id.", ImportLedNext);
        var add = Tool("Add ▾", "Add a control of any kind", () => { });
        add.Click += (_, _) => ShowMenu(add, AddChoices.Select(ch => (ch.Name, ch.Tip, (Action)(() => AddKind(ch.Kind, ch.Ways)))));
        Tool("Duplicate", "Ctrl+D", Duplicate);
        Tool("Delete", "Delete key", Delete);
        Tool("Link all…", "Go through every control that isn't linked yet: press each one on the real panel", LinkAll);
        Tool("Set photo…", "A photo of your control panel taken straight on; drag the controls onto it", SetPhoto);
        Tool("Remove photo", "", RemovePhoto);
        var opacityBox = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 4) };
        opacityBox.Children.Add(new TextBlock { Text = "Photo opacity", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        opacityBox.Children.Add(_opacity);
        bar.Children.Add(opacityBox);
        _opacity.ValueChanged += (_, e) =>
        {
            if (Math.Abs(e.NewValue - _layout.BackgroundOpacity) < 0.001) return;
            Checkpoint();
            _layout.BackgroundOpacity = e.NewValue;
            _photo.Opacity = e.NewValue;
            Save();
        };

        // ---- panel
        _canvas.Background = Brushes.Transparent;
        _canvas.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _canvas) Select(null); };
        _canvas.MouseMove += OnDragMove;
        _canvas.MouseLeftButtonUp += OnDragEnd;
        var board = new Border { CornerRadius = new CornerRadius(8), Child = _canvas };
        board.SetResourceReference(Border.BackgroundProperty, "ControlFillColorDefaultBrush");
        _empty = new TextBlock
        {
            Text = "No layout yet. Use “Start from…” for a game controller or a typical cabinet, “Import from LED-Next…” to bring in your panel, or “Add” to place controls yourself.",
            TextWrapping = TextWrapping.Wrap, FontSize = 15, MaxWidth = 520,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var stage = new Grid();
        stage.Children.Add(new Viewbox { Child = board, Stretch = Stretch.Uniform });
        stage.Children.Add(_empty);

        var hint = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
            Text = "Each control is labelled with what it outputs in the profile picked above. Select a control to change or add its binding; double-click opens the binding's settings (Ctrl+S saves). " +
                   "Drag controls to move them, or use the arrow keys (Shift = 10×); Tab selects the next control, Esc none. Ctrl+C / Ctrl+V copy, Ctrl+Z / Ctrl+Y undo the layout. " +
                   "Drag the small square on a selected control to resize it. A dashed orange ring means the control isn't linked to an input yet. " +
                   "Buttons light up white while you press them; sticks, pedals and wheels move with the real ones.",
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");

        var left = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(hint, Dock.Bottom);
        left.Children.Add(bar);
        left.Children.Add(hint);
        left.Children.Add(stage);

        // ---- properties
        var side = new ScrollViewer { Width = 320, Margin = new Thickness(14, 0, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _props };
        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(side, Dock.Right);
        root.Children.Add(side);
        root.Children.Add(left);
        Content = root;

        PreviewKeyDown += OnKey;
        _live = new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Background, (_, _) => LiveTick(), Dispatcher);
        _vm.PropertyChanged += OnMainChanged;
        Activated += (_, _) => RefreshCaptions();
        Closed += (_, _) => { _live.Stop(); _vm.PropertyChanged -= OnMainChanged; Watch(null); };

        Rebuild();
        _profileBox.SelectedItem = _vm.Selected; // also builds the properties
        if (_profile is null) Select(null);
        _live.Start();
    }

    // ------------------------------------------------------------------ drawing

    private void Rebuild()
    {
        _canvas.Width = _layout.Width;
        _canvas.Height = _layout.Height;
        _canvas.Children.Clear();
        _visuals.Clear();
        _photo.Width = _layout.Width;
        _photo.Height = _layout.Height;
        _photo.Opacity = _layout.BackgroundOpacity;
        _photo.Source = LoadPhoto();
        _opacity.Value = _layout.BackgroundOpacity;
        _canvas.Children.Add(_photo);
        foreach (var c in _layout.Controls) _canvas.Children.Add(MakeVisual(c).Root);
        _empty.Visibility = _layout.Controls.Count == 0 && _photo.Source is null ? Visibility.Visible : Visibility.Collapsed;
        if (_selected is not null && !_layout.Controls.Contains(_selected)) _selected = null;
        foreach (var v in _visuals.Values) Paint(v);
        RefreshCaptions();
    }

    private ImageSource? LoadPhoto()
    {
        if (_layout.BackgroundImage is not { Length: > 0 } file) return null;
        var path = System.IO.Path.Combine(_images, file);
        if (!File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad; // don't keep the file locked
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            return bmp;
        }
        catch { return null; }
    }

    private Visual MakeVisual(PanelControl c)
    {
        var (w, h) = PanelControl.DrawnSize(c.Kind, c.Size);
        double size = Math.Min(w, h);
        Shape body, ring;
        if (c.Kind == PanelControlKind.Pedal)
        {
            body = new Rectangle { StrokeThickness = 2, RadiusX = 10, RadiusY = 10 };
            ring = new Rectangle { StrokeThickness = 3, Margin = new Thickness(-5), RadiusX = 14, RadiusY = 14, IsHitTestVisible = false };
        }
        else
        {
            body = new Ellipse { StrokeThickness = c.Kind == PanelControlKind.Wheel ? Math.Max(6, size * 0.09) : 2 };
            ring = new Ellipse { StrokeThickness = 3, Margin = new Thickness(-5), IsHitTestVisible = false };
        }
        string glyph = c.Kind switch
        {
            PanelControlKind.Spinner => "⟳",
            PanelControlKind.Trackball => "◉",
            _ => "",
        };
        bool hasKnob = c.Kind is PanelControlKind.Joystick or PanelControlKind.AnalogStick;
        var label = new TextBlock
        {
            Text = c.Kind == PanelControlKind.Coin ? "" : c.Label.Length > 0 ? c.Label : glyph.Length > 0 ? glyph
                 : hasKnob || c.Kind is PanelControlKind.Wheel or PanelControlKind.Pedal ? "" : c.Kind.ToString().ToUpperInvariant(),
            Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = Math.Clamp(size * 0.3, 11, 40),
            HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false,
            VerticalAlignment = c.Kind == PanelControlKind.Pedal ? VerticalAlignment.Top : hasKnob ? VerticalAlignment.Top : VerticalAlignment.Center,
            Margin = c.Kind == PanelControlKind.Pedal ? new Thickness(0, 6, 0, 0) : hasKnob ? new Thickness(0, -size * 0.02, 0, 0) : new Thickness(0),
        };
        if (hasKnob) label.FontSize = Math.Clamp(size * 0.14, 10, 26);
        var id = new TextBlock
        {
            Text = c.Id, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(-40, 0, -40, -16), TextAlignment = TextAlignment.Center, IsHitTestVisible = false,
        };
        id.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        // What the control outputs in the shown profile, under it in place of the id.
        var captionText = new TextBlock { Foreground = Brushes.White, FontSize = 20, FontWeight = FontWeights.SemiBold };
        var caption = new Border
        {
            Child = captionText, Background = CaptionBrush, CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 1, 7, 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(-120, 0, -120, -22), Visibility = Visibility.Collapsed,
        };
        var grip = new Rectangle
        {
            Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -12, -12), Cursor = Cursors.SizeNWSE, Fill = Brushes.White, StrokeThickness = 1.5,
            Visibility = Visibility.Collapsed, ToolTip = "Drag to resize",
        };
        grip.SetResourceReference(Shape.StrokeProperty, "AccentFillColorDefaultBrush");
        var grid = new Grid { Width = w, Height = h, Cursor = Cursors.Hand, ToolTip = c.Id };
        grid.Children.Add(ring);
        grid.Children.Add(body);
        var v = new Visual { Model = c, Root = grid, Body = body, Ring = ring, Caption = caption, CaptionText = captionText, IdText = id, ResizeGrip = grip };

        if (c.Kind == PanelControlKind.Pedal)
        {
            v.Level = new Rectangle
            {
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(5), Height = 0, RadiusX = 6, RadiusY = 6,
                Fill = new SolidColorBrush(Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF)), IsHitTestVisible = false,
            };
            grid.Children.Add(v.Level);
            // tread lines
            for (int i = 1; i <= 4; i++)
                grid.Children.Add(new Rectangle
                {
                    Height = 2, Margin = new Thickness(w * 0.2, 0, w * 0.2, 0), VerticalAlignment = VerticalAlignment.Top,
                    RenderTransform = new TranslateTransform(0, h * (0.25 + i * 0.13)), Fill = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)), IsHitTestVisible = false,
                });
        }
        else if (c.Kind == PanelControlKind.Wheel)
        {
            v.Spin = new RotateTransform(0);
            var spokes = new Grid { IsHitTestVisible = false, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = v.Spin };
            spokes.Children.Add(new Rectangle { Width = size * 0.08, Height = size / 2, VerticalAlignment = VerticalAlignment.Top, Fill = Brushes.White, RadiusX = 3, RadiusY = 3 });
            spokes.Children.Add(new Rectangle { Height = size * 0.06, Margin = new Thickness(size * 0.05, 0, size * 0.05, 0), VerticalAlignment = VerticalAlignment.Center, Fill = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)) });
            spokes.Children.Add(new Ellipse { Width = size * 0.22, Height = size * 0.22, Fill = new SolidColorBrush(Color.FromArgb(0xC0, 0x20, 0x20, 0x24)) });
            grid.Children.Add(spokes);
        }
        else if (hasKnob)
        {
            // The gate: 4 or 8 marks for a digital stick, a ring for an analog one.
            if (c.Kind == PanelControlKind.Joystick)
            {
                int n = c.Ways == 4 ? 4 : 8;
                for (int i = 0; i < n; i++)
                {
                    double ang = i * 2 * Math.PI / n;
                    grid.Children.Add(new Ellipse
                    {
                        Width = size * 0.07, Height = size * 0.07, IsHitTestVisible = false,
                        Fill = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)),
                        RenderTransform = new TranslateTransform(Math.Sin(ang) * size * 0.38, -Math.Cos(ang) * size * 0.38),
                    });
                }
            }
            else
                grid.Children.Add(new Ellipse { Margin = new Thickness(size * 0.12), Stroke = new SolidColorBrush(Color.FromArgb(0x90, 0, 0, 0)), StrokeThickness = 2, IsHitTestVisible = false });
            v.KnobMove = new TranslateTransform();
            v.Knob = new Ellipse
            {
                Width = size * (c.Kind == PanelControlKind.Joystick ? 0.38 : 0.34), Height = size * (c.Kind == PanelControlKind.Joystick ? 0.38 : 0.34),
                Fill = new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1C)), Stroke = Brushes.White, StrokeThickness = 2,
                RenderTransform = v.KnobMove, IsHitTestVisible = false,
            };
            grid.Children.Add(v.Knob);
        }

        grid.Children.Add(label);
        grid.Children.Add(id);
        grid.Children.Add(caption);
        grid.Children.Add(grip);
        Canvas.SetLeft(grid, c.X - w / 2);
        Canvas.SetTop(grid, c.Y - h / 2);
        _visuals[c] = v;
        grid.MouseLeftButtonDown += (_, e) => OnDragStart(c, e);
        grid.MouseRightButtonUp += (_, e) => { Select(c); e.Handled = true; };
        grip.MouseLeftButtonDown += (_, e) => OnResizeStart(c, e);
        return v;
    }

    private static readonly Brush CaptionBrush = new SolidColorBrush(Color.FromArgb(0xD8, 0x10, 0x10, 0x14));

    private void Paint(Visual v)
    {
        var c = v.Model;
        bool active = Environment.TickCount64 < v.ActiveUntil;
        var player = PlayerBrushes[Math.Clamp(c.Player, 0, 4)];
        if (c.Kind == PanelControlKind.Wheel)
        {
            v.Body.Fill = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
            v.Body.Stroke = active ? ActiveBrush : player;
        }
        else if (v.Knob is not null)
        {
            // Sticks: the base keeps its colour, the knob lights up (an analog stick's button, or any direction).
            v.Body.Fill = player;
            v.Body.Stroke = Brushes.Black;
            v.Knob.Fill = active ? ActiveBrush : new SolidColorBrush(Color.FromRgb(0x18, 0x18, 0x1C));
        }
        else
        {
            v.Body.Fill = active && c.Kind != PanelControlKind.Pedal ? ActiveBrush : player;
            v.Body.Stroke = active ? (c.Kind == PanelControlKind.Pedal ? ActiveBrush : player) : Brushes.Black;
        }
        v.ResizeGrip.Visibility = ReferenceEquals(c, _selected) ? Visibility.Visible : Visibility.Collapsed;
        if (ReferenceEquals(c, _selected))
        {
            v.Ring.SetResourceReference(Shape.StrokeProperty, "AccentFillColorDefaultBrush");
            v.Ring.StrokeDashArray = null;
            v.Ring.Visibility = Visibility.Visible;
        }
        else if (!c.IsLinked)
        {
            v.Ring.Stroke = WarnBrush;
            v.Ring.StrokeDashArray = new DoubleCollection { 2, 2 };
            v.Ring.Visibility = Visibility.Visible;
        }
        else v.Ring.Visibility = Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ selection and properties

    private void Select(PanelControl? c)
    {
        _selected = c;
        foreach (var v in _visuals.Values) Paint(v);
        BuildProperties();
        Focus();
    }

    private void BuildProperties()
    {
        _props.Children.Clear();
        TextBlock Head(string t) { var h = new TextBlock { Text = t, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 12, 0, 4) }; _props.Children.Add(h); return h; }

        int linked = _layout.Controls.Count(x => x.IsLinked);
        var summary = new TextBlock { Text = $"{_layout.Controls.Count} controls · {linked} linked", FontSize = 15, FontWeight = FontWeights.SemiBold };
        _props.Children.Add(summary);
        _props.Children.Add(_status);

        var c = _selected;
        if (c is null)
        {
            var t = new TextBlock { Text = "Click a control to edit it, link it to the input it produces, and see or change what it does in the profile picked above.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            _props.Children.Add(t);
            return;
        }

        Head("Id (the same as in LED-Next)");
        var id = new TextBox { Text = c.Id };
        id.LostFocus += (_, _) =>
        {
            var v = id.Text.Trim();
            if (v.Length == 0 || v == c.Id) { id.Text = c.Id; return; }
            if (_layout.Find(v) is not null) { _status.Text = $"Another control is already called {v}."; id.Text = c.Id; return; }
            Edit(() => c.Id = v);
        };
        _props.Children.Add(id);

        Head("Label");
        var label = new TextBox { Text = c.Label };
        label.LostFocus += (_, _) => { if (label.Text != c.Label) Edit(() => c.Label = label.Text); };
        _props.Children.Add(label);

        Head("Player (0 = shared)");
        var player = new ComboBox { ItemsSource = new[] { 0, 1, 2, 3, 4 }, SelectedItem = Math.Clamp(c.Player, 0, 4) };
        player.SelectionChanged += (_, _) => { if (player.SelectedItem is int p && p != c.Player) Edit(() => c.Player = p); };
        _props.Children.Add(player);

        Head("Kind");
        var kind = new ComboBox { ItemsSource = Enum.GetValues<PanelControlKind>(), SelectedItem = c.Kind };
        kind.SelectionChanged += (_, _) =>
        {
            if (kind.SelectedItem is not PanelControlKind k || k == c.Kind) return;
            Edit(() => { c.Kind = k; c.Links.RemoveAll(l => !PanelControl.PartsOf(k).Contains(l.Part)); });
            BuildProperties();
        };
        _props.Children.Add(kind);

        if (c.Kind == PanelControlKind.Joystick)
        {
            Head("Gate");
            var ways = new ComboBox { ItemsSource = new[] { "8-way", "4-way" }, SelectedIndex = c.Ways == 4 ? 1 : 0 };
            ways.SelectionChanged += (_, _) => { int w = ways.SelectedIndex == 1 ? 4 : 8; if (w != c.Ways) Edit(() => c.Ways = w); };
            _props.Children.Add(ways);
        }

        Head($"Size");
        var size = new Slider { Minimum = 16, Maximum = 600, Value = c.Size };
        size.PreviewMouseLeftButtonDown += (_, _) => Checkpoint();
        size.ValueChanged += (_, e) => { c.Size = Math.Round(e.NewValue); Rebuild(); };
        size.PreviewMouseLeftButtonUp += (_, _) => Save();
        _props.Children.Add(size);

        Head("Linked inputs");
        var note = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 0, 0, 6),
            Text = c.Kind switch
            {
                PanelControlKind.Joystick => "Push the stick in each direction when asked.",
                PanelControlKind.Spinner => "Turn the spinner when asked (this links that one spinner, even if you have two of the same kind).",
                PanelControlKind.Trackball => "Roll the ball left/right for X, then up/down for Y.",
                PanelControlKind.AnalogStick => "Push the stick right for X, then down for Y, then click it if it has a button (optional). Then circle it to calibrate.",
                PanelControlKind.Pedal => "Press the pedal (or lever) all the way, then calibrate it.",
                PanelControlKind.Wheel => "Turn the wheel to the right, then calibrate it.",
                _ => "Press the control on the real panel when asked.",
            },
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        _props.Children.Add(note);
        foreach (var part in c.Parts)
        {
            var link = c.Link(part);
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var linkBtn = new Button { Content = link is null ? "Link…" : "Relink…", Margin = new Thickness(6, 0, 0, 0) };
            linkBtn.Click += (_, _) => LinkPart(c, part);
            var clear = new Button { Content = "✕", Margin = new Thickness(4, 0, 0, 0), ToolTip = "Remove this link", IsEnabled = link is not null };
            clear.Click += (_, _) => { Edit(() => c.Links.RemoveAll(l => l.Part == part)); BuildProperties(); };
            DockPanel.SetDock(clear, Dock.Right);
            DockPanel.SetDock(linkBtn, Dock.Right);
            row.Children.Add(clear);
            row.Children.Add(linkBtn);
            bool optional = PanelControl.IsOptional(c.Kind, part);
            var text = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                Text = (c.Parts.Length > 1 ? part + ": " : "") + (link is null ? optional ? "none (optional)" : "not linked" : Describe(link)),
                ToolTip = link is null ? null : $"{ProfileVm.DeviceName(link.Input.DeviceId)} · {link.Input}",
            };
            if (link is null && !optional) text.Foreground = WarnBrush;
            row.Children.Add(text);
            _props.Children.Add(row);
            if (link is not null && PanelControl.IsAnalog(c.Kind, part))
            {
                var cal = Faint(link.RangeUsed is { } used
                    ? $"Calibrated: {used:P0} of the full travel" + (used < 0.8 ? " — it doesn't reach the ends, so games may never see it fully pressed or turned. A binding's sensitivity (or curve) can stretch it." : "")
                    : "Not calibrated");
                cal.Margin = new Thickness(0, 0, 0, 4);
                if (link.RangeUsed is < 0.8) cal.Foreground = WarnBrush;
                _props.Children.Add(cal);
            }
        }
        if (c.Parts.Any(pt => PanelControl.IsAnalog(c.Kind, pt) && c.Link(pt) is not null))
        {
            var calibrate = new Button { Content = "Calibrate…", Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Move it through its whole range so the drawing follows it exactly" };
            calibrate.Click += (_, _) => Calibrate(c);
            _props.Children.Add(calibrate);
        }

        BuildProfileSection(c);
    }

    private static string Describe(PanelLink l)
    {
        string dir = l.Input.Kind == InputKind.Axis && l.Sign != 0 ? (l.Sign > 0 ? " +" : " −") : "";
        return l.Input + dir;
    }

    // ------------------------------------------------------------------ the profile's bindings

    private void OnMainChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Selected) && !ReferenceEquals(_profileBox.SelectedItem, _vm.Selected))
            _profileBox.SelectedItem = _vm.Selected;
    }

    /// <summary>Follows the bindings of <paramref name="p"/>, so labels change as you edit them (here or in the main window).</summary>
    private void Watch(ProfileVm? p)
    {
        if (ReferenceEquals(p, _profile)) return;
        if (_profile is not null) _profile.PropertyChanged -= OnProfileChanged;
        _profile = p;
        if (p is not null) p.PropertyChanged += OnProfileChanged;
        RefreshCaptions();
        BuildProperties();
    }

    private void OnProfileChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(ProfileVm.Outputs) or nameof(ProfileVm.Name)) || _captionsPending) return;
        _captionsPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { _captionsPending = false; RefreshCaptions(); });
    }

    private List<(Binding Binding, string[] Parts)> Mapped(PanelControl c) =>
        _profile is null ? new() : PanelMapping.BindingsFor(c, _profile.Model, ProfileVm.SlotDevice);

    private void RefreshCaptions()
    {
        foreach (var v in _visuals.Values)
        {
            var mapped = Mapped(v.Model);
            var text = PanelMapping.Caption(mapped);
            v.CaptionText.Text = text;
            v.Caption.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            v.IdText.Visibility = text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; // the id stays in the tooltip
            Panel.SetZIndex(v.Root, text.Length > 0 ? 1 : 0);
            v.Caption.ToolTip = string.Join("\n", mapped.Where(m => m.Binding.Output is not null).Select(m =>
                (v.Model.Parts.Length > 1 ? string.Join("/", m.Parts) + " → " : "") + OutputNames.Describe(m.Binding.Output!) +
                (m.Binding.Enabled ? "" : " (off)") + $"   [{m.Binding.Name}]"));
        }
    }

    /// <summary>The selected control's bindings in the shown profile: pick the output, open the settings, or add one.</summary>
    private void BuildProfileSection(PanelControl c)
    {
        if (_profile is not { } p) return;
        var head = new TextBlock { Text = $"In “{p.Name}”", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 4), TextTrimming = TextTrimming.CharacterEllipsis };
        _props.Children.Add(head);
        if (c.Links.Count == 0)
        {
            _props.Children.Add(Faint("Link the control first, then its bindings show here."));
            return;
        }

        var mapped = Mapped(c);
        ComboBox? toOpen = null;
        foreach (var (b, parts) in mapped)
        {
            if (p.Bindings.FirstOrDefault(x => ReferenceEquals(x.Model, b)) is not { } bvm) continue;
            var title = (c.Parts.Length > 1 ? string.Join("/", parts) + " · " : "") + b.Name + (b.Enabled ? "" : " (off)");
            var name = new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(0, 6, 0, 2), TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = $"Mode: {b.Mode}" };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            _props.Children.Add(name);

            var row = new DockPanel();
            var settings = new Button { Content = "Settings…", Margin = new Thickness(6, 0, 0, 0), ToolTip = "Mode, deadzone, toggle, states…" };
            settings.Click += (_, _) => { new SettingsDialog(bvm) { Owner = this }.ShowDialog(); BuildProperties(); RefreshCaptions(); };
            DockPanel.SetDock(settings, Dock.Right);
            row.Children.Add(settings);
            var output = new ComboBox { ItemsSource = bvm.Outputs, SelectedItem = bvm.SelectedOutput, ToolTip = "What this control does in the profile" };
            output.SelectionChanged += (_, _) =>
            {
                if (output.SelectedItem is OutputOption o && !ReferenceEquals(o, bvm.SelectedOutput)) bvm.SelectedOutput = o;
            };
            row.Children.Add(output);
            _props.Children.Add(row);
            if (ReferenceEquals(b, _openAfterBuild)) toOpen = output;
        }

        // Inputs of this control no binding reads yet.
        var covered = mapped.SelectMany(m => m.Parts).ToHashSet();
        foreach (var (input, parts) in PanelMapping.InputsOf(c).Where(x => !x.Parts.All(covered.Contains)))
        {
            var add = new Button
            {
                Content = "Add binding" + (c.Parts.Length > 1 ? " for " + string.Join("/", parts) : ""),
                Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            };
            add.Click += (_, _) => AddBinding(c, input, parts);
            _props.Children.Add(add);
        }
        if (mapped.Count == 0)
            _props.Children.Add(Faint("This control does nothing in this profile yet."));

        var save = new Button { Content = "Save profiles", Command = _vm.SaveCommand, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = "Ctrl+S — the same as Save in the main window" };
        _props.Children.Add(save);

        _openAfterBuild = null;
        if (toOpen is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { toOpen.Focus(); toOpen.IsDropDownOpen = true; });
    }

    private static TextBlock Faint(string text)
    {
        var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
        return t;
    }

    /// <summary>Adds a binding that reads this control to the shown profile and opens its output list.</summary>
    private void AddBinding(PanelControl c, InputRef input, string[] parts)
    {
        if (_profile is not { } p) return;
        var bvm = p.AddBinding();
        bvm.SetInput(new InputRef(input.DeviceId, input.Kind, input.Index, input.Label));
        if (c.Kind == PanelControlKind.Pedal) bvm.TriggerFullRange = true; // released = 0 %, pressed = 100 % on a trigger
        bvm.Name = c.Id + (c.Parts.Length > 1 ? " " + string.Join("/", parts) : "") + (c.Label.Length > 0 ? $" ({c.Label})" : "");
        _openAfterBuild = bvm.Model;
        _status.Text = $"Added a binding for {c.Id} to “{p.Name}”. Pick what it outputs.";
        Select(c);
        RefreshCaptions();
    }

    /// <summary>Double-click: the settings of the control's binding, or a new binding if it has none.</summary>
    private void OpenBinding(PanelControl c)
    {
        Select(c);
        if (_profile is not { } p || c.Links.Count == 0) return;
        var mapped = Mapped(c);
        if (mapped.Count > 0 && p.Bindings.FirstOrDefault(x => ReferenceEquals(x.Model, mapped[0].Binding)) is { } bvm)
        {
            new SettingsDialog(bvm) { Owner = this }.ShowDialog();
            BuildProperties();
            RefreshCaptions();
        }
        else if (PanelMapping.InputsOf(c) is { Count: > 0 } inputs)
            AddBinding(c, inputs[0].Input, inputs[0].Parts);
    }

    // ------------------------------------------------------------------ editing

    private void Checkpoint()
    {
        _undo.Push(_layout.ToJson());
        _redo.Clear();
    }

    private void Edit(Action change)
    {
        Checkpoint();
        change();
        Save();
        Rebuild();
    }

    private void Save()
    {
        try { _layout.Save(_path); }
        catch (Exception ex) { _status.Text = "Couldn't save the panel: " + ex.Message; }
    }

    private void Restore(string json)
    {
        string? keep = _selected?.Id;
        _layout = PanelLayout.FromJson(json);
        Save();
        Rebuild();
        Select(keep is null ? null : _layout.Find(keep));
    }

    private void Add(PanelControl? template)
    {
        var c = template ?? new PanelControl { Id = _layout.NextIdAfter("P1_B0"), Label = "", Player = 1, X = _layout.Width / 2, Y = _layout.Height / 2 };
        Edit(() => _layout.Controls.Add(c));
        Select(c);
    }

    private static readonly (string Name, string Tip, PanelControlKind Kind, int Ways)[] AddChoices =
    {
        ("Button", "A push button", PanelControlKind.Button, 8),
        ("Joystick (8-way)", "Digital stick with micro-switches, diagonals allowed", PanelControlKind.Joystick, 8),
        ("Joystick (4-way)", "Digital stick restricted to up/down/left/right", PanelControlKind.Joystick, 4),
        ("Analog stick", "Analog stick, optionally with a button in it", PanelControlKind.AnalogStick, 8),
        ("Trackball", "Ball: X and Y movement", PanelControlKind.Trackball, 8),
        ("Spinner", "Rotary spinner", PanelControlKind.Spinner, 8),
        ("Pedal or lever", "Gas, brake, clutch, throttle lever, trigger", PanelControlKind.Pedal, 8),
        ("Wheel", "Steering wheel or rudder", PanelControlKind.Wheel, 8),
        ("Start button", "Player start", PanelControlKind.Start, 8),
        ("Coin", "Coin input", PanelControlKind.Coin, 8),
    };

    private void AddKind(PanelControlKind kind, int ways)
    {
        int player = _selected?.Player is > 0 and var pl ? pl : 1;
        string prefix = kind switch
        {
            PanelControlKind.Joystick => $"P{player}_JOY",
            PanelControlKind.AnalogStick => $"P{player}_STICK",
            PanelControlKind.Pedal => $"P{player}_PEDAL",
            PanelControlKind.Wheel => $"P{player}_WHEEL",
            PanelControlKind.Start => $"P{player}_START",
            PanelControlKind.Coin => $"P{player}_COIN",
            PanelControlKind.Trackball => "TRACKBALL",
            PanelControlKind.Spinner => "SPINNER",
            _ => $"P{player}_B0",
        };
        string id = kind == PanelControlKind.Button ? _layout.NextIdAfter(prefix) : _layout.Find(prefix) is null ? prefix : _layout.NextIdAfter(prefix + "1");
        double size = kind switch
        {
            PanelControlKind.Wheel => 260, PanelControlKind.AnalogStick => 130, PanelControlKind.Pedal => 150,
            PanelControlKind.Trackball => 130, PanelControlKind.Joystick => 90, PanelControlKind.Coin => 16, _ => 56,
        };
        Add(new PanelControl { Id = id, Player = kind is PanelControlKind.Trackball or PanelControlKind.Spinner ? 0 : player, Kind = kind, Ways = ways, Size = size, X = _layout.Width / 2, Y = _layout.Height / 2 });
    }

    private void UseTemplate(PanelTemplates.Template tp)
    {
        if (_layout.Controls.Count > 0 &&
            System.Windows.MessageBox.Show(this, $"Replace this layout with “{tp.Name}”?\n\nLinks you made stay with controls that have the same id. Ctrl+Z undoes it.",
                "Start from a layout", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        var fresh = tp.Build();
        Edit(() =>
        {
            _layout.MergeFrom(fresh);
            _layout.BackgroundImage = null;
        });
        Select(null);
        _status.Text = $"Started from “{tp.Name}”. Use “Link all…” to press each control once.";
    }

    private void ShowMenu(FrameworkElement owner, IEnumerable<(string Name, string Tip, Action Run)> items)
    {
        var menu = new ContextMenu { PlacementTarget = owner, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var (name, tip, run) in items)
        {
            var mi = new MenuItem { Header = name, ToolTip = tip };
            mi.Click += (_, _) => run();
            menu.Items.Add(mi);
        }
        menu.IsOpen = true;
    }

    private void Duplicate()
    {
        if (_selected is not { } s) return;
        var c = s.Clone();
        c.Id = _layout.NextIdAfter(s.Id);
        c.X += PanelControl.DrawnSize(s.Kind, s.Size).W + 16;
        c.Links.Clear(); // a copy is another physical control
        Add(c);
    }

    private void Delete()
    {
        if (_selected is not { } s) return;
        Edit(() => _layout.Controls.Remove(s));
        Select(null);
    }

    private void Nudge(double dx, double dy)
    {
        if (_selected is not { } s) return;
        Edit(() => { s.X = Math.Clamp(Math.Round(s.X + dx), 0, _layout.Width); s.Y = Math.Clamp(Math.Round(s.Y + dy), 0, _layout.Height); });
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        double step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 10 : 1;
        switch (e.Key)
        {
            case Key.Left: Nudge(-step, 0); break;
            case Key.Right: Nudge(step, 0); break;
            case Key.Up: Nudge(0, -step); break;
            case Key.Down: Nudge(0, step); break;
            case Key.Delete: Delete(); break;
            case Key.Escape when _selected is not null: Select(null); break;
            case Key.S when ctrl:
                if (_vm.SaveCommand.CanExecute(null)) { _vm.SaveCommand.Execute(null); _status.Text = "Profiles saved."; }
                break;
            case Key.Tab when _layout.Controls.Count > 0:
            {
                // Tab / Shift+Tab: next / previous control.
                int i = _selected is null ? -1 : _layout.Controls.IndexOf(_selected);
                int n = _layout.Controls.Count;
                i = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? (i <= 0 ? n - 1 : i - 1) : (i + 1) % n;
                Select(_layout.Controls[i]);
                break;
            }
            case Key.D when ctrl: Duplicate(); break;
            case Key.C when ctrl && _selected is not null: _clipboard = System.Text.Json.JsonSerializer.Serialize(_selected); break;
            case Key.V when ctrl && _clipboard is not null:
            {
                var c = System.Text.Json.JsonSerializer.Deserialize<PanelControl>(_clipboard)!;
                c.Id = _layout.NextIdAfter(c.Id);
                c.X += 24; c.Y += 24;
                c.Links.Clear();
                Add(c);
                break;
            }
            case Key.Z when ctrl && _undo.Count > 0: _redo.Push(_layout.ToJson()); Restore(_undo.Pop()); break;
            case Key.Y when ctrl && _redo.Count > 0: _undo.Push(_layout.ToJson()); Restore(_redo.Pop()); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------------ dragging

    private void OnDragStart(PanelControl c, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) { e.Handled = true; OpenBinding(c); return; }
        Select(c);
        _dragging = true;
        _dragMoved = false;
        _dragStart = e.GetPosition(_canvas);
        _dragOrigin = (c.X, c.Y);
        _canvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnResizeStart(PanelControl c, MouseButtonEventArgs e)
    {
        Select(c);
        _dragging = true;
        _resizing = true;
        _dragMoved = false;
        _dragStart = e.GetPosition(_canvas);
        _resizeOrigin = c.Size;
        _canvas.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || _selected is not { } c) return;
        var p = e.GetPosition(_canvas);
        if (_resizing)
        {
            // Grows from the centre: twice the mouse movement, the larger of the two directions.
            double d = Math.Abs(p.X - _dragStart.X) > Math.Abs(p.Y - _dragStart.Y) ? p.X - _dragStart.X : p.Y - _dragStart.Y;
            if (!_dragMoved && Math.Abs(d) < 2) return;
            if (!_dragMoved) { Checkpoint(); _dragMoved = true; }
            double size = Math.Clamp(Math.Round(_resizeOrigin + 2 * d), 16, 600);
            if (size == c.Size) return;
            c.Size = size;
            var old = _visuals[c].Root;
            int at = _canvas.Children.IndexOf(old);
            _canvas.Children.RemoveAt(at);
            _canvas.Children.Insert(at, MakeVisual(c).Root);
            Paint(_visuals[c]);
            RefreshCaptions();
            return;
        }
        double dx = p.X - _dragStart.X, dy = p.Y - _dragStart.Y;
        if (!_dragMoved && Math.Abs(dx) + Math.Abs(dy) < 3) return;
        if (!_dragMoved) { Checkpoint(); _dragMoved = true; }
        c.X = Math.Clamp(Math.Round(_dragOrigin.X + dx), 0, _layout.Width);
        c.Y = Math.Clamp(Math.Round(_dragOrigin.Y + dy), 0, _layout.Height);
        if (_visuals.TryGetValue(c, out var v))
        {
            var (w, h) = PanelControl.DrawnSize(c.Kind, c.Size);
            Canvas.SetLeft(v.Root, c.X - w / 2);
            Canvas.SetTop(v.Root, c.Y - h / 2);
        }
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        _canvas.ReleaseMouseCapture();
        if (_dragMoved) Save();
        if (_resizing) { _resizing = false; if (_dragMoved) BuildProperties(); }
    }

    // ------------------------------------------------------------------ photo and import

    private void SetPhoto()
    {
        var dlg = new OpenFileDialog { Title = "Photo of your control panel", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var name = CopyPhoto(dlg.FileName);
            Edit(() =>
            {
                _layout.BackgroundImage = name;
                // Match the panel to the photo's shape the first time, so it isn't stretched.
                if (_layout.Controls.Count == 0 && LoadSize(dlg.FileName) is { } sz) { _layout.Width = 1600; _layout.Height = Math.Round(1600 * sz.H / sz.W); }
            });
        }
        catch (Exception ex) { _status.Text = "Couldn't use that picture: " + ex.Message; }
    }

    private static (double W, double H)? LoadSize(string file)
    {
        try
        {
            var d = BitmapDecoder.Create(new Uri(file), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            return (d.Frames[0].PixelWidth, d.Frames[0].PixelHeight);
        }
        catch { return null; }
    }

    private string CopyPhoto(string source)
    {
        Directory.CreateDirectory(_images);
        var name = "panel-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + System.IO.Path.GetExtension(source).ToLowerInvariant();
        File.Copy(source, System.IO.Path.Combine(_images, name), overwrite: true);
        return name;
    }

    private void RemovePhoto()
    {
        if (_layout.BackgroundImage is null) return;
        Edit(() => _layout.BackgroundImage = null);
    }

    private void ImportLedNext()
    {
        var dlg = new OpenFileDialog
        {
            Title = "LED-Next's cabinet.json (in LED-Next's config folder)",
            Filter = "LED-Next cabinet|cabinet.json|JSON files|*.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var (imported, photo) = PanelLayout.ImportLedNext(dlg.FileName);
            if (_layout.Controls.Count > 0 &&
                System.Windows.MessageBox.Show(this,
                    $"Replace this panel with LED-Next's ({imported.Controls.Count} controls)?\n\nLinks you made here stay with the controls that have the same id.",
                    "Import from LED-Next", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
                return;
            string? copied = photo is null ? null : CopyPhoto(photo);
            Edit(() =>
            {
                _layout.MergeFrom(imported);
                if (copied is not null) _layout.BackgroundImage = copied;
            });
            Select(null);
            _status.Text = $"Imported {imported.Controls.Count} controls from LED-Next" + (copied is null ? "." : " with its panel photo.");
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(this, "Couldn't read that file: " + ex.Message, "Import from LED-Next");
        }
    }

    // ------------------------------------------------------------------ linking

    /// <summary>Asks for one part of a control on the real panel. False = cancelled.</summary>
    private bool LinkPart(PanelControl c, string part)
    {
        Select(c);
        bool movement = c.Kind is PanelControlKind.Spinner or PanelControlKind.Trackball;
        string what = c.Kind switch
        {
            PanelControlKind.Joystick => $"Push {c.Id} {part.ToLowerInvariant()}",
            PanelControlKind.AnalogStick => part switch { "X" => $"Push {c.Id} to the right", "Y" => $"Push {c.Id} down (towards you)", _ => $"Click {c.Id} (press down on the stick)" },
            PanelControlKind.Pedal => $"Press {c.Id} all the way" + (c.Label.Length > 0 ? $" ({c.Label})" : ""),
            PanelControlKind.Wheel => $"Turn {c.Id} to the right",
            PanelControlKind.Spinner => $"Turn {c.Id}",
            PanelControlKind.Trackball => part == "X" ? $"Roll {c.Id} left or right" : $"Roll {c.Id} up or down",
            _ => $"Press {c.Id}" + (c.Label.Length > 0 ? $" ({c.Label})" : ""),
        };
        var dlg = new BindDialog(_vm.Services.Inputs, _vm.InterceptionRunning, _vm.Services.Hooks.DrainDiagnostics)
        {
            Owner = this,
            Prompt = what + " on the real panel.",
            CaptureMovement = movement,
            AnyDevice = !movement, // two identical spinners must be told apart
        };
        if (dlg.ShowDialog() != true || dlg.Captured is not { } captured) return false;

        var input = _vm.UseSlot(captured);
        int sign = 0;
        if (captured.Kind == InputKind.Axis)
        {
            sign = _vm.Services.Inputs.TryRead(captured, out var v) && Math.Abs(v) > 0.2 ? Math.Sign(v)
                 : part is "Up" or "Right" or "X" or "Y" or "Axis" ? 1 : part is "Down" or "Left" ? -1 : 0;
        }
        if (movement && captured.Kind == InputKind.Delta)
        {
            // Spinner: horizontal movement; trackball: the axis asked for.
            int index = c.Kind == PanelControlKind.Trackball && part == "Y" ? 1 : c.Kind == PanelControlKind.Trackball ? 0 : captured.Index;
            input = new InputRef(input.DeviceId, InputKind.Delta, index, input.Label);
        }
        Edit(() =>
        {
            c.Links.RemoveAll(l => l.Part == part);
            c.Links.Add(new PanelLink { Part = part, Input = input, Sign = sign });
        });
        Select(c);
        _status.Text = $"{c.Id}{(c.Parts.Length > 1 ? " " + part : "")} → {Describe(c.Link(part)!)}";
        // Calibrate analog parts straight away (a stick once both its axes are linked).
        if (PanelControl.IsAnalog(c.Kind, part) && !(c.Kind == PanelControlKind.AnalogStick && part == "X" && c.Link("Y") is null))
            Calibrate(c);
        return true;
    }

    /// <summary>Records the range and rest position of the control's analog parts.</summary>
    private void Calibrate(PanelControl c)
    {
        var parts = c.Parts.Where(pt => PanelControl.IsAnalog(c.Kind, pt) && c.Link(pt) is not null)
            .Select(pt => (Name: c.Kind == PanelControlKind.AnalogStick ? $"{c.Id} {pt}" : c.Id, Link: c.Link(pt)!, Read: Resolve(c.Link(pt)!.Input))).ToList();
        if (parts.Count == 0) return;
        string how = c.Kind switch
        {
            PanelControlKind.AnalogStick => "Move the stick slowly round its edge a few times, let it go back to the centre, then press Done.",
            PanelControlKind.Pedal => "Press the pedal (or move the lever) all the way and back a few times, let it go, then press Done.",
            _ => "Turn it fully left and fully right a few times, let it go back to the centre, then press Done.",
        };
        Checkpoint();
        var dlg = new CalibrateDialog($"Calibrate {c.Id}", how, parts, _vm.Services.Inputs) { Owner = this };
        if (dlg.ShowDialog() == true)
        {
            Save();
            Rebuild();
            Select(c);
            var low = parts.Where(x => x.Link.RangeUsed is < 0.8).ToList();
            _status.Text = low.Count == 0 ? $"{c.Id} calibrated." : $"{c.Id} calibrated — {string.Join(", ", low.Select(x => $"{x.Name} reaches only {x.Link.RangeUsed:P0}"))} of its travel.";
        }
        else _undo.Pop();
    }

    /// <summary>Goes through every part not linked yet, player by player.</summary>
    private void LinkAll()
    {
        var todo = _layout.Controls.OrderBy(c => c.Player == 0 ? 9 : c.Player).ThenBy(c => c.Id, StringComparer.OrdinalIgnoreCase)
            .SelectMany(c => c.Parts.Where(p => c.Link(p) is null).Select(p => (c, p))).ToList();
        if (todo.Count == 0) { _status.Text = "Every control is linked. Use Relink… on a control to change one."; return; }
        int done = 0;
        foreach (var (c, p) in todo)
        {
            if (!LinkPart(c, p)) break;
            done++;
        }
        _status.Text = $"Linked {done} of {todo.Count}." + (done < todo.Count ? " Stopped — press “Link all…” to carry on." : "");
        BuildProperties();
    }

    // ------------------------------------------------------------------ live view

    /// <summary>A slot input reads the controller filling the slot.</summary>
    private InputRef Resolve(InputRef r) =>
        r.Slot is { } n && _vm.Services.Engine.SlotAssignments.TryGetValue(n, out var ids) && ids[0] is { } id
            ? new InputRef(id, r.Kind, r.Index, r.Label) : r;

    /// <summary>Moves a stick's knob: x, y -1..1 (right, down).</summary>
    private static void MoveKnob(Visual v, double x, double y)
    {
        if (v.KnobMove is null) return;
        if (Math.Abs(x - v.Shown.X) < 0.004 && Math.Abs(y - v.Shown.Y) < 0.004) return;
        v.Shown.X = x; v.Shown.Y = y;
        double r = Math.Min(v.Root.Width, v.Root.Height) * (v.Model.Kind == PanelControlKind.Joystick ? 0.24 : 0.3);
        v.KnobMove.X = x * r;
        v.KnobMove.Y = y * r;
    }

    private void LiveTick()
    {
        long now = Environment.TickCount64;
        var src = _vm.Services.Inputs;
        foreach (var v in _visuals.Values)
        {
            var c = v.Model;
            bool wasActive = now < v.ActiveUntil;
            double Read(string part) => c.Link(part) is { } l && src.TryRead(Resolve(l.Input), out var x) ? x : double.NaN;

            switch (c.Kind)
            {
                case PanelControlKind.AnalogStick:
                {
                    double x = Read("X"), y = Read("Y");
                    double cx = double.IsNaN(x) ? 0 : c.Link("X")!.Centred(x), cy = double.IsNaN(y) ? 0 : c.Link("Y")!.Centred(y);
                    MoveKnob(v, cx, cy);
                    if (c.Link("Press") is { } pl && src.TryRead(Resolve(pl.Input), out var pv) && pv >= 0.5) v.ActiveUntil = now + 150;
                    break;
                }
                case PanelControlKind.Joystick:
                {
                    bool On(string part) => c.Link(part) is { } l && src.TryRead(Resolve(l.Input), out var val) && PanelControl.IsActive(l, val);
                    double dx = (On("Right") ? 1 : 0) - (On("Left") ? 1 : 0), dy = (On("Down") ? 1 : 0) - (On("Up") ? 1 : 0);
                    if (c.Ways == 4 && dx != 0 && dy != 0) dy = 0; // a 4-way gate has no diagonals
                    if (dx != 0 && dy != 0) { dx *= 0.71; dy *= 0.71; }
                    MoveKnob(v, dx, dy);
                    if (dx != 0 || dy != 0) v.ActiveUntil = now + 150;
                    break;
                }
                case PanelControlKind.Pedal:
                {
                    double raw = Read("Axis");
                    double tr = double.IsNaN(raw) ? 0 : c.Link("Axis")!.Travel(raw);
                    if (Math.Abs(tr - v.Shown.Z) > 0.004 && v.Level is not null)
                    {
                        v.Shown.Z = tr;
                        v.Level.Height = Math.Max(0, (v.Root.Height - 10) * tr);
                    }
                    if (tr > 0.05) v.ActiveUntil = now + 150;
                    break;
                }
                case PanelControlKind.Wheel:
                {
                    double raw = Read("Axis");
                    double a = double.IsNaN(raw) ? 0 : c.Link("Axis")!.Centred(raw);
                    if (Math.Abs(a - v.Shown.Z) > 0.004 && v.Spin is not null) { v.Shown.Z = a; v.Spin.Angle = a * 135; }
                    if (Math.Abs(a) > 0.05) v.ActiveUntil = now + 150;
                    break;
                }
                default:
                    foreach (var l in c.Links)
                        if (src.TryRead(Resolve(l.Input), out var value) && PanelControl.IsActive(l, value)) { v.ActiveUntil = now + 150; break; }
                    break;
            }
            bool isActive = now < v.ActiveUntil;
            if (isActive != wasActive) Paint(v);
        }
    }
}
