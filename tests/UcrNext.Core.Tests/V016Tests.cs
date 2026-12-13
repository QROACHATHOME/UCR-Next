using System.Text.Json;

namespace UcrNext.Core.Tests;

/// <summary>v0.16: custom response curves and the shared Direct axis path the curve editor draws.</summary>
public class ResponseCurveTests
{
    private static List<CurvePoint> Pts(params double[] ys) =>
        ys.Select((y, i) => new CurvePoint(i / (double)(ys.Length - 1), y)).ToList();

    [Fact]
    public void Curve_passes_through_its_points_and_never_overshoots()
    {
        var pts = Pts(0, 0.07, 0.25, 0.56, 1);
        foreach (var p in pts) Assert.Equal(p.Y, AxisProcessor.EvalCurve(pts, p.X), 9);
        double last = -1;
        for (int i = 0; i <= 200; i++)
        {
            double y = AxisProcessor.EvalCurve(pts, i / 200.0);
            Assert.InRange(y, 0, 1);
            Assert.True(y >= last - 1e-12, "monotone points give a monotone curve");
            last = y;
        }
    }

    [Fact]
    public void Flat_segment_stays_flat()
    {
        var pts = Pts(0, 0.5, 0.5, 1);
        Assert.Equal(0.5, AxisProcessor.EvalCurve(pts, 0.5), 9);
    }

    [Fact]
    public void Shape_with_a_curve_is_deadzone_then_curve_then_anti_deadzone_and_mirrored()
    {
        var s = new AxisSettings { Deadzone = 0.2, AntiDeadzone = 0.1, Curve = Pts(0, 0.25, 1) };
        Assert.Equal(0, AxisProcessor.Shape(0.15, s));                     // inside the deadzone
        // 0.6 → past the deadzone (0.6-0.2)/0.8 = 0.5 → curve 0.25 → anti-deadzone 0.1 + 0.9·0.25
        Assert.Equal(0.325, AxisProcessor.Shape(0.6, s), 9);
        Assert.Equal(-0.325, AxisProcessor.Shape(-0.6, s), 9);
        Assert.Equal(1, AxisProcessor.Shape(1, s), 9);
        s.Sensitivity = 3; // ignored while a curve is set
        Assert.Equal(0.325, AxisProcessor.Shape(0.6, s), 9);
    }

    [Fact]
    public void Without_a_curve_nothing_changes()
    {
        var s = new AxisSettings { Deadzone = 0.1, AntiDeadzone = 0.2, Sensitivity = 0.8 };
        double expected = (0.2 + 0.8 * ((0.55 - 0.1) / 0.9)) * 0.8;
        Assert.Equal(expected, AxisProcessor.Shape(0.55, s), 9);
    }

    [Fact]
    public void Switching_to_a_curve_keeps_the_same_response()
    {
        foreach (var s in new[]
        {
            new AxisSettings { Sensitivity = 1 },
            new AxisSettings { Sensitivity = 0.7, Deadzone = 0.1 },
            new AxisSettings { Sensitivity = 1, AntiDeadzone = 0.25 },
            new AxisSettings { Sensitivity = 0.5, NonLinearSensitivity = true },
        })
        {
            var curved = JsonSerializer.Deserialize<AxisSettings>(JsonSerializer.Serialize(s))!;
            curved.Curve = CurvePresets.FromSensitivity(s, 11);
            for (double x = -1; x <= 1.0001; x += 0.1)
                Assert.InRange(Math.Abs(AxisProcessor.Shape(x, s) - AxisProcessor.Shape(x, curved)), 0, 0.01);
        }
    }

    [Fact]
    public void Presets_apply_and_are_recognised()
    {
        var s = new AxisSettings { Sensitivity = 2 };
        var precise = CurvePresets.All.Single(p => p.Name == "Precise");
        CurvePresets.Apply(s, precise);
        Assert.Equal("Precise", CurvePresets.Describe(s));
        Assert.True(AxisProcessor.Shape(0.5, s) < 0.5);

        s.Curve![2].Y = 0.3;
        Assert.Equal("Custom curve", CurvePresets.Describe(s));

        CurvePresets.Apply(s, CurvePresets.All.Single(p => p.Name == "Straight"));
        Assert.Null(s.Curve);
        Assert.Equal(1, s.Sensitivity);
        Assert.Equal("Straight", CurvePresets.Describe(s));
        Assert.Equal(0.5, AxisProcessor.Shape(0.5, s), 9);
    }

    [Fact]
    public void Curve_is_saved_only_when_set()
    {
        Assert.DoesNotContain("Curve", JsonSerializer.Serialize(new AxisSettings()));
        var s = new AxisSettings { Curve = Pts(0, 0.3, 1) };
        var back = JsonSerializer.Deserialize<AxisSettings>(JsonSerializer.Serialize(s))!;
        Assert.Equal(3, back.Curve!.Count);
        Assert.Equal(0.3, back.Curve[1].Y);
    }

    [Fact]
    public void Engine_uses_the_curve_for_a_pedal_on_a_trigger()
    {
        var pedal = new InputRef("fake:pedals", InputKind.Axis, 2, "Gas");
        var input = new FakeInput();
        var pad = new FakePad();
        var engine = new MappingEngine(input, new FakeKm(), pad);
        var b = new Binding
        {
            Name = "gas", Input = pedal, Output = OutputRef.Xbox(XboxAxis.RightTrigger),
            Settings = { TriggerFullRange = true, Curve = Pts(0, 0.25, 1) },
        };
        engine.SetProfiles(new[] { new Profile { Name = "P", Enabled = true, Bindings = { b } } });

        foreach (double raw in new[] { -1, -0.5, 0, 0.5, 1 })
        {
            input.Values[pedal] = raw;
            engine.Tick();
            double expected = AxisProcessor.DirectAxis(raw, b.Settings, true, out _);
            Assert.Equal(expected, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 2);
        }
        input.Values[pedal] = 0; engine.Tick();
        Assert.Equal(0.25, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 2); // half travel → the curve's middle point
        input.Values[pedal] = -1; engine.Tick();
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 2);   // released
    }

    [Fact]
    public void Pedal_curve_deadzone_is_the_start_of_the_travel()
    {
        var s = new AxisSettings { TriggerFullRange = true, Deadzone = 0.1, Curve = Pts(0, 1) };
        Assert.Equal(0, AxisProcessor.DirectAxis(-0.85, s, true, out _), 9);           // 7.5 % pressed: dead
        Assert.Equal(0.5, AxisProcessor.DirectAxis(0.1, s, true, out _), 9);           // 55 % → (0.55-0.1)/0.9
        s.Invert = true;
        Assert.Equal(1, AxisProcessor.DirectAxis(-1, s, true, out _), 9);              // inverted: -1 is fully pressed
        // Without a curve the old (UCR) maths stays: deadzone around the centre of the axis.
        var plain = new AxisSettings { TriggerFullRange = true, Deadzone = 0.1 };
        Assert.Equal(0.5, AxisProcessor.DirectAxis(0.05, plain, true, out _), 9);
    }

    [Fact]
    public void Live_viewers_are_counted_separately()
    {
        var engine = new MappingEngine(new FakeInput(), new FakeKm(), null);
        object a = new(), b = new();
        engine.SetLiveViewer(a, true);
        engine.SetLiveViewer(b, true);
        engine.SetLiveViewer(a, false);
        engine.SetLiveViewer(a, false); // repeated stop is harmless
        Assert.True(engine.LiveCapture);
        engine.SetLiveViewer(b, false);
        Assert.False(engine.LiveCapture);
    }
}
