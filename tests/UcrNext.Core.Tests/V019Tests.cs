namespace UcrNext.Core.Tests;

/// <summary>v0.19: Windows pointer speed — what it does to mouse movement, and cancelling it out.</summary>
public class PointerSpeedTests
{
    private static readonly InputRef X = new("fake", InputKind.Axis, 0);
    private static readonly InputRef Btn = new("fake", InputKind.Button, 0);

    [Theory]
    [InlineData(1, 1 / 32.0)]
    [InlineData(6, 0.5)]
    [InlineData(10, 1.0)]
    [InlineData(14, 2.0)]
    [InlineData(20, 3.5)]
    [InlineData(0, 1 / 32.0)]   // out of range is clamped
    [InlineData(99, 3.5)]
    public void Windows_slider_table(int speed, double expected) => Assert.Equal(expected, PointerSpeed.Multiplier(speed), 6);

    [Theory]
    [InlineData(4)]
    [InlineData(10)]
    [InlineData(17)]
    public void Ignoring_the_slider_gives_the_middle_speed_on_screen(int speed)
    {
        Assert.Equal(1000, PointerSpeed.OnScreen(1000, speed, ignoreWindowsSpeed: true), 6);
        Assert.Equal(1000 * PointerSpeed.Multiplier(speed), PointerSpeed.OnScreen(1000, speed, ignoreWindowsSpeed: false), 6);
    }

    [Fact]
    public void Pixels_per_second_for_direct_and_axis_to_delta()
    {
        var direct = new Binding { Input = X, Output = OutputRef.Mouse(MouseAxis.X) };
        Assert.Equal(MappingEngine.MousePixelsPerTick * MappingEngine.TicksPerSecond, MappingEngine.MousePixelsPerSecond(direct, 1), 6);
        Assert.Equal(750, MappingEngine.MousePixelsPerSecond(direct, 0.5), 6);
        direct.Settings.Sensitivity = 2;                                   // saturates at half travel
        Assert.Equal(1500, MappingEngine.MousePixelsPerSecond(direct, 0.5), 6);

        var button = new Binding { Input = Btn, Output = OutputRef.Mouse(MouseAxis.Y) };
        Assert.Equal(1500, MappingEngine.MousePixelsPerSecond(button, 1), 6);

        var delta = new Binding { Mode = BindingMode.AxisToDelta, Input = X, Output = OutputRef.Mouse(MouseAxis.X), Settings = { MinDelta = 2, MaxDelta = 10 } };
        Assert.Equal(1000, MappingEngine.MousePixelsPerSecond(delta, 1), 6);   // 10 px per 10 ms
        Assert.Equal(0, MappingEngine.MousePixelsPerSecond(delta, 0), 6);
    }

    [Fact]
    public void Mouse_scale_multiplies_the_moves_sent()
    {
        var input = new FakeInput { Values = { [X] = 1 } };
        var km = new FakeKm();
        var engine = new MappingEngine(input, km, null) { MouseScale = 0.5 };
        engine.SetProfiles(new[] { new Profile { Name = "P", Bindings = { new Binding { Input = X, Output = OutputRef.Mouse(MouseAxis.X) } } } });
        engine.Tick();
        Assert.Equal("move 3 0", km.Events.Last());   // 6 px per tick × 0.5
    }
}
