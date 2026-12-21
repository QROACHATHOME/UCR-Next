using System.Text.RegularExpressions;

namespace UcrNext.Core;

/// <summary>What a game action is, which decides where it goes on the panel.</summary>
public enum GameActionKind { Stick, Button, Coin, Start, System }

/// <summary>
/// One way to press an action: a single key, or four keys for a stick (up, down, left, right).
/// A key combination such as Alt+Enter has no keys (it can't be one panel button).
/// </summary>
public sealed record GameKeys(int[] Vks, string Text)
{
    public bool IsCombination => Vks.Length == 0;
    public bool IsStick => Vks.Length == 4;
}

/// <summary>One action of the game ("push"), with the keys that do it ("Space or Z").</summary>
public sealed class GameAction
{
    public string Name { get; set; } = "";
    public GameActionKind Kind { get; set; }
    public List<GameKeys> Keys { get; set; } = new();
    /// <summary>The name without notes in brackets: "select (opens the operator menu)" → "select".</summary>
    public string ShortName => System.Text.RegularExpressions.Regex.Replace(Name, @"\s*\([^)]*\)", "").Trim() is { Length: > 0 } n ? n : Name;
    public override string ToString() => string.Join(" or ", Keys.Select(k => k.Text)) + " = " + Name;
}

/// <summary>A line of the readme's controls: "Player 1  Arrow keys = stick, Space or Z = push, 5 = coin".</summary>
public sealed class GameControlGroup
{
    public string Label { get; set; } = "";
    /// <summary>1-4, or 0 when the line doesn't say.</summary>
    public int Player { get; set; }
    /// <summary>Operator menu, test switch, fullscreen, screenshot…: not used by default.</summary>
    public bool IsSystem { get; set; }
    public List<GameAction> Actions { get; set; } = new();
    public string SourceLine { get; set; } = "";
    public string Summary => string.Join(", ", Actions);
}

/// <summary>The controls a game's readme lists, read by <see cref="GameReadmeParser"/>.</summary>
public sealed class GameReadme
{
    public string Title { get; set; } = "";
    /// <summary>"chomp.exe" when the readme names the program to run.</summary>
    public string? Program { get; set; }
    /// <summary>The readme mentions a gamepad / controller / XInput.</summary>
    public bool MentionsGamepad { get; set; }
    public List<GameControlGroup> Groups { get; set; } = new();
    /// <summary>Lines among the controls that couldn't be read.</summary>
    public List<string> NotUnderstood { get; set; } = new();

    /// <summary>Every single key the game uses, in any group (used or not): a panel key on this list must not reach the game unchanged by accident.</summary>
    public HashSet<int> AllKeys() =>
        Groups.SelectMany(g => g.Actions).SelectMany(a => a.Keys).SelectMany(k => k.Vks).ToHashSet();
}

/// <summary>
/// Reads the controls section of a game's readme — lines such as
/// "Player 1   Arrow keys = stick, Space or Z = push, 5 = coin", "Fire: Left Ctrl" or "F2   TEST switch" —
/// without any internet service. Lines it can't read are listed in <see cref="GameReadme.NotUnderstood"/>.
/// </summary>
public static class GameReadmeParser
{
    private static readonly Regex LabelColon = new(@"^(?<label>(?:player|p)\s*\d|\d\s*(?:p|up)|operator|service|system|general|other|misc|debug|cabinet)\s*[:\-–]\s*(?<rest>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex HeadRest = new(@"^(?<head>\S.*?)(?:\t+| {2,})(?<rest>\S.*)$");
    private static readonly Regex LabelWords = new(@"^(?:(?:player|p)\s*\d|\d\s*(?:p|up)\b|player\s+(?:one|two|three|four)|operator|service|system|general|other|misc|debug|cabinet|both players|all players|everyone)\b", RegexOptions.IgnoreCase);
    private static readonly Regex PlayerNumber = new(@"(?:player|\bp)\s*(?<n>[1-4])\b|\b(?<n>[1-4])\s*(?:p|up)\b|player\s+(?<w>one|two|three|four)", RegexOptions.IgnoreCase);
    private static readonly Regex SystemLabel = new(@"operator|service|system|debug|cabinet|test|admin", RegexOptions.IgnoreCase);
    private static readonly Regex SystemAction = new(
        @"\b(test|service|operator|menu|fullscreen|full screen|window(ed)?|screenshot|screen shot|quit|exit|pause|reset|debug|volume|mute|save|load|state|config|configure|setup|settings|fps|record|rewind|fast.?forward|turbo mode|overlay|toggle|select \(|dip|tilt|self.?test|info screen|bookkeeping)\b",
        RegexOptions.IgnoreCase);
    private static readonly Regex StickAction = new(@"\b(stick|joystick|move|movement|moving|walk|run|direction|directions|d-?pad|steer|steering|aim|navigate)\b", RegexOptions.IgnoreCase);
    private static readonly Regex DirectionAction = new(@"^(?:(?:move|aim|walk|go|stick|joystick)\s+)?(?<d>up|down|left|right)$", RegexOptions.IgnoreCase);
    private static readonly Regex CoinAction = new(@"\b(coin|credit|insert)\b", RegexOptions.IgnoreCase);
    private static readonly Regex StartAction = new(@"\bstart\b", RegexOptions.IgnoreCase);
    private static readonly Regex GamepadWords = new(@"\b(gamepad|game pad|controller|joypad|xinput|xbox|dualshock|ds4)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Program = new(@"(?<![\w\\/.-])([\w.-]+\.exe)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Separator = new(@"^\s*([=\-_*#~]{3,}|\s*)$");
    private static readonly Regex Arrows = new(@"^(?:the\s+)?(?:arrow|cursor|direction)(?:\s+keys?)?$|^arrows$", RegexOptions.IgnoreCase);

    private static readonly Dictionary<string, int> Names = BuildNames();

    private static Dictionary<string, int> BuildNames()
    {
        var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (char c = 'A'; c <= 'Z'; c++) d[c.ToString()] = c;
        for (char c = '0'; c <= '9'; c++) d[c.ToString()] = c;
        for (int f = 1; f <= 24; f++) d["F" + f] = 0x6F + f;
        for (int n = 0; n <= 9; n++)
            foreach (var p in new[] { "numpad ", "numpad", "num ", "num", "keypad ", "keypad", "kp ", "kp", "np", "pad " })
                d[p + n] = 0x60 + n;
        void Add(int vk, params string[] names) { foreach (var n in names) d[n] = vk; }
        Add(0x20, "space", "spacebar", "space bar");
        Add(0x0D, "enter", "return", "ret");
        Add(0x1B, "esc", "escape");
        Add(0x09, "tab");
        Add(0x08, "backspace", "back space", "bksp");
        Add(0xA0, "shift", "lshift", "left shift", "l-shift", "l shift", "shift left");
        Add(0xA1, "rshift", "right shift", "r-shift", "r shift", "shift right");
        Add(0xA2, "ctrl", "control", "lctrl", "left ctrl", "left control", "l-ctrl", "l ctrl", "lcontrol", "ctrl left");
        Add(0xA3, "rctrl", "right ctrl", "right control", "r-ctrl", "r ctrl", "rcontrol", "ctrl right");
        Add(0xA4, "alt", "lalt", "left alt", "l-alt", "l alt", "alt left");
        Add(0xA5, "ralt", "right alt", "r-alt", "r alt", "altgr", "alt gr", "alt right");
        Add(0x26, "up", "up arrow", "arrow up", "cursor up", "↑");
        Add(0x28, "down", "down arrow", "arrow down", "cursor down", "↓");
        Add(0x25, "left", "left arrow", "arrow left", "cursor left", "←");
        Add(0x27, "right", "right arrow", "arrow right", "cursor right", "→");
        Add(0x2D, "insert", "ins");
        Add(0x2E, "delete", "del");
        Add(0x24, "home");
        Add(0x23, "end");
        Add(0x21, "page up", "pageup", "pgup", "pg up");
        Add(0x22, "page down", "pagedown", "pgdn", "pg dn", "pgdown");
        Add(0x14, "caps lock", "capslock", "caps");
        Add(0x90, "num lock", "numlock");
        Add(0x91, "scroll lock", "scrolllock", "scrlk");
        Add(0x13, "pause", "break", "pause/break");
        Add(0x2C, "print screen", "printscreen", "prtsc", "prt sc", "print");
        Add(0x5B, "win", "windows", "lwin", "left win");
        Add(0x5D, "menu", "apps", "context menu");
        Add(0x6A, "numpad *", "num *", "keypad *", "numpad multiply");
        Add(0x6B, "numpad +", "num +", "keypad +", "numpad plus");
        Add(0x6D, "numpad -", "num -", "keypad -", "numpad minus");
        Add(0x6E, "numpad .", "num .", "keypad .", "numpad del", "numpad decimal");
        Add(0x6F, "numpad /", "num /", "keypad /", "numpad divide");
        Add(0xBA, ";", "semicolon");
        Add(0xBB, "plus", "equals", "equal");
        Add(0xBC, "comma");
        Add(0xBD, "-", "minus", "dash", "hyphen");
        Add(0xBE, ".", "period", "full stop", "dot");
        Add(0xBF, "/", "slash", "forward slash");
        Add(0xC0, "`", "~", "backtick", "back tick", "grave", "tilde");
        Add(0xDB, "[", "left bracket", "open bracket");
        Add(0xDD, "]", "right bracket", "close bracket");
        Add(0xDC, "\\", "backslash");
        Add(0xDE, "'", "apostrophe", "quote");
        return d;
    }

    /// <summary>The virtual-key code of one key name ("Space", "Z", "Left Ctrl", "F2", "Numpad 4"), or 0.</summary>
    public static int KeyCode(string name)
    {
        var n = name.Trim().Trim('"', '\'', '[', ']', '<', '>', '(', ')', '*', '`').Trim();
        if (n.Length == 0) n = name.Trim(); // a key that is itself punctuation
        if (n.EndsWith(" key", StringComparison.OrdinalIgnoreCase)) n = n[..^4].Trim();
        return Names.TryGetValue(n, out var vk) ? vk : Names.TryGetValue(name.Trim(), out vk) ? vk : 0;
    }

    /// <summary>
    /// Reads the key side of "Space or Z = push": alternatives split by "or", "/", "," and "|".
    /// "Arrow keys", "W A S D", "WASD" and "IJKL" are sticks (up, down, left, right); "Alt+Enter" is a combination.
    /// Null if any part isn't a key.
    /// </summary>
    public static List<GameKeys>? ParseKeys(string text)
    {
        var parts = Regex.Split(text.Trim(), @"\s+or\s+|\s*/\s*(?=\S)|\s*,\s*|\s*\|\s*", RegexOptions.IgnoreCase)
            .Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        // "/" on its own is the slash key, not a separator.
        if (text.Trim() == "/") parts = new List<string> { "/" };
        if (parts.Count == 0) return null;
        var result = new List<GameKeys>();
        foreach (var part in parts)
        {
            var k = ParseOne(part);
            if (k is null) return null;
            result.Add(k);
        }
        return result;
    }

    private static GameKeys? ParseOne(string part)
    {
        var p = part.Trim().Trim('"', '\'');
        if (p.Length == 0) return null;
        if (Arrows.IsMatch(p)) return new GameKeys(new[] { 0x26, 0x28, 0x25, 0x27 }, "Arrow keys");
        int single = KeyCode(p);
        if (single != 0) return new GameKeys(new[] { single }, p);
        if (p.Contains('+') && p.Length > 1)
        {
            var keys = p.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return keys.Length >= 2 && keys.All(x => KeyCode(x) != 0) ? new GameKeys(Array.Empty<int>(), p) : null;
        }
        // "W A S D" / "I J K L": four letters, up-left-down-right as on the keyboard.
        var tokens = p.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 4 && tokens.All(t => t.Length == 1 && char.IsLetterOrDigit(t[0])))
            return Stick(tokens.Select(t => (int)char.ToUpperInvariant(t[0])).ToArray(), p);
        // "WASD" / "IJKL" / "ESDF" written as one word (capitals, so "move" or "fire" aren't read as keys).
        if (p.Length == 4 && p.All(char.IsUpper))
            return Stick(p.Select(c => (int)c).ToArray(), p);
        return null;
    }

    /// <summary>Four keys written up, left, down, right (W A S D) → stored up, down, left, right.</summary>
    private static GameKeys Stick(int[] uldr, string text) => new(new[] { uldr[0], uldr[2], uldr[1], uldr[3] }, text);

    public static GameReadme Parse(string text)
    {
        var r = new GameReadme();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        r.Title = lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !Separator.IsMatch(l)) ?? "";
        int dash = r.Title.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0) r.Title = r.Title[..dash].Trim();
        r.Title = Regex.Replace(r.Title, @"\s+v?\d+(\.\d+)+[a-z]?$", "", RegexOptions.IgnoreCase); // "0.5.12"
        if (r.Title.Length > 60) r.Title = r.Title[..60].Trim();
        r.Program = Program.Match(text) is { Success: true } m ? m.Groups[1].Value : null;
        r.MentionsGamepad = GamepadWords.IsMatch(text);

        int first = -1, last = -1;
        var unread = new List<(int Line, string Text)>();
        for (int i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || Separator.IsMatch(line) || i == 0) continue;
            var g = ParseLine(line);
            if (g is null) { unread.Add((i, line)); continue; }
            r.Groups.Add(g);
            if (first < 0) first = i;
            last = i;
        }
        // Unreadable lines among the controls (not the prose before or after them).
        r.NotUnderstood = unread.Where(u => u.Line > first && u.Line < last).Select(u => u.Text)
            .Where(t => !t.EndsWith(':') && t.Split(' ').Length > 1).ToList();
        return r;
    }

    /// <summary>One line of controls, or null if it has none.</summary>
    public static GameControlGroup? ParseLine(string line)
    {
        string? label = null;
        string body = line;
        List<(string Keys, string Action, bool KeysFirst)>? pairs = null;

        if (LabelColon.Match(line) is { Success: true } lc && lc.Groups["rest"].Value.Contains('='))
        {
            label = lc.Groups["label"].Value; body = lc.Groups["rest"].Value;
        }
        else if (HeadRest.Match(line) is { Success: true } hr)
        {
            var head = hr.Groups["head"].Value.TrimEnd(':').Trim();
            var rest = hr.Groups["rest"].Value;
            if (LabelWords.IsMatch(head)) { label = head; body = rest; }
            else if (!line.Contains('=') && ParseKeys(head) is not null) pairs = new() { (head, rest, true) }; // "F2   TEST switch"
        }

        pairs ??= SplitPairs(body);
        var actions = new List<GameAction>();
        foreach (var (keysText, actionText, keysFirst) in pairs)
        {
            // "key = action" is the usual way round; "action: key" for colons. Try the usual side first.
            var a = actionText; var k = keysText;
            var keys = ParseKeys(k);
            if (keys is null)
            {
                var swapped = ParseKeys(a);
                if (swapped is not null) { keys = swapped; (k, a) = (a, k); }
            }
            if (keys is null) continue;
            var name = Regex.Replace(a.Trim().TrimEnd('.'), @"\s+", " ");
            actions.Add(new GameAction { Name = name, Keys = keys, Kind = Classify(name, keys, label) });
        }
        if (actions.Count == 0) return null;

        var g = new GameControlGroup
        {
            Label = label ?? (pairs.Count == 1 && pairs[0].KeysFirst && !line.Contains('=') ? pairs[0].Keys : "Controls"),
            SourceLine = line,
            Actions = MergeDirections(actions),
        };
        var pm = PlayerNumber.Match(label ?? "");
        if (pm.Success)
            g.Player = pm.Groups["n"].Success ? int.Parse(pm.Groups["n"].Value)
                     : Array.IndexOf(new[] { "one", "two", "three", "four" }, pm.Groups["w"].Value.ToLowerInvariant()) + 1;
        g.IsSystem = (label is not null && SystemLabel.IsMatch(label)) || g.Actions.All(a => a.Kind == GameActionKind.System);
        return g;
    }

    /// <summary>"Arrow keys = stick, Space or Z = push" → pairs; commas inside a key list ("F11, Alt+Enter = …") stay with it.</summary>
    private static List<(string, string, bool)> SplitPairs(string body)
    {
        var segments = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < body.Length; i++)
        {
            char c = body[i];
            if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if ((c == ',' || c == ';') && depth == 0) { segments.Add(body[start..i]); start = i + 1; }
        }
        segments.Add(body[start..]);

        var pairs = new List<(string, string, bool)>();
        string pending = "";
        foreach (var raw in segments)
        {
            var s = pending.Length > 0 ? pending + ", " + raw.Trim() : raw.Trim();
            int eq = s.IndexOf('=');
            if (eq > 0 && eq < s.Length - 1) { pairs.Add((s[..eq].Trim(), s[(eq + 1)..].Trim(), true)); pending = ""; continue; }
            var dashM = Regex.Match(s, @"^(?<a>.+?)\s+[-–—]\s+(?<b>.+)$");
            if (dashM.Success) { pairs.Add((dashM.Groups["a"].Value, dashM.Groups["b"].Value, true)); pending = ""; continue; }
            int colon = s.IndexOf(':');
            if (colon > 0 && colon < s.Length - 1) { pairs.Add((s[(colon + 1)..].Trim(), s[..colon].Trim(), false)); pending = ""; continue; }
            pending = s; // a key list continuing after a comma
        }
        return pairs;
    }

    private static GameActionKind Classify(string action, List<GameKeys> keys, string? label)
    {
        if (keys.Any(k => k.IsCombination)) return GameActionKind.System;
        if (keys.Any(k => k.IsStick) && !SystemAction.IsMatch(action)) return GameActionKind.Stick;
        if (CoinAction.IsMatch(action)) return GameActionKind.Coin;
        if (StartAction.IsMatch(action) && !Regex.IsMatch(action, @"restart", RegexOptions.IgnoreCase)) return GameActionKind.Start;
        if (SystemAction.IsMatch(action)) return GameActionKind.System;
        if (label is not null && SystemLabel.IsMatch(label)) return GameActionKind.System;
        if (keys.Count == 1 && keys[0].IsStick) return GameActionKind.Stick;
        if (StickAction.IsMatch(action) && keys.All(k => k.IsStick)) return GameActionKind.Stick;
        return GameActionKind.Button;
    }

    /// <summary>"W = up, S = down, A = left, D = right" in one line → one stick action.</summary>
    private static List<GameAction> MergeDirections(List<GameAction> actions)
    {
        var dirs = new Dictionary<string, GameAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions)
            if (a.Kind == GameActionKind.Button && a.Keys.Count >= 1 && a.Keys[0].Vks.Length == 1 && DirectionAction.Match(a.Name) is { Success: true } m)
                dirs[m.Groups["d"].Value] = a;
        if (dirs.Count != 4) return actions;
        var order = new[] { "up", "down", "left", "right" };
        var stick = new GameAction
        {
            Name = "stick", Kind = GameActionKind.Stick,
            Keys = { new GameKeys(order.Select(d => dirs[d].Keys[0].Vks[0]).ToArray(), string.Join(" ", order.Select(d => dirs[d].Keys[0].Text))) },
        };
        var result = actions.Where(a => !dirs.Values.Contains(a)).ToList();
        result.Insert(actions.IndexOf(dirs["up"]) is var i && i >= 0 ? Math.Min(i, result.Count) : 0, stick);
        return result;
    }
}

/// <summary>What happens to one panel control (part) in a profile built from a readme.</summary>
public enum ReadmeMapOutcome
{
    /// <summary>The panel already sends what the game wants.</summary>
    Same,
    /// <summary>The panel's key is blocked and the game's key sent instead.</summary>
    Swap,
    /// <summary>A non-keyboard input (e.g. a joystick button) sends the game's key / pad button.</summary>
    Bind,
    /// <summary>The panel's key is one the game uses for something else: blocked.</summary>
    Block,
    /// <summary>Not used by the game; left alone.</summary>
    Free,
    /// <summary>The panel control isn't linked in the Control layout.</summary>
    NotLinked,
}

/// <summary>One part of one panel control in the mapping preview.</summary>
public sealed class ReadmeMapRow
{
    public required PanelControl Control { get; init; }
    public required string Part { get; init; }
    public PanelLink? Link { get; init; }
    /// <summary>The key the panel sends (0 if it isn't a keyboard key).</summary>
    public int PanelVk { get; init; }
    /// <summary>What the game should get (a key or a virtual pad button), or null for nothing.</summary>
    public OutputRef? Output { get; set; }
    /// <summary>"P1 push", "P2 stick up".</summary>
    public string What { get; set; } = "";
    /// <summary>The panel's key is one the game uses (so it can't be left alone).</summary>
    public bool PanelKeyIsGameKey { get; set; }

    public string ControlName => Control.Kind == PanelControlKind.Joystick ? $"{Control.Id} {Part.ToLowerInvariant()}" : Control.Id;

    public ReadmeMapOutcome Outcome =>
        Link is null ? ReadmeMapOutcome.NotLinked
        : Output is { Target: OutputTarget.Keyboard } o && PanelVk != 0 && o.Index == PanelVk ? ReadmeMapOutcome.Same
        : Output is not null && PanelVk != 0 ? ReadmeMapOutcome.Swap
        : Output is not null ? ReadmeMapOutcome.Bind
        : PanelKeyIsGameKey ? ReadmeMapOutcome.Block
        : ReadmeMapOutcome.Free;
}

public enum ReadmeLayout { Keyboard, Xbox }

/// <summary>Maps a game's readme controls onto the arcade panel and builds the profile.</summary>
public static class ReadmeMapper
{
    private static readonly XboxButton[] XboxOrder =
        { XboxButton.A, XboxButton.B, XboxButton.X, XboxButton.Y, XboxButton.LeftShoulder, XboxButton.RightShoulder, XboxButton.LeftThumb, XboxButton.RightThumb };

    /// <summary>The key a panel link sends, if it is a keyboard key (any keyboard, Raw Input or Interception).</summary>
    public static int KeyOf(PanelLink? link) =>
        link?.Input is { Kind: InputKind.Button } i && (i.DeviceId == "keyboard" || i.DeviceId.StartsWith("rawkbd:") || i.DeviceId.StartsWith("ikbd:"))
            && i.Index is > 0 and < 256 ? i.Index : 0;

    private static int ButtonNumber(PanelControl c) =>
        Regex.Match(c.Id, @"B(?:UTTON)?_?(\d+)$", RegexOptions.IgnoreCase) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 1000;

    /// <summary>
    /// The preview: every part of every panel control, with what the game should get.
    /// Sticks go to the player's joystick, buttons in order to the player's buttons (with
    /// <paramref name="spreadAlternatives"/>, "Space or Z" fills two buttons), coins and starts to the
    /// player's coin and start (a shared one to all of them). Panel keys the game uses for something else are blocked.
    /// </summary>
    public static (List<ReadmeMapRow> Rows, List<string> Warnings) Map(GameReadme readme, IEnumerable<GameControlGroup> use, PanelLayout panel,
        ReadmeLayout layout = ReadmeLayout.Keyboard, bool spreadAlternatives = true)
    {
        var groups = use.ToList();
        var gameKeys = readme.AllKeys();
        var warnings = new List<string>();
        var rows = new List<ReadmeMapRow>();
        foreach (var c in panel.Controls)
            foreach (var part in c.Parts)
            {
                var link = c.Link(part);
                int vk = KeyOf(link);
                rows.Add(new ReadmeMapRow { Control = c, Part = part, Link = link, PanelVk = vk, PanelKeyIsGameKey = vk != 0 && gameKeys.Contains(vk) });
            }
        ReadmeMapRow? Row(PanelControl c, string part) => rows.FirstOrDefault(r => r.Control == c && r.Part == part);
        static string P(int player) => player == 0 ? "" : $"P{player} ";

        var actions = groups.SelectMany(g => g.Actions.Select(a => (Player: g.Player, Action: a)))
            .Where(x => x.Action.Kind != GameActionKind.System).ToList();
        int players = Math.Max(1, actions.Select(a => a.Player).DefaultIfEmpty(1).Max());

        for (int p = 1; p <= Math.Max(players, 4); p++)
        {
            var mine = actions.Where(a => a.Player == p || (a.Player == 0 && p == 1)).Select(a => a.Action).ToList();
            if (mine.Count == 0) continue;
            int pad = p - 1;

            // Stick → the player's joystick.
            var stick = mine.FirstOrDefault(a => a.Kind == GameActionKind.Stick && a.Keys.Any(k => k.IsStick));
            var joy = panel.Controls.FirstOrDefault(c => c.Kind == PanelControlKind.Joystick && c.Player == p)
                      ?? (p == 1 ? panel.Controls.FirstOrDefault(c => c.Kind == PanelControlKind.Joystick && c.Player == 0) : null);
            if (stick is not null)
            {
                if (joy is null) warnings.Add($"{P(p)}{stick.ShortName}: your panel has no joystick for player {p}.");
                else
                {
                    var keys = stick.Keys.First(k => k.IsStick).Vks;
                    var dirs = new[] { "Up", "Down", "Left", "Right" };
                    var pads = new[] { XboxButton.DPadUp, XboxButton.DPadDown, XboxButton.DPadLeft, XboxButton.DPadRight };
                    for (int d = 0; d < 4; d++)
                        if (Row(joy, dirs[d]) is { } r)
                        {
                            r.Output = layout == ReadmeLayout.Xbox ? OutputRef.Xbox(pads[d], pad) : OutputRef.Key(keys[d]);
                            r.What = $"{P(p)}{stick.ShortName} {dirs[d].ToLowerInvariant()}";
                        }
                }
            }

            // Buttons in order → the player's buttons.
            var buttons = panel.Controls.Where(c => c.Kind == PanelControlKind.Button && c.Player == p)
                .OrderBy(ButtonNumber).ThenBy(c => c.Y > 0 ? Math.Round(c.Y / 40) : 0).ThenBy(c => c.X).ToList();
            var wanted = new List<(string What, int Vk)>();
            foreach (var a in mine.Where(a => a.Kind == GameActionKind.Button))
            {
                var singles = a.Keys.Where(k => k.Vks.Length == 1).ToList();
                if (singles.Count == 0) continue;
                foreach (var k in spreadAlternatives ? singles : singles.Take(1))
                    wanted.Add((singles.Count > 1 && spreadAlternatives ? $"{P(p)}{a.ShortName} ({k.Text})" : $"{P(p)}{a.ShortName}", k.Vks[0]));
            }
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i >= buttons.Count)
                {
                    warnings.Add($"{wanted[i].What}: player {p} has only {buttons.Count} button(s) on your panel.");
                    continue;
                }
                if (Row(buttons[i], "Press") is { } r)
                {
                    r.Output = layout == ReadmeLayout.Xbox ? (i < XboxOrder.Length ? OutputRef.Xbox(XboxOrder[i], pad) : null) : OutputRef.Key(wanted[i].Vk);
                    r.What = wanted[i].What;
                }
            }

            // Coin and start.
            foreach (var (kind, panelKind, xbox) in new[] { (GameActionKind.Coin, PanelControlKind.Coin, XboxButton.Back), (GameActionKind.Start, PanelControlKind.Start, XboxButton.Start) })
            {
                var a = mine.FirstOrDefault(x => x.Kind == kind && x.Keys.Any(k => k.Vks.Length == 1));
                if (a is null) continue;
                bool shared = actions.Any(x => x.Action == a && x.Player == 0);
                var targets = shared
                    ? panel.Controls.Where(c => c.Kind == panelKind).ToList()
                    : panel.Controls.Where(c => c.Kind == panelKind && c.Player == p).DefaultIfEmpty(
                        panel.Controls.FirstOrDefault(c => c.Kind == panelKind && c.Player == 0)).OfType<PanelControl>().ToList();
                if (targets.Count == 0) { warnings.Add($"{P(p)}{a.ShortName}: your panel has no {(kind == GameActionKind.Coin ? "coin" : "start")} button for player {p}."); continue; }
                int vk = a.Keys.First(k => k.Vks.Length == 1).Vks[0];
                foreach (var t in targets)
                    if (Row(t, "Press") is { } r && r.Output is null)
                    {
                        r.Output = layout == ReadmeLayout.Xbox ? OutputRef.Xbox(xbox, Math.Max(0, (t.Player == 0 ? 1 : t.Player) - 1)) : OutputRef.Key(vk);
                        r.What = (shared && t.Player > 0 ? $"P{t.Player} " : P(p)) + a.ShortName;
                    }
            }
        }

        foreach (var r in rows.Where(r => r.Output is null && r.PanelKeyIsGameKey))
            r.What = "the game uses " + VirtualKeys.Name(r.PanelVk) + " for " + (WhatUses(readme, r.PanelVk) ?? "something else");
        if (!panel.Controls.Any(c => c.Links.Count > 0))
            warnings.Insert(0, "None of your panel's controls are linked yet: open View → Control layout (F2) and use Link all…, so UCR-Next knows which key each control sends.");
        return (rows, warnings);
    }

    /// <summary>
    /// The panel controls the game uses, for LED-Next to light: every control whose part sends the game something
    /// (one entry per joystick), with what it does ("push") as the label.
    /// </summary>
    public static List<LedLight> Lights(IEnumerable<ReadmeMapRow> rows)
    {
        var list = new List<LedLight>();
        foreach (var r in rows)
        {
            if (r.Outcome is not (ReadmeMapOutcome.Same or ReadmeMapOutcome.Swap or ReadmeMapOutcome.Bind)) continue;
            if (list.Any(l => l.Control == r.Control.Id)) continue;
            string kind = r.Control.Kind switch
            {
                PanelControlKind.Joystick or PanelControlKind.AnalogStick => "stick",
                PanelControlKind.Start => "start",
                PanelControlKind.Coin => "coin",
                PanelControlKind.Button => "button",
                _ => r.Control.Kind.ToString().ToLowerInvariant(),
            };
            var label = Regex.Replace(r.What, @"^P\d\s+", "");
            if (kind == "stick") label = Regex.Replace(label, @"\s+(up|down|left|right)$", "", RegexOptions.IgnoreCase);
            int number = kind == "button" ? ButtonNumber(r.Control) : 0;
            list.Add(new LedLight(r.Control.Id, kind, r.Control.Player, number == 1000 ? 0 : number, label));
        }
        return list;
    }

    /// <summary>"P1 push" for a key the readme lists.</summary>
    public static string? WhatUses(GameReadme readme, int vk)
    {
        foreach (var g in readme.Groups)
            foreach (var a in g.Actions)
                if (a.Keys.Any(k => k.Vks.Contains(vk)))
                    return (g.Player > 0 ? $"P{g.Player} " : g.IsSystem && g.Label.Length > 0 && g.Label != "Controls" && GameReadmeParser.ParseKeys(g.Label) is null ? g.Label + " " : "") + a.ShortName;
        return null;
    }

    /// <summary>
    /// The profile: a binding (with Block on) for each swapped or bound control, and the panel keys the
    /// game uses for something else as blocked keys. It waits for the game's program when the readme names one.
    /// </summary>
    public static Profile BuildProfile(GameReadme readme, string name, string? program, IEnumerable<ReadmeMapRow> rows, string? gameName = null)
    {
        var p = new Profile { Name = name.Length > 0 ? name : "New game" };
        if (!string.IsNullOrWhiteSpace(program)) p.Applications.Add(program.Trim());
        var game = string.IsNullOrWhiteSpace(gameName) ? readme.Title : gameName.Trim();
        if (game.Length > 0) p.Games.Add(game);
        foreach (var r in rows)
        {
            switch (r.Outcome)
            {
                case ReadmeMapOutcome.Block:
                    if (!p.BlockedKeys.Contains(r.PanelVk)) p.BlockedKeys.Add(r.PanelVk);
                    break;
                case ReadmeMapOutcome.Swap or ReadmeMapOutcome.Bind:
                    var input = r.Link!.Input;
                    var b = new Binding { Output = r.Output, Block = r.PanelVk != 0 };
                    if (r.PanelVk != 0)
                        // Any keyboard, so the hook can block it (Raw Input can't); Interception blocks its own device.
                        b.Input = input.DeviceId.StartsWith("ikbd:") ? input : new InputRef("keyboard", InputKind.Button, r.PanelVk, "Key " + VirtualKeys.Name(r.PanelVk));
                    else
                    {
                        b.Input = input;
                        if (input.Kind == InputKind.Axis)
                        {
                            b.Settings.Half = r.Link.Sign < 0 ? AxisHalf.Low : AxisHalf.High;
                            b.Settings.ButtonThreshold = 0;
                        }
                    }
                    string target = OutputNames.Short(r.Output!);
                    b.Name = r.What.Length > 0 ? r.What : $"{r.ControlName} → {target}";
                    p.Bindings.Add(b);
                    break;
            }
        }
        p.BlockedKeys.Sort();
        return p;
    }
}
