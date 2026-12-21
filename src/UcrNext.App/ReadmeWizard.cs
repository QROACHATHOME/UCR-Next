using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using UcrNext.Core;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = System.Windows.Controls.TextBox;

namespace UcrNext.App;

/// <summary>
/// New profile from a game's readme: paste the controls the readme lists, choose which to use, and check how
/// they land on your arcade panel (Control layout). Keys the panel sends that the game uses for something
/// else are blocked; the rest are swapped for the keys the game wants.
/// </summary>
public sealed class ReadmeWizard : Window
{
    private static readonly Brush Good = new SolidColorBrush(Color.FromRgb(0x22, 0xA0, 0x4B));
    private static readonly Brush Swap = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly Brush Bad = new SolidColorBrush(Color.FromRgb(0xDC, 0x45, 0x45));
    private static readonly Brush Warn = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));

    private sealed record Choice(OutputRef? Output, string Name)
    {
        public override string ToString() => Name;
    }

    private readonly PanelLayout _panel;
    private readonly Grid _pages = new();
    private readonly FrameworkElement[] _page = new FrameworkElement[3];
    private readonly TextBlock _stepText = new() { Opacity = 0.75 };
    private readonly TextBlock _heading = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 8) };
    private readonly Button _back = new() { Content = "Back", MinWidth = 100 };
    private readonly Button _next = new() { Content = "Next", MinWidth = 120, Margin = new Thickness(8, 0, 8, 0) };

    // Step 1
    private readonly TextBox _text = new()
    {
        AcceptsReturn = true, AcceptsTab = false, TextWrapping = TextWrapping.NoWrap, FontFamily = new FontFamily("Consolas"), FontSize = 13,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalContentAlignment = VerticalAlignment.Top,
    };

    // Step 2
    private readonly TextBox _name = new() { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _program = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _game = new() { MinWidth = 320, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBox _platform = new() { MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly CheckBox _led = new() { Content = "Also light these buttons in LED-Next", Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _ledNote = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.75, Margin = new Thickness(26, 2, 0, 0) };
    private bool _ledDefaultSet;
    private readonly StackPanel _groups = new();
    private readonly TextBlock _unread = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 10, 0, 0) };
    private readonly List<(CheckBox Box, GameControlGroup Group)> _groupBoxes = new();

    // Step 3
    private readonly RadioButton _keys = new() { GroupName = "layout", Content = "Keyboard keys (the keys the readme lists)", IsChecked = true };
    private readonly RadioButton _xbox = new() { GroupName = "layout", Content = "Xbox controller per player (only if the game supports a controller)", Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox _spread = new() { Content = "Give each alternative key its own button (\"Space or Z = push\" → two buttons)", IsChecked = true, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _warnings = new() { TextWrapping = TextWrapping.Wrap, Foreground = Warn, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Grid _table = new();
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) };

    private int _step;
    private GameReadme? _readme;
    private string? _fileName, _loadedText;
    private List<ReadmeMapRow> _rows = new();

    /// <summary>The profile to add, when the wizard finished.</summary>
    public Profile? Result { get; private set; }

    public ReadmeWizard(MainViewModel vm)
    {
        Theming.Prepare(this);
        Title = "New profile from a game's readme";
        Width = 1000; Height = 760; MinWidth = 720; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var path = PanelLayout.PathIn(PanelLayout.FolderFor(vm.Services.Store.Directory));
        _panel = File.Exists(path) ? PanelLayout.Load(path) : new PanelLayout();

        _page[0] = BuildPaste();
        _page[1] = BuildChoose();
        _page[2] = BuildPreview();
        foreach (var p in _page) _pages.Children.Add(p);

        _back.Click += (_, _) => Show(_step - 1);
        _next.Click += (_, _) => Next();
        var cancel = new Button { Content = "Cancel", MinWidth = 100, IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(20, 8, 20, 16) };
        buttons.Children.Add(_back);
        buttons.Children.Add(_next);
        buttons.Children.Add(cancel);

        var top = new StackPanel { Margin = new Thickness(20, 14, 20, 0) };
        top.Children.Add(_stepText);
        top.Children.Add(_heading);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(buttons);
        _pages.Margin = new Thickness(20, 0, 20, 0);
        root.Children.Add(_pages);
        Content = root;

        _keys.Checked += (_, _) => Remap();
        _xbox.Checked += (_, _) => Remap();
        _spread.Checked += (_, _) => Remap();
        _spread.Unchecked += (_, _) => Remap();
        Show(0);
        Loaded += (_, _) => _text.Focus();
    }

    private static TextBlock Text(string s, double opacity = 1) => new() { Text = s, TextWrapping = TextWrapping.Wrap, Opacity = opacity };

    // ---------- step 1: paste ----------

    private FrameworkElement BuildPaste()
    {
        var open = new Button { Content = "Open a readme file…", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8) };
        open.Click += (_, _) => OpenFile();
        var top = new StackPanel();
        top.Children.Add(Text("Paste the controls from the game's readme (or the whole readme), or open the file. UCR-Next reads lines such as " +
                              "\"Player 1   Arrow keys = stick, Space or Z = push, 5 = coin\", \"Fire: Left Ctrl\" or \"F2   test switch\". " +
                              "Nothing is sent anywhere: it is read on this PC.", 0.85));
        top.Children.Add(new Border { Height = 10 });
        top.Children.Add(open);
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dock.Children.Add(top);
        dock.Children.Add(_text);
        return dock;
    }

    private void OpenFile()
    {
        var dlg = new OpenFileDialog { Title = "The game's readme", Filter = "Readmes and settings|*.txt;*.md;*.nfo;*.diz;*.ini;*.cfg;readme*|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        try { _text.Text = _loadedText = File.ReadAllText(dlg.FileName); _fileName = Path.GetFileName(dlg.FileName); }
        catch (Exception ex) { MessageBox.Show(this, "Couldn't read the file: " + ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    // ---------- step 2: choose ----------

    private FrameworkElement BuildChoose()
    {
        var s = new StackPanel();
        s.Children.Add(new TextBlock { Text = "Profile name", FontWeight = FontWeights.SemiBold });
        s.Children.Add(_name);
        s.Children.Add(new TextBlock { Text = "Only active while this program is in front (empty = everywhere)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        s.Children.Add(_program);
        s.Children.Add(new TextBlock { Text = "Game name, as your front end (LaunchBox, BigBox…) calls it", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        s.Children.Add(_game);
        s.Children.Add(Text("Kept in the profile's Games list; LED-Next finds the game by this name to light its buttons.", 0.7));
        s.Children.Add(new TextBlock { Text = "Front-end platform (optional, e.g. Windows or Arcade)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 0) });
        s.Children.Add(_platform);
        s.Children.Add(Text("Only needed when the same name is on more than one platform.", 0.7));
        s.Children.Add(new TextBlock { Text = "Controls to put on your panel", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 2) });
        s.Children.Add(Text("Untick the ones you don't need. Operator menus, test switches, fullscreen and screenshots start unticked. " +
                            "Keys you leave out are still blocked where your panel would press them by accident.", 0.8));
        _groups.Margin = new Thickness(0, 8, 0, 0);
        s.Children.Add(_groups);
        s.Children.Add(_unread);
        return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private bool ReadText()
    {
        // The file's name gives the game's name when the readme has none (only while the text is the file's).
        _readme = GameReadmeParser.Parse(_text.Text, _text.Text == _loadedText ? _fileName : null);
        if (_readme.Groups.Count == 0)
        {
            MessageBox.Show(this, "No controls found in that text. Paste the part of the readme that lists the keys, e.g. \"Player 1   Arrow keys = stick, Z = fire\".",
                Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return false;
        }
        _name.Text = _readme.Title;
        _game.Text = _readme.Title;
        _program.Text = _readme.Program ?? "";
        _groups.Children.Clear();
        _groupBoxes.Clear();
        foreach (var g in _readme.Groups)
        {
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = g.Label, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = g.Summary, TextWrapping = TextWrapping.Wrap, Opacity = 0.8 });
            var box = new CheckBox { Content = content, IsChecked = !g.IsSystem, Margin = new Thickness(0, 0, 0, 8) };
            _groupBoxes.Add((box, g));
            _groups.Children.Add(box);
        }
        _unread.Text = _readme.NotUnderstood.Count == 0 ? ""
            : "Not understood (fix these by hand in the next step if they matter):\n  " + string.Join("\n  ", _readme.NotUnderstood);
        _unread.Visibility = _readme.NotUnderstood.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (_readme.MentionsGamepad) _xbox.Content = "Xbox controller per player (the readme mentions a controller)";
        return true;
    }

    // ---------- step 3: preview ----------

    private FrameworkElement BuildPreview()
    {
        var s = new StackPanel();
        s.Children.Add(Text("Each panel control, the key it sends now, and what the game will get. Change any row with its list.", 0.85));
        s.Children.Add(new Border { Height = 8 });
        s.Children.Add(_keys);
        s.Children.Add(_xbox);
        s.Children.Add(_spread);
        s.Children.Add(_warnings);
        _table.Margin = new Thickness(0, 12, 0, 0);
        foreach (var w in new[] { 1.1, 1.0, 1.5, 2.2 }) _table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w, GridUnitType.Star) });
        s.Children.Add(_table);
        s.Children.Add(_summary);
        s.Children.Add(_led);
        s.Children.Add(_ledNote);
        return new ScrollViewer { Content = s, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private void Remap()
    {
        if (_readme is null || _step != 2) return;
        var use = _groupBoxes.Where(x => x.Box.IsChecked == true).Select(x => x.Group);
        var (rows, warnings) = ReadmeMapper.Map(_readme, use, _panel, _xbox.IsChecked == true ? ReadmeLayout.Xbox : ReadmeLayout.Keyboard, _spread.IsChecked == true);
        _rows = rows;
        _warnings.Text = string.Join("\n", warnings);
        _warnings.Visibility = warnings.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        BuildTable();
    }

    private List<Choice> Choices()
    {
        var list = new List<Choice> { new(null, "(nothing)") };
        if (_xbox.IsChecked == true)
            for (int pad = 0; pad < 4; pad++)
                foreach (XboxButton b in Enum.GetValues<XboxButton>())
                    if (b != XboxButton.Guide) list.Add(new Choice(OutputRef.Xbox(b, pad), $"Xbox #{pad + 1}: {b}"));
        foreach (var (vk, name) in VirtualKeys.Known) list.Add(new Choice(OutputRef.Key(vk), name));
        return list;
    }

    private void BuildTable()
    {
        _table.Children.Clear();
        _table.RowDefinitions.Clear();
        var choices = Choices();
        void Cell(UIElement e, int row, int col) { Grid.SetRow(e, row); Grid.SetColumn(e, col); _table.Children.Add(e); }

        _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        string[] heads = { "Panel control", "It sends", "The game gets", "Result" };
        for (int c = 0; c < 4; c++) Cell(new TextBlock { Text = heads[c], Opacity = 0.7, Margin = new Thickness(0, 0, 8, 6) }, 0, c);

        var shown = _rows.Where(r => r.Outcome != ReadmeMapOutcome.NotLinked)
            .OrderBy(r => r.Control.Player == 0 ? 9 : r.Control.Player)
            .ThenBy(r => r.Control.Kind switch { PanelControlKind.Joystick => 0, PanelControlKind.Button => 1, PanelControlKind.Start => 2, PanelControlKind.Coin => 3, _ => 4 })
            .ThenBy(r => r.Control.Id, StringComparer.OrdinalIgnoreCase).ToList();
        int row = 1;
        foreach (var r in shown)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(new TextBlock { Text = r.ControlName, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) }, row, 0);
            Cell(new TextBlock { Text = r.PanelVk != 0 ? VirtualKeys.Name(r.PanelVk) : r.Link?.Input.Label is { Length: > 0 } l ? l : "(not a key)", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) }, row, 1);
            var combo = new ComboBox { ItemsSource = choices, Margin = new Thickness(0, 2, 8, 2), IsTextSearchEnabled = true };
            combo.SelectedItem = choices.FirstOrDefault(c => Equals(c.Output, r.Output)) ?? choices[0];
            var result = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
            ShowResult(r, result);
            var thisRow = r;
            combo.SelectionChanged += (_, _) =>
            {
                thisRow.Output = (combo.SelectedItem as Choice)?.Output;
                if (thisRow.Output is null) thisRow.What = "";
                else if (thisRow.What.Length == 0 || thisRow.What.StartsWith("the game uses")) thisRow.What = $"{thisRow.ControlName} → {OutputNames.Short(thisRow.Output)}";
                ShowResult(thisRow, result);
                UpdateSummary();
            };
            Cell(combo, row, 2);
            Cell(result, row, 3);
            row++;
        }
        int notLinked = _rows.Where(r => r.Outcome == ReadmeMapOutcome.NotLinked).Select(r => r.Control).Distinct().Count();
        if (notLinked > 0)
        {
            _table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var t = Text($"{notLinked} panel control(s) aren't linked in the Control layout (F2) and are left out.", 0.75);
            t.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetColumnSpan(t, 4);
            Cell(t, row, 0);
        }
        UpdateSummary();
    }

    private static void ShowResult(ReadmeMapRow r, TextBlock t)
    {
        var target = r.Output is null ? "" : OutputNames.Short(r.Output);
        t.ClearValue(TextBlock.ForegroundProperty);
        t.Opacity = 1;
        switch (r.Outcome)
        {
            case ReadmeMapOutcome.Same: t.Text = $"already right: {r.What}"; t.Foreground = Good; break;
            case ReadmeMapOutcome.Swap: t.Text = $"swapped → {target}  ({r.What})"; t.Foreground = Swap; break;
            case ReadmeMapOutcome.Bind: t.Text = $"sends {target}  ({r.What})"; t.Foreground = Swap; break;
            case ReadmeMapOutcome.Block: t.Text = $"blocked: {r.What}"; t.Foreground = Bad; break;
            default: t.Text = "left alone (the game doesn't use it)"; t.Opacity = 0.6; break;
        }
    }

    private void UpdateSummary()
    {
        int swaps = _rows.Count(r => r.Outcome is ReadmeMapOutcome.Swap or ReadmeMapOutcome.Bind);
        int blocks = _rows.Where(r => r.Outcome == ReadmeMapOutcome.Block).Select(r => r.PanelVk).Distinct().Count();
        int same = _rows.Count(r => r.Outcome == ReadmeMapOutcome.Same);
        _summary.Text = $"The profile will have {swaps} binding(s) and {blocks} blocked key(s); {same} control(s) already send the right key. " +
                        "You can change it afterwards in the keyboard view (F5) or the bindings list.";
    }

    /// <summary>What happened to the lights for LED-Next, for the status bar (null if none were sent).</summary>
    public string? LedNextResult { get; private set; }

    private void SendToLedNext()
    {
        var lights = ReadmeMapper.Lights(_rows);
        var game = _game.Text.Trim().Length > 0 ? _game.Text.Trim() : _name.Text.Trim();
        if (lights.Count == 0) { LedNextResult = "no buttons to light in LED-Next"; return; }
        try
        {
            var (how, _) = LedNextLink.Send(game, _platform.Text, _program.Text, lights);
            LedNextResult = how == LedNextDelivery.Pipe
                ? $"{lights.Count} lit control(s) sent to LED-Next (see its status bar)"
                : $"{lights.Count} lit control(s) left for LED-Next; it picks them up when it starts";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LedNextResult = "couldn't send the lights to LED-Next: " + ex.Message;
        }
    }

    // ---------- navigation ----------

    private void Show(int step)
    {
        _step = Math.Clamp(step, 0, 2);
        for (int i = 0; i < 3; i++) _page[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
        _stepText.Text = $"Step {_step + 1} of 3";
        _heading.Text = _step switch
        {
            0 => "Paste the game's controls",
            1 => "Choose the controls to use",
            _ => "Check what each panel control does",
        };
        _back.IsEnabled = _step > 0;
        _next.Content = _step == 2 ? "Create profile" : "Next";
        if (_step == 2)
        {
            Remap();
            bool running = LedNextLink.IsRunning();
            if (!_ledDefaultSet) { _led.IsChecked = running; _ledDefaultSet = true; }
            _ledNote.Text = (running ? "LED-Next is running. " : "LED-Next isn't running: it picks them up when it starts. ") +
                            $"It keeps them as the template \"UCR-Next: {_game.Text.Trim()}\" and lights them for that game when the name matches one game " +
                            "that has no lights of your own yet.";
        }
    }

    private void Next()
    {
        switch (_step)
        {
            case 0:
                if (ReadText()) Show(1);
                break;
            case 1:
                if (!_groupBoxes.Any(x => x.Box.IsChecked == true))
                {
                    MessageBox.Show(this, "Tick at least one line of controls.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }
                Show(2);
                break;
            default:
                Result = ReadmeMapper.BuildProfile(_readme!, _name.Text.Trim(), _program.Text.Trim(), _rows, _game.Text);
                if (_led.IsChecked == true) SendToLedNext();
                DialogResult = true;
                break;
        }
    }
}
