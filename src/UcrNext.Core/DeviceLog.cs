namespace UcrNext.Core;

/// <summary>
/// Remembers when input devices appear and disappear while UCR-Next runs, so the health check can point
/// out a controller that keeps dropping out (loose cable, unpowered hub, USB power saving).
/// </summary>
public sealed class DeviceLog
{
    public sealed record Entry(DateTime Time, string DeviceId, string Name, bool Connected);

    private readonly object _lock = new();
    private readonly List<Entry> _entries = new();
    private Dictionary<string, string>? _present;

    public DateTime Started { get; } = DateTime.Now;

    /// <summary>Feeds the current device list; the first call is the starting point and logs nothing.</summary>
    public void Update(IEnumerable<DeviceInfo> devices, DateTime? now = null)
    {
        var t = now ?? DateTime.Now;
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in devices)
            if (!IsAlwaysThere(d.DeviceId)) current[d.DeviceId] = d.Name;
        lock (_lock)
        {
            if (_present is not null)
            {
                foreach (var (id, name) in _present)
                    if (!current.ContainsKey(id)) _entries.Add(new Entry(t, id, name, false));
                foreach (var (id, name) in current)
                    if (!_present.ContainsKey(id)) _entries.Add(new Entry(t, id, name, true));
                if (_entries.Count > 2000) _entries.RemoveRange(0, _entries.Count - 2000);
            }
            _present = current;
        }
    }

    public IReadOnlyList<Entry> Entries { get { lock (_lock) return _entries.ToList(); } }

    /// <summary>Times each device disappeared, by device id.</summary>
    public IReadOnlyDictionary<string, (string Name, int Count, DateTime Last)> Disconnects()
    {
        var r = new Dictionary<string, (string, int, DateTime)>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Entries.Where(e => !e.Connected))
            r[e.DeviceId] = r.TryGetValue(e.DeviceId, out var x) ? (e.Name, x.Item2 + 1, e.Time) : (e.Name, 1, e.Time);
        return r;
    }

    private static bool IsAlwaysThere(string id) => id is "keyboard" or "mouse";
}
