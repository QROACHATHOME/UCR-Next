using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using UcrNext.Core;

namespace UcrNext.App;

/// <summary>
/// Windows' pointer settings (speed slider, Enhance pointer precision), read live so the binding
/// details can show how Windows scales UCR-Next's mouse movement.
/// </summary>
public sealed class WindowsPointer : Observable
{
    public static WindowsPointer Current { get; } = new();

    private int _speed = PointerSpeed.Default;
    private bool _enhanced;
    private bool _ignoreSpeed;

    /// <summary>Raised (UI thread) when Windows' settings or the ignore option change.</summary>
    public event Action? Changed;

    private WindowsPointer()
    {
        Refresh();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.Mouse)
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);
        };
    }

    /// <summary>Slider position 1..20 (10 = middle).</summary>
    public int Speed => _speed;
    /// <summary>Enhance pointer precision (Windows' mouse acceleration) is on.</summary>
    public bool Enhanced => _enhanced;
    public double Multiplier => PointerSpeed.Multiplier(_speed);

    /// <summary>UCR-Next cancels out the speed slider (the app setting).</summary>
    public bool IgnoreSpeed
    {
        get => _ignoreSpeed;
        set { if (Set(ref _ignoreSpeed, value)) Notify(); }
    }

    /// <summary>Scale the engine applies to mouse moves.</summary>
    public double Compensation => PointerSpeed.Compensation(_speed, _ignoreSpeed);

    public string SpeedText => $"Windows pointer speed: {_speed} of 20 (moves {PointerSpeed.Format(Multiplier)})" +
                               (_ignoreSpeed && _speed != PointerSpeed.Default ? " — cancelled out by UCR-Next" : "");

    public string PrecisionText => _enhanced
        ? "Enhance pointer precision: on — fast stick movements go further than slow ones" +
          (_ignoreSpeed ? "; this part can't be cancelled out" : "")
        : "Enhance pointer precision: off";

    public void Refresh()
    {
        int speed = PointerSpeed.Default;
        if (SystemParametersInfo(SPI_GETMOUSESPEED, 0, ref speed, 0) == 0 || speed < 1 || speed > 20) speed = PointerSpeed.Default;
        var mouse = new int[3];
        bool enhanced = SystemParametersInfo(SPI_GETMOUSE, 0, mouse, 0) != 0 && mouse[2] != 0;
        if (speed == _speed && enhanced == _enhanced) return;
        _speed = speed; _enhanced = enhanced;
        Notify();
    }

    private void Notify()
    {
        foreach (var n in new[] { nameof(Speed), nameof(Enhanced), nameof(Multiplier), nameof(Compensation), nameof(SpeedText), nameof(PrecisionText) })
            Raise(n);
        Changed?.Invoke();
    }

    /// <summary>Opens Mouse Properties on the Pointer Options tab.</summary>
    public static void OpenWindowsSettings()
    {
        try { Process.Start(new ProcessStartInfo("rundll32.exe", "shell32.dll,Control_RunDLL main.cpl,,2") { UseShellExecute = false }); }
        catch { Process.Start(new ProcessStartInfo("main.cpl") { UseShellExecute = true }); }
    }

    private const uint SPI_GETMOUSE = 0x0003, SPI_GETMOUSESPEED = 0x0070;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SystemParametersInfo(uint action, uint param, ref int value, uint winIni);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SystemParametersInfo(uint action, uint param, int[] value, uint winIni);
}
