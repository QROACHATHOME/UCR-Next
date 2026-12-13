using System.Diagnostics;

namespace UcrNext.Core;

/// <summary>Runs poll + engine tick on a dedicated background thread at a fixed rate.</summary>
public sealed class EngineRunner : IDisposable
{
    private readonly CompositeInputSource _source;
    private readonly MappingEngine _engine;
    private readonly int _periodMs;
    private Thread? _thread;
    private volatile bool _running;
    private volatile bool _mapping;

    /// <summary>Raised on the engine thread when a tick throws (the loop keeps running).</summary>
    public event Action<Exception>? Error;

    /// <summary>
    /// Called on the engine thread right after every poll, with the Stopwatch time in ms (health check sampling).
    /// Keep it quick: it runs inside the mapping loop.
    /// </summary>
    public Action<double>? AfterPoll { get; set; }

    /// <summary>Devices appearing and disappearing since UCR-Next started.</summary>
    public DeviceLog DeviceLog { get; } = new();

    /// <summary>The engine's intended time between reads.</summary>
    public int PeriodMs => _periodMs;

    /// <summary>How the loop waits ("high-resolution timer"…), known once it has started.</summary>
    public string TimerMethod { get; private set; } = "";

    private readonly object _statsLock = new();
    private readonly Queue<double> _intervals = new();

    /// <summary>Real time between reads over the last ~2 seconds: average and longest, in ms.</summary>
    public (double Average, double Longest, int Samples) LoopStats
    {
        get
        {
            lock (_statsLock)
                return _intervals.Count == 0 ? (0, 0, 0) : (_intervals.Average(), _intervals.Max(), _intervals.Count);
        }
    }

    public EngineRunner(CompositeInputSource source, MappingEngine engine, int periodMs = 4)
    {
        _source = source; _engine = engine; _periodMs = periodMs;
    }

    /// <summary>True while bindings are being applied. Polling runs regardless (press-to-bind needs it).</summary>
    public bool IsMapping
    {
        get => _mapping;
        set
        {
            if (_mapping == value) return;
            _mapping = value;
            _engine.SetActive(value);
        }
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Name = "UcrNext engine", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    private void Loop()
    {
        using var timer = new PreciseTimer();
        TimerMethod = timer.Method;
        var sw = Stopwatch.StartNew();
        double next = 0, nextDevices = 0, last = -1;
        int window = Math.Max(10, 2000 / Math.Max(1, _periodMs));
        while (_running)
        {
            double now = sw.Elapsed.TotalMilliseconds;
            if (last >= 0)
                lock (_statsLock)
                {
                    _intervals.Enqueue(now - last);
                    while (_intervals.Count > window) _intervals.Dequeue();
                }
            last = now;
            try
            {
                _source.PollAll();
                AfterPoll?.Invoke(sw.Elapsed.TotalMilliseconds);
                if (now >= nextDevices)
                {
                    var devices = _source.Devices.ToList();
                    _engine.SetConnectedDevices(devices);
                    DeviceLog.Update(devices);
                    nextDevices = now + 500;
                }
                if (_mapping) _engine.Tick();
            }
            catch (Exception ex)
            {
                Error?.Invoke(ex);
            }
            next += _periodMs;
            double wait = next - sw.Elapsed.TotalMilliseconds;
            if (wait > 0) timer.Wait(wait);
            else if (wait < -100) next = sw.Elapsed.TotalMilliseconds; // fell far behind; resync
        }
    }

    public void Dispose()
    {
        _running = false;
        _thread?.Join(500);
        _engine.ReleaseAll();
    }
}
