using System.Text.Json;
using System.Text.Json.Serialization;

namespace UcrNext.Core;

/// <summary>
/// Kind of a control on the panel. The first eight are LED-Next's names, so its layouts import as they are;
/// Joystick is a digital (micro-switch) stick. The rest are UCR-Next's own.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum PanelControlKind { Button, Start, Coin, Admin, Trackball, Spinner, Other, Joystick, AnalogStick, Pedal, Wheel }

/// <summary>Which input one part of a panel control is (a joystick has four parts, a trackball two).</summary>
public sealed class PanelLink
{
    /// <summary>"Press", "Up", "Down", "Left", "Right", "Turn", "X", "Y".</summary>
    public string Part { get; set; } = "Press";
    public InputRef Input { get; set; } = new();
    /// <summary>For an axis: the direction that counts as this part (+1 or -1). 0 = any change.</summary>
    public int Sign { get; set; }

    /// <summary>Calibration of an analog part (raw -1..1 values seen while linking); null = not calibrated.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Min { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Max { get; set; }
    /// <summary>Where the control rests: the centre of a stick or wheel, a released pedal.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Rest { get; set; }

    [JsonIgnore] public bool IsCalibrated => Min is not null && Max is not null && Max > Min;

    /// <summary>
    /// A raw value as -1..1 around the rest position (stick, wheel), using the calibration if there is one,
    /// with <see cref="Sign"/> applied so +1 is the part's own direction (right, down for Y, pressed for a pedal).
    /// </summary>
    public double Centred(double raw)
    {
        double v;
        if (IsCalibrated)
        {
            double rest = Math.Clamp(Rest ?? (Min!.Value + Max!.Value) / 2, Min!.Value, Max!.Value);
            v = raw >= rest
                ? (Max!.Value - rest < 1e-6 ? 0 : (raw - rest) / (Max.Value - rest))
                : (rest - Min!.Value < 1e-6 ? 0 : (raw - rest) / (rest - Min.Value));
        }
        else v = raw;
        return Math.Clamp(Sign < 0 ? -v : v, -1, 1);
    }

    /// <summary>A pedal's travel 0 (released) .. 1 (fully pressed), using the calibration if there is one.</summary>
    public double Travel(double raw)
    {
        if (IsCalibrated)
        {
            double rest = Rest ?? Min!.Value;
            // The far end from the released position is "fully pressed".
            double far = Math.Abs(Max!.Value - rest) >= Math.Abs(Min!.Value - rest) ? Max.Value : Min.Value;
            return Math.Abs(far - rest) < 1e-6 ? 0 : Math.Clamp((raw - rest) / (far - rest), 0, 1);
        }
        return Math.Clamp(Sign < 0 ? (1 - raw) / 2 : (raw + 1) / 2, 0, 1);
    }

    /// <summary>How much of the full -1..1 range the control reached while calibrating (0..1), or null.</summary>
    [JsonIgnore] public double? RangeUsed => IsCalibrated ? (Max!.Value - Min!.Value) / 2 : null;
}

/// <summary>One control on the panel. X/Y are its centre, in panel units.</summary>
public sealed class PanelControl
{
    /// <summary>Stable name, e.g. "P1_B1", "P2_START" (LED-Next uses the same ids).</summary>
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    /// <summary>1-4, or 0 for shared controls.</summary>
    public int Player { get; set; }
    public PanelControlKind Kind { get; set; } = PanelControlKind.Button;
    public double X { get; set; }
    public double Y { get; set; }
    public double Size { get; set; } = 56;
    /// <summary>Digital joystick: 4-way or 8-way (drawn with diagonals). Other kinds ignore it.</summary>
    public int Ways { get; set; } = 8;
    /// <summary>The inputs this control produces, one per part.</summary>
    public List<PanelLink> Links { get; set; } = new();

    /// <summary>The parts a control of this kind has, in the order they are linked.</summary>
    public static string[] PartsOf(PanelControlKind kind) => kind switch
    {
        PanelControlKind.Joystick => new[] { "Up", "Down", "Left", "Right" },
        PanelControlKind.Spinner => new[] { "Turn" },
        PanelControlKind.Trackball => new[] { "X", "Y" },
        PanelControlKind.AnalogStick => new[] { "X", "Y", "Press" },
        PanelControlKind.Pedal or PanelControlKind.Wheel => new[] { "Axis" },
        _ => new[] { "Press" },
    };

    /// <summary>Parts a control can do without (an analog stick without a button in it).</summary>
    public static bool IsOptional(PanelControlKind kind, string part) => kind == PanelControlKind.AnalogStick && part == "Press";

    /// <summary>Parts that are analog axes and can be calibrated.</summary>
    public static bool IsAnalog(PanelControlKind kind, string part) =>
        kind is PanelControlKind.Pedal or PanelControlKind.Wheel || (kind == PanelControlKind.AnalogStick && part is "X" or "Y");

    /// <summary>Drawn size (width, height) in panel units.</summary>
    public static (double W, double H) DrawnSize(PanelControlKind kind, double size) => kind switch
    {
        PanelControlKind.Coin => (16, 16),
        PanelControlKind.Pedal => (Math.Round(size * 0.62), Math.Round(size * 1.25)),
        _ => (size, size),
    };

    [JsonIgnore] public string[] Parts => PartsOf(Kind);
    public PanelLink? Link(string part) => Links.FirstOrDefault(l => l.Part == part);
    /// <summary>Every part that must have an input has one.</summary>
    [JsonIgnore] public bool IsLinked => Parts.All(p => Link(p) is not null || IsOptional(Kind, p));

    public PanelControl Clone() => JsonSerializer.Deserialize<PanelControl>(JsonSerializer.Serialize(this))!;

    /// <summary>
    /// True if a part of this control is active for <paramref name="value"/>: a pressed button,
    /// a stick pushed past half way in the part's direction, or any movement of a spinner/trackball.
    /// </summary>
    public static bool IsActive(PanelLink link, double value) => link.Input.Kind switch
    {
        InputKind.Delta => value != 0,
        InputKind.Axis when link.IsCalibrated => Math.Abs(link.Centred(value)) >= 0.25,
        InputKind.Axis when link.Sign != 0 => value * link.Sign >= 0.5,
        InputKind.Axis => Math.Abs(value) >= 0.5,
        _ => value >= 0.5,
    };
}

/// <summary>The arcade control panel as it looks: a photo and the controls on it, stored in %APPDATA%\UCR-Next\panel.json.</summary>
public sealed class PanelLayout
{
    public double Width { get; set; } = 1600;
    public double Height { get; set; } = 640;
    /// <summary>Picture file name in the panel-images folder; null = no photo.</summary>
    public string? BackgroundImage { get; set; }
    public double BackgroundOpacity { get; set; } = 0.6;
    public List<PanelControl> Controls { get; set; } = new();

    public PanelControl? Find(string id) => Controls.FirstOrDefault(c => c.Id == id);

    /// <summary>
    /// The folder the panel is kept in: the one that holds the profiles folder
    /// (%APPDATA%\UCR-Next normally; a test copy started with --profiles keeps its own).
    /// </summary>
    public static string FolderFor(string profilesDirectory) =>
        Path.GetDirectoryName(Path.GetFullPath(profilesDirectory).TrimEnd('\\', '/')) ?? profilesDirectory;

    public static string PathIn(string folder) => Path.Combine(folder, "panel.json");
    public static string ImagesIn(string folder) => Path.Combine(folder, "panel-images");

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static PanelLayout Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<PanelLayout>(File.ReadAllText(path), Options) ?? new();
        }
        catch (JsonException) { /* fall back to an empty panel */ }
        return new PanelLayout();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, ToJson());
        File.Move(tmp, path, overwrite: true);
    }

    public string ToJson() => JsonSerializer.Serialize(this, Options);
    public static PanelLayout FromJson(string json) => JsonSerializer.Deserialize<PanelLayout>(json, Options) ?? new();

    /// <summary>An id no control uses yet: bumps a trailing number ("P1_B8" → "P1_B9") or appends one.</summary>
    public string NextIdAfter(string sourceId)
    {
        int digits = sourceId.Length - sourceId.TrimEnd("0123456789".ToCharArray()).Length;
        if (digits > 0)
        {
            var prefix = sourceId[..^digits];
            for (long n = long.Parse(sourceId[^digits..]) + 1; ; n++)
                if (Find($"{prefix}{n}") is null) return $"{prefix}{n}";
        }
        for (int i = 2; ; i++)
            if (Find($"{sourceId}_{i}") is null) return $"{sourceId}_{i}";
    }

    /// <summary>
    /// Reads LED-Next's cabinet.json (its "panel": size, photo, buttons with id/label/player/kind/x/y/size).
    /// Links are not in LED-Next's file. Returns the layout and the full path of its photo, if any.
    /// </summary>
    public static (PanelLayout Layout, string? PhotoPath) ImportLedNext(string cabinetJsonPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(cabinetJsonPath));
        var root = doc.RootElement;
        var panel = Get(root, "panel") ?? throw new FormatException("This file has no \"panel\" (expected LED-Next's cabinet.json).");
        var layout = new PanelLayout
        {
            Width = Num(panel, "width", 1600),
            Height = Num(panel, "height", 640),
            BackgroundOpacity = Num(panel, "backgroundOpacity", 0.6),
        };
        string? photo = null;
        if (Get(panel, "backgroundImage") is { ValueKind: JsonValueKind.String } bg && bg.GetString() is { Length: > 0 } file)
        {
            var full = Path.IsPathRooted(file) ? file : Path.Combine(Path.GetDirectoryName(cabinetJsonPath)!, file);
            if (File.Exists(full)) photo = full;
        }
        if (Get(panel, "buttons") is { ValueKind: JsonValueKind.Array } buttons)
            foreach (var b in buttons.EnumerateArray())
            {
                var c = new PanelControl
                {
                    Id = Str(b, "id"),
                    Label = Str(b, "label"),
                    Player = (int)Num(b, "player", 0),
                    X = Num(b, "x", 0),
                    Y = Num(b, "y", 0),
                    Size = Num(b, "size", 56),
                };
                if (Enum.TryParse<PanelControlKind>(Str(b, "kind"), true, out var k)) c.Kind = k;
                else if (Get(b, "kind") is { ValueKind: JsonValueKind.Number } kn && kn.TryGetInt32(out int ki) && Enum.IsDefined((PanelControlKind)ki)) c.Kind = (PanelControlKind)ki;
                if (c.Id.Length == 0) c.Id = layout.NextIdAfter("CONTROL");
                if (layout.Find(c.Id) is null) layout.Controls.Add(c);
            }
        return (layout, photo);

        static JsonElement? Get(JsonElement e, string name)
        {
            if (e.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in e.EnumerateObject())
                if (p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) return p.Value;
            return null;
        }
        static double Num(JsonElement e, string name, double def) =>
            Get(e, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetDouble(out var d) ? d : def;
        static string Str(JsonElement e, string name) =>
            Get(e, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";
    }

    /// <summary>
    /// Takes positions, sizes, names and photo from <paramref name="imported"/> and keeps the links
    /// already made for controls with the same id (so re-importing after moving buttons in LED-Next is safe).
    /// </summary>
    public void MergeFrom(PanelLayout imported)
    {
        var old = Controls.ToDictionary(c => c.Id);
        Width = imported.Width;
        Height = imported.Height;
        BackgroundOpacity = imported.BackgroundOpacity;
        Controls = imported.Controls.Select(c =>
        {
            if (old.TryGetValue(c.Id, out var prev))
            {
                c.Links = prev.Links.Where(l => PanelControl.PartsOf(c.Kind).Contains(l.Part)).ToList();
                c.Ways = prev.Ways;
            }
            return c;
        }).ToList();
    }
}

/// <summary>What a profile does with the controls on the panel.</summary>
public static class PanelMapping
{
    /// <summary>
    /// The bindings of <paramref name="profile"/> that read one of the control's linked inputs (main or extra input),
    /// each with the parts of the control it covers, in profile order. <paramref name="resolve"/> turns a slot id
    /// into the device filling it, so a link made to a slot matches a binding made to the device, and the other way round.
    /// </summary>
    public static List<(Binding Binding, string[] Parts)> BindingsFor(PanelControl control, Profile profile, Func<string, string> resolve)
    {
        bool Same(InputRef? a, InputRef b) =>
            a is not null && a.Kind == b.Kind && a.Index == b.Index &&
            (a.DeviceId == b.DeviceId || string.Equals(resolve(a.DeviceId), resolve(b.DeviceId), StringComparison.Ordinal));

        var result = new List<(Binding, string[])>();
        foreach (var b in profile.Bindings)
        {
            var parts = control.Links
                .Where(l => Same(b.Input, l.Input) || b.ExtraInputs.Any(x => Same(x, l.Input)))
                .Select(l => l.Part).Distinct().ToArray();
            if (parts.Length > 0) result.Add((b, parts));
        }
        return result;
    }

    /// <summary>Groups the control's linked parts by input (an analog stick's Up and Down are one axis).</summary>
    public static List<(InputRef Input, string[] Parts)> InputsOf(PanelControl control) =>
        control.Parts.Select(p => control.Link(p)).Where(l => l is not null)
            .GroupBy(l => l!.Input).Select(g => (g.Key, g.Select(l => l!.Part).ToArray())).ToList();

    /// <summary>A short caption for the control: the outputs of the enabled bindings, e.g. "A", "Z · X", "LeftX · LeftY".</summary>
    public static string Caption(IEnumerable<(Binding Binding, string[] Parts)> bindings, int max = 2)
    {
        var names = bindings.Where(x => x.Binding.Enabled && x.Binding.Output is not null)
            .Select(x => OutputNames.Short(x.Binding.Output!)).Distinct().ToList();
        if (names.Count <= max) return string.Join(" · ", names);
        return string.Join(" · ", names.Take(max)) + $" +{names.Count - max}";
    }
}

/// <summary>Ready-made layouts to start from: a game controller or a typical cabinet. Ids follow LED-Next's pattern.</summary>
public static class PanelTemplates
{
    public sealed record Template(string Name, string Description, Func<PanelLayout> Build);

    public static IReadOnlyList<Template> All { get; } = new[]
    {
        new Template("Xbox controller", "Sticks with their buttons, triggers, D-pad, face and shoulder buttons", Xbox),
        new Template("2-player arcade panel", "Two 8-way joysticks with 6 buttons each, start and coin", () => Arcade(2, trackball: false)),
        new Template("2-player panel with trackball and spinner", "As above, plus a trackball and a spinner in the middle", () => Arcade(2, trackball: true)),
        new Template("4-player arcade panel", "Four joysticks with 4 buttons each", () => Arcade(4, trackball: false)),
        new Template("Racing cabinet", "Wheel, gas and brake pedals, gear up/down, start and view buttons", Racing),
        new Template("Flight stick and throttle", "Analog stick with a trigger and hat, throttle lever and buttons", Flight),
    };

    private static PanelControl C(string id, string label, int player, PanelControlKind kind, double x, double y, double size = 56, int ways = 8) =>
        new() { Id = id, Label = label, Player = player, Kind = kind, X = x, Y = y, Size = size, Ways = ways };

    private static PanelLayout Xbox()
    {
        var l = new PanelLayout { Width = 1600, Height = 900 };
        l.Controls.AddRange(new[]
        {
            C("LT", "LT", 1, PanelControlKind.Pedal, 330, 150, 110),
            C("RT", "RT", 1, PanelControlKind.Pedal, 1270, 150, 110),
            C("LB", "LB", 1, PanelControlKind.Button, 440, 230, 70),
            C("RB", "RB", 1, PanelControlKind.Button, 1160, 230, 70),
            C("LS", "L", 1, PanelControlKind.AnalogStick, 470, 420, 150),
            C("DPAD", "", 1, PanelControlKind.Joystick, 620, 640, 140, 8),
            C("RS", "R", 1, PanelControlKind.AnalogStick, 980, 640, 150),
            C("BACK", "Back", 0, PanelControlKind.Start, 700, 420, 50),
            C("GUIDE", "Guide", 0, PanelControlKind.Admin, 800, 340, 70),
            C("START", "Start", 0, PanelControlKind.Start, 900, 420, 50),
            C("Y", "Y", 4, PanelControlKind.Button, 1160, 330, 70),
            C("X", "X", 2, PanelControlKind.Button, 1070, 420, 70),
            C("B", "B", 1, PanelControlKind.Button, 1250, 420, 70),
            C("A", "A", 3, PanelControlKind.Button, 1160, 510, 70),
        });
        return l;
    }

    private static PanelLayout Arcade(int players, bool trackball)
    {
        var l = new PanelLayout { Width = 1600, Height = players > 2 ? 760 : 640 };
        int perPlayerButtons = players > 2 ? 4 : 6;
        double span = l.Width / players;
        for (int p = 1; p <= players; p++)
        {
            double x0 = span * (p - 1) + (players > 2 ? 40 : 90);
            double y0 = players > 2 && p % 2 == 0 ? 400 : 300;
            if (players > 2) y0 = 340;
            l.Controls.Add(C($"P{p}_JOY", "", p, PanelControlKind.Joystick, x0 + 70, y0, 90, 8));
            for (int b = 1; b <= perPlayerButtons; b++)
            {
                int col = (b - 1) % 3, row = (b - 1) / 3;
                double gap = players > 2 ? 66 : 80;
                l.Controls.Add(C($"P{p}_B{b}", b.ToString(), p, PanelControlKind.Button, x0 + 200 + col * gap + row * 14, y0 - 40 + row * gap, players > 2 ? 54 : 60));
            }
            l.Controls.Add(C($"P{p}_START", $"{p}P", p, PanelControlKind.Start, x0 + 70, 90, 44));
            l.Controls.Add(C($"P{p}_COIN", "", p, PanelControlKind.Coin, x0 + 140, 90, 16));
        }
        if (trackball)
        {
            l.Controls.Add(C("TRACKBALL", "", 0, PanelControlKind.Trackball, 800, 470, 150));
            l.Controls.Add(C("SPINNER", "", 0, PanelControlKind.Spinner, 800, 190, 80));
            foreach (var c in l.Controls.Where(c => c.Player == 2)) c.X += 60;
            foreach (var c in l.Controls.Where(c => c.Player == 1)) c.X -= 60;
        }
        return l;
    }

    private static PanelLayout Racing()
    {
        var l = new PanelLayout { Width = 1600, Height = 760 };
        l.Controls.AddRange(new[]
        {
            C("WHEEL", "", 1, PanelControlKind.Wheel, 800, 300, 380),
            C("GEAR_DOWN", "−", 1, PanelControlKind.Button, 520, 300, 70),
            C("GEAR_UP", "+", 1, PanelControlKind.Button, 1080, 300, 70),
            C("START", "Start", 0, PanelControlKind.Start, 1300, 160, 60),
            C("VIEW", "View", 1, PanelControlKind.Button, 1400, 160, 60),
            C("COIN", "", 0, PanelControlKind.Coin, 1350, 80, 16),
            C("BRAKE", "Brake", 1, PanelControlKind.Pedal, 700, 630, 170),
            C("GAS", "Gas", 1, PanelControlKind.Pedal, 900, 630, 170),
        });
        return l;
    }

    private static PanelLayout Flight()
    {
        var l = new PanelLayout { Width = 1600, Height = 760 };
        l.Controls.AddRange(new[]
        {
            C("STICK", "", 1, PanelControlKind.AnalogStick, 1050, 420, 260),
            C("TRIGGER", "Fire", 1, PanelControlKind.Button, 1050, 170, 80),
            C("HAT", "", 1, PanelControlKind.Joystick, 1260, 200, 90, 8),
            C("B2", "2", 1, PanelControlKind.Button, 1250, 360, 60),
            C("B3", "3", 1, PanelControlKind.Button, 1250, 450, 60),
            C("B4", "4", 1, PanelControlKind.Button, 1250, 540, 60),
            C("THROTTLE", "Throttle", 1, PanelControlKind.Pedal, 450, 420, 260),
            C("T1", "T1", 1, PanelControlKind.Button, 640, 300, 56),
            C("T2", "T2", 1, PanelControlKind.Button, 640, 390, 56),
            C("RUDDER", "Rudder", 1, PanelControlKind.Wheel, 800, 650, 120),
        });
        return l;
    }
}
