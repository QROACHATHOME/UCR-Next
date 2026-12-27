using System.Diagnostics;
using System.Text.Json;
using UcrNext.Core;

namespace UcrNext.Devices;

/// <summary>
/// Hides devices from games through the HidHide driver's command line (HidHideCLI.exe), on a background thread.
/// UCR-Next registers itself as a program that still sees hidden devices, remembers in a file which devices it
/// hid (so they are unhidden again after a crash, at the next start) and never touches devices it didn't hide.
/// </summary>
public sealed class HidHideController : IDisposable
{
    private readonly string _statePath;
    private readonly string _appPath;
    private readonly object _lock = new();
    private readonly AutoResetEvent _wake = new(false);
    private HashSet<string> _hidden;      // instance paths UCR-Next has hidden (persisted)
    private HashSet<string> _wanted = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool _running = true;
    private readonly Thread _worker;

    public HidHideController(string statePath, string? cliPath = null)
    {
        _statePath = statePath;
        _appPath = Environment.ProcessPath ?? "";
        CliPath = cliPath ?? FindCli();
        _hidden = Load(statePath);
        Status = CliPath is null ? "HidHide: not installed" : _hidden.Count > 0 ? "HidHide: unhiding devices left hidden last time" : "HidHide: ready";
        _worker = new Thread(Work) { IsBackground = true, Name = "UcrNext HidHide" };
        _worker.Start();
        if (_hidden.Count > 0) _wake.Set(); // left hidden by a crash: unhide unless a profile still wants them
    }

    public string? CliPath { get; }
    public bool IsAvailable => CliPath is not null;
    public string Status { get; private set; }

    /// <summary>Instance paths hidden by UCR-Next right now.</summary>
    public IReadOnlyCollection<string> Hidden { get { lock (_lock) return _hidden.ToList(); } }

    /// <summary>The devices (instance paths) that should be hidden now; the change is made in the background.</summary>
    public void Want(IEnumerable<string> instancePaths)
    {
        var set = new HashSet<string>(instancePaths.Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase);
        lock (_lock)
        {
            if (set.SetEquals(_wanted)) return;
            _wanted = set;
        }
        _wake.Set();
    }

    /// <summary>Unhides everything UCR-Next hid, waiting for it (at exit).</summary>
    public void UnhideAll()
    {
        lock (_lock) _wanted = new(StringComparer.OrdinalIgnoreCase);
        Sync();
    }

    private void Work()
    {
        while (_running)
        {
            bool ok = Sync();
            _wake.WaitOne(ok ? Timeout.Infinite : 5000); // retry while HidHide can't be reached
        }
    }

    private readonly object _syncLock = new();

    /// <summary>Makes HidHide match what is wanted. False if HidHide couldn't be changed (try again later).</summary>
    private bool Sync()
    {
        lock (_syncLock)
        {
            HashSet<string> wanted, hidden;
            lock (_lock) { wanted = new(_wanted, StringComparer.OrdinalIgnoreCase); hidden = new(_hidden, StringComparer.OrdinalIgnoreCase); }
            var hide = wanted.Except(hidden, StringComparer.OrdinalIgnoreCase).ToList();
            var unhide = hidden.Except(wanted, StringComparer.OrdinalIgnoreCase).ToList();
            if (hide.Count == 0 && unhide.Count == 0) return true;
            if (CliPath is null)
            {
                Status = "HidHide: not installed (needed to hide devices from games)";
                return true; // nothing to retry
            }
            var args = HiddenDevices.Commands(_appPath, hide, unhide, cloakOn: hide.Count > 0);
            var (ok, output) = Run(args);
            if (!ok)
            {
                Status = output.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
                    ? "HidHide: can't change it while HidHide's configuration program is open — close it"
                    : "HidHide: failed — " + output.Trim();
                return false;
            }
            lock (_lock) _hidden = wanted;
            Save(_statePath, wanted);
            Status = wanted.Count == 0 ? "HidHide: no devices hidden" : $"HidHide: hiding {wanted.Count} device{(wanted.Count == 1 ? "" : "s")} from games";
            return true;
        }
    }

    private (bool Ok, string Output) Run(List<string> args)
    {
        try
        {
            var psi = new ProcessStartInfo(CliPath!)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(10000)) { try { p.Kill(); } catch { } return (false, "HidHideCLI did not answer"); }
            string output = stdout.Result + stderr.Result;
            return (p.ExitCode == 0, output);
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>HidHideCLI.exe in HidHide's install folder (with or without the x64 subfolder), or null.</summary>
    public static string? FindCli()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var p in new[]
                 {
                     Path.Combine(pf, "Nefarius Software Solutions", "HidHide", "x64", "HidHideCLI.exe"),
                     Path.Combine(pf, "Nefarius Software Solutions", "HidHide", "HidHideCLI.exe"),
                 })
            if (File.Exists(p)) return p;
        return null;
    }

    private static HashSet<string> Load(string path)
    {
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<List<string>>(File.ReadAllText(path)) is { } list)
                return new(list, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return new(StringComparer.OrdinalIgnoreCase);
    }

    private static void Save(string path, IEnumerable<string> hidden)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(hidden.OrderBy(h => h).ToList()));
        }
        catch { }
    }

    public void Dispose()
    {
        UnhideAll();
        _running = false;
        _wake.Set();
        _worker.Join(1000);
    }
}
