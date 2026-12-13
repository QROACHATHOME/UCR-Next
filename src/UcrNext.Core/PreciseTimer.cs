using System.Runtime.InteropServices;

namespace UcrNext.Core;

/// <summary>
/// Sleeps for short times accurately. A plain Thread.Sleep(4) lasts about 15.6 ms on Windows unless
/// the process raises the timer resolution, which made the engine read controls only ~64 times a second.
/// Uses a high-resolution waitable timer (Windows 10 1803+), which also keeps working while the window is
/// hidden; falls back to timeBeginPeriod(1) + Sleep.
/// </summary>
public sealed class PreciseTimer : IDisposable
{
    private readonly IntPtr _timer;
    private readonly bool _raisedPeriod;

    /// <summary>"high-resolution timer", "1 ms timer resolution" or "standard Sleep".</summary>
    public string Method { get; }

    public PreciseTimer()
    {
        Method = "standard Sleep";
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            _timer = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
            if (_timer != IntPtr.Zero) { Method = "high-resolution timer"; return; }
            _raisedPeriod = timeBeginPeriod(1) == 0;
            if (_raisedPeriod) Method = "1 ms timer resolution";
        }
        catch (Exception) { /* keep standard Sleep */ }
    }

    /// <summary>Waits about <paramref name="ms"/> milliseconds (fractions allowed).</summary>
    public void Wait(double ms)
    {
        if (ms <= 0) return;
        if (_timer != IntPtr.Zero)
        {
            long due = -(long)(ms * 10_000); // negative = relative, in 100 ns units
            if (SetWaitableTimerEx(_timer, ref due, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0))
            {
                WaitForSingleObject(_timer, INFINITE);
                return;
            }
        }
        Thread.Sleep(Math.Max(1, (int)Math.Round(ms)));
    }

    public void Dispose()
    {
        if (_timer != IntPtr.Zero) CloseHandle(_timer);
        if (_raisedPeriod) timeEndPeriod(1);
    }

    private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x2, TIMER_ALL_ACCESS = 0x1F0003, INFINITE = 0xFFFFFFFF;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWaitableTimerEx(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, IntPtr wakeContext, uint tolerableDelay);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("winmm.dll")]
    private static extern uint timeBeginPeriod(uint ms);

    [DllImport("winmm.dll")]
    private static extern uint timeEndPeriod(uint ms);
}
