using System.Diagnostics;
using System.Text.Json.Nodes;
using UcrNext.Core;
using UcrNext.Devices;

// ucrnext.exe — command-line control for a running UCR-Next.
// Exit codes: 0 ok, 1 error / not running, 2 usage.

const string Usage =
    "ucrnext <command> [args]\n\n" +
    CommandProcessor.Help + "\n\n" +
    "Local commands (work without a running instance):\n" +
    "  launch [--silent] [--start]        start UCR-Next if it is not running\n" +
    "        --silent (or --background) = straight to the tray, no window\n" +
    "  autostart [status|off|logon|elevated] [--program ucr|ucr-next]\n" +
    "        logon    = start hidden at Windows logon\n" +
    "        elevated = same, as administrator (via Task Scheduler; shows a UAC prompt)\n" +
    "        --program = start UCR.exe or UCR-Next.exe (the same app; for scripts that look for UCR.exe)\n";

if (args.Length == 0 || args[0] is "help" or "-h" or "--help" or "/?")
{
    Console.WriteLine(Usage);
    return args.Length == 0 ? 2 : 0;
}

string cmd = args[0].ToLowerInvariant();

if (cmd == "launch")
{
    if (CommandPipe.Send("status", 300) is not null)
    {
        Console.WriteLine("UCR-Next is already running.");
        return 0;
    }
    string exe = Autostart.AppExe();
    if (!File.Exists(exe) || !exe.EndsWith("UCR-Next.exe", StringComparison.OrdinalIgnoreCase))
    {
        Console.Error.WriteLine("UCR-Next.exe was not found next to ucrnext.exe.");
        return 1;
    }
    Process.Start(new ProcessStartInfo(exe, string.Join(" ", args.Skip(1))) { UseShellExecute = true });
    for (int i = 0; i < 50; i++)
    {
        Thread.Sleep(200);
        if (CommandPipe.Send("status", 300) is not null) { Console.WriteLine("UCR-Next started."); return 0; }
    }
    Console.Error.WriteLine("UCR-Next was launched but is not answering yet.");
    return 1;
}

if (cmd == "autostart")
{
    string sub = args.Length > 1 ? args[1].ToLowerInvariant() : "status";
    if (sub == "status")
    {
        Console.WriteLine("Autostart: " + Describe(Autostart.Current()));
        return 0;
    }
    Autostart.Mode? mode = sub switch
    {
        "off" => Autostart.Mode.Off,
        "logon" or "on" => Autostart.Mode.Logon,
        "elevated" or "admin" => Autostart.Mode.Elevated,
        _ => null,
    };
    if (mode is null) { Console.Error.WriteLine(Usage); return 2; }
    string? program = null;
    if (args.Length > 2)
    {
        program = args.Length == 4 && args[2] == "--program" ? StartProgram.Parse(args[3]) : null;
        if (program is null) { Console.Error.WriteLine(Usage); return 2; }
    }
    var err = Autostart.Set(mode.Value, program);
    if (err is not null) { Console.Error.WriteLine("error: " + err); return 1; }
    Console.WriteLine("Autostart: " + Describe(Autostart.Current()));
    return 0;
}

if (cmd == "import")
{
    // Send an absolute path (the app's working folder differs), or import offline if it isn't running.
    var rest = args.Skip(1).ToList();
    int pathIdx = rest.FindIndex(a => !a.StartsWith("--"));
    if (pathIdx < 0) { Console.Error.WriteLine("usage: ucrnext import <path\\to\\context.xml> [--per-device]"); return 2; }
    string full = Path.GetFullPath(rest[pathIdx]);
    if (Directory.Exists(full)) full = Path.Combine(full, "context.xml");
    if (!File.Exists(full)) { Console.Error.WriteLine($"error: file not found: {full}"); return 1; }
    rest[pathIdx] = full;
    args = new[] { "import" }.Concat(rest).ToArray();

    if (CommandPipe.Send("status", 300) is null)
    {
        bool perDevice = rest.Contains("--per-device", StringComparer.OrdinalIgnoreCase);
        // Offline there is no running Interception, so per-device means Raw Input.
        var result = new UcrImporter(KeyMapping.ScanToVk, perDevice ? UcrImporter.PerDevice.RawInput : UcrImporter.PerDevice.Any).ImportFile(full);
        var store = new ProfileStore(ProfileStore.DefaultDirectory);
        result.SaveTo(store);
        Console.WriteLine(result.Report);
        Console.WriteLine($"\nSaved {result.Profiles.Count} profile(s) to {store.Directory} (UCR-Next was not running). Imported profiles start disabled.");
        return 0;
    }
}

if (cmd == "api")
{
    // ucrnext api <method> [Name=value ...] [{json}] [@file.json] [-]     (- = JSON from standard input)
    string request;
    try { request = ApiRequest(args.Skip(1).ToList()); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
    {
        Console.Error.WriteLine("error: " + ex.Message);
        return 2;
    }
    var answer = CommandPipe.Send(request);
    if (answer is null)
    {
        Console.Error.WriteLine("UCR-Next is not running. Start it with: ucrnext launch --background");
        return 1;
    }
    Console.WriteLine(answer);
    return JsonNode.Parse(answer)?["ok"]?.GetValue<bool>() == true ? 0 : 1;
}

var reply = CommandPipe.Send(string.Join(" ", args.Select(CommandLine.Quote)), cmd == "import" ? 30000 : 2000);
if (reply is null)
{
    Console.Error.WriteLine("UCR-Next is not running. Start it with: ucrnext launch --background");
    return 1;
}
Console.WriteLine(reply);
return reply.StartsWith("error:", StringComparison.Ordinal) ? 1 : 0;

static string ApiRequest(List<string> args)
{
    if (args.Count == 0) return "api help";
    var all = new JsonObject();
    void AddAll(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject o) throw new ArgumentException("a JSON object is expected");
        foreach (var (key, value) in o) all[key] = value?.DeepClone();
    }
    foreach (var a in args.Skip(1))
    {
        int eq = a.IndexOf('=');
        if (a == "-") AddAll(Console.In.ReadToEnd());
        else if (a.StartsWith('@')) AddAll(File.ReadAllText(a[1..]));
        else if (a.TrimStart().StartsWith('{')) AddAll(a);
        else if (eq > 0) all[a[..eq]] = Value(a[(eq + 1)..]);
        else throw new ArgumentException($"\"{a}\": use Name=value, {{json}}, @file or -");
    }
    return $"api {args[0]} {all.ToJsonString()}";

    // Name=@file: the file's JSON, or its text when it isn't JSON. Name=[..] or {..}: JSON. Anything else: text.
    static JsonNode? Value(string text)
    {
        bool file = text.StartsWith('@');
        if (file) text = File.ReadAllText(text[1..]);
        if (text.TrimStart() is not ['{' or '[', ..]) return text;
        try { return JsonNode.Parse(text); }
        catch (System.Text.Json.JsonException) when (file) { return text; }
    }
}

static string Describe(Autostart.Mode m) => m switch
{
    Autostart.Mode.Logon => $"on — {Autostart.CurrentProgram()} starts hidden at logon (Run key)",
    Autostart.Mode.Elevated => $"on — {Autostart.CurrentProgram()} starts hidden at logon as administrator (Task Scheduler)",
    _ => "off",
};
