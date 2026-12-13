using System.Diagnostics;

namespace UcrNext.Core.Tests;

/// <summary>v0.20: controller health check, device log and the precise engine timer.</summary>
public class HealthCheckTests
{
    private const string Dev = "dinput:1234:5678@ABC";
    private static readonly InputRef X = new(Dev, InputKind.Axis, 0, "X Axis");
    private static readonly InputRef Z = new(Dev, InputKind.Axis, 2, "Z Axis");
    private static readonly InputRef B1 = new(Dev, InputKind.Button, 0, "Button 1");
    private static readonly InputRef B2 = new(Dev, InputKind.Button, 1, "Button 2");
    private static readonly Dictionary<string, string> Names = new() { [Dev] = "Test stick" };

    private static IEnumerable<HealthFinding> Findings(HealthRecorder r) => r.Analyse(Names).Single(c => c.DeviceId == Dev).Findings;

    [Fact]
    public void Polling_rate_uses_the_busy_windows()
    {
        // 125 Hz = 12-13 reports per 100 ms; a few quiet windows while the user changes hands don't matter.
        var buckets = new[] { 12, 13, 12, 13, 12, 2, 0, 13, 12, 13 };
        Assert.Equal(125, HealthRecorder.NearestUsualRate(HealthRecorder.PollingRate(buckets)));
        Assert.Equal(1000, HealthRecorder.NearestUsualRate(HealthRecorder.PollingRate(new[] { 99, 100, 101, 100, 98 })));
        Assert.Equal(0, HealthRecorder.PollingRate(new[] { 5, 0 }));    // too little to tell
        Assert.Equal(73, HealthRecorder.NearestUsualRate(73));         // unusual rates are shown as measured
    }

    [Fact]
    public void Reports_count_only_while_moving()
    {
        var r = new HealthRecorder();
        r.SetPhase(HealthRecorder.Phase.Rest);
        r.Report(Dev, "Test stick", 1, 10);
        r.SetPhase(HealthRecorder.Phase.Move);
        for (int i = 0; i < 300; i++) r.Report(Dev, "Test stick", 1, 1000 + i * 4); // 250 Hz for 1.2 s
        var rate = Findings(r).Single(f => f.Text.StartsWith("USB report rate"));
        Assert.Contains("250 Hz", rate.Text);
        Assert.Equal(HealthLevel.Good, rate.Level);
    }

    [Fact]
    public void Jitter_drift_and_range()
    {
        var r = new HealthRecorder();
        r.SetPhase(HealthRecorder.Phase.Rest);
        for (int i = 0; i < 100; i++)
            r.Sample(i * 4, new[] { (X, 0.12 + (i % 2) * 0.01), (Z, -1.0 + (i % 2) * 0.08) });   // X: 12 % off centre; Z: pedal at rest, noisy
        r.SetPhase(HealthRecorder.Phase.Move);
        r.Sample(500, new[] { (X, -1.0), (Z, -1.0) });
        r.Sample(504, new[] { (X, 1.0), (Z, 0.6) });

        var f = Findings(r).ToList();
        Assert.Contains(f, x => x.Text.StartsWith("X Axis rests 12% off centre") && x.Level == HealthLevel.Warning);
        Assert.Contains(f, x => x.Text.StartsWith("Z Axis jumps around by 4%") && x.Level == HealthLevel.Problem);
        Assert.Contains(f, x => x.Text == "X Axis reaches its full range.");
        Assert.Contains(f, x => x.Text.StartsWith("Z Axis only reaches") && x.Level == HealthLevel.Warning);
        Assert.DoesNotContain(f, x => x.Text.StartsWith("Z Axis rests")); // resting at an end is normal for a pedal
    }

    [Fact]
    public void Quiet_centred_stick_has_no_complaints()
    {
        var r = new HealthRecorder();
        r.SetPhase(HealthRecorder.Phase.Rest);
        for (int i = 0; i < 50; i++) r.Sample(i * 4, new[] { (X, 0.002) });
        Assert.Empty(Findings(r));
        Assert.Equal(HealthLevel.Good, r.Analyse(Names).Single().Level);
    }

    [Fact]
    public void Chatter_and_stuck_buttons()
    {
        var r = new HealthRecorder();
        r.SetPhase(HealthRecorder.Phase.Rest);
        r.Sample(0, new[] { (B1, 0.0), (B2, 1.0) });
        r.Sample(100, new[] { (B1, 0.0), (B2, 1.0) });
        r.SetPhase(HealthRecorder.Phase.Move);
        double t = 200;
        void S(double b1) { r.Sample(t, new[] { (B1, b1), (B2, 1.0) }); t += 4; }
        S(1); S(1); S(0); S(1); S(1);          // released for 4 ms, pressed again: chatter
        t += 200; S(0); t += 200; S(1); S(0);   // a normal second press
        var f = Findings(r).ToList();
        Assert.Contains(f, x => x.Text.StartsWith("Button 1: 1 double press out of 3"));
        Assert.Contains(f, x => x.Text.StartsWith("Button 2 was pressed the whole time"));
    }

    [Fact]
    public void Keyboards_and_mice_are_left_out_of_value_checks()
    {
        Assert.True(HealthRecorder.IsController("xinput:0"));
        Assert.True(HealthRecorder.IsController("winmm:1234:1"));
        Assert.False(HealthRecorder.IsController("rawmouse:046D:C077@X"));
        Assert.False(HealthRecorder.IsController("keyboard"));
        Assert.False(HealthRecorder.IsController("dinput:1234:BEAD@P1"));   // vJoy output
    }

    [Fact]
    public void Device_log_counts_disconnects_after_the_start()
    {
        var log = new DeviceLog();
        var pad = new DeviceInfo("dinput:1:2@A", "P1 stick", "DirectInput", 8, 2);
        var kb = new DeviceInfo("keyboard", "Keyboard", "Hooks", 0, 0);
        log.Update(new[] { pad, kb });           // starting point
        log.Update(new[] { kb });                // dropped out
        log.Update(new[] { pad, kb });
        log.Update(new[] { kb });
        log.Update(Array.Empty<DeviceInfo>());   // keyboard "missing" is ignored
        var d = Assert.Single(log.Disconnects());
        Assert.Equal(("P1 stick", 2), (d.Value.Name, d.Value.Count));
        var finding = Assert.Single(HealthChecks.Disconnects(log));
        Assert.Equal(HealthLevel.Warning, finding.Level);
        Assert.Contains("disconnected 2 times", finding.Text);
    }

    [Fact]
    public void Engine_rate_verdicts()
    {
        Assert.Equal(HealthLevel.Good, HealthChecks.EngineRate(4.0, 6, 4, "high-resolution timer").Level);
        Assert.Equal(HealthLevel.Problem, HealthChecks.EngineRate(15.6, 27, 4, "standard Sleep").Level);
        Assert.Equal(HealthLevel.Info, HealthChecks.EngineRate(0, 0, 4, "").Level);
    }

    [Fact]
    public void Report_text_lists_every_finding()
    {
        var card = new HealthDevice { Name = "Test stick", DeviceId = Dev };
        card.Findings.Add(new HealthFinding(HealthLevel.Warning, "X Axis jitters by 2% while untouched.", "A deadzone of 3% hides it."));
        string text = HealthChecks.Report(new[] { card }, "0.20.0");
        Assert.Contains("[Warning] Test stick", text);
        Assert.Contains("A deadzone of 3% hides it.", text);
    }

    [Fact]
    public void Precise_timer_waits_about_four_ms()
    {
        using var timer = new PreciseTimer();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < 50; i++) timer.Wait(4);
        double avg = sw.Elapsed.TotalMilliseconds / 50;
        Assert.InRange(avg, 3.5, 8); // a plain Sleep(4) takes ~15.6 ms
    }
}
