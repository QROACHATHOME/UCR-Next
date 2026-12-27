using System.Text.Json;

namespace UcrNext.Core.Tests;

/// <summary>Swapping a profile's triggers (pedals the other way round), and passing a real Xbox controller through.</summary>
public class SwapTriggersTests
{
    private static readonly InputRef Left = new("fake", InputKind.Axis, 0), Right = new("fake", InputKind.Axis, 1);

    private static Profile Pedals(bool swap, OutputTarget target = OutputTarget.Xbox360) => new()
    {
        Name = "Race",
        SwapTriggers = swap,
        Bindings =
        {
            new Binding { Name = "Left pedal", Input = Left, Output = new OutputRef(target, OutputKind.Axis, (int)XboxAxis.LeftTrigger), Settings = { TriggerFullRange = true } },
            new Binding { Name = "Right pedal", Input = Right, Output = new OutputRef(target, OutputKind.Axis, (int)XboxAxis.RightTrigger), Settings = { TriggerFullRange = true } },
            new Binding { Name = "Stick", Input = new InputRef("fake", InputKind.Axis, 2), Output = OutputRef.Xbox(XboxAxis.LeftX) },
        },
    };

    private static (MappingEngine Engine, FakeInput Input, FakePad Pad) Run(Profile p)
    {
        var input = new FakeInput();
        var pad = new FakePad();
        var e = new MappingEngine(input, new FakeKm(), pad);
        e.SetProfiles(new[] { p });
        input.Values[Left] = 1;    // left pedal floored
        input.Values[Right] = -1;  // right pedal released
        input.Values[new InputRef("fake", InputKind.Axis, 2)] = 0.5;
        e.Tick();
        return (e, input, pad);
    }

    [Fact]
    public void Off_the_pedals_drive_their_own_triggers()
    {
        var s = Run(Pedals(false)).Pad.Last[0];
        Assert.Equal(1, s.Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(0, s.Axes[(int)XboxAxis.RightTrigger], 3);
    }

    [Fact]
    public void On_the_game_gets_LT_and_RT_the_other_way_round()
    {
        var s = Run(Pedals(true)).Pad.Last[0];
        Assert.Equal(0, s.Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(1, s.Axes[(int)XboxAxis.RightTrigger], 3);
        Assert.Equal(0.5, s.Axes[(int)XboxAxis.LeftX], 3); // sticks are untouched
    }

    [Fact]
    public void The_profile_keeps_its_bindings_as_they_were()
    {
        var p = Pedals(true);
        Run(p);
        Assert.Equal((int)XboxAxis.LeftTrigger, p.Bindings[0].Output!.Index);
        Assert.Equal((int)XboxAxis.RightTrigger, p.Bindings[1].Output!.Index);
    }

    [Fact]
    public void Switching_it_off_again_takes_effect_at_once()
    {
        var p = Pedals(true);
        var (e, _, pad) = Run(p);
        p.SwapTriggers = false;
        e.SetProfiles(new[] { p });
        e.Tick();
        Assert.Equal(1, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);
    }

    [Fact]
    public void A_button_on_a_trigger_is_swapped_too()
    {
        var key = new InputRef("fake", InputKind.Button, 5);
        var p = new Profile { SwapTriggers = true, Bindings = { new Binding { Input = key, Output = OutputRef.Xbox(XboxAxis.RightTrigger), Settings = { ButtonAxisPressed = 1 } } } };
        var input = new FakeInput();
        var pad = new FakePad();
        var e = new MappingEngine(input, new FakeKm(), pad);
        e.SetProfiles(new[] { p });
        input.Values[key] = 1;
        e.Tick();
        Assert.Equal(1, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);
    }

    [Fact]
    public void DualShock4_swaps_L2_and_R2_analog_and_buttons()
    {
        var s = Run(Pedals(true, OutputTarget.DualShock4)).Pad.Ds4Last[0];
        Assert.Equal(0, s.Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(1, s.Axes[(int)XboxAxis.RightTrigger], 3);
        var ps = PadState.ForDs4();
        ps.Buttons[(int)Ds4Button.L2] = true;
        ps.SwapTriggers();
        Assert.True(ps.Buttons[(int)Ds4Button.R2]);
        Assert.False(ps.Buttons[(int)Ds4Button.L2]);
    }

    /// <summary>
    /// The cabinet's case: an always-on profile (TeknoRaceBB) sends the pedals to P1's triggers unswapped,
    /// and the game's profile only ticks Swap triggers. The pad the game reads must still be swapped.
    /// </summary>
    [Fact]
    public void It_swaps_the_pad_also_for_other_active_profiles()
    {
        var always = Pedals(false);
        always.Name = "Always on";
        var game = new Profile { Name = "Game", SwapTriggers = true, Applications = { "game.exe" },
            Bindings = { new Binding { Input = new InputRef("fake", InputKind.Button, 9), Output = OutputRef.Xbox(XboxButton.A) } } };
        var input = new FakeInput();
        var pad = new FakePad();
        var e = new MappingEngine(input, new FakeKm(), pad);
        e.SetProfiles(new[] { always, game });
        input.Values[Left] = 1; input.Values[Right] = -1;

        e.ForegroundApp = "game.exe";
        e.Tick();
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(1, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);

        e.ForegroundApp = "explorer.exe"; // the swapping profile is no longer active
        e.Tick();
        Assert.Equal(1, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);
    }

    [Fact]
    public void Two_profiles_sending_the_same_pedals_still_give_one_trigger_each()
    {
        var input = new FakeInput();
        var pad = new FakePad();
        var e = new MappingEngine(input, new FakeKm(), pad);
        e.SetProfiles(new[] { Pedals(false), Pedals(true) });
        input.Values[Left] = 1; input.Values[Right] = -1;
        e.Tick();
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(1, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);
    }

    [Fact]
    public void The_option_is_saved_with_the_profile()
    {
        var back = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(Pedals(true)))!;
        Assert.True(back.SwapTriggers);
        Assert.False(JsonSerializer.Deserialize<Profile>("{}")!.SwapTriggers); // older profiles: off
    }

    [Fact]
    public void Pass_through_copies_every_control_of_the_real_pad()
    {
        var list = XboxPassThrough.Bindings("xinput:1", 0);
        Assert.Equal(20, list.Count);
        Assert.All(list, b => Assert.Equal("xinput:1", b.Input!.DeviceId));
        Assert.Equal(14, list.Count(b => b.Input!.Kind == InputKind.Button));
        Assert.Equal(Enum.GetValues<XboxButton>().Except(new[] { XboxButton.Guide }).OrderBy(x => x),
            list.Where(b => b.Output!.Kind == OutputKind.Button).Select(b => (XboxButton)b.Output!.Index).OrderBy(x => x));
        Assert.Equal(OutputRef.Xbox(XboxButton.A), list.Single(b => b.Input!.Kind == InputKind.Button && b.Input.Index == 10).Output);
        Assert.Equal(OutputRef.Xbox(XboxAxis.RightTrigger), list.Single(b => b.Input!.Kind == InputKind.Trigger && b.Input.Index == 1).Output);
        Assert.StartsWith("XInput #2", list[0].Input!.Label);
    }

    [Fact]
    public void Pass_through_with_swap_gives_the_game_the_real_RT_as_LT()
    {
        var input = new FakePadInput();
        var pad = new FakePad();
        var e = new MappingEngine(input, new FakeKm(), pad);
        var p = new Profile { SwapTriggers = true };
        p.Bindings.AddRange(XboxPassThrough.Bindings("xinput:0", 0));
        e.SetProfiles(new[] { p });
        input.Values[new InputRef("xinput:0", InputKind.Trigger, 1)] = 0.8; // real RT
        input.Values[new InputRef("xinput:0", InputKind.Button, 10)] = 1;   // real A
        e.Tick();
        Assert.Equal(0.8, pad.Last[0].Axes[(int)XboxAxis.LeftTrigger], 3);
        Assert.Equal(0, pad.Last[0].Axes[(int)XboxAxis.RightTrigger], 3);
        Assert.True(pad.Last[0].Buttons[(int)XboxButton.A]);
    }

    private sealed class FakePadInput : IInputSource
    {
        public Dictionary<InputRef, double> Values { get; } = new();
        public bool TryRead(InputRef input, out double value)
        {
            value = Values.TryGetValue(input, out var v) ? v : 0;
            return true;
        }
    }
}

/// <summary>Hiding a profile's devices from games through HidHide.</summary>
public class HiddenDevicesTests
{
    private static readonly DeviceMatch Pedals = new() { DeviceId = "dinput:3416:1018@565534775400", Name = "CAMMUS CP5 Pedals" };

    [Fact]
    public void Hidden_while_the_profile_is_on_and_mapping_is_on()
    {
        var p = new Profile { HideDevices = { Pedals } };
        Assert.Single(HiddenDevices.Wanted(new[] { p }, mapping: true));
        Assert.Empty(HiddenDevices.Wanted(new[] { p }, mapping: false));
        p.Enabled = false;
        Assert.Empty(HiddenDevices.Wanted(new[] { p }, mapping: true));
    }

    [Fact]
    public void A_programs_list_does_not_wait_for_the_game_to_be_in_front()
    {
        var p = new Profile { Applications = { "BigFootCrush.exe" }, HideDevices = { Pedals } };
        Assert.Single(HiddenDevices.Wanted(new[] { p }, mapping: true));
    }

    [Fact]
    public void Two_profiles_hiding_the_same_device_hide_it_once()
    {
        var a = new Profile { HideDevices = { Pedals } };
        var b = new Profile { HideDevices = { new DeviceMatch { DeviceId = Pedals.DeviceId, Name = Pedals.Name } } };
        Assert.Single(HiddenDevices.Wanted(new[] { a, b }, mapping: true));
    }

    [Fact]
    public void Commands_register_UCR_Next_hide_and_unhide()
    {
        var args = HiddenDevices.Commands(@"C:\UCR\UCR-Next.exe", new[] { @"HID\VID_3416&PID_1018\B&1D73B3BC&8&0000" }, new[] { @"HID\OLD" }, cloakOn: true);
        Assert.Equal(new[] { "--app-reg", @"C:\UCR\UCR-Next.exe", "--dev-unhide", @"HID\OLD", "--dev-hide", @"HID\VID_3416&PID_1018\B&1D73B3BC&8&0000", "--cloak-on" }, args);
        Assert.Equal(new[] { "--dev-unhide", @"HID\OLD" }, HiddenDevices.Commands("x.exe", Array.Empty<string>(), new[] { @"HID\OLD" }, cloakOn: false));
        Assert.Empty(HiddenDevices.Commands("x.exe", Array.Empty<string>(), Array.Empty<string>(), cloakOn: false));
    }

    [Fact]
    public void Older_profiles_hide_nothing()
    {
        Assert.Empty(System.Text.Json.JsonSerializer.Deserialize<Profile>("{}")!.HideDevices);
    }
}
