using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using UcrNext.Core;
using UcrNext.Devices;

namespace UcrNext.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly App _app;

    public MainWindow(MainViewModel vm, App app)
    {
        InitializeComponent();
        Theming.Prepare(this);
        _vm = vm;
        _app = app;
        DataContext = vm;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F2) { ShowPanel(); e.Handled = true; }
            else if (e.Key == Key.F3) { ShowLive(); e.Handled = true; }
            else if (e.Key == Key.F4) { ShowHealth(); e.Handled = true; }
            else if (e.Key == Key.F5) { ShowKeyboard(); e.Handled = true; }
            else if (e.Key == Key.Escape && _vm.SelectedBinding is not null && !IsDropDownOpen(e.OriginalSource as DependencyObject))
            {
                _vm.SelectedBinding = null;
                e.Handled = true;
            }
        };
        PresetList.ItemsSource = CurvePresets.All;
        _detailsTimer = new System.Windows.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(33),
            System.Windows.Threading.DispatcherPriority.Render, (_, _) => UpdateDetailsLive(), Dispatcher);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.SelectedBinding)) return;
            if (vm.SelectedBinding is not null) SideTabs.SelectedIndex = 0;
            UpdateDetailsTimer();
        };
        IsVisibleChanged += (_, _) => UpdateDetailsTimer();
        StateChanged += (_, _) => UpdateDetailsTimer();
        Closed += (_, _) => { _detailsTimer.Stop(); _vm.Services.Engine.SetLiveViewer(this, false); };
        vm.ProfilesActivated += OnProfilesActivated;
        _bannerTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _bannerTimer.Tick += (_, _) => { _bannerTimer.Stop(); ActivationBanner.Visibility = Visibility.Collapsed; };
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.Selected)) AnimateProfileSwitch(); };
        StateChanged += OnStateChanged;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(MainViewModel.GroupProfilesByType) or nameof(MainViewModel.ProfileSort)
            or nameof(MainViewModel.ProfileShow) or nameof(MainViewModel.ProfileFind)) ApplyProfileView(); };
        ((System.Collections.Specialized.INotifyCollectionChanged)ProfileList.Items).CollectionChanged += (_, _) => OnShownProfilesChanged();
        ApplyProfileView();
    }

    /// <summary>
    /// What the profile list shows and in which order: the filter and sort above it, and (View → Group profiles
    /// by game type) headings per type with that order inside each. Kept up to date as profiles change.
    /// </summary>
    private void ApplyProfileView()
    {
        if (System.Windows.Data.CollectionViewSource.GetDefaultView(_vm.Profiles) is not System.Windows.Data.ListCollectionView view) return;
        using (view.DeferRefresh())
        {
            view.GroupDescriptions.Clear();
            view.LiveGroupingProperties.Clear();
            view.LiveSortingProperties.Clear();
            view.LiveFilteringProperties.Clear();
            view.Filter = x => x is ProfileVm p && _vm.IsShown(p);
            view.LiveFilteringProperties.Add(nameof(ProfileVm.Name));
            view.LiveFilteringProperties.Add(nameof(ProfileVm.Enabled));
            view.LiveFilteringProperties.Add(nameof(ProfileVm.IsActive));
            view.IsLiveFiltering = true;
            view.CustomSort = new ProfileOrder(_vm);
            view.LiveSortingProperties.Add(nameof(ProfileVm.Name));
            if (_vm.GroupProfilesByType)
            {
                view.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ProfileVm.GameTypeGroup)));
                view.LiveGroupingProperties.Add(nameof(ProfileVm.GameTypeGroup));
                view.LiveSortingProperties.Add(nameof(ProfileVm.GameTypeGroup));
            }
            view.IsLiveGrouping = _vm.GroupProfilesByType;
            view.IsLiveSorting = true;
        }
        OnShownProfilesChanged();
        if (_vm.Selected is { } sel && ProfileList.Items.Contains(sel)) ProfileList.ScrollIntoView(sel);
    }

    private bool _shownChangedPending;

    /// <summary>Updates "2 of 9 shown" and selects the open profile again when it is back in the list.</summary>
    private void OnShownProfilesChanged()
    {
        if (_shownChangedPending) return;
        _shownChangedPending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            _shownChangedPending = false;
            int shown = ProfileList.Items.Count, all = _vm.Profiles.Count;
            ProfileCountText.Text = shown == 0 ? $"No profile matches ({all} hidden)" : $"{shown} of {all} profiles shown";
            ProfileCountText.Visibility = shown == all ? Visibility.Collapsed : Visibility.Visible;
            // By index: the list still names the hidden profile as its SelectedItem, but nothing is selected.
            if (_vm.Selected is { } sel && ProfileList.SelectedIndex < 0) ProfileList.SelectedIndex = ProfileList.Items.IndexOf(sel);
        });
    }

    /// <summary>Game type when grouped (alphabetical, "No game type" last), then the chosen order.</summary>
    private sealed class ProfileOrder(MainViewModel vm) : System.Collections.IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not ProfileVm a || y is not ProfileVm b) return 0;
            int c = vm.GroupProfilesByType ? GameTypes.Compare(a.GameTypeGroup, b.GameTypeGroup) : 0;
            if (c == 0) c = ProfileListFilter.Compare(vm.ProfileSort, a.Model, b.Model);
            return c != 0 ? c : vm.Profiles.IndexOf(a).CompareTo(vm.Profiles.IndexOf(b));
        }
    }

    /// <summary>Normal or maximized: what the window goes back to when it is shown after being minimized.</summary>
    public WindowState RestoreState { get; private set; } = WindowState.Normal;

    /// <summary>Settings → Minimize to tray: a minimized window leaves the taskbar; the tray icon brings it back.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) { RestoreState = WindowState; return; }
        if (!_app.ShouldHideOnMinimize) return;
        // Stays minimized while hidden; App.ShowWindow restores it to RestoreState.
        Dispatcher.BeginInvoke(() => { if (WindowState == WindowState.Minimized) Hide(); });
        _vm.Status = "UCR-Next is in the tray — double-click its icon to bring the window back.";
    }

    /// <summary>Slides the bindings in when another profile is selected.</summary>
    private void AnimateProfileSwitch()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BindingsPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        if (BindingsPanel.RenderTransform is TranslateTransform t)
            t.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(14, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _vm.ApplyPending();
        if (_app.IsQuitting) { base.OnClosing(e); return; }
        e.Cancel = true;
        if (_app.ShouldHideOnClose)
        {
            Hide(); // unsaved edits stay active and unsaved; they are asked about when UCR-Next exits
            _vm.Status = "UCR-Next keeps running in the background (tray icon).";
            return;
        }
        _app.RequestQuit();
    }

    // ---- Menu ----

    private void HideWindow_Click(object sender, RoutedEventArgs e)
    {
        if (!_app.ShouldHideOnClose && !_vm.ShowTrayIcon)
        {
            MessageBox.Show(this, "With no tray icon, bring the window back with:\n\n    ucrnext show", "UCR-Next");
        }
        Hide();
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => _app.RequestQuit();

    private void OpenProfiles_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(_vm.Services.Store.Directory) { UseShellExecute = true });

    private void TraySetting_Click(object sender, RoutedEventArgs e) => _app.ApplyTraySetting();

    private PanelWindow? _panel;
    private LiveWindow? _live;
    private readonly System.Windows.Threading.DispatcherTimer _bannerTimer;

    private void Live_Click(object sender, RoutedEventArgs e) => ShowLive();

    private void WindowsMouse_Click(object sender, RoutedEventArgs e) => WindowsPointer.OpenWindowsSettings();

    private void Guide_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("https://github.com/QROACHATHOME/UCR-Next#readme") { UseShellExecute = true }); }
        catch (Exception ex) { _vm.Status = "Couldn't open the browser: " + ex.Message; }
    }

    // ------------------------------------------------------------------ binding details panel

    private readonly System.Windows.Threading.DispatcherTimer _detailsTimer;

    private static bool IsDropDownOpen(DependencyObject? d)
    {
        for (; d is not null; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ComboBox { IsDropDownOpen: true }) return true;
        return false;
    }

    private void BindingRow_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BindingVm b) _vm.SelectedBinding = b;
    }

    private void CloseDetails_Click(object sender, RoutedEventArgs e) => _vm.SelectedBinding = null;

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is CurvePresets.Preset p) _vm.SelectedBinding?.ApplyPreset(p);
    }

    /// <summary>The curve's live dot runs only while a binding with a curve is shown.</summary>
    private void UpdateDetailsTimer()
    {
        bool on = IsVisible && WindowState != WindowState.Minimized && _vm.SelectedBinding is not null;
        _vm.Services.Engine.SetLiveViewer(this, on);
        if (on) _detailsTimer.Start();
        else { _detailsTimer.Stop(); DetailsCurve.SetLive(null, null); }
    }

    private void UpdateDetailsLive()
    {
        if (_vm.SelectedBinding is not { ShowCurve: true } b || b.Model.Input is not { } input)
        {
            DetailsCurve.SetLive(null, null);
            return;
        }
        // The engine's own values while the binding is active; otherwise just the control's position.
        var row = _vm.Services.Engine.GetLiveSnapshot().Bindings.FirstOrDefault(r => r.BindingId == b.Model.Id && r.Valid);
        if (row is not null)
        {
            DetailsCurve.SetLive(row.InputValue, b.Model.Mode == BindingMode.Direct ? row.OutputValue : null);
            return;
        }
        var resolved = input.Slot is { } n && _vm.Services.Engine.SlotAssignments.TryGetValue(n, out var ids) && ids[0] is { } id
            ? new InputRef(id, input.Kind, input.Index, input.Label) : input;
        DetailsCurve.SetLive(_vm.Services.Inputs.TryRead(resolved, out var v) ? v : null, null);
    }

    private void ShowLive()
    {
        ActivationBanner.Visibility = Visibility.Collapsed;
        if (_live is null)
        {
            _live = new LiveWindow(_vm) { Owner = this };
            _live.Closed += (_, _) => _live = null;
        }
        _live.Show();
        if (_live.WindowState == WindowState.Minimized) _live.WindowState = WindowState.Normal;
        _live.Activate();
    }

    private void DismissBanner_Click(object sender, RoutedEventArgs e) { _bannerTimer.Stop(); ActivationBanner.Visibility = Visibility.Collapsed; }

    /// <summary>
    /// A profile just became active. Only while UCR-Next is in front (one of its windows is active):
    /// show the banner, or open the live view if that setting is on. Never pops up over a game.
    /// </summary>
    private void OnProfilesActivated(IReadOnlyList<string> names)
    {
        bool inFront = IsActive || OwnedWindows.Cast<Window>().Any(w => w.IsActive);
        if (!inFront || !IsVisible || WindowState == WindowState.Minimized) return;
        ActivationText.Text = (names.Count == 1 ? $"\"{names[0]}\" is now active" : "Now active: " + string.Join(", ", names)) +
                              " — use your controls to see it work.";
        if (_vm.OpenLiveViewOnActivation && _live is null) { ShowLive(); return; }
        if (_live is not null) return; // already watching
        ActivationBanner.Visibility = Visibility.Visible;
        _bannerTimer.Stop();
        _bannerTimer.Start();
    }

    private void Panel_Click(object sender, RoutedEventArgs e) => ShowPanel();

    private HealthWindow? _health;

    private void Health_Click(object sender, RoutedEventArgs e) => ShowHealth();

    private KeyboardWindow? _keyboard;

    private void Keyboard_Click(object sender, RoutedEventArgs e) => ShowKeyboard();

    private void ShowKeyboard()
    {
        if (_keyboard is null)
        {
            _keyboard = new KeyboardWindow(_vm) { Owner = this };
            _keyboard.Closed += (_, _) => _keyboard = null;
        }
        _keyboard.Show();
        if (_keyboard.WindowState == WindowState.Minimized) _keyboard.WindowState = WindowState.Normal;
        _keyboard.Activate();
    }

    private void ShowHealth()
    {
        if (_health is null)
        {
            _health = new HealthWindow(_vm) { Owner = this };
            _health.Closed += (_, _) => _health = null;
        }
        _health.Show();
        _health.Activate();
    }

    private void ShowPanel()
    {
        if (_panel is null)
        {
            _panel = new PanelWindow(_vm) { Owner = this };
            _panel.Closed += (_, _) => _panel = null;
        }
        _panel.Show();
        _panel.Activate();
    }

    private void DeviceSlots_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SlotsDialog(_vm.Services.Settings.DeviceSlots, _vm.Devices.ToList(), ProfileVm.DeviceName) { Owner = this };
        if (dlg.ShowDialog() == true) _vm.ApplySlots(dlg.Result, dlg.Renames, dlg.ConvertBindings);
    }

    private void AutostartOff_Click(object sender, RoutedEventArgs e) => _vm.SetAutostart(Autostart.Mode.Off);
    private void AutostartLogon_Click(object sender, RoutedEventArgs e) => _vm.SetAutostart(Autostart.Mode.Logon);
    private void AutostartElevated_Click(object sender, RoutedEventArgs e) => _vm.SetAutostart(Autostart.Mode.Elevated);
    private void AutostartUcrNext_Click(object sender, RoutedEventArgs e) => _vm.SetAutostart(Autostart.Current(), StartProgram.UcrNext);
    private void AutostartUcr_Click(object sender, RoutedEventArgs e) => _vm.SetAutostart(Autostart.Current(), StartProgram.Ucr);

    private void ThemeSystem_Click(object sender, RoutedEventArgs e) => _vm.Theme = "System";
    private void ThemeLight_Click(object sender, RoutedEventArgs e) => _vm.Theme = "Light";
    private void ThemeDark_Click(object sender, RoutedEventArgs e) => _vm.Theme = "Dark";

    private void CliHelp_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this,
            "ucrnext.exe (next to UCR-Next.exe) controls the running app:\n\n" + CommandProcessor.Help +
            "\n\nAlso: ucrnext launch [--silent] [--start]   (--silent: straight to the tray)\n      ucrnext autostart [status|off|logon|elevated] [--program ucr|ucr-next]" +
            "\n\nUCR-Next.exe --silent starts it in the tray without showing the window.",
            "UCR-Next command line");

    private void Details_Click(object sender, RoutedEventArgs e) =>
        MessageBox.Show(this, _vm.DetailsText, "UCR-Next status");

    // ---- Profiles ----

    private void AddProfile_Click(object sender, RoutedEventArgs e) => _vm.AddProfile();

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } p) _vm.DuplicateProfile(p);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } p) return;
        if (MessageBox.Show(this, $"Delete profile \"{p.Name}\"?\n\nYou can undo this (Ctrl+Z) until you save. After saving, the file is kept in the profiles folder's \"deleted\" subfolder.",
                "UCR-Next", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            _vm.DeleteProfile(p);
    }

    private void CopyProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } p) return;
        if (SetClipboard(_vm.ProfileText(p))) _vm.Status = $"Copied profile \"{p.Name}\" — paste it with Ctrl+V (here, or into a message to share it)";
    }

    private void Paste_Click(object sender, RoutedEventArgs e) => _vm.Status = _vm.Paste(GetClipboard());

    private void ProfileList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox) return; // typing in a text box
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.C when ctrl: CopyProfile_Click(sender, e); break;
            case Key.V when ctrl: Paste_Click(sender, e); break;
            case Key.D when ctrl: DuplicateProfile_Click(sender, e); break;
            case Key.Delete: DeleteProfile_Click(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } p) return;
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export profile", FileName = SafeFileName(p.Name) + ".ucrnext.json",
            Filter = "UCR-Next profile (*.ucrnext.json)|*.ucrnext.json|JSON files (*.json)|*.json",
        };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, _vm.ProfileText(p));
        _vm.Status = $"Exported \"{p.Name}\" to {dlg.FileName}";
    }

    private void ImportProfileFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Import a UCR-Next profile",
            Filter = "UCR-Next profile (*.json)|*.json|All files|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;
        try { _vm.Status = _vm.Paste(File.ReadAllText(dlg.FileName)); }
        catch (IOException ex) { _vm.Status = "Could not read the file: " + ex.Message; }
    }

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();

    private bool SetClipboard(string text)
    {
        try { Clipboard.SetText(text); return true; }
        catch (Exception ex) { _vm.Status = "Clipboard busy, try again: " + ex.Message; return false; }
    }

    private string? GetClipboard()
    {
        try { return Clipboard.ContainsText() ? Clipboard.GetText() : null; }
        catch { return null; }
    }

    // ---- Profile settings ----

    private void AddApp_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } profile || sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button };
        foreach (var exe in ForegroundWatcher.RunningWindowedApps())
        {
            var item = new MenuItem { Header = exe };
            item.Click += (_, _) => profile.AddApplication(exe);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "(no programs with windows found)", IsEnabled = false });
        menu.IsOpen = true;
    }

    private void GameTypeBox_DropDownOpened(object sender, EventArgs e) => _vm.RaiseGameTypeChoices();

    /// <summary>Picking a type from the list applies at once (typed text applies when the box loses focus).</summary>
    private void GameTypeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ComboBox box && box.SelectedItem is string type && _vm.Selected is { } p && box.IsDropDownOpen) p.GameType = type;
    }

    private void ChooseSound_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } p) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"Sound for \"{p.Name}\"",
            Filter = "Sound files (*.wav;*.mp3;*.wma;*.m4a;*.aac)|*.wav;*.mp3;*.wma;*.m4a;*.aac|All files|*.*",
        };
        if (p.HasSound && System.IO.Path.GetDirectoryName(p.ActivationSound) is { } dir && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        if (dlg.ShowDialog(this) != true) return;
        p.ActivationSound = dlg.FileName;
        _vm.PlaySound(dlg.FileName);
    }

    private void TestSound_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { HasSound: true } p) _vm.PlaySound(p.ActivationSound);
    }

    private void ClearSound_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } p) p.ActivationSound = "";
    }

    private void Wizard_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ProfileWizard(_vm) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Result is { } profile) _vm.AddWizardProfile(profile);
    }

    private void ReadmeWizard_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new ReadmeWizard(_vm) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result is not { } profile) return;
        _vm.AddWizardProfile(profile);
        if (dlg.LedNextResult is { } led) _vm.Status += " · " + led;
        ShowKeyboard();
    }

    // ---- Devices list ----

    private static DeviceVm? DeviceOf(object sender) => (sender as FrameworkElement)?.DataContext as DeviceVm;

    private void DeviceRow_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && DeviceOf(sender) is { } d) { EditDevice(d); e.Handled = true; }
    }

    private void EditDevice_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceOf(sender) is { } d) EditDevice(d);
    }

    private void EditDevice(DeviceVm d) => new DeviceDialog(d, _vm.Catalog) { Owner = this }.ShowDialog();

    private void HideDevice_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceOf(sender) is not { } d) return;
        _vm.Catalog.SetHidden(d.DeviceId, true);
        _vm.Status = $"Hid \"{d.DisplayName}\" — tick 'Show hidden devices' under the list to see it again";
    }

    private void UnhideDevice_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceOf(sender) is { } d) _vm.Catalog.SetHidden(d.DeviceId, false);
    }

    private void CopyDeviceId_Click(object sender, RoutedEventArgs e)
    {
        if (DeviceOf(sender) is { } d && SetClipboard(d.DeviceId)) _vm.Status = "Copied " + d.DeviceId;
    }

    private void AddSkipDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } profile || sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button };
        foreach (var d in _vm.Devices.Where(d => d.DeviceId is not ("keyboard" or "mouse")))
        {
            var item = new MenuItem { Header = $"{_vm.Catalog.Alias(d.DeviceId) ?? d.Name}   ({d.DeviceId})" };
            item.Click += (_, _) => profile.AddSkipDevice(d);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "(no controllers connected — plug the device in first)", IsEnabled = false });
        menu.IsOpen = true;
    }

    private void AddXboxPassThrough_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } profile || sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button };
        foreach (var d in _vm.Devices.Where(d => XboxPassThrough.IsXInput(d.DeviceId)))
        {
            string name = _vm.Catalog.Alias(d.DeviceId) ?? d.Name;
            var item = new MenuItem { Header = $"{name}   ({d.DeviceId})" };
            item.Click += (_, _) =>
            {
                int pad = profile.AddXboxPassThrough(d.DeviceId, name);
                MessageBox.Show(this,
                    $"Added 20 bindings that copy {name} onto virtual Xbox 360 P{pad + 1}" +
                    (profile.SwapTriggers ? ", with LT and RT swapped." : ". Tick \"Swap left and right triggers\" to swap LT and RT.") +
                    "\n\nThe game must not see the real controller as well: in HidHide's configuration client, add UCR-Next.exe " +
                    "under Applications, tick the controller under Devices and turn on \"Enable device hiding\".",
                    "Pass a real Xbox controller through", MessageBoxButton.OK, MessageBoxImage.Information);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "(no Xbox controller connected — turn it on first)", IsEnabled = false });
        menu.IsOpen = true;
    }

    private void AddHideDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } profile || sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button };
        if (!_vm.HidHideInstalled)
            menu.Items.Add(new MenuItem { Header = "(HidHide isn't installed — get it from github.com/nefarius/HidHide)", IsEnabled = false });
        else
        {
            foreach (var d in _vm.Devices.Where(d => d.DeviceId.StartsWith("dinput:", StringComparison.Ordinal)))
            {
                var item = new MenuItem { Header = $"{_vm.Catalog.Alias(d.DeviceId) ?? d.Name}   ({d.DeviceId})" };
                item.Click += (_, _) => profile.AddHideDevice(d);
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "(no joysticks, wheels or pedals connected)", IsEnabled = false });
        }
        menu.IsOpen = true;
    }

    private void RemoveHideDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } profile && (sender as FrameworkElement)?.DataContext is DeviceMatch m) profile.RemoveHideDevice(m);
    }

    private void RemoveSkipDevice_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } profile && (sender as FrameworkElement)?.DataContext is DeviceMatch m) profile.RemoveSkipDevice(m);
    }

    private void ImportUcr_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Select UCR's context.xml (in the folder where UCR.exe is)",
            Filter = "UCR settings (context.xml)|context.xml|XML files (*.xml)|*.xml|All files|*.*",
        };
        if (dlg.ShowDialog(this) != true) return;

        string how = _vm.InterceptionRunning
            ? "Yes = per device through Interception (can also block keys)"
            : "Yes = per device through Raw Input (no driver; the original key still reaches the game)";
        bool perDevice = MessageBox.Show(this,
            "Keep UCR's per-keyboard / per-mouse bindings tied to the specific device?\n\n" +
            how + "\nNo = accept them from any keyboard / mouse (can block keys)",
            "Import UCR profiles", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

        try
        {
            var result = _vm.ImportUcr(dlg.FileName, perDevice);
            ShowText("UCR import report", result.Report +
                $"\n\nImported {result.Profiles.Count} profile(s). They start disabled — tick the ones you want, " +
                "or use 'ucrnext solo <profile>'. Re-importing the same file updates them and keeps your games, programs, groups and device rules.");
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not import: " + ex.Message, "Import UCR profiles", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void ShowText(string title, string text)
    {
        var box = new TextBox
        {
            Text = text, IsReadOnly = true, FontFamily = new FontFamily("Consolas"),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            TextWrapping = TextWrapping.NoWrap, Margin = new Thickness(8), VerticalContentAlignment = VerticalAlignment.Top,
        };
        var w = new Window { Title = title, Owner = this, Width = 760, Height = 480, Content = box, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Theming.Prepare(w);
        w.ShowDialog();
    }

    // ---- Groups ----

    private void AddGroup_Click(object sender, RoutedEventArgs e) => _vm.Selected?.AddGroup();

    private void AutoGroup_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is { } p) _vm.GroupByDevice(p);
    }

    private void ToggleGroup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GroupVm g) g.IsExpanded = !g.IsExpanded;
    }

    private void AddBindingToGroup_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GroupVm g) return;
        g.IsExpanded = true;
        BindInput(g.Owner.AddBinding(g));
    }

    private void GroupColor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not GroupVm g) return;
        var panel = new WrapPanel { Width = 5 * 30, Margin = new Thickness(4) };
        var menu = new ContextMenu { PlacementTarget = el };
        foreach (var hex in GroupColors.Palette)
        {
            var dot = new Ellipse
            {
                Width = 22, Height = 22, Margin = new Thickness(4), Fill = GroupColors.Brush(hex), Cursor = Cursors.Hand,
                Stroke = hex.Equals(g.Color, StringComparison.OrdinalIgnoreCase) ? (Brush)FindResource("TextFillColorPrimaryBrush") : null,
                StrokeThickness = 2, ToolTip = hex,
            };
            dot.MouseLeftButtonUp += (_, _) => { g.Color = hex; menu.IsOpen = false; };
            panel.Children.Add(dot);
        }
        menu.Items.Add(new MenuItem { Header = panel, StaysOpenOnClick = true });
        menu.IsOpen = true;
    }

    private void GroupMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not GroupVm g) return;
        var p = g.Owner;
        var menu = new ContextMenu { PlacementTarget = el };
        Add(menu, "Add binding to this group", () => { g.IsExpanded = true; BindInput(p.AddBinding(g)); });
        Add(menu, "Copy this group's bindings", () =>
        {
            if (SetClipboard(_vm.BindingsText(g.Bindings))) _vm.Status = $"Copied {g.Bindings.Count} binding(s) — paste them into any profile";
        }, g.Bindings.Count > 0);
        Add(menu, "Paste bindings into this group", () => _vm.Status = _vm.Paste(GetClipboard(), g));
        if (g.IsGroup)
        {
            menu.Items.Add(new Separator());
            int i = p.Model.Groups.IndexOf(g.Model!);
            Add(menu, "Move group up", () => p.MoveGroup(g, -1), i > 0);
            Add(menu, "Move group down", () => p.MoveGroup(g, +1), i < p.Model.Groups.Count - 1);
            menu.Items.Add(new Separator());
            Add(menu, "Delete group (keeps its bindings)", () => p.RemoveGroup(g));
        }
        menu.IsOpen = true;
    }

    private static void Add(ContextMenu menu, string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    // ---- Bindings ----

    private void AddBinding_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Selected is not { } p) return;
        BindInput(p.AddBinding());
    }

    private void DeleteBinding_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BindingVm b) b.Owner.RemoveBinding(b);
    }

    private void BindingMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.DataContext is not BindingVm b) return;
        var menu = new ContextMenu { PlacementTarget = el };
        Add(menu, "Copy", () => { if (SetClipboard(_vm.BindingsText(new[] { b }))) _vm.Status = $"Copied \"{b.Name}\" — paste it into any profile"; });
        Add(menu, "Duplicate", () => b.Owner.DuplicateBinding(b));
        var move = new MenuItem { Header = "Move to group" };
        foreach (var g in b.Owner.GroupChoices)
        {
            var target = g;
            var item = new MenuItem
            {
                Header = g.Name, IsChecked = ReferenceEquals(g, b.Group),
                Icon = new Ellipse { Width = 10, Height = 10, Fill = g.Brush },
            };
            item.Click += (_, _) => b.Group = target;
            move.Items.Add(item);
        }
        var newGroup = new MenuItem { Header = "New group…" };
        newGroup.Click += (_, _) => b.Group = b.Owner.AddGroup();
        move.Items.Add(new Separator());
        move.Items.Add(newGroup);
        menu.Items.Add(move);
        menu.Items.Add(new Separator());
        Add(menu, "Delete", () => b.Owner.RemoveBinding(b));
        menu.IsOpen = true;
    }

    private void BindInput_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BindingVm b) BindInput(b);
    }

    private void BindExtra_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BindingVm.ExtraSlot slot) return;
        var dlg = new BindDialog(_vm.Services.Inputs, _vm.InterceptionRunning, _vm.Services.Hooks.DrainDiagnostics) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Captured is { } input) slot.Owner.SetExtra(slot.Index, _vm.UseSlot(input));
    }

    private void BindingSettings_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BindingVm b) new SettingsDialog(b) { Owner = this }.ShowDialog();
    }

    private void BindInput(BindingVm binding)
    {
        var dlg = new BindDialog(_vm.Services.Inputs, _vm.InterceptionRunning, _vm.Services.Hooks.DrainDiagnostics) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Captured is { } input) binding.SetInput(_vm.UseSlot(input));
    }
}
