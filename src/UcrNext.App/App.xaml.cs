using System.Windows;
using System.Windows.Threading;
using UcrNext.Core;

namespace UcrNext.App;

/// <summary>
/// Startup options:
///   --background   start without showing the window (tray icon only, unless --no-tray);
///                  also --silent, --tray, -silent, /silent
///   --start        turn mapping on immediately
///   --no-tray      no notification-area icon (control it with ucrnext.exe)
///   --profiles DIR use another profile folder
///   -p / --profile "Parent,Child"   the original UCR's option: enable only that profile and start
///                  mapping, in the background (so UCR-Next can stand in for UCR.exe; see UcrCompat)
/// Only one instance runs per user; a second launch asks the first one to show its window
/// (or to start mapping, with --start) and exits.
/// </summary>
public partial class App : Application, IControlHost
{
    private Mutex? _singleInstance;
    private AppServices? _services;
    private MainViewModel? _vm;
    private MainWindow? _window;
    private TrayIcon? _tray;
    private CommandPipeServer? _pipe;
    private bool _startedInBackground;
    private bool _quitting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandled;

        var args = e.Args.ToList();
        bool background = args.Any(IsSilentArg);
        bool start = args.Contains("--start");
        bool noTray = args.Contains("--no-tray");
        int pi = args.IndexOf("--profiles");
        string? profileDir = pi >= 0 && pi + 1 < args.Count ? args[pi + 1] : null;
        int si = args.IndexOf("--settings");
        string settingsPath = si >= 0 && si + 1 < args.Count ? System.IO.Path.GetFullPath(args[si + 1]) : AppSettings.DefaultPath;
        string? ucrProfile = UcrCompat.ProfileArgument(args.Where((a, i) => !(i == pi || (pi >= 0 && i == pi + 1) || i == si || (si >= 0 && i == si + 1))).ToList());
        if (ucrProfile is not null) background = true; // called like UCR.exe by a frontend: don't pop up over the game

        _singleInstance = new Mutex(true, @"Local\UcrNext-" + Environment.UserName, out bool first);
        if (!first)
        {
            if (ucrProfile is not null)
            {
                // The running copy may still be starting up (pipe not listening yet): keep trying for a while.
                for (int i = 0; i < 20 && CommandPipe.Send("ucr " + CommandLine.Quote(ucrProfile)) is null; i++) Thread.Sleep(500);
                Shutdown();
                return;
            }
            if (start) CommandPipe.Send("start");
            else if (!background) CommandPipe.Send("show"); // --start only turns mapping on: no window over the game
            Shutdown();
            return;
        }

        _services = new AppServices(profileDir, settingsPath);
        Theming.Apply(_services.Settings.Theme);
        _vm = new MainViewModel(_services);
        _services.Hooks.PanicPressed += () => Dispatcher.InvokeAsync(() =>
        {
            if (_vm.IsMapping) { _vm.IsMapping = false; _vm.Status = "Mapping stopped by Ctrl+Alt+Pause"; }
        });

        var processor = new CommandProcessor(this);
        var api = new AutomationApi(new AutomationHost(_vm, this), work => Dispatcher.Invoke(work));
        _pipe = new CommandPipeServer(cmd => AutomationApi.IsApiCommand(cmd) ? api.Execute(cmd) : Dispatcher.Invoke(() => processor.Execute(cmd)));

        _startedInBackground = background;
        if (!noTray && (_services.Settings.ShowTrayIcon || background)) CreateTray();
        if (start || _services.Settings.StartMappingOnLaunch) _vm.IsMapping = true;
        if (ucrProfile is not null) _vm.Status = processor.Execute("ucr " + CommandLine.Quote(ucrProfile));
        if (!background) ShowWindow();
    }

    /// <summary>Start hidden in the tray: "--background", or the common installer-style spellings.</summary>
    internal static bool IsSilentArg(string a) =>
        a.TrimStart('-', '/').ToLowerInvariant() is "background" or "silent" or "tray" or "hidden" or "minimized";

    private void CreateTray()
    {
        if (_tray is not null || _vm is null) return;
        _tray = new TrayIcon(_vm, ShowWindow, RequestQuit);
    }

    /// <summary>Called from the settings menu when "Show tray icon" changes.</summary>
    public void ApplyTraySetting()
    {
        if (_services!.Settings.ShowTrayIcon) CreateTray();
        else if (!_startedInBackground) { _tray?.Dispose(); _tray = null; }
    }

    /// <summary>The window's close button: hide to the tray or exit.</summary>
    /// <summary>Minimizing hides the window to the tray (setting on and a tray icon to bring it back).</summary>
    public bool ShouldHideOnMinimize => !_quitting && _tray is not null && _services!.Settings.MinimizeToTray;

    public bool ShouldHideOnClose => !_quitting && _tray is not null && (_services!.Settings.CloseToTray || _startedInBackground);

    // ---- IControlHost (called on the UI thread) ----

    public bool IsMapping
    {
        get => _vm!.IsMapping;
        set => _vm!.IsMapping = value;
    }

    IReadOnlyList<Profile> IControlHost.Profiles => _vm!.Profiles.Select(p => p.Model).ToList();

    public IReadOnlyList<string> ActiveProfileNames => _services!.Engine.ActiveProfileNames;

    public void SetProfileEnabled(Profile profile, bool enabled)
    {
        var vm = _vm!.Profiles.FirstOrDefault(p => ReferenceEquals(p.Model, profile));
        if (vm is not null) vm.Enabled = enabled; // applied and saved at once
    }

    public void ReloadProfiles() => _vm!.Reload();

    public bool HasUnsavedChanges { get { _vm!.ApplyPending(); return _vm.HasUnsavedChanges; } }

    public void SaveProfiles() => _vm!.Save();

    public void ShowWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(_vm!, this);
            _window.Closed += (_, _) => _window = null;
            MainWindow = _window;
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = _window.RestoreState;
        _window.Activate();
    }

    public void HideWindow() => _window?.Hide();

    public bool IsQuitting => _quitting;

    /// <summary>Exit from the window or tray: asks first if there are unsaved edits.</summary>
    public void RequestQuit()
    {
        if (_quitting || _vm is null) return;
        _vm.ApplyPending();
        if (_vm.HasUnsavedChanges)
        {
            ShowWindow();
            var answer = MessageBox.Show(_window!, "Save your changes to the profiles before closing?\n\n" +
                "Yes = save, No = throw them away, Cancel = keep UCR-Next open.",
                "UCR-Next", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes) _vm.Save();
        }
        Quit();
    }

    /// <summary>Exits without asking (CLI "quit" checks for unsaved edits itself).</summary>
    public void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        // Let the pipe reply go out before shutting down.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _window?.Close();
            Shutdown();
        });
    }

    public IEnumerable<string> StatusLines() => _services!.StatusLines();

    public string ImportUcr(string path, bool perDevice) => _vm!.ImportUcr(path, perDevice).Report;

    protected override void OnExit(ExitEventArgs e)
    {
        _pipe?.Dispose();
        _tray?.Dispose();
        _services?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show(e.Exception.ToString(), "UCR-Next error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
