namespace UcrNext.Core;

/// <summary>One binding's values in the last tick (recorded while <see cref="MappingEngine.LiveCapture"/> is on).</summary>
public readonly record struct LiveValue(double Input, double Output, bool Pressed, bool Valid);

/// <summary>An active binding as the live view shows it: input value → output value.</summary>
/// <param name="Valid">False when the input couldn't be read (device missing) or nothing was recorded yet.</param>
/// <param name="Allowed">False while its "only while states" conditions don't hold.</param>
public sealed record LiveBinding(
    Guid BindingId, string Profile, string Name, BindingMode Mode,
    InputRef? Input, OutputRef? Output,
    double InputValue, double OutputValue, bool Pressed, bool Valid, bool Allowed);

/// <summary>What the mapping engine is doing right now (see <see cref="MappingEngine.GetLiveSnapshot"/>).</summary>
public sealed record LiveSnapshot(
    bool MappingOn,
    IReadOnlyList<string> ActiveProfiles,
    IReadOnlyList<LiveBinding> Bindings,
    IReadOnlyDictionary<int, PadState> XboxPads,
    IReadOnlyDictionary<int, PadState> Ds4Pads,
    IReadOnlyDictionary<int, VJoyState> VJoy,
    IReadOnlyList<int> KeysDown,
    IReadOnlyList<MouseButton> MouseDown);
