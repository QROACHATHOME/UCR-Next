using System.Text.Json;
using System.Text.Json.Nodes;

namespace UcrNext.Core;

/// <summary>What the automation API needs from the running app. Everything is called on the UI thread.</summary>
public interface IAutomationHost
{
    IControlHost Control { get; }
    string Version { get; }
    /// <summary>Why profiles can't be changed right now (a dialog is open), or null.</summary>
    string? EditBlocked { get; }
    IReadOnlyList<DeviceInfo> Devices { get; }
    string DeviceName(string deviceId);
    IReadOnlyList<VJoyDeviceInfo> VJoyDevices { get; }
    IEnumerable<(InputRef Input, double Value)> ReadInputs();
    /// <summary>Makes a control read as a value until called with null.</summary>
    void Simulate(InputRef input, double? value);
    /// <summary>Records input and output values for <see cref="Live"/> while on.</summary>
    void Watch(object viewer, bool on);
    LiveSnapshot Live();
    IReadOnlyList<Guid> ActiveProfileIds { get; }
    Guid? SelectedProfileId { get; }
    void SelectProfile(Guid id);
    /// <summary>Each of these is one undo step and isn't saved until <see cref="IControlHost.SaveProfiles"/>.</summary>
    void AddProfile(Profile profile);
    void ReplaceProfile(Profile profile);
    void DeleteProfile(Guid id);
    void Revert();
    bool Undo();
    bool Redo();
    AppSettings Settings { get; }
    void SetDeviceSlots(List<DeviceSlot> slots);
    PanelLayout LoadPanel();
}

/// <summary>
/// The hooks for scripts: "api method {json}" in, {"ok":true,"result":…} or {"ok":false,"error":"…"} out, over
/// the same per-user pipe as the text commands. It works on the profiles themselves rather than on the window, so
/// everything can be read and changed without looking at the screen, and the window follows.
/// </summary>
public sealed class AutomationApi
{
    private const string Prefix = "api";

    private readonly IAutomationHost _host;
    private readonly Action<Action> _onUi;
    private readonly List<Method> _methods;

    /// <param name="onUi">Runs an action on the UI thread and waits for it.</param>
    public AutomationApi(IAutomationHost host, Action<Action> onUi)
    {
        _host = host; _onUi = onUi;
        _methods = BuildMethods();
    }

    public static bool IsApiCommand(string line) =>
        line.Equals(Prefix, StringComparison.OrdinalIgnoreCase) || line.StartsWith(Prefix + " ", StringComparison.OrdinalIgnoreCase);

    /// <param name="Waits">Runs outside the UI thread because it waits for something.</param>
    private sealed record Method(string Name, string About, (string Name, string About)[] Args, Func<Args, object?> Run, bool Edits = false, bool Waits = false);

    /// <summary>Never throws: whatever goes wrong is the answer. Call it from any thread but the UI thread.</summary>
    public string Execute(string line)
    {
        try
        {
            var parts = line.Trim().Split((char[]?)null, 3, StringSplitOptions.RemoveEmptyEntries);
            string name = parts.Length > 1 ? parts[1] : "help";
            var method = _methods.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"unknown method \"{name}\" (\"help\" lists them)");
            var json = parts.Length > 2 ? ProfileJson.Parse(parts[2]) : null;
            var args = new Args(json as JsonObject ?? (json is null ? new JsonObject() : throw new ArgumentException("the arguments must be a JSON object")));
            foreach (var (key, _) in args.Json)
                if (!method.Args.Any(a => a.Name.Equals(key, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"{method.Name} has no argument \"{key}\"" + (method.Args.Length == 0 ? "" : $" (it has {string.Join(", ", method.Args.Select(a => a.Name))})"));

            JsonNode? result = null;
            void Run() => result = JsonSerializer.SerializeToNode(method.Run(args));
            if (method.Waits) Run();
            else _onUi(() =>
            {
                if (method.Edits && _host.EditBlocked is { } why) throw new InvalidOperationException(why);
                Run();
            });
            return new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString(Indented);
        }
        catch (Exception ex)
        {
            return new JsonObject { ["ok"] = false, ["error"] = ex.Message }.ToJsonString(Indented);
        }
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>The arguments of one call.</summary>
    private sealed class Args(JsonObject json)
    {
        public JsonObject Json => json;
        public JsonNode? Node(string name) => json.FirstOrDefault(kv => kv.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        public string? Text(string name) => Node(name)?.ToString();
        public string Need(string name) => Text(name) is { Length: > 0 } s ? s : throw new ArgumentException($"{name} is missing");
        public JsonObject Object(string name) => Node(name) as JsonObject ?? throw new ArgumentException($"{name} must be a JSON object");
        public bool Flag(string name, bool otherwise) => Text(name) is not { } s ? otherwise
            : bool.TryParse(s, out var b) ? b : throw new ArgumentException($"{name} must be true or false");
        public double Number(string name, double otherwise, double min, double max)
        {
            if (Text(name) is not { } s) return otherwise;
            if (!double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var d) || !(d >= min && d <= max))
                throw new ArgumentException($"{name} must be a number from {min} to {max}");
            return d;
        }
        public T Choice<T>(string name, T otherwise) where T : struct, Enum => Text(name) is not { } s ? otherwise
            : Enum.TryParse<T>(s, true, out var v) && Enum.IsDefined(v) ? v
            : throw new ArgumentException($"{name} must be one of {string.Join(", ", Enum.GetNames<T>())}");
    }

    private List<Method> BuildMethods()
    {
        (string, string) profile = ("Profile", "its Id, name, or the start of its name"),
            save = ("Save", "true = also save to disk (saves every unsaved change); otherwise it is tried out live until \"save\""),
            simPart = ("Input", "{DeviceId, Kind, Index} as given by inputs.read, input.wait or a binding");
        return new List<Method>
        {
            new("help", "This list.", None, _ => new
            {
                Usage = "ucrnext api <method> [Name=value ...] [{json}] [@file.json] [-]",
                Notes = new[]
                {
                    "Every answer is {\"ok\":true,\"result\":...} or {\"ok\":false,\"error\":\"...\"}.",
                    "Names aren't case-sensitive. Unknown names are errors.",
                    "Changes work at once and are one undo step each; they are kept only after \"save\" (or Save=true).",
                    "Switching a profile on or off is saved at once, as in the window.",
                },
                Methods = _methods.Select(m => new { m.Name, m.About, Args = m.Args.ToDictionary(a => a.Name, a => a.About) }),
            }),
            new("schema", "Every setting a profile, binding, group and slot can have: type, default, meaning and allowed values.",
                new[] { ("Type", "only this one, e.g. Profile, Binding, AxisSettings, BindingMode") }, a =>
                {
                    var all = SettingsSchema.Build();
                    if (a.Text("Type") is not { } type) return all;
                    var one = all.FirstOrDefault(kv => kv.Key.Equals(type, StringComparison.OrdinalIgnoreCase));
                    return one.Value ?? throw new ArgumentException($"no type \"{type}\" (there are {string.Join(", ", all.Select(kv => kv.Key))})");
                }),
            new("state", "Mapping on/off, active and selected profiles, unsaved changes, drivers and devices.", None, _ => State()),

            new("profile.list", "The profiles, with the same filter and order as the window's list.", new[]
            {
                ("Show", "All (default), On = switched on, Active = working right now"),
                ("Sort", "NameAscending (default), NameDescending, NewestFirst, OldestFirst"),
                ("Find", "part of the name"),
            }, ListProfiles),
            new("profile.get", "Every setting of one profile, plus its problems.", new[] { profile }, a => Describe(Find(a))),
            new("profile.create", "Makes a profile. It starts switched off unless Settings has \"Enabled\": true.", new[]
            {
                ("Settings", "the settings that differ from the defaults (see schema Profile), Bindings included. In a binding, Output can be a name from outputs.list and Group a group's name"),
                save,
            }, CreateProfile, Edits: true),
            new("profile.fromReadme", "Makes a profile from the controls in a game's readme, using the linked Control layout (as the window's readme wizard does). It starts switched off.", new[]
            {
                ("Text", "the readme's text"), ("Name", "profile name (default: the game's title)"), ("Program", "the game's exe (default: from the readme)"),
                ("Game", "the game's name for the Games list"), ("Layout", "Keyboard (default) or Xbox"),
                ("Spread", "false = don't give alternative keys their own buttons"), ("System", "true = also operator, test and window keys"),
                ("Preview", "true = only show what it would do"), save,
            }, FromReadme, Edits: true),
            new("profile.update", "Changes settings of a profile.", new[]
            {
                profile, ("Changes", "only the settings to change; null = back to the default. A list replaces the whole list (single bindings: binding.*)"), save,
            }, a => Edit(a, p => ProfileJson.Apply(p, a.Object("Changes"), Outputs())), Edits: true),
            new("profile.duplicate", "Copies a profile; the copy starts switched off.", new[] { profile, ("Name", "name of the copy"), save }, a =>
            {
                var p = Find(a);
                var copy = ProfileCopy.CloneAsNew(p, a.Text("Name") is { Length: > 0 } n ? Unused(n) : ProfileCopy.CopyName(p.Name, Profiles.Select(x => x.Name)));
                copy.Enabled = false;
                return Add(copy, a);
            }, Edits: true),
            new("profile.delete", "Removes a profile (undo brings it back; once saved, its file is in the \"deleted\" folder).", new[] { profile, save }, a =>
            {
                var p = Find(a);
                _host.DeleteProfile(p.Id);
                return new { Deleted = p.Name, Saved = SaveIfAsked(a) };
            }, Edits: true),

            new("binding.add", "Adds bindings to a profile.", new[] { profile, ("Bindings", "a list of bindings (see schema Binding), or one"), save },
                a => Edit(a, p => ProfileJson.AddBindings(p, a.Node("Bindings") switch
                {
                    JsonArray list => list,
                    JsonObject one => new JsonArray(one.DeepClone()),
                    _ => throw new ArgumentException("Bindings is missing"),
                }, Outputs())), Edits: true),
            new("binding.update", "Changes settings of one binding.", new[]
            {
                profile, ("Binding", "its Id or exact name"), ("Changes", "only the settings to change, e.g. {\"Settings\":{\"Deadzone\":0.1}}; null = back to the default"), save,
            }, a => Edit(a, p => ProfileJson.ChangeBinding(p, FindBinding(p, a).Id, a.Object("Changes"), Outputs())), Edits: true),
            new("binding.delete", "Removes one binding.", new[] { profile, ("Binding", "its Id or exact name"), save }, a => Edit(a, p =>
            {
                var c = ProfileCopy.DeepCopy(p);
                var id = FindBinding(p, a).Id;
                c.Bindings.RemoveAll(b => b.Id == id);
                return c;
            }), Edits: true),

            new("profile.use", "Uses a profile: switches it on, every other one off, and starts mapping.", new[] { profile, ("Start", "false = leave mapping as it is") }, a =>
            {
                var p = Find(a);
                foreach (var other in Profiles) _host.Control.SetProfileEnabled(other, other.Id == p.Id);
                if (a.Flag("Start", true)) _host.Control.IsMapping = true;
                return State();
            }),
            new("profile.enable", "Switches one profile on or off and leaves the others alone.", new[] { profile, ("On", "true (default) or false") }, a =>
            {
                _host.Control.SetProfileEnabled(Find(a), a.Flag("On", true));
                return State();
            }),
            new("profile.select", "Opens a profile in the window.", new[] { profile }, a => { _host.SelectProfile(Find(a).Id); return State(); }, Edits: true),
            new("mapping.set", "Starts or stops mapping.", new[] { ("On", "true or false") }, a =>
            {
                a.Need("On");
                _host.Control.IsMapping = a.Flag("On", true);
                return State();
            }),
            new("live", "What the active profiles are doing now: every active binding's input and output value, virtual pads, keys held.", None, _ =>
                Watched(() => { Thread.Sleep(60); return OnUi(() => Live(_host.Live(), null)); }), Waits: true),
            new("input.simulate", "Pretends a control is used, to try the active profiles. Their outputs really are sent to Windows. Mapping must be on.",
                new[] { simPart, ("Value", "button 0 or 1 (default 1), axis -1 to 1, trigger 0 to 1"), ("Ms", "how long, 50 to 10000 (default 200)") }, Simulate, Waits: true),

            new("devices.list", "The connected devices with the ids bindings use, and the device slots.", None, _ => new
            {
                Devices = _host.Devices.Select(d => new { d.DeviceId, Name = _host.DeviceName(d.DeviceId), d.Provider, d.Buttons, d.Axes }),
                Slots = _host.Settings.DeviceSlots,
            }),
            new("inputs.read", "Every control with its value now.", new[] { ("Device", "only this device id"), ("Used", "true = only controls that aren't at 0") }, a =>
            {
                string? device = a.Text("Device");
                bool used = a.Flag("Used", false);
                return _host.ReadInputs().Where(x => IsDevice(x.Input, device) && (!used || Math.Abs(x.Value) > 0.05))
                    .Select(x => new { x.Input, x.Value }).ToList();
            }),
            new("input.wait", "Waits until someone presses a button or moves an axis past half way, and says which. For a key it lists both \"any keyboard\" and the one keyboard.", new[]
            {
                ("Seconds", "how long to wait, up to 60 (default 15)"), ("Device", "only this device id"), ("Movement", "true = also mouse, trackball and spinner movement"),
            }, WaitForInput, Waits: true),
            new("outputs.list", "Every output a binding can have, with the name to use for it.", new[] { ("Find", "part of the name, e.g. \"Xbox 360 #1\" or \"Key:\"") }, a =>
            {
                string find = a.Text("Find") ?? "";
                return Outputs().Select(o => new { Name = OutputNames.Describe(o), Output = o })
                    .Where(o => o.Name.Contains(find, StringComparison.OrdinalIgnoreCase)).ToList();
            }),
            new("slots.set", "Replaces the device slots (saved at once; bindings aren't changed).", new[] { ("Slots", "a list of slots, see schema DeviceSlot") }, a =>
            {
                var slots = ProfileJson.Read<List<DeviceSlot>>(a.Node("Slots") as JsonArray ?? throw new ArgumentException("Slots must be a list"));
                if (slots.Any(s => s is null || string.IsNullOrWhiteSpace(s.Name) || s.Device is null || s.Shadows is null || s.Shadows.Contains(null!)))
                    throw new ArgumentException("every slot needs a Name, and Device and Shadows can't be null");
                if (slots.GroupBy(s => s.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)) throw new ArgumentException("two slots have the same name");
                _host.SetDeviceSlots(slots);
                return _host.Settings.DeviceSlots;
            }, Edits: true),
            new("settings.get", "The app's own settings (read only).", None, _ => _host.Settings),

            new("save", "Saves every unsaved change.", None, _ => { _host.Control.SaveProfiles(); return State(); }, Edits: true),
            new("revert", "Goes back to the saved profiles.", None, _ => { _host.Revert(); return State(); }, Edits: true),
            new("undo", "Takes back the last change.", None, _ => new { Done = _host.Undo(), State = State() }, Edits: true),
            new("redo", "Puts back a change taken back with undo.", None, _ => new { Done = _host.Redo(), State = State() }, Edits: true),
        };
    }

    private static readonly (string, string)[] None = Array.Empty<(string, string)>();

    private IReadOnlyList<Profile> Profiles => _host.Control.Profiles;
    private List<OutputRef> Outputs() => OutputNames.All(_host.VJoyDevices).ToList();

    private T OnUi<T>(Func<T> f)
    {
        T result = default!;
        _onUi(() => result = f());
        return result;
    }

    // ---- Reading ----

    private object State()
    {
        var active = _host.ActiveProfileIds.ToHashSet();
        return new
        {
            _host.Version,
            Mapping = _host.Control.IsMapping,
            ActiveProfiles = Profiles.Where(p => active.Contains(p.Id)).Select(p => p.Name),
            SwitchedOn = Profiles.Where(p => p.Enabled).Select(p => p.Name),
            Selected = Profiles.FirstOrDefault(p => p.Id == _host.SelectedProfileId)?.Name,
            UnsavedChanges = _host.Control.HasUnsavedChanges,
            _host.EditBlocked,
            Details = _host.Control.StatusLines(),
        };
    }

    private object ListProfiles(Args a)
    {
        var show = a.Choice("Show", ProfileShow.All);
        var sort = a.Choice("Sort", ProfileSort.NameAscending);
        var active = _host.ActiveProfileIds.ToHashSet();
        return Profiles.Where(p => ProfileListFilter.Matches(show, a.Text("Find"), p.Name, p.Enabled, active.Contains(p.Id)))
            .Order(Comparer<Profile>.Create((x, y) => ProfileListFilter.Compare(sort, x, y)))
            .Select(p => new { p.Id, p.Name, p.Created, p.Enabled, Active = active.Contains(p.Id), p.GameType, p.Applications, p.Games, Bindings = p.Bindings.Count })
            .ToList();
    }

    private object Describe(Profile p) => new { Profile = p, Active = _host.ActiveProfileIds.Contains(p.Id), Problems = Problems(p) };

    private List<string> Problems(Profile p) => ProfileJson.Problems(p, Outputs().ToHashSet(), id => InputRef.SlotOf(id) is { } slot
        ? _host.Settings.DeviceSlots.Any(s => string.Equals(s.Name, slot, StringComparison.OrdinalIgnoreCase))
        : id is "keyboard" or "mouse" || _host.Devices.Any(d => d.Is(id)));

    private Profile Find(Args a)
    {
        string name = a.Need("Profile");
        if (Guid.TryParse(name, out var id) && Profiles.FirstOrDefault(p => p.Id == id) is { } byId) return byId;
        var found = Profiles.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (found.Count == 0) found = Profiles.Where(p => p.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count switch
        {
            1 => found[0],
            0 => throw new ArgumentException($"no profile named \"{name}\""),
            _ => throw new ArgumentException($"\"{name}\" matches several profiles, use the Id: " + string.Join(", ", found.Select(p => $"{p.Name} ({p.Id})"))),
        };
    }

    private static Binding FindBinding(Profile p, Args a)
    {
        string name = a.Need("Binding");
        var found = p.Bindings.Where(b => Guid.TryParse(name, out var id) ? b.Id == id : b.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        return found.Count == 1 ? found[0]
            : throw new ArgumentException(found.Count == 0 ? $"\"{p.Name}\" has no binding \"{name}\"" : $"several bindings are named \"{name}\", use the Id");
    }

    // ---- Changing ----

    private bool SaveIfAsked(Args a)
    {
        if (!a.Flag("Save", false)) return false;
        _host.Control.SaveProfiles();
        return true;
    }

    private string Unused(string name) =>
        Profiles.Any(p => p.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ? ProfileCopy.CopyName(name, Profiles.Select(p => p.Name)) : name;

    private object Add(Profile p, Args a)
    {
        a.Flag("Save", false); // a bad value must fail before anything changes
        _host.AddProfile(p);
        bool saved = SaveIfAsked(a);
        return new { Profile = p, Problems = Problems(p), Saved = saved };
    }

    private object CreateProfile(Args a)
    {
        var made = ProfileJson.Apply(new Profile { Enabled = false }, a.Node("Settings") is null ? new JsonObject() : a.Object("Settings"), Outputs());
        // New ids throughout, so an exported profile can be used as the settings.
        return Add(ProfileCopy.CloneAsNew(made, Unused(made.Name)), a);
    }

    private object Edit(Args a, Func<Profile, Profile> change)
    {
        var before = Find(a);
        a.Flag("Save", false);
        var after = change(before);
        _host.ReplaceProfile(after);
        var now = Profiles.First(p => p.Id == after.Id);
        if (now.Enabled != after.Enabled || before.Enabled != after.Enabled) _host.Control.SetProfileEnabled(now, after.Enabled);
        bool saved = SaveIfAsked(a);
        return new { Profile = now, Problems = Problems(now), Saved = saved };
    }

    private object FromReadme(Args a)
    {
        var readme = GameReadmeParser.Parse(a.Need("Text"));
        if (readme.Groups.Count == 0) throw new ArgumentException("no controls found in that text");
        bool system = a.Flag("System", false);
        var (rows, warnings) = ReadmeMapper.Map(readme, readme.Groups.Where(g => system || !g.IsSystem), _host.LoadPanel(),
            a.Choice("Layout", ReadmeLayout.Keyboard), a.Flag("Spread", true));
        var p = ReadmeMapper.BuildProfile(readme, Unused(a.Text("Name") ?? readme.Title), a.Text("Program") ?? readme.Program, rows, a.Text("Game"));
        p.Enabled = false;
        return new
        {
            Warnings = warnings,
            readme.NotUnderstood,
            Controls = rows.Select(r => new { Control = r.ControlName, Outcome = r.Outcome.ToString(), Output = r.Output is null ? null : OutputNames.Describe(r.Output), r.What }),
            Made = a.Flag("Preview", false) ? new { Profile = p, Problems = Problems(p), Saved = false } : Add(p, a),
        };
    }

    // ---- Live ----

    /// <summary>Runs with live values being recorded.</summary>
    private T Watched<T>(Func<T> f)
    {
        var viewer = new object();
        _onUi(() => _host.Watch(viewer, true));
        try { return f(); }
        finally { _onUi(() => _host.Watch(viewer, false)); }
    }

    private static object Live(LiveSnapshot s, InputRef? only)
    {
        static object Pad<TButton>(PadState p) where TButton : struct, Enum => new
        {
            Pressed = Enum.GetValues<TButton>().Where(b => p.Buttons[Convert.ToInt32(b)]).Select(b => b.ToString()),
            Axes = Enum.GetValues<XboxAxis>().ToDictionary(x => x.ToString(), x => Math.Round(p.Axes[(int)x], 4)),
        };
        return new
        {
            Mapping = s.MappingOn,
            s.ActiveProfiles,
            Bindings = s.Bindings.Where(b => only is null || only.Equals(b.Input)).Select(b => new
            {
                b.BindingId, b.Profile, b.Name, Mode = b.Mode.ToString(), b.Input, Output = b.Output is null ? null : OutputNames.Describe(b.Output),
                b.InputValue, b.OutputValue, b.Pressed, InputAvailable = b.Valid, StatesAllow = b.Allowed,
            }),
            Xbox360 = s.XboxPads.ToDictionary(kv => $"#{kv.Key + 1}", kv => Pad<XboxButton>(kv.Value)),
            DualShock4 = s.Ds4Pads.ToDictionary(kv => $"#{kv.Key + 1}", kv => Pad<Ds4Button>(kv.Value)),
            VJoy = s.VJoy.ToDictionary(kv => kv.Key.ToString(), kv => new
            {
                Pressed = Enumerable.Range(1, VJoyState.MaxButtons).Where(b => kv.Value.Buttons[b - 1]),
                Axes = Enum.GetValues<VJoyAxis>().ToDictionary(x => x.ToString(), x => Math.Round(kv.Value.Axes[(int)x], 4)),
                Hats = Enumerable.Range(1, OutputRef.MaxPovHats).Select(kv.Value.PovAngle),
            }),
            KeysHeld = s.KeysDown.Select(VirtualKeys.Name),
            MouseHeld = s.MouseDown.Select(b => b.ToString()),
        };
    }

    private object Simulate(Args a)
    {
        var input = ProfileJson.Read<InputRef>(a.Object("Input"));
        if (input.DeviceId.Length == 0) throw new ArgumentException("Input needs a DeviceId");
        if (input.Kind == InputKind.Delta) throw new ArgumentException("movement (Delta) can't be simulated");
        if (input.Slot is not null) throw new ArgumentException("give the device in the slot, not the slot");
        double value = a.Number("Value", 1, input.Kind == InputKind.Axis ? -1 : 0, 1);
        int ms = (int)a.Number("Ms", 200, 50, 10_000);
        if (!OnUi(() => _host.Control.IsMapping)) throw new InvalidOperationException("mapping is off (mapping.set On=true, or profile.use)");
        return Watched(() =>
        {
            try
            {
                _onUi(() => _host.Simulate(input, value));
                Thread.Sleep(Math.Max(40, ms / 2));
                var live = OnUi(() => Live(_host.Live(), input));
                Thread.Sleep(ms - ms / 2);
                return live;
            }
            finally { _onUi(() => _host.Simulate(input, null)); }
        });
    }

    private static bool IsDevice(InputRef input, string? device) => device is null || input.DeviceId.Equals(device, StringComparison.OrdinalIgnoreCase);

    /// <summary>The same rules as the window's "press to bind": a clear change from how things were at the start.</summary>
    private object WaitForInput(Args a)
    {
        string? device = a.Text("Device");
        bool movement = a.Flag("Movement", false);
        var until = DateTime.UtcNow.AddSeconds(a.Number("Seconds", 15, 0.1, 60));
        // The same control can be listed twice (keys: by the hook and by Raw Input).
        Dictionary<InputRef, double> Read() => OnUi(() => _host.ReadInputs().Where(x => IsDevice(x.Input, device))
            .GroupBy(x => x.Input).ToDictionary(g => g.Key, g => g.MaxBy(x => Math.Abs(x.Value)).Value));
        var before = Read();
        var hits = new Dictionary<InputRef, int>();
        void Check()
        {
            foreach (var (input, value) in Read())
            {
                double change = value - before.GetValueOrDefault(input);
                bool hit = input.Kind switch
                {
                    InputKind.Delta => movement && Math.Abs(value) >= 1,
                    InputKind.Axis => Math.Abs(change) >= 0.5,
                    _ => change >= 0.5,
                };
                if (hit) hits.TryAdd(input, input.Kind == InputKind.Delta ? Math.Sign(value) : Math.Sign(change));
            }
        }
        while (hits.Count == 0)
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("nothing was pressed");
            Thread.Sleep(15);
            Check();
        }
        Thread.Sleep(30); // the other provider's version of the same key can come a moment later
        Check();
        return OnUi(() => hits.Select(h => new { Input = h.Key, Direction = h.Value, Device = _host.DeviceName(h.Key.DeviceId) }).ToList());
    }
}
