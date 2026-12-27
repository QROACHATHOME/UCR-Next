namespace UcrNext.Core;

/// <summary>
/// Bindings that copy a real Xbox controller (read through XInput) onto a virtual Xbox 360 pad, control for control.
/// With <see cref="Profile.SwapTriggers"/> on, the game then gets the controller with its triggers swapped.
/// The real controller must be hidden from the game (HidHide), or the game reads both.
/// </summary>
public static class XboxPassThrough
{
    /// <summary>XInput button index (as XInputProvider numbers them) → the virtual pad's button.</summary>
    private static readonly (string Name, XboxButton Button)[] Buttons =
    {
        ("D-Pad Up", XboxButton.DPadUp), ("D-Pad Down", XboxButton.DPadDown), ("D-Pad Left", XboxButton.DPadLeft),
        ("D-Pad Right", XboxButton.DPadRight), ("Start", XboxButton.Start), ("Back", XboxButton.Back),
        ("Left Stick Click", XboxButton.LeftThumb), ("Right Stick Click", XboxButton.RightThumb),
        ("LB", XboxButton.LeftShoulder), ("RB", XboxButton.RightShoulder),
        ("A", XboxButton.A), ("B", XboxButton.B), ("X", XboxButton.X), ("Y", XboxButton.Y),
    };

    private static readonly (string Name, XboxAxis Axis)[] Sticks =
    {
        ("Left Stick X", XboxAxis.LeftX), ("Left Stick Y", XboxAxis.LeftY),
        ("Right Stick X", XboxAxis.RightX), ("Right Stick Y", XboxAxis.RightY),
    };

    /// <summary>True for a device id this helper can copy ("xinput:0" … "xinput:3").</summary>
    public static bool IsXInput(string deviceId) => deviceId.StartsWith("xinput:", StringComparison.Ordinal);

    /// <summary>
    /// 20 bindings: 14 buttons, 4 stick axes and the 2 triggers of <paramref name="deviceId"/> → virtual pad
    /// <paramref name="pad"/> (0 = P1), in group <paramref name="groupId"/>.
    /// </summary>
    public static List<Binding> Bindings(string deviceId, int pad, Guid? groupId = null)
    {
        pad = Math.Clamp(pad, 0, OutputRef.MaxXboxPads - 1);
        string from = $"XInput #{(int.TryParse(deviceId.AsSpan(deviceId.IndexOf(':') + 1), out int slot) ? slot + 1 : 1)}";
        var list = new List<Binding>();
        Binding Make(string name, InputKind kind, int index, OutputRef output) => new()
        {
            Name = name,
            Input = new InputRef(deviceId, kind, index, $"{from} {name}"),
            Output = output,
            GroupId = groupId,
        };
        for (int i = 0; i < Buttons.Length; i++) list.Add(Make(Buttons[i].Name, InputKind.Button, i, OutputRef.Xbox(Buttons[i].Button, pad)));
        for (int i = 0; i < Sticks.Length; i++) list.Add(Make(Sticks[i].Name, InputKind.Axis, i, OutputRef.Xbox(Sticks[i].Axis, pad)));
        list.Add(Make("LT", InputKind.Trigger, 0, OutputRef.Xbox(XboxAxis.LeftTrigger, pad)));
        list.Add(Make("RT", InputKind.Trigger, 1, OutputRef.Xbox(XboxAxis.RightTrigger, pad)));
        return list;
    }
}
