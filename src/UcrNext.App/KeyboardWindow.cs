using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using UcrNext.Core;
using UcrNext.Devices;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using KeyAction = UcrNext.App.ProfileVm.KeyAction;

namespace UcrNext.App;

/// <summary>
/// A picture of a keyboard for one profile: click a key (or press it, on the keyboard or the panel) and
/// choose whether games get it, never get it, or get another key instead. For emulators whose keys can't
/// be changed: block the keys the panel sends that the game would misread, or swap them for the ones it wants.
/// </summary>
public sealed class KeyboardWindow : Window
{
    private const double U = 46; // one key width in pixels

    private static readonly Brush KeyBrush = new SolidColorBrush(Color.FromArgb(0x38, 0x80, 0x80, 0x80));
    private static readonly Brush BlockBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x45, 0x45));
    private static readonly Brush SwapBrush = new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6));
    private static readonly Brush SentBrush = new SolidColorBrush(Color.FromRgb(0x22, 0xA0, 0x4B));
    private static readonly Brush UsedBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0xB0, 0x20));
    private static readonly Brush PressedBrush = new SolidColorBrush(Color.FromArgb(0xD0, 0xFF, 0xFF, 0xFF));
    private static readonly Brush White = Brushes.White;

    /// <summary>One key on the drawing: position and size in key units.</summary>
    private sealed record KeySpec(double X, double Y, double W, double H, int Vk, string Label);

    private sealed class KeyView
    {
        public required KeySpec Spec;
        public required Border Box;
        public required TextBlock Main;
        public required TextBlock Sub;
    }

    private readonly MainViewModel _vm;
    private readonly ComboBox _profileBox = new() { MinWidth = 240, DisplayMemberPath = "Name", VerticalAlignment = VerticalAlignment.Center };
    private readonly Canvas _canvas = new();
    private readonly List<KeyView> _keys = new();
    private readonly HashSet<int> _pressed = new();
    private readonly TextBlock _keyTitle = new() { FontSize = 20, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly RadioButton _pass = new() { GroupName = "keyaction", Content = "Let it through — games get this key" };
    private readonly RadioButton _block = new() { GroupName = "keyaction", Content = "Block it — games never get this key", Margin = new Thickness(0, 6, 0, 0) };
    private readonly RadioButton _swap = new() { GroupName = "keyaction", Content = "Block it and send this key instead:", Margin = new Thickness(0, 6, 0, 0) };
    private readonly ComboBox _target = new() { Margin = new Thickness(28, 4, 0, 0), MinWidth = 180, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _pickHint = new()
    {
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(28, 6, 0, 0), FontWeight = FontWeights.SemiBold,
        Text = "Now click the key games should get instead (or press it, or pick it from the list).",
    };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0), Opacity = 0.85 };
    private readonly StackPanel _details = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold };
    private readonly DispatcherTimer _timer;
    private Guid? _profileId;
    private int _selectedVk;
    private bool _updating;
    /// <summary>"Send instead" was chosen for this key, but the key to send isn't picked yet.</summary>
    private int _pendingSwap;

    public KeyboardWindow(MainViewModel vm)
    {
        _vm = vm;
        Theming.Prepare(this);
        Title = "Keyboard — block and swap keys";
        Width = 1500; Height = 720; MinWidth = 900; MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---- top: profile and explanation ----
        var top = new StackPanel { Margin = new Thickness(18, 14, 18, 6) };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = "Profile", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) });
        row.Children.Add(_profileBox);
        var clear = new Button { Content = "Let every key through", Margin = new Thickness(12, 0, 0, 0), ToolTip = "Unblock all keys of this profile and remove its key swaps" };
        clear.Click += (_, _) => ClearAll();
        row.Children.Add(clear);
        top.Children.Add(row);
        top.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0),
            Text = "For games and emulators whose keys can't be changed. Click a key, or press it on your keyboard or arcade panel, " +
                   "then choose what games get: the key, nothing (blocked), or another key in its place. This only applies while the profile is " +
                   "active and mapping is on, and only to keys from any keyboard — keys UCR-Next sends itself always get through. " +
                   "Ctrl+Alt+Pause always stops mapping.",
        });
        _hint.Margin = new Thickness(0, 6, 0, 0);
        _hint.Text = "Keys are not blocked while a UCR-Next window is in front: try it in the game (or Notepad).";
        top.Children.Add(_hint);

        // ---- keyboard drawing ----
        BuildKeys();
        var legend = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        legend.Children.Add(Legend(BlockBrush, null, "blocked"));
        legend.Children.Add(Legend(SwapBrush, null, "swapped for another key"));
        legend.Children.Add(Legend(KeyBrush, SentBrush, "sent by this profile"));
        legend.Children.Add(Legend(KeyBrush, UsedBrush, "used by another binding (e.g. a key → Xbox button)"));
        var board = new StackPanel { Margin = new Thickness(18, 8, 12, 12) };
        board.Children.Add(new Viewbox { Child = _canvas, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.Both, HorizontalAlignment = HorizontalAlignment.Left, MaxHeight = 6.5 * U * 1.35 });
        board.Children.Add(legend);
        _summary.Margin = new Thickness(0, 10, 0, 0);
        board.Children.Add(_summary);

        // ---- side: the selected key ----
        _target.ItemsSource = VirtualKeys.Known.Where(k => !MappingEngine.NeverBlocked(k.Vk)).Select(k => new KeyChoice(k.Vk, k.Name)).ToList();
        _target.DisplayMemberPath = nameof(KeyChoice.Name);
        _pass.Checked += (_, _) => Apply(KeyAction.PassThrough);
        _block.Checked += (_, _) => Apply(KeyAction.Block);
        _swap.Checked += (_, _) => Apply(KeyAction.SendInstead);
        _target.SelectionChanged += (_, _) => { if (_target.SelectedItem is not null) Apply(KeyAction.SendInstead, fromList: true); }; // picking a key means "send this instead"
        _details.Children.Add(_keyTitle);
        _details.Children.Add(new TextBlock { Text = "What games get when this key is pressed:", Margin = new Thickness(0, 10, 0, 6), Opacity = 0.85 });
        _details.Children.Add(_pass);
        _details.Children.Add(_block);
        _details.Children.Add(_swap);
        _details.Children.Add(_target);
        _details.Children.Add(_pickHint);
        _details.Children.Add(_info);
        var side = new StackPanel { Margin = new Thickness(6, 8, 18, 12) };
        side.Children.Add(new TextBlock { Text = "Click a key, or press it.", TextWrapping = TextWrapping.Wrap, Opacity = 0.8, Margin = new Thickness(0, 0, 0, 10) });
        side.Children.Add(_details);

        var save = new Button { Content = "Save profiles", MinWidth = 110, ToolTip = "Save, like Save in the main window" };
        save.Click += (_, _) => _vm.Save();
        var close = new Button { Content = "Close", MinWidth = 90, Margin = new Thickness(6, 0, 0, 0) };
        close.Click += (_, _) => Close();
        var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 4, 18, 14) };
        bottom.Children.Add(save);
        bottom.Children.Add(close);

        var middle = new Grid();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(310) });
        var boardScroll = new ScrollViewer { Content = board, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var sideScroll = new ScrollViewer { Content = side, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetColumn(sideScroll, 1);
        middle.Children.Add(boardScroll);
        middle.Children.Add(sideScroll);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(middle);
        Content = root;

        _profileBox.ItemsSource = vm.Profiles;
        _profileBox.SelectionChanged += (_, _) =>
        {
            if (_profileBox.SelectedItem is not ProfileVm p) return;
            _profileId = p.Model.Id;
            if (!ReferenceEquals(p, _vm.Selected)) _vm.Selected = p;
            Refresh();
        };
        _profileBox.SelectedItem = _vm.Selected ?? _vm.Profiles.FirstOrDefault();

        PreviewKeyDown += OnKeyDown;
        PreviewKeyUp += OnKeyUp;
        Deactivated += (_, _) => { _pressed.Clear(); Refresh(); };
        // Undo, Revert and edits in the main window replace or change the profile: keep the drawing current.
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Normal, (_, _) => Refresh(), Dispatcher);
        Loaded += (_, _) => _timer.Start();
        Closed += (_, _) => _timer.Stop();
    }

    private sealed record KeyChoice(int Vk, string Name);

    private ProfileVm? Profile
    {
        get
        {
            var p = _vm.Profiles.FirstOrDefault(x => x.Model.Id == _profileId);
            if (p is not null && !ReferenceEquals(_profileBox.SelectedItem, p)) _profileBox.SelectedItem = p; // replaced by undo
            return p;
        }
    }

    // ---------- the drawing ----------

    private static IEnumerable<KeySpec> Layout()
    {
        KeySpec K(double x, double y, int vk, string label, double w = 1, double h = 1) => new(x, y, w, h, vk, label);
        // Function row
        yield return K(0, 0, 0x1B, "Esc");
        for (int i = 0; i < 12; i++) yield return K(2 + i + (i / 4) * 0.5, 0, 0x70 + i, "F" + (i + 1));
        yield return K(15.25, 0, 0x2C, "PrtSc"); yield return K(16.25, 0, 0x91, "ScrLk"); yield return K(17.25, 0, 0x13, "Pause");
        // Number row
        yield return K(0, 1.25, 0xC0, "`");
        for (int i = 1; i <= 10; i++) yield return K(i, 1.25, i == 10 ? '0' : '0' + i, (i % 10).ToString());
        yield return K(11, 1.25, 0xBD, "-"); yield return K(12, 1.25, 0xBB, "="); yield return K(13, 1.25, 0x08, "Backspace", 2);
        // Letters
        yield return K(0, 2.25, 0x09, "Tab", 1.5);
        string q = "QWERTYUIOP";
        for (int i = 0; i < q.Length; i++) yield return K(1.5 + i, 2.25, q[i], q[i].ToString());
        yield return K(11.5, 2.25, 0xDB, "["); yield return K(12.5, 2.25, 0xDD, "]"); yield return K(13.5, 2.25, 0xDC, "\\", 1.5);
        yield return K(0, 3.25, 0x14, "Caps", 1.75);
        string a = "ASDFGHJKL";
        for (int i = 0; i < a.Length; i++) yield return K(1.75 + i, 3.25, a[i], a[i].ToString());
        yield return K(10.75, 3.25, 0xBA, ";"); yield return K(11.75, 3.25, 0xDE, "'"); yield return K(12.75, 3.25, 0x0D, "Enter", 2.25);
        yield return K(0, 4.25, 0xA0, "Shift", 2.25);
        string z = "ZXCVBNM";
        for (int i = 0; i < z.Length; i++) yield return K(2.25 + i, 4.25, z[i], z[i].ToString());
        yield return K(9.25, 4.25, 0xBC, ","); yield return K(10.25, 4.25, 0xBE, "."); yield return K(11.25, 4.25, 0xBF, "/");
        yield return K(12.25, 4.25, 0xA1, "Shift", 2.75);
        yield return K(0, 5.25, 0xA2, "Ctrl", 1.25); yield return K(1.25, 5.25, 0x5B, "Win", 1.25); yield return K(2.5, 5.25, 0xA4, "Alt", 1.25);
        yield return K(3.75, 5.25, 0x20, "Space", 6.25);
        yield return K(10, 5.25, 0xA5, "Alt", 1.25); yield return K(11.25, 5.25, 0x5C, "Win", 1.25); yield return K(12.5, 5.25, 0x5D, "Menu", 1.25);
        yield return K(13.75, 5.25, 0xA3, "Ctrl", 1.25);
        // Navigation and arrows
        yield return K(15.25, 1.25, 0x2D, "Ins"); yield return K(16.25, 1.25, 0x24, "Home"); yield return K(17.25, 1.25, 0x21, "PgUp");
        yield return K(15.25, 2.25, 0x2E, "Del"); yield return K(16.25, 2.25, 0x23, "End"); yield return K(17.25, 2.25, 0x22, "PgDn");
        yield return K(16.25, 4.25, 0x26, "↑");
        yield return K(15.25, 5.25, 0x25, "←"); yield return K(16.25, 5.25, 0x28, "↓"); yield return K(17.25, 5.25, 0x27, "→");
        // Numeric keypad
        yield return K(18.5, 1.25, 0x90, "Num"); yield return K(19.5, 1.25, 0x6F, "/"); yield return K(20.5, 1.25, 0x6A, "*"); yield return K(21.5, 1.25, 0x6D, "-");
        yield return K(18.5, 2.25, 0x67, "7"); yield return K(19.5, 2.25, 0x68, "8"); yield return K(20.5, 2.25, 0x69, "9"); yield return K(21.5, 2.25, 0x6B, "+", 1, 2);
        yield return K(18.5, 3.25, 0x64, "4"); yield return K(19.5, 3.25, 0x65, "5"); yield return K(20.5, 3.25, 0x66, "6");
        yield return K(18.5, 4.25, 0x61, "1"); yield return K(19.5, 4.25, 0x62, "2"); yield return K(20.5, 4.25, 0x63, "3"); yield return K(21.5, 4.25, 0x0D, "Enter", 1, 2);
        yield return K(18.5, 5.25, 0x60, "0", 2); yield return K(20.5, 5.25, 0x6E, ".");
    }

    private void BuildKeys()
    {
        const double gap = 4;
        foreach (var k in Layout())
        {
            var main = new TextBlock { Text = k.Label, FontSize = k.Label.Length > 3 ? 12 : 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };
            var sub = new TextBlock { FontSize = k.W < 1.5 ? 9 : 10.5, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(main);
            stack.Children.Add(sub);
            var box = new Border
            {
                Width = k.W * U - gap, Height = k.H * U - gap, CornerRadius = new CornerRadius(5),
                Background = KeyBrush, BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent,
                Child = stack, Cursor = Cursors.Hand, Padding = new Thickness(2, 0, 2, 0),
            };
            var view = new KeyView { Spec = k, Box = box, Main = main, Sub = sub };
            box.MouseLeftButtonDown += (_, e) => { Select(k.Vk); e.Handled = true; };
            Canvas.SetLeft(box, k.X * U);
            Canvas.SetTop(box, k.Y * U);
            _canvas.Children.Add(box);
            _keys.Add(view);
        }
        _canvas.Width = 22.5 * U;
        _canvas.Height = 6.25 * U;
    }

    private static FrameworkElement Legend(Brush fill, Brush? border, string text)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 18, 4) };
        p.Children.Add(new Border { Width = 18, Height = 18, CornerRadius = new CornerRadius(3), Background = fill, BorderBrush = border ?? Brushes.Transparent, BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 6, 0) });
        p.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return p;
    }

    /// <summary>Colours and labels every key from the profile; fills in the selected key's details.</summary>
    private void Refresh()
    {
        var p = Profile;
        var sent = new Dictionary<int, List<string>>();
        var used = new Dictionary<int, List<string>>();
        if (p is not null)
        {
            foreach (var b in p.Model.Bindings.Where(b => b.Enabled))
            {
                if (b.Output is { Target: OutputTarget.Keyboard } o) Add(sent, o.Index, b.Name);
                foreach (var i in b.ExtraInputs.Prepend(b.Input))
                    if (i is { DeviceId: KeyboardMouseHookProvider.KeyboardId, Kind: InputKind.Button } && !ProfileVm.IsKeySwap(b, i.Index))
                        Add(used, i.Index, b.Name);
            }
        }
        int blocked = 0, swapped = 0;
        foreach (var k in _keys)
        {
            int vk = k.Spec.Vk;
            var action = p?.ActionOf(vk) ?? KeyAction.PassThrough;
            bool pressed = _pressed.Contains(vk);
            k.Box.Background = pressed ? PressedBrush : action switch { KeyAction.Block => BlockBrush, KeyAction.SendInstead => SwapBrush, _ => KeyBrush };
            k.Main.Foreground = pressed ? Brushes.Black : action == KeyAction.PassThrough ? (Brush)TextBrush : White;
            k.Sub.Foreground = k.Main.Foreground;
            k.Sub.Text = action switch
            {
                KeyAction.Block => k.Spec.W >= 1.5 ? "blocked" : "off",
                KeyAction.SendInstead => "→ " + ShortName(p!.KeySwap(vk)!.Model.Output!.Index),
                _ => "",
            };
            k.Sub.Visibility = k.Sub.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            k.Box.BorderBrush = vk == _selectedVk ? AccentBrush
                : sent.ContainsKey(vk) ? SentBrush
                : used.ContainsKey(vk) ? UsedBrush
                : Brushes.Transparent;
            k.Box.BorderThickness = new Thickness(vk == _selectedVk ? 3 : 2);
            var tip = new List<string> { VirtualKeys.Name(vk) };
            if (sent.TryGetValue(vk, out var s)) tip.Add("Sent by: " + string.Join(", ", s));
            if (used.TryGetValue(vk, out var u)) tip.Add("Read by: " + string.Join(", ", u));
            k.Box.ToolTip = string.Join("\n", tip);
        }
        if (p is not null)
        {
            blocked = p.Model.BlockedKeys.Count;
            swapped = p.Bindings.Count(b => b.Model.Input is { } i && ProfileVm.IsKeySwap(b.Model, i.Index) && b.Model.Block && b.Model.Enabled);
        }
        _summary.Text = p is null ? "No profile selected." :
            blocked == 0 && swapped == 0 ? $"\"{p.Name}\" lets every key through." :
            $"\"{p.Name}\": {Count(blocked, "key")} blocked, {Count(swapped, "key")} swapped.";
        UpdateDetails(p, sent, used);
    }

    private static string Count(int n, string what) => n == 1 ? $"1 {what}" : $"{n} {what}s";

    private static void Add(Dictionary<int, List<string>> map, int vk, string name)
    {
        if (!map.TryGetValue(vk, out var l)) map[vk] = l = new List<string>();
        if (!l.Contains(name)) l.Add(name);
    }

    private static string ShortName(int vk)
    {
        var n = VirtualKeys.Name(vk);
        return n.StartsWith("Numpad ") ? "Num " + n[7..] : n;
    }

    private Brush TextBrush => TryFindResource("TextFillColorPrimaryBrush") as Brush ?? Foreground ?? Brushes.Black;
    private Brush AccentBrush => TryFindResource("AccentFillColorDefaultBrush") as Brush ?? SwapBrush;

    // ---------- the selected key ----------

    private void Select(int vk)
    {
        if (_pendingSwap != 0 && vk != _pendingSwap && Profile is { } p)
        {
            // Choosing the key to send: the selection stays on the key being swapped.
            if (MappingEngine.NeverBlocked(vk)) return;
            _pendingSwap = 0;
            p.SetKeyAction(_selectedVk, KeyAction.SendInstead, vk);
            Refresh();
            return;
        }
        if (vk != _selectedVk) _pendingSwap = 0;
        _selectedVk = vk;
        Refresh();
    }

    private void UpdateDetails(ProfileVm? p, Dictionary<int, List<string>> sent, Dictionary<int, List<string>> used)
    {
        if (p is null || _selectedVk == 0) { _details.Visibility = Visibility.Collapsed; return; }
        _details.Visibility = Visibility.Visible;
        int vk = _selectedVk;
        _keyTitle.Text = VirtualKeys.Name(vk);
        bool never = MappingEngine.NeverBlocked(vk);
        var action = p.ActionOf(vk);
        _updating = true;
        try
        {
            bool pending = _pendingSwap == vk && action != KeyAction.SendInstead;
            _pass.IsChecked = action == KeyAction.PassThrough && !pending;
            _block.IsChecked = action == KeyAction.Block && !pending;
            _swap.IsChecked = action == KeyAction.SendInstead || pending;
            _block.IsEnabled = _swap.IsEnabled = !never;
            if (action == KeyAction.SendInstead && p.KeySwap(vk)?.Model.Output is { } o && !_target.IsDropDownOpen)
                _target.SelectedItem = ((IEnumerable<KeyChoice>)_target.ItemsSource).FirstOrDefault(c => c.Vk == o.Index);
            _target.IsEnabled = !never;
        }
        finally { _updating = false; }

        var lines = new List<string>();
        if (never) lines.Add("Pause can't be blocked: Ctrl+Alt+Pause always stops mapping.");
        if (sent.TryGetValue(vk, out var s)) lines.Add("This profile sends this key: " + string.Join(", ", s) + ". Those always get through, even if the key is blocked.");
        if (used.TryGetValue(vk, out var u)) lines.Add("Also read by: " + string.Join(", ", u) + ". Blocking the key doesn't stop those bindings.");
        if (action == KeyAction.SendInstead) lines.Add("The swap is a binding in the profile's list (with Block on): you can also edit or delete it there.");
        _pickHint.Visibility = _pendingSwap == vk ? Visibility.Visible : Visibility.Collapsed;
        _info.Text = string.Join("\n\n", lines);
        _info.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Apply(KeyAction action, bool fromList = false)
    {
        if (_updating || Profile is not { } p || _selectedVk == 0) return;
        _pendingSwap = 0;
        if (action == KeyAction.SendInstead)
        {
            if (!fromList || _target.SelectedItem is not KeyChoice c)
            {
                // The radio button: the next key clicked or pressed (or picked from the list) is the one to send.
                _pendingSwap = _selectedVk;
                if (p.ActionOf(_selectedVk) != KeyAction.SendInstead)
                {
                    _updating = true;
                    _target.SelectedItem = null; // so any pick counts as a change
                    _updating = false;
                }
                Refresh();
                return;
            }
            if (c.Vk == _selectedVk) { p.SetKeyAction(_selectedVk, KeyAction.PassThrough); Refresh(); return; }
            p.SetKeyAction(_selectedVk, KeyAction.SendInstead, c.Vk);
        }
        else p.SetKeyAction(_selectedVk, action);
        Refresh();
    }

    private void ClearAll()
    {
        if (Profile is not { } p) return;
        var vks = p.Model.BlockedKeys.ToList();
        vks.AddRange(p.Bindings.Where(b => b.Model.Input is { } i && ProfileVm.IsKeySwap(b.Model, i.Index) && b.Model.Block).Select(b => b.Model.Input!.Index));
        if (vks.Count == 0) return;
        if (MessageBox.Show(this, $"Let every key through in \"{p.Name}\"? This unblocks {Count(p.Model.BlockedKeys.Count, "key")} and removes its key swaps (Undo in the main window brings them back).",
                "Keyboard", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        foreach (int vk in vks.Distinct()) p.SetKeyAction(vk, KeyAction.PassThrough);
        Refresh();
    }

    // ---------- pressing keys selects them ----------

    private static int VkOf(KeyEventArgs e)
    {
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, _ => e.Key };
        return KeyInterop.VirtualKeyFromKey(key);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (_target.IsDropDownOpen || _profileBox.IsDropDownOpen) return; // typing in a list
        int vk = VkOf(e);
        if (vk is <= 0 or >= 256) return;
        e.Handled = true; // Tab, arrows, Alt… select keys here instead of moving the focus
        if (_pressed.Add(vk) || _selectedVk != vk) Select(vk);
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        int vk = VkOf(e);
        if (vk is <= 0 or >= 256) return;
        if (_target.IsDropDownOpen || _profileBox.IsDropDownOpen) return;
        e.Handled = true;
        if (!_pressed.Remove(vk)) _selectedVk = vk; // Print Screen only sends "up"
        Refresh();
    }
}
