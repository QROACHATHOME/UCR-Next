using System.Diagnostics;
using System.Security;
using Microsoft.Win32;
using UcrNext.Core;

namespace UcrNext.Devices;

/// <summary>
/// Start UCR-Next silently when the user logs on. Two modes:
/// <list type="bullet">
/// <item>Logon: HKCU Run key, no admin rights needed.</item>
/// <item>Elevated: a Task Scheduler logon task with highest privileges, so UCR-Next can also send
/// input to games running as administrator. Creating/removing it shows one UAC prompt.</item>
/// </list>
/// A real Windows service is deliberately not used: services run in session 0, where they cannot
/// see the user's keyboard/mouse or send input to the user's desktop.
/// Either mode can start UCR-Next.exe or its copy UCR.exe (see <see cref="StartProgram"/>). The choice is
/// remembered in the registry, so turning the start with Windows off and on again keeps it.
/// </summary>
public static class Autostart
{
    public const string Name = "UCR-Next";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ChoiceKey = @"Software\UCR-Next";
    private const string ChoiceValue = "StartProgram";
    public const string LaunchArgs = "--background --start";

    public enum Mode { Off, Logon, Elevated }

    public static Mode Current()
    {
        if (TaskExists()) return Mode.Elevated;
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Name) is string ? Mode.Logon : Mode.Off;
    }

    /// <summary>The program that starts with Windows ("UCR-Next.exe" or "UCR.exe"): from the current entry, else the remembered choice.</summary>
    public static string CurrentProgram()
    {
        if (StartProgram.FromCommand(TaskCommand()) is { } inTask) return inTask;
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
            if (StartProgram.FromCommand(run?.GetValue(Name) as string) is { } inRun) return inRun;
        using var k = Registry.CurrentUser.OpenSubKey(ChoiceKey);
        return StartProgram.Parse(k?.GetValue(ChoiceValue) as string) ?? StartProgram.UcrNext;
    }

    /// <summary>Path of UCR-Next.exe (works when called from the app or from the CLI next to it).</summary>
    public static string AppExe()
    {
        string here = Path.Combine(AppContext.BaseDirectory, "UCR-Next.exe");
        return File.Exists(here) ? here : Environment.ProcessPath!;
    }

    /// <summary>
    /// Applies the mode, starting <paramref name="program"/> ("UCR-Next.exe" or "UCR.exe"; null keeps the
    /// current choice). Returns an error message, or null on success.
    /// </summary>
    public static string? Set(Mode mode, string? program = null)
    {
        try
        {
            program ??= CurrentProgram();
            string exe = AppExe();
            if (program == StartProgram.Ucr)
            {
                exe = Path.Combine(Path.GetDirectoryName(exe)!, StartProgram.Ucr);
                if (!File.Exists(exe) && mode != Mode.Off) return $"{StartProgram.Ucr} was not found next to UCR-Next.exe";
            }
            // Already set up exactly like this: no needless administrator prompt.
            bool taskIsRight = mode == Mode.Elevated && string.Equals(TaskCommand(), exe, StringComparison.OrdinalIgnoreCase);

            // Remove whatever is there first so only one autostart entry exists.
            if (mode != Mode.Elevated && TaskExists())
            {
                var err = RunSchtasksElevated($"/Delete /TN \"{Name}\" /F");
                if (err is not null) return err;
            }
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (mode == Mode.Logon) k.SetValue(Name, $"\"{exe}\" {LaunchArgs}");
                else k.DeleteValue(Name, false);
            }
            if (mode == Mode.Elevated && !taskIsRight)
            {
                string xml = Path.Combine(Path.GetTempPath(), "ucrnext-task.xml");
                File.WriteAllText(xml, TaskXml(exe), System.Text.Encoding.Unicode);
                var err = RunSchtasksElevated($"/Create /TN \"{Name}\" /XML \"{xml}\" /F");
                try { File.Delete(xml); } catch { }
                if (err is not null) return err;
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ChoiceKey)) k.SetValue(ChoiceValue, program);
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    private static bool TaskExists() => QueryTask() is not null;

    /// <summary>The path the logon task runs, or null if there is no task.</summary>
    private static string? TaskCommand() => QueryTask() is { } xml ? StartProgram.TaskCommand(xml) : null;

    /// <summary>The logon task's definition, or null if there is no task.</summary>
    private static string? QueryTask()
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", $"/Query /TN \"{Name}\" /XML")
            {
                CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi)!;
            p.ErrorDataReceived += (_, _) => { };
            p.BeginErrorReadLine();
            var output = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(5000) || p.ExitCode != 0) return null;
            return output.Wait(1000) ? output.Result : "";
        }
        catch { return null; }
    }

    private static string? RunSchtasksElevated(string args)
    {
        var psi = new ProcessStartInfo("schtasks.exe", args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
        try
        {
            using var p = Process.Start(psi)!;
            p.WaitForExit(30000);
            return p.ExitCode == 0 ? null : $"schtasks failed (exit code {p.ExitCode})";
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return "cancelled at the administrator prompt";
        }
    }

    /// <summary>
    /// Task definition: runs at this user's logon, interactive (same desktop as the user),
    /// highest privileges, no time limit, runs on battery.
    /// </summary>
    private static string TaskXml(string exe)
    {
        string user = SecurityElement.Escape($"{Environment.UserDomainName}\\{Environment.UserName}");
        string cmd = SecurityElement.Escape(exe);
        string dir = SecurityElement.Escape(Path.GetDirectoryName(exe)!);
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Description>Starts UCR-Next (input remapper) in the background at logon.</Description></RegistrationInfo>
              <Triggers>
                <LogonTrigger><Enabled>true</Enabled><UserId>{user}</UserId></LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{user}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>false</StartWhenAvailable>
                <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
                <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <RunOnlyIfIdle>false</RunOnlyIfIdle>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>5</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{cmd}</Command>
                  <Arguments>{LaunchArgs}</Arguments>
                  <WorkingDirectory>{dir}</WorkingDirectory>
                </Exec>
              </Actions>
            </Task>
            """;
    }
}
