using System.Xml.Linq;

namespace UcrNext.Core.Tests;

/// <summary>
/// v0.15: imported analog bindings must stay analog (users saw pedals act as on/off), and
/// UCR's Axis to Axis Increment without "Continue Mode" only moves when the input changes.
/// </summary>
public class AnalogImportTests
{
    private static string Ctx(string mappings) => $"""
        <?xml version="1.0" encoding="utf-8"?>
        <Context xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
          <Profiles>
            <Profile Title="P" Guid="55555555-5555-5555-5555-555555555555">
              <Mappings>{mappings}</Mappings>
              <InputDeviceConfigurations>
                <DeviceConfiguration Guid="aaaaaaaa-0000-0000-0000-000000000001"><Device Title="Pad" ProviderName="SharpDX_XInput" DeviceHandle="xb360" DeviceNumber="0" /></DeviceConfiguration>
                <DeviceConfiguration Guid="aaaaaaaa-0000-0000-0000-000000000002"><Device Title="Pedals" ProviderName="SharpDX_DirectInput" DeviceHandle="VID_06A3&amp;PID_0763" DeviceNumber="0" /></DeviceConfiguration>
              </InputDeviceConfigurations>
              <OutputDeviceConfigurations>
                <DeviceConfiguration Guid="bbbbbbbb-0000-0000-0000-000000000001"><Device Title="Xbox 360 1" ProviderName="Core_ViGEm" DeviceHandle="xb360" DeviceNumber="0" /></DeviceConfiguration>
                <DeviceConfiguration Guid="bbbbbbbb-0000-0000-0000-000000000002"><Device Title="vJoy Stick 1" ProviderName="Core_vJoyInterfaceWrap" DeviceHandle="0" DeviceNumber="0" /></DeviceConfiguration>
              </OutputDeviceConfigurations>
            </Profile>
          </Profiles>
        </Context>
        """;

    private static string In(string cfg, int type, int value) =>
        $"""<DeviceBinding IsBound="true" DeviceConfigurationGuid="aaaaaaaa-0000-0000-0000-00000000000{cfg}" KeyType="{type}" KeyValue="{value}" KeySubValue="0" />""";
    private static string Out(string cfg, int type, int value) =>
        $"""<DeviceBinding IsBound="true" DeviceConfigurationGuid="bbbbbbbb-0000-0000-0000-00000000000{cfg}" KeyType="{type}" KeyValue="{value}" KeySubValue="0" />""";
    private static string Map(string title, string inputs, string plugin, string outputs, string props) =>
        $"""<Mapping Title="{title}"><DeviceBindings>{inputs}</DeviceBindings><Plugins><Plugin xsi:type="{plugin}"><Outputs>{outputs}</Outputs><Filters />{props}</Plugin></Plugins></Mapping>""";

    private static (Profile P, List<string> Notes) Import(string mappings)
    {
        var r = new UcrImporter(_ => 0, false).Import(XDocument.Parse(Ctx(mappings)));
        var p = r.Profiles.Single();
        p.Enabled = true;
        // Point every input at the fake input source (same kind and index).
        InputRef Fake(InputRef i) => new("fake:" + i.DeviceId, i.Kind, i.Index, i.Label);
        foreach (var b in p.Bindings)
        {
            if (b.Input is not null) b.Input = Fake(b.Input);
            b.ExtraInputs = b.ExtraInputs.Select(x => x is null ? null : Fake(x)).ToList();
        }
        return (p, r.Notes);
    }

    // DirectInput offsets: X 0, Y 4, Z 8, Rz 20, Slider 24. XInput axes: LX 0 … LT 4, RT 5.
    // The fake inputs skip the DirectInput Y flip, so the merger avoids Y (its import compensation would cancel out).
    private static readonly string Mappings =
        Map("Gas", In("2", 0, 8), "AxisToAxis", Out("1", 0, 5), "<Invert>false</Invert><DeadZone>0</DeadZone><Sensitivity>100</Sensitivity>") +
        Map("Brake", In("2", 0, 4), "AxisToAxis", Out("2", 0, 2), "<Invert>true</Invert><DeadZone>0</DeadZone><Sensitivity>100</Sensitivity>") +
        Map("Clutch", In("2", 0, 24), "AxisToAxis", Out("1", 0, 0), "<DeadZone>10</DeadZone><Sensitivity>150</Sensitivity><Linear>false</Linear>") +
        Map("Rudder", In("2", 0, 20), "AxisToAxis", Out("2", 0, 0), "<Sensitivity>100</Sensitivity><Linear>true</Linear><AntiDeadZone>10</AntiDeadZone>") +
        Map("Pad LT", In("1", 0, 4), "AxisToAxis", Out("2", 0, 5), "<Sensitivity>100</Sensitivity>") +
        Map("Merged", In("2", 0, 8) + In("2", 0, 20), "AxisMerger", Out("1", 0, 1), "<Mode>Average</Mode>") +
        Map("Stick", In("2", 0, 0) + In("2", 0, 4), "AxesToAxes", Out("1", 0, 2) + Out("1", 0, 3), "<Sensitivity>100</Sensitivity>");

    private static double OutputValue(OutputRef o, FakePad pad, FakeVJoy vjoy) => o.Target switch
    {
        OutputTarget.Xbox360 => pad.Last.TryGetValue(o.Device, out var ps) ? ps.Axes[o.Index] : 0,
        OutputTarget.VJoy => vjoy.Updates.LastOrDefault(u => u.Device == o.Device).State?.Axes[o.Index] ?? 0,
        _ => double.NaN,
    };

    [Fact]
    public void Every_imported_axis_binding_stays_analog_over_the_full_sweep()
    {
        var (p, notes) = Import(Mappings);
        Assert.DoesNotContain(notes, n => n.Contains("skipped"));
        Assert.Equal(8, p.Bindings.Count); // 5 direct + merger + 2 stick halves

        foreach (var binding in p.Bindings)
        {
            var input = new FakeInput();
            var pad = new FakePad();
            var vjoy = new FakeVJoy();
            var engine = new MappingEngine(input, new FakeKm(), pad, vjoy);
            var solo = new Profile { Name = "solo", Enabled = true, Bindings = { binding } };
            engine.SetProfiles(new[] { solo });

            var levels = new HashSet<double>();
            bool trigger = binding.Input!.Kind == InputKind.Trigger;
            for (int i = 0; i <= 40; i++)
            {
                double v = trigger ? i / 40.0 : -1 + i / 20.0;
                input.Values[binding.Input] = v;
                foreach (var extra in binding.ExtraInputs) if (extra is not null) input.Values[extra] = v; // stick pairs, mergers
                engine.Tick();
                levels.Add(Math.Round(OutputValue(binding.Output!, pad, vjoy), 4));
            }
            // A 41-step sweep must give many output levels, not just on/off (2-3 levels).
            Assert.True(levels.Count >= 12, $"\"{binding.Name}\" ({binding.Mode}) gave only {levels.Count} output levels: {string.Join(", ", levels.Order())}");
        }
    }

    [Fact]
    public void Pedal_to_trigger_covers_released_to_fully_pressed()
    {
        var (p, _) = Import(Mappings);
        var gas = p.Bindings.Single(b => b.Name == "Gas");
        var input = new FakeInput();
        var pad = new FakePad();
        var engine = new MappingEngine(input, new FakeKm(), pad, new FakeVJoy());
        engine.SetProfiles(new[] { new Profile { Name = "x", Enabled = true, Bindings = { gas } } });

        double At(double axis) { input.Values[gas.Input!] = axis; engine.Tick(); return pad.Last[0].Axes[(int)XboxAxis.RightTrigger]; }
        Assert.Equal(0, At(-1), 3);
        Assert.Equal(0.5, At(0), 3);
        Assert.Equal(1, At(1), 3);
    }

    [Fact]
    public void Increment_continue_mode_is_imported()
    {
        var (p, notes) = Import(
            Map("On", In("2", 0, 8), "AxisToAxisIncrement", Out("1", 0, 0), "<RelativeContinue>true</RelativeContinue><RelativeSensitivity>2</RelativeSensitivity>") +
            Map("Off", In("2", 0, 8), "AxisToAxisIncrement", Out("1", 0, 1), "<RelativeContinue>false</RelativeContinue><RelativeSensitivity>2</RelativeSensitivity>") +
            Map("Default", In("2", 0, 8), "AxisToAxisIncrement", Out("1", 0, 2), "<RelativeSensitivity>2</RelativeSensitivity>"));
        Assert.True(p.Bindings.Single(b => b.Name == "On").Settings.IncrementContinue);
        Assert.False(p.Bindings.Single(b => b.Name == "Off").Settings.IncrementContinue);
        Assert.True(p.Bindings.Single(b => b.Name == "Default").Settings.IncrementContinue);
        Assert.Contains(notes, n => n.Contains("Increment") && n.Contains("Direct"));
    }

    [Fact]
    public void Increment_without_continue_moves_only_when_the_input_changes()
    {
        var inRef = new InputRef("fake:p", InputKind.Axis, 0);
        Binding Make(bool cont) => new()
        {
            Name = cont ? "cont" : "once", Mode = BindingMode.Increment, Input = inRef,
            Output = OutputRef.Xbox(cont ? XboxAxis.LeftX : XboxAxis.LeftY),
            Settings = new AxisSettings { IncrementRate = 2, IncrementContinue = cont },
        };
        var input = new FakeInput();
        var pad = new FakePad();
        long now = 0;
        var engine = new MappingEngine(input, new FakeKm(), pad) { Clock = () => now };
        engine.SetProfiles(new[] { new Profile { Name = "x", Enabled = true, Bindings = { Make(true), Make(false) } } });

        input.Values[inRef] = 0.5;
        for (int i = 0; i < 20; i++) { engine.Tick(); now += 10; }   // held still for 200 ms
        var held = pad.Last[0];
        Assert.True(held.Axes[(int)XboxAxis.LeftX] > 0.15);             // continue: keeps moving (20 steps × 1 %)
        Assert.Equal(0.01, held.Axes[(int)XboxAxis.LeftY], 4);           // once: a single step

        input.Values[inRef] = 0.6; engine.Tick(); now += 10;            // the input changes → one more step
        Assert.Equal(0.022, pad.Last[0].Axes[(int)XboxAxis.LeftY], 4);
    }
}

public class LiveSnapshotTests
{
    [Fact]
    public void Snapshot_reports_binding_values_and_outputs_only_while_capturing()
    {
        var stick = new InputRef("fake:pad", InputKind.Axis, 0, "Stick X");
        var btn = new InputRef("fake:pad", InputKind.Button, 1, "Fire");
        var input = new FakeInput();
        var pad = new FakePad();
        var engine = new MappingEngine(input, new FakeKm(), pad);
        var p = new Profile
        {
            Name = "Live", Enabled = true,
            Bindings =
            {
                new Binding { Name = "steer", Input = stick, Output = OutputRef.Xbox(XboxAxis.LeftX) },
                new Binding { Name = "fire", Input = btn, Output = OutputRef.Xbox(XboxButton.A) },
            },
        };
        engine.SetProfiles(new[] { p });

        input.Values[stick] = 0.4;
        input.Values[btn] = 1;
        engine.Tick();
        Assert.All(engine.GetLiveSnapshot().Bindings, b => Assert.False(b.Valid)); // not capturing yet

        engine.SetLiveViewer(this, true);
        engine.Tick();
        var snap = engine.GetLiveSnapshot();
        Assert.True(snap.MappingOn);
        Assert.Equal(new[] { "Live" }, snap.ActiveProfiles);
        var steer = snap.Bindings.Single(b => b.Name == "steer");
        Assert.True(steer.Valid);
        Assert.Equal(0.4, steer.InputValue, 6);
        Assert.Equal(0.4, steer.OutputValue, 6);
        Assert.True(snap.Bindings.Single(b => b.Name == "fire").Pressed);
        Assert.Equal(0.4, snap.XboxPads[0].Axes[(int)XboxAxis.LeftX], 6);
        Assert.True(snap.XboxPads[0].Buttons[(int)XboxButton.A]);

        // The snapshot is a copy: later ticks don't change it.
        input.Values[stick] = -1;
        engine.Tick();
        Assert.Equal(0.4, snap.XboxPads[0].Axes[(int)XboxAxis.LeftX], 6);
        Assert.Equal(-1, engine.GetLiveSnapshot().Bindings.Single(b => b.Name == "steer").OutputValue, 6);
    }
}
