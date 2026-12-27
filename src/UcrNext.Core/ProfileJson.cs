using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace UcrNext.Core;

/// <summary>
/// Turns partial JSON into profile changes, and checks the outcome. A change only lists what should be
/// different; null puts a setting back to its default. Names aren't case-sensitive, but an unknown name is an
/// error, so a typing mistake never passes silently.
/// </summary>
public static class ProfileJson
{
    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonSerializerOptions Strict = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static JsonNode? Parse(string json) => JsonNode.Parse(json, NodeOptions);

    private static JsonObject ToNode<T>(T value) => (JsonObject)Parse(JsonSerializer.Serialize(value))!;

    public static T Read<T>(JsonNode node) =>
        node.Deserialize<T>(Strict) ?? throw new ArgumentException($"{typeof(T).Name} expected");

    /// <summary>
    /// The profile with <paramref name="changes"/> applied (the original is left alone; its id stays).
    /// "Bindings" replaces the whole list, see <see cref="AddBindings"/> and <see cref="ChangeBinding"/> for single ones.
    /// </summary>
    public static Profile Apply(Profile profile, JsonObject changes, IReadOnlyList<OutputRef> outputs)
    {
        var target = ToNode(profile);
        var rest = Copy(changes);
        bool hasBindings = rest.ContainsKey(nameof(Profile.Bindings));
        var bindings = rest[nameof(Profile.Bindings)];
        rest.Remove(nameof(Profile.Bindings));
        rest.Remove(nameof(Profile.Id));
        Merge(target, rest);
        if (hasBindings)
        {
            var list = new JsonArray();
            foreach (var b in bindings switch { null => new JsonArray(), JsonArray a => a, _ => throw new ArgumentException("Bindings must be a list") })
                list.Add(NewBinding(b, target, outputs));
            target[nameof(Profile.Bindings)] = list;
        }
        return Finish(target);
    }

    public static Profile AddBindings(Profile profile, JsonArray bindings, IReadOnlyList<OutputRef> outputs)
    {
        var target = ToNode(profile);
        var list = (JsonArray)target[nameof(Profile.Bindings)]!;
        foreach (var b in bindings)
        {
            var added = NewBinding(b, target, outputs);
            added.Remove(nameof(Binding.Id)); // always a new one
            list.Add(added);
        }
        return Finish(target);
    }

    public static Profile ChangeBinding(Profile profile, Guid bindingId, JsonObject changes, IReadOnlyList<OutputRef> outputs)
    {
        var target = ToNode(profile);
        var list = (JsonArray)target[nameof(Profile.Bindings)]!;
        var binding = (JsonObject)list[profile.Bindings.FindIndex(b => b.Id == bindingId)]!;
        var c = Copy(changes);
        c.Remove(nameof(Binding.Id));
        ResolveNames(c, target, outputs);
        Merge(binding, c);
        return Finish(target);
    }

    private static JsonObject NewBinding(JsonNode? node, JsonObject profile, IReadOnlyList<OutputRef> outputs)
    {
        if (node is not JsonObject o) throw new ArgumentException("Each binding must be an object");
        var b = Copy(o);
        ResolveNames(b, profile, outputs);
        return Merge(new JsonObject(NodeOptions), b);
    }

    /// <summary>Shorthands: "Output" as its display name ("Xbox 360 #1: A"), "Group" as a group's name (made if missing).</summary>
    private static void ResolveNames(JsonObject binding, JsonObject profile, IReadOnlyList<OutputRef> outputs)
    {
        if (binding[nameof(Binding.Output)] is JsonValue text)
            binding[nameof(Binding.Output)] = ToNode(FindOutput(text.ToString(), outputs));
        if (!binding.ContainsKey("Group")) return;
        var group = binding["Group"]?.ToString();
        binding.Remove("Group");
        if (string.IsNullOrWhiteSpace(group)) { binding[nameof(Binding.GroupId)] = null; return; }
        var groups = profile[nameof(Profile.Groups)] as JsonArray;
        if (groups is null) profile[nameof(Profile.Groups)] = groups = new JsonArray();
        var found = groups.OfType<JsonObject>().FirstOrDefault(g => string.Equals(g[nameof(BindingGroup.Name)]?.ToString(), group, StringComparison.CurrentCultureIgnoreCase));
        if (found is null) groups.Add(found = ToNode(new BindingGroup { Name = group }));
        if (found[nameof(BindingGroup.Id)] is null) found[nameof(BindingGroup.Id)] = Guid.NewGuid().ToString();
        binding[nameof(Binding.GroupId)] = found[nameof(BindingGroup.Id)]!.ToString();
    }

    public static OutputRef FindOutput(string name, IReadOnlyList<OutputRef> outputs) =>
        outputs.FirstOrDefault(o => string.Equals(OutputNames.Describe(o), name.Trim(), StringComparison.OrdinalIgnoreCase))
        ?? throw new ArgumentException($"no output is called \"{name}\" (outputs.list gives the names, e.g. \"Xbox 360 #1: A\", \"Key: Space\")");

    private static JsonObject Copy(JsonObject o) => (JsonObject)Parse(o.ToJsonString())!;

    private static JsonObject Merge(JsonObject target, JsonObject changes)
    {
        foreach (var (key, value) in changes.ToList())
        {
            if (value is null) target.Remove(key);
            else if (value is JsonObject o) target[key] = Merge(target[key] is JsonObject t ? Copy(t) : new JsonObject(NodeOptions), o);
            else if (value is JsonArray a)
                target[key] = new JsonArray(a.Select(x => x is JsonObject i ? Merge(new JsonObject(NodeOptions), i) : x?.DeepClone()).ToArray());
            else target[key] = value.DeepClone();
        }
        return target;
    }

    private static Profile Finish(JsonObject node)
    {
        var p = Read<Profile>(node);
        static void NoNulls<T>(IEnumerable<T> list, string name) where T : class
        {
            if (list.Any(x => x is null)) throw new ArgumentException($"{name} can't contain null");
        }
        NoNulls(p.Applications, nameof(p.Applications)); NoNulls(p.Games, nameof(p.Games)); NoNulls(p.Groups, nameof(p.Groups));
        NoNulls(p.SkipIfDevicesPresent, nameof(p.SkipIfDevicesPresent)); NoNulls(p.HideDevices, nameof(p.HideDevices)); NoNulls(p.Bindings, nameof(p.Bindings));
        if (p.Name.Trim().Length == 0) throw new ArgumentException("a profile needs a name");
        if (p.BlockedKeys.Any(k => k is < 1 or > 255)) throw new ArgumentException("BlockedKeys are Windows key codes, 1 to 255");
        if (p.Bindings.GroupBy(b => b.Id).Any(g => g.Count() > 1)) throw new ArgumentException("two bindings have the same Id");
        if (p.Groups.GroupBy(g => g.Id).Any(g => g.Count() > 1)) throw new ArgumentException("two groups have the same Id");
        foreach (var b in p.Bindings)
        {
            NoNulls(b.Conditions, "Conditions");
            if (b.Settings.Curve is { } curve) NoNulls(curve, "Curve");
            if (!Enum.IsDefined(b.Mode)) throw new ArgumentException($"binding \"{b.Name}\": unknown Mode {(int)b.Mode}");
            if (b.Output is { } o && !IsValid(o)) throw new ArgumentException($"binding \"{b.Name}\": there is no output {o.Target} {o.Kind} {o.Index} on device {o.Device}");
            foreach (var i in b.ExtraInputs.Append(b.Input))
                if (i is not null && (i.DeviceId.Length == 0 || i.Index < 0 || !Enum.IsDefined(i.Kind))) throw new ArgumentException($"binding \"{b.Name}\": an input needs a DeviceId, a Kind and an Index");
            int need = Binding.ExtraInputNames(b.Mode).Length;
            while (b.ExtraInputs.Count < need) b.ExtraInputs.Add(null);
            // Switching to a mode with fewer inputs drops the others, as in the window.
            if (b.ExtraInputs.Count > need) b.ExtraInputs.RemoveRange(need, b.ExtraInputs.Count - need);
        }
        return p;
    }

    /// <summary>False for an output that doesn't exist (the mapping engine relies on this).</summary>
    public static bool IsValid(OutputRef o)
    {
        bool In<T>() where T : struct, Enum => o.Index >= 0 && o.Index < Enum.GetValues<T>().Length;
        bool pad = o.Device is >= 0 and < OutputRef.MaxXboxPads;
        return (o.Target, o.Kind) switch
        {
            (OutputTarget.Keyboard, OutputKind.Button) => o.Index is > 0 and < 256,
            (OutputTarget.Mouse, OutputKind.Button) => In<MouseButton>(),
            (OutputTarget.Mouse, OutputKind.Axis) => In<MouseAxis>(),
            (OutputTarget.Xbox360, OutputKind.Button) => pad && In<XboxButton>(),
            (OutputTarget.DualShock4, OutputKind.Button) => pad && In<Ds4Button>(),
            (OutputTarget.Xbox360 or OutputTarget.DualShock4, OutputKind.Axis) => pad && In<XboxAxis>(),
            (OutputTarget.VJoy, OutputKind.Button) => o.Device is >= 1 and <= 16 && o.Index is >= 0 and < VJoyState.MaxButtons,
            (OutputTarget.VJoy, OutputKind.Axis) => o.Device is >= 1 and <= 16 && In<VJoyAxis>(),
            (OutputTarget.VJoy, OutputKind.Pov) => o.Device is >= 1 and <= 16 && o.Index is >= 0 and < OutputRef.MaxPovHats * 4,
            _ => false,
        };
    }

    /// <summary>Things that would keep a (valid) profile from doing what it looks like it does.</summary>
    /// <param name="deviceExists">Whether a device id or slot is connected right now.</param>
    public static List<string> Problems(Profile p, IReadOnlyCollection<OutputRef> outputs, Func<string, bool> deviceExists)
    {
        var list = new List<string>();
        if (p.Bindings.Count == 0) list.Add("The profile has no bindings.");
        foreach (var b in p.Bindings)
        {
            void Add(string text) => list.Add($"Binding \"{b.Name}\": {text}");
            if (b.Input is null && Binding.NeedsInput(b.Mode)) Add("no input");
            if (b.Output is null && Binding.NeedsOutput(b.Mode)) Add("no output");
            if (b.Output is { Target: OutputTarget.VJoy } v && !outputs.Contains(v)) Add($"{OutputNames.Describe(v)} isn't set up on this PC");
            var names = Binding.ExtraInputNames(b.Mode);
            for (int i = 0; i < names.Length; i++)
                if (b.Extra(i) is null && !names[i].Contains("(optional)")) Add($"no input for \"{names[i]}\"");
            foreach (var id in b.ExtraInputs.Append(b.Input).OfType<InputRef>().Select(i => i.DeviceId).Distinct())
                if (!deviceExists(id)) Add($"device {id} isn't connected");
            var s = b.Settings;
            if (s.Deadzone is < 0 or > 0.95) Add($"Deadzone {s.Deadzone} is outside 0 to 0.95");
            if (s.AntiDeadzone is < 0 or > 0.95) Add($"AntiDeadzone {s.AntiDeadzone} is outside 0 to 0.95");
            if (s.Curve is { } c && c.Any(pt => pt.X is < 0 or > 1 || pt.Y is < 0 or > 1)) Add("Curve points must be between 0 and 1");
            if (b.Mode == BindingMode.SetState && s.StateName.Trim().Length == 0) Add("no StateName");
            if (b.GroupId is { } g && p.Groups.All(x => x.Id != g)) Add("its group doesn't exist");
        }
        return list;
    }
}
