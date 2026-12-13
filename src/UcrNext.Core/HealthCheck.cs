namespace UcrNext.Core;

/// <summary>Green, orange or red mark for one finding.</summary>
public enum HealthLevel { Good, Info, Warning, Problem }

/// <summary>One line of the health check: what was found and what to do about it.</summary>
public sealed record HealthFinding(HealthLevel Level, string Text, string Advice = "");

/// <summary>Results for one device (or for UCR-Next / Windows as a whole).</summary>
public sealed class HealthDevice
{
    public required string Name { get; init; }
    public string DeviceId { get; init; } = "";
    public List<HealthFinding> Findings { get; } = new();
    public HealthLevel Level => Findings.Count == 0 ? HealthLevel.Good : Findings.Max(f => f.Level);
}

/// <summary>
/// Records what the health check sees: control values during the "leave everything alone" and "move
/// everything" phases, and USB report times per device. Fed from the engine thread (samples) and the UI
/// thread (reports); thread-safe. <see cref="Analyse"/> turns it into findings.
/// </summary>
public sealed class HealthRecorder
{
    public enum Phase { Idle, Rest, Move }

    /// <summary>A press this soon after the same button was released counts as chatter (worn switch).</summary>
    public const double ChatterMs = 25;
    /// <summary>Report rates are counted in windows this long.</summary>
    public const double BucketMs = 100;

    private sealed class Control
    {
        public required InputRef Input;
        public double RestMin = double.MaxValue, RestMax = double.MinValue, RestSum; public int RestN;
        public double MoveMin = double.MaxValue, MoveMax = double.MinValue;
        public bool Down; public double ReleasedAt = double.NaN, PressedAt;
        public int Presses, Chatter; public bool HeldAllRest = true, SeenRest;
    }

    private sealed class Reports
    {
        public required string Name;
        public readonly Dictionary<long, int> Buckets = new();
        public int Total;
    }

    private readonly object _lock = new();
    private readonly Dictionary<InputRef, Control> _controls = new();
    private readonly Dictionary<string, Reports> _reports = new(StringComparer.OrdinalIgnoreCase);
    private Phase _phase = Phase.Idle;

    public Phase Current { get { lock (_lock) return _phase; } }

    public void SetPhase(Phase p) { lock (_lock) _phase = p; }

    private const string VJoyPrefix = "dinput:1234:BEAD";

    /// <summary>Game controllers only (DirectInput, XInput, WinMM); keyboards and mice are left out of the value checks.</summary>
    public static bool IsController(string deviceId) =>
        !deviceId.StartsWith(VJoyPrefix, StringComparison.OrdinalIgnoreCase) && // vJoy's virtual sticks are UCR-Next's own output
        deviceId.StartsWith("dinput:", StringComparison.OrdinalIgnoreCase) ||
        deviceId.StartsWith("xinput:", StringComparison.OrdinalIgnoreCase) ||
        deviceId.StartsWith("winmm:", StringComparison.OrdinalIgnoreCase);

    /// <summary>All control values at one moment (engine thread, every poll).</summary>
    public void Sample(double timeMs, IEnumerable<(InputRef Input, double Value)> values)
    {
        lock (_lock)
        {
            if (_phase == Phase.Idle) return;
            foreach (var (input, v) in values)
            {
                if (!IsController(input.DeviceId)) continue;
                if (!_controls.TryGetValue(input, out var c)) _controls[input] = c = new Control { Input = input };
                if (input.Kind == InputKind.Button)
                {
                    bool down = v >= 0.5;
                    if (_phase == Phase.Rest) { c.SeenRest = true; if (!down) c.HeldAllRest = false; }
                    if (down && !c.Down)
                    {
                        if (_phase == Phase.Move)
                        {
                            c.Presses++;
                            if (!double.IsNaN(c.ReleasedAt) && timeMs - c.ReleasedAt < ChatterMs) c.Chatter++;
                        }
                        c.PressedAt = timeMs;
                    }
                    else if (!down && c.Down) c.ReleasedAt = timeMs;
                    c.Down = down;
                    continue;
                }
                if (_phase == Phase.Rest)
                {
                    c.RestMin = Math.Min(c.RestMin, v); c.RestMax = Math.Max(c.RestMax, v); c.RestSum += v; c.RestN++;
                }
                else
                {
                    c.MoveMin = Math.Min(c.MoveMin, v); c.MoveMax = Math.Max(c.MoveMax, v);
                }
            }
        }
    }

    /// <summary>USB reports from a device (UI thread). Only counted while moving.</summary>
    public void Report(string deviceId, string name, int count, double timeMs)
    {
        lock (_lock)
        {
            if (_phase != Phase.Move) return;
            if (!_reports.TryGetValue(deviceId, out var r)) _reports[deviceId] = r = new Reports { Name = name };
            long bucket = (long)Math.Floor(timeMs / BucketMs);
            r.Buckets[bucket] = r.Buckets.GetValueOrDefault(bucket) + count;
            r.Total += count;
        }
    }

    /// <summary>Reports per second so far, by device (for the live display while moving).</summary>
    public IReadOnlyList<(string DeviceId, string Name, double Rate)> LiveRates()
    {
        lock (_lock) return _reports.Select(kv => (kv.Key, kv.Value.Name, PollingRate(kv.Value.Buckets.Values))).ToList();
    }

    /// <summary>
    /// Report rate from per-100 ms counts: the busiest windows (90th percentile), so pauses in movement
    /// and messages handled in bursts don't skew it. 0 when there's too little to tell.
    /// </summary>
    public static double PollingRate(IEnumerable<int> bucketCounts)
    {
        var counts = bucketCounts.Where(c => c > 0).OrderBy(c => c).ToList();
        if (counts.Count < 3) return 0;
        int at = (int)Math.Floor((counts.Count - 1) * 0.9);
        return counts[at] * (1000.0 / BucketMs);
    }

    /// <summary>The nearest usual USB rate (1000, 500, 250, 125 Hz…) when close to one; otherwise the measured value.</summary>
    public static double NearestUsualRate(double hz)
    {
        foreach (var usual in new[] { 1000.0, 500, 250, 200, 125, 100, 62.5 })
            if (Math.Abs(hz - usual) <= usual * 0.12) return usual;
        return Math.Round(hz);
    }

    /// <summary>Turns everything recorded into findings, one card per device.</summary>
    public List<HealthDevice> Analyse(IReadOnlyDictionary<string, string> deviceNames)
    {
        lock (_lock)
        {
            var cards = new Dictionary<string, HealthDevice>(StringComparer.OrdinalIgnoreCase);
            HealthDevice Card(string id, string? fallback = null) =>
                cards.TryGetValue(id, out var d) ? d
                : cards[id] = new HealthDevice { DeviceId = id, Name = deviceNames.GetValueOrDefault(id) ?? fallback ?? id };

            // USB report rate.
            foreach (var (id, r) in _reports)
            {
                var card = Card(id, r.Name);
                double hz = PollingRate(r.Buckets.Values);
                if (hz <= 0) { card.Findings.Add(new(HealthLevel.Info, "USB report rate: not enough movement to measure.")); continue; }
                double usual = NearestUsualRate(hz);
                double ms = 1000 / usual;
                string rate = $"USB report rate: {usual:0.#} Hz — USB adds up to {ms:0.#} ms";
                card.Findings.Add(usual >= 250
                    ? new(HealthLevel.Good, rate)
                    : usual >= 100
                        ? new(HealthLevel.Info, rate, "Normal for most arcade encoders and older controllers. Some can be switched to a faster mode with the maker's tool.")
                        : new(HealthLevel.Warning, rate, "Slow: the device or its USB connection sends few updates. Try another USB port (on the PC, not a hub) or check the maker's settings."));
            }

            foreach (var c in _controls.Values.OrderBy(c => c.Input.DeviceId).ThenBy(c => c.Input.Kind).ThenBy(c => c.Input.Index))
            {
                string label = string.IsNullOrEmpty(c.Input.Label) ? $"{c.Input.Kind} {c.Input.Index + 1}" : ShortLabel(c.Input.Label!, deviceNames.GetValueOrDefault(c.Input.DeviceId));
                if (c.Input.Kind == InputKind.Button)
                {
                    if (c.SeenRest && c.HeldAllRest)
                        Card(c.Input.DeviceId).Findings.Add(new(HealthLevel.Warning, $"{label} was pressed the whole time you weren't touching anything.",
                            "A stuck or wrongly wired switch, or a button set to \"always on\" (turbo/lock) on the controller."));
                    if (c.Chatter > 0)
                        Card(c.Input.DeviceId).Findings.Add(new(c.Chatter >= 3 ? HealthLevel.Problem : HealthLevel.Warning,
                            $"{label}: {c.Chatter} double press{(c.Chatter == 1 ? "" : "es")} out of {c.Presses} (released and pressed again within {ChatterMs:0} ms).",
                            "A worn or dirty microswitch. Replace the switch, or as a stopgap set a debounce on its binding (More settings…)."));
                    continue;
                }

                bool trigger = c.Input.Kind == InputKind.Trigger;
                double scale = trigger ? 1 : 2; // full range of the value
                if (c.RestN > 0)
                {
                    double noise = (c.RestMax - c.RestMin) / scale;
                    double mean = c.RestSum / c.RestN;
                    bool atEnd = trigger ? (mean < 0.05 || mean > 0.95) : Math.Abs(mean) > 0.9;
                    if (noise >= 0.03)
                        Card(c.Input.DeviceId).Findings.Add(new(HealthLevel.Problem, $"{label} jumps around by {noise:P0} while untouched.",
                            $"Usually a worn or dirty potentiometer, or a loose wire. Clean or replace it; a deadzone of {Math.Ceiling(noise * 100 + 1):0}% hides it meanwhile."));
                    else if (noise >= 0.01)
                        Card(c.Input.DeviceId).Findings.Add(new(HealthLevel.Warning, $"{label} jitters by {noise:P0} while untouched.",
                            $"A deadzone of {Math.Ceiling(noise * 100 + 1):0}% on its bindings hides it."));
                    if (!trigger && !atEnd)
                    {
                        double off = Math.Abs(mean);
                        if (off >= 0.05 && off < 0.25)
                            Card(c.Input.DeviceId).Findings.Add(new(HealthLevel.Warning, $"{label} rests {off:P0} off centre (drift).",
                                $"Recalibrate it in Windows (Game Controllers → Properties → Settings → Calibrate), or set a deadzone of about {Math.Ceiling(off * 100 + 2):0}%."));
                        else if (off >= 0.25)
                            Card(c.Input.DeviceId).Findings.Add(new(HealthLevel.Info, $"{label} rests at {mean:+0%;-0%} — fine for a throttle, lever or slider; for a stick it would mean heavy drift."));
                    }
                }

                if (c.MoveMax > double.MinValue && c.MoveMax - c.MoveMin > 0.2 * scale)
                {
                    double lo = c.MoveMin, hi = c.MoveMax;
                    bool full = trigger ? lo <= 0.03 && hi >= 0.97 : lo <= -0.95 && hi >= 0.95;
                    string range = trigger ? $"{lo:P0} to {hi:P0}" : $"{lo:+0%;-0%;0%} to {hi:+0%;-0%;0%}";
                    Card(c.Input.DeviceId).Findings.Add(full
                        ? new(HealthLevel.Good, $"{label} reaches its full range.")
                        : new(HealthLevel.Warning, $"{label} only reaches {range}.",
                            "If you moved it all the way: recalibrate it in Windows (Game Controllers), or calibrate it in Control layout so the drawing matches. A binding's sensitivity can stretch it to 100%."));
                }
            }

            foreach (var id in _controls.Keys.Select(k => k.DeviceId).Distinct(StringComparer.OrdinalIgnoreCase)) Card(id);
            return cards.Values.OrderByDescending(c => c.Level).ThenBy(c => c.Name).ToList();
        }
    }

    /// <summary>"P1 stick X Axis" → "X Axis" when the label starts with the device name.</summary>
    private static string ShortLabel(string label, string? device) =>
        device is not null && label.StartsWith(device + " ", StringComparison.OrdinalIgnoreCase) ? label[(device.Length + 1)..] : label;
}

/// <summary>Findings about UCR-Next itself and Windows, independent of the guided test.</summary>
public static class HealthChecks
{
    /// <summary>How often the engine actually reads the controls.</summary>
    public static HealthFinding EngineRate(double averageMs, double longestMs, int periodMs, string timerMethod)
    {
        if (averageMs <= 0) return new(HealthLevel.Info, "UCR-Next's read rate isn't known yet.");
        string text = $"UCR-Next reads your controls every {averageMs:0.0} ms ({1000 / averageMs:0} times a second); longest gap {longestMs:0} ms. Timer: {timerMethod}.";
        if (averageMs <= periodMs * 1.5 && longestMs <= 20) return new(HealthLevel.Good, text);
        if (averageMs <= periodMs * 3) return new(HealthLevel.Warning, text, "The PC is busy; close heavy background programs.");
        return new(HealthLevel.Problem, text, "Much slower than it should be. Restart UCR-Next; if it stays, tell the developer.");
    }

    /// <summary>One finding per device that dropped out since UCR-Next started.</summary>
    public static IEnumerable<HealthFinding> Disconnects(DeviceLog log)
    {
        var minutes = Math.Max(1, (DateTime.Now - log.Started).TotalMinutes);
        foreach (var (_, (name, count, last)) in log.Disconnects().OrderByDescending(kv => kv.Value.Count))
            yield return new(count >= 3 ? HealthLevel.Problem : HealthLevel.Warning,
                $"{name} disconnected {count} time{(count == 1 ? "" : "s")} in the last {FormatMinutes(minutes)} (last at {last:t}).",
                "If you didn't unplug it: check the cable and plug, use a USB port on the PC or a powered hub, and turn off USB power saving " +
                "(Device Manager → Universal Serial Bus controllers → each USB Root Hub → Power Management → untick \"Allow the computer to turn off this device\").");
    }

    private static string FormatMinutes(double m) => m < 90 ? $"{m:0} min" : $"{m / 60:0.#} hours";

    /// <summary>Plain-text report for pasting into a message.</summary>
    public static string Report(IEnumerable<HealthDevice> cards, string version)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"UCR-Next {version} controller health check, {DateTime.Now:g}");
        foreach (var c in cards)
        {
            sb.AppendLine();
            sb.AppendLine($"[{c.Level}] {c.Name}{(c.DeviceId.Length > 0 && c.DeviceId != c.Name ? $"  ({c.DeviceId})" : "")}");
            if (c.Findings.Count == 0) sb.AppendLine("  - nothing to report");
            foreach (var f in c.Findings)
            {
                sb.AppendLine($"  - {f.Level}: {f.Text}");
                if (f.Advice.Length > 0) sb.AppendLine($"      {f.Advice}");
            }
        }
        return sb.ToString();
    }
}
