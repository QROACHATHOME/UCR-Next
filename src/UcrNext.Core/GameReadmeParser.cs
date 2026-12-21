using System.Text.RegularExpressions;

namespace UcrNext.Core;

/// <summary>
/// Reads the controls a game's readme lists — lines such as
/// "Player 1   Arrow keys = stick, Space or Z = push, 5 = coin", "Fire: Left Ctrl", "F2   TEST switch",
/// "Throttle W Brake Z" or "1 for coins", tables with a column per player, and the pad maps of a settings .ini —
/// without any internet service. When the readme has a controls section ("CONTROLS", "Keys", "Controls:"), only
/// that section is read; lists for a gamepad (Xbox, DualShock…) give the pad button of an action, never keys.
/// Lines it can't read are listed in <see cref="GameReadme.NotUnderstood"/>.
/// </summary>
public static class GameReadmeParser
{
    private static readonly Regex LabelColon = new(@"^(?<label>(?:player|p)\s*\d|\d\s*(?:p|up)|operator|service|system|general|other|misc|debug|cabinet|keyboard)\s*[:\-–]\s*(?<rest>.+)$", RegexOptions.IgnoreCase);
    private static readonly Regex HeadRest = new(@"^(?<head>\S.*?)(?: {2,})(?<rest>\S.*)$");
    private static readonly Regex LabelWords = new(@"^(?:(?:player|p)\s*\d|\d\s*(?:p|up)\b|player\s+(?:one|two|three|four)|operator|service|system|general|other|misc|debug|cabinet|keyboard|both players|all players|everyone)\b", RegexOptions.IgnoreCase);
    private static readonly Regex LabelOnly = new(@"^(?:(?:player|p)\s*\d|\d\s*(?:p|up)|player\s+(?:one|two|three|four)|operator|service|system|general|other|misc|debug|cabinet|keyboard)(?:\s+keyboard)?$", RegexOptions.IgnoreCase);
    private static readonly Regex PlayerNumber = new(@"(?:player|\bp)\s*(?<n>[1-4])\b|\b(?<n>[1-4])\s*(?:p|up)\b|player\s+(?<w>one|two|three|four)", RegexOptions.IgnoreCase);
    private static readonly Regex SystemLabel = new(@"operator|service|system|debug|cabinet|test|admin", RegexOptions.IgnoreCase);
    private static readonly Regex OperatorAction = new(@"\b(test|service|operator)\b", RegexOptions.IgnoreCase);
    private static readonly Regex SystemAction = new(
        @"\b(test|service|operator|menu|fullscreen|full screen|window(ed)?|screenshot|screen shot|quit|quits|exit|pause|reset|debug|volume|mute|save|load|state|config|configure|setup|settings|fps|record|rewind|fast.?forward|turbo mode|overlay|toggle|select \(|dip|tilt|self.?test|info screen|bookkeeping|cursor)\b",
        RegexOptions.IgnoreCase);
    private static readonly Regex StickAction = new(@"\b(stick|joystick|move|movement|moving|walk|run|direction|directions|d-?pad|steer|steering|aim|navigate)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Directional = new(@"\b(up\s*/\s*down|directions?|move|movement|stick|joystick|d-?pad)\b", RegexOptions.IgnoreCase);
    private static readonly Regex DirectionAction = new(@"^(?:(?:move|aim|walk|go|stick|joystick|nav)\s*)?(?<d>up|down|left|right)$", RegexOptions.IgnoreCase);
    private static readonly Regex CoinAction = new(@"\b(coins?|credits?|insert)\b", RegexOptions.IgnoreCase);
    private static readonly Regex StartAction = new(@"\bstart\b", RegexOptions.IgnoreCase);
    private static readonly Regex GamepadWords = new(@"\b(gamepad|game pad|controller|joypad|xinput|xbox|dualshock|dualsense|ds4|joytokey)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Separator = new(@"^\s*([=\-_*#~]{3,}|\s*)$");
    private static readonly Regex Arrows = new(@"^(?:the\s+)?(?:arrow|cursor|direction)(?:\s+keys?)?$|^arrows$", RegexOptions.IgnoreCase);

    /// <summary>A heading that starts the controls section.</summary>
    private static readonly Regex ControlsHeading = new(@"^(?:game\s+|keyboard\s+|default\s+)?(?:controls?|keys|key\s*bindings?|key\s*map(?:ping)?s?|button\s*map(?:ping)?s?)\b", RegexOptions.IgnoreCase);
    /// <summary>A sub-heading that stays in the controls section ("Player 2 keyboard", "Xbox pads", "Cabinet").</summary>
    private static readonly Regex ControlsSubheading = new(@"^(?:keyboard|keys|player|p\s*\d|\d\s*p\b|pads?\b|xbox|dual\s*shock|ds4|dualsense|game\s*pads?|controllers?|joysticks?|arcade sticks?|cabinet|operator|changing|usb)", RegexOptions.IgnoreCase);
    /// <summary>The start of a line (or heading) about a gamepad: "Xbox pad", "DualShock 4", "Pads (…)", "XBOX CONTROLER".</summary>
    private static readonly Regex PadHead = new(@"^\(?\s*(?:xbox|dual\s*shock|ds4|dualsense|ps[345]\b|game\s*pads?|pads?\b|controllers?\b|controler|xinput|joypad|changing the pad)", RegexOptions.IgnoreCase);
    /// <summary>A pad note inside a key line: "Xbox: Back", "pad: Start/Options", "DS4/DualSense: R3".</summary>
    private static readonly Regex PadChunk = new(@"^(?:xbox|pad|gamepad|ds4|dualshock|dualsense|ps4|ps5|controller)s?\b[^:]{0,20}:", RegexOptions.IgnoreCase);
    /// <summary>Words naming a part that isn't a keyboard key, dropped from a key list ("Left Ctrl / Space / Left mouse button").</summary>
    private static readonly Regex NotAKey = new(@"\b(mouse|click|trigger|triggers|stick|d-?pad|touch\s*pad|touchpad|touch|pads?|wheel|pedal|gun|button\s+\d)\b|^(?:[LR][123BT]|RB|LB|RT|LT)$", RegexOptions.IgnoreCase);
    /// <summary>Keys that are also ordinary English words: in free text they only count in short lines.</summary>
    private static readonly HashSet<string> WordKeys = new(StringComparer.OrdinalIgnoreCase)
        { "insert", "delete", "home", "end", "return", "enter", "space", "tab", "print", "pause", "break", "escape", "up", "down", "left", "right", "control", "shift", "alt", "caps" };

    private static readonly Dictionary<string, int> Names = BuildNames();
    private static readonly Dictionary<string, XboxButton?> PadNames = BuildPadNames();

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
        Add(0x5D, "apps", "context menu", "menu key");
        Add(0x6A, "numpad *", "num *", "keypad *", "numpad multiply");
        Add(0x6B, "numpad +", "num +", "keypad +", "numpad plus");
        Add(0x6D, "numpad -", "num -", "keypad -", "numpad minus");
        Add(0x6E, "numpad .", "num .", "keypad .", "numpad del", "numpad decimal");
        Add(0x6F, "numpad /", "num /", "keypad /", "numpad divide");
        Add(0xBA, ";", "semicolon");
        Add(0xBB, "plus", "equals", "equal");
        Add(0xBC, ",", "comma");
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

    /// <summary>Xbox and DualShock button names; triggers are known but have no button (null).</summary>
    private static Dictionary<string, XboxButton?> BuildPadNames()
    {
        var d = new Dictionary<string, XboxButton?>(StringComparer.OrdinalIgnoreCase);
        void Add(XboxButton? b, params string[] names) { foreach (var n in names) d[n] = b; }
        Add(XboxButton.A, "a", "cross", "a button");
        Add(XboxButton.B, "b", "circle", "b button");
        Add(XboxButton.X, "x", "square", "x button");
        Add(XboxButton.Y, "y", "triangle", "y button");
        Add(XboxButton.LeftShoulder, "lb", "l1", "left bumper", "left shoulder");
        Add(XboxButton.RightShoulder, "rb", "r1", "right bumper", "right shoulder");
        Add(XboxButton.Back, "back", "view", "share", "select", "create");
        Add(XboxButton.Start, "start", "menu", "options", "start button");
        Add(XboxButton.Guide, "guide", "ps", "home", "ps button");
        Add(XboxButton.LeftThumb, "l3", "ls", "left-stick click", "left stick click");
        Add(XboxButton.RightThumb, "r3", "rs", "right-stick click", "right stick click");
        Add(XboxButton.DPadUp, "dup", "d-pad up", "dpad up");
        Add(XboxButton.DPadDown, "ddown", "d-pad down", "dpad down");
        Add(XboxButton.DPadLeft, "dleft", "d-pad left", "dpad left");
        Add(XboxButton.DPadRight, "dright", "d-pad right", "dpad right");
        Add(null, "lt", "rt", "l2", "r2", "left trigger", "right trigger", "touchpad", "touch pad", "d-pad", "dpad", "left stick", "right stick", "sticks");
        return d;
    }

    /// <summary>The virtual-key code of one key name ("Space", "Z", "Left Ctrl", "F2", "Numpad 4"), or 0.</summary>
    public static int KeyCode(string name)
    {
        var n = name.Trim().Trim('"', '\'', '*', '`').Trim();
        if (n.Length > 2 && (n[0], n[^1]) is ('[', ']') or ('(', ')') or ('<', '>')) n = n[1..^1].Trim(); // "[Z]", "(A)", but not "1)"
        if (n.Length == 0) n = name.Trim(); // a key that is itself punctuation
        if (n.EndsWith(" key", StringComparison.OrdinalIgnoreCase)) n = n[..^4].Trim();
        return Names.TryGetValue(n, out var vk) ? vk : Names.TryGetValue(name.Trim(), out vk) ? vk : 0;
    }

    /// <summary>The pad button of one name ("A", "Cross", "LB", "Back"); null for a trigger, a stick or an unknown name.</summary>
    public static XboxButton? PadButton(string name) =>
        PadNames.TryGetValue(name.Trim().Trim('"', '\'', '`', '.').Trim(), out var b) ? b : null;

    private static bool IsPadName(string name) => PadNames.ContainsKey(name.Trim().Trim('"', '\'', '`', '.').Trim());

    /// <summary>The first pad button in "A or RT", "Back / Share (pressed alone)", "D-pad / LB / RB".</summary>
    private static XboxButton? FirstPadButton(string text)
    {
        foreach (var part in Regex.Split(Regex.Replace(text, @"\([^)]*\)", " "), @"\s+or\s+|\s*/\s*|\s*,\s*", RegexOptions.IgnoreCase))
            if (PadButton(part) is { } b) return b;
        return null;
    }

    /// <summary>
    /// Reads the key side of "Space or Z = push": alternatives split by "or", "and", "/", "," and "|".
    /// "Arrow keys", "W A S D", "WASD" and "IJKL" are sticks (up, down, left, right); "Alt+Enter" is a combination.
    /// Null if any part isn't a key.
    /// </summary>
    public static List<GameKeys>? ParseKeys(string text) => ParseKeys(text, lenient: false);

    /// <param name="lenient">Drop parts that are a mouse button, pad button or stick ("Left Ctrl / Left mouse button"); null only if no key is left.</param>
    private static List<GameKeys>? ParseKeys(string text, bool lenient)
    {
        var t = text.Trim();
        if (t.Length == 1) return ParseOne(t) is { } k1 ? new List<GameKeys> { k1 } : null; // "/", ",", "." on their own
        t = t.TrimEnd('.', ';').Trim();
        if (t.Length == 0) return null;
        t = Regex.Replace(t, @"\b(up|down|left|right)\s+arrows\b", "$1", RegexOptions.IgnoreCase); // "Left / Right arrows"
        if (lenient) t = Regex.Replace(t, @"\s*\([^)]*\)", "").Trim();
        if (t.Length == 0) return null;
        var parts = Regex.Split(t, @"\s+or\s+|\s+and\s+|\s*/\s*(?=\S)|\s*,\s*|\s*\|\s*", RegexOptions.IgnoreCase)
            .Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        if (parts.Count == 0) return null;
        var result = new List<GameKeys>();
        foreach (var part in parts)
        {
            var k = ParseOne(part);
            if (k is null)
            {
                if (lenient && (NotAKey.IsMatch(part) || IsPadName(part))) continue;
                return null;
            }
            result.Add(k);
        }
        return result.Count > 0 ? result : null;
    }

    private static GameKeys? ParseOne(string part)
    {
        var p = part.Trim().Trim('"', '\'', '`');
        if (p.Length == 0) p = part.Trim();
        if (p.Length == 0) return null;
        if (Arrows.IsMatch(p)) return new GameKeys(new[] { 0x26, 0x28, 0x25, 0x27 }, "Arrow keys");
        int single = KeyCode(p);
        if (single != 0) return new GameKeys(new[] { single }, p);
        if (p.Contains('+') && p.Length > 1)
        {
            var keys = p.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return keys.Length >= 2 && keys.All(x => KeyCode(x) != 0) ? new GameKeys(Array.Empty<int>(), p) : null;
        }
        // "W A S D" / "I J K L": four letters; by their place on the keyboard, else written up-left-down-right.
        var tokens = p.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 4 && tokens.All(t => t.Length == 1 && char.IsLetterOrDigit(t[0])))
        {
            var letters = tokens.Select(t => char.ToUpperInvariant(t[0])).ToArray();
            return StickByPlace(letters) is { } byPlace ? new GameKeys(byPlace, p) : Stick(letters.Select(c => (int)c).ToArray(), p);
        }
        // "WASD" / "IJKL" / "ESDF" written as one word: only when the four keys make an inverted T ("TEST" doesn't).
        if (p.Length == 4 && p.All(char.IsUpper) && StickByPlace(p.ToCharArray()) is { } word)
            return new GameKeys(word, p);
        return null;
    }

    /// <summary>Four keys written up, left, down, right (W A S D) → stored up, down, left, right.</summary>
    private static GameKeys Stick(int[] uldr, string text) => new(new[] { uldr[0], uldr[2], uldr[1], uldr[3] }, text);

    /// <summary>Up, down, left, right of four letters that make an inverted T on the keyboard (WASD, IJKL, ESDF, TFGH), in any order.</summary>
    private static int[]? StickByPlace(char[] letters)
    {
        const string top = "QWERTYUIOP", home = "ASDFGHJKL";
        if (letters.Length != 4 || letters.Distinct().Count() != 4) return null;
        foreach (var up in letters)
        {
            int c = top.IndexOf(up);
            if (c < 1 || c > 7) continue;
            var rest = letters.Where(x => x != up).ToList();
            if (rest.Contains(home[c - 1]) && rest.Contains(home[c]) && rest.Contains(home[c + 1]))
                return new int[] { up, home[c], home[c - 1], home[c + 1] };
        }
        return null;
    }

    /// <summary>Keys given for a moving action ("Up/Down/L/R  W / S / A / D", "A and D for steering") as one stick.</summary>
    private static List<GameKeys> AsStick(string name, List<GameKeys> keys)
    {
        if (keys.Any(k => k.Vks.Length != 1)) return keys;
        var vks = keys.Select(k => k.Vks[0]).ToArray();
        var text = string.Join(" ", keys.Select(k => k.Text));
        if (vks.Length == 4 && Directional.IsMatch(name))
        {
            var letters = vks.Select(v => (char)v).ToArray();
            return new() { new GameKeys(StickByPlace(letters) ?? vks, text) }; // else written up, down, left, right
        }
        if (vks.Length == 2 && Regex.IsMatch(name, @"\bsteer", RegexOptions.IgnoreCase))
            return new() { new GameKeys(new[] { 0, 0, vks[0], vks[1] }, text) };
        return keys;
    }

    // ---------------------------------------------------------------- whole readme

    private sealed record Line(int Indent, string Text);

    /// <summary>Reads a readme (or a settings .ini). <paramref name="fileName"/>, when the text was opened from a file, gives the game's name when the text doesn't.</summary>
    public static GameReadme Parse(string text, string? fileName = null)
    {
        var r = new GameReadme();
        var lines = SplitLines(text);
        bool ini = IsIni(fileName, lines);
        r.Title = ChooseTitle(TitleFromText(lines, ini), NameFromFile(fileName));
        r.Program = FindProgram(text);
        r.MentionsGamepad = GamepadWords.IsMatch(text) || Regex.IsMatch(text, @"\bleft stick\b", RegexOptions.IgnoreCase);
        var padNotes = new List<PadNote>();
        if (ini) ParseIni(lines, r);
        else ParseText(lines, r, padNotes);
        AttachPads(r, padNotes);
        if (Regex.IsMatch(text, @"joy\s*to\s*key", RegexOptions.IgnoreCase)) // the keys listed are a pad's
            foreach (var a in r.Groups.SelectMany(g => g.Actions).Where(a => a.Pad is null && a.Keys.Count == 1 && a.Keys[0].Vks.Length == 1))
                a.Pad = a.Keys[0].Vks[0] switch { 'A' => XboxButton.A, 'B' => XboxButton.B, 'X' => XboxButton.X, 'Y' => XboxButton.Y, _ => null };
        return r;
    }

    private static List<Line> SplitLines(string text)
    {
        var raw = text.TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var list = new List<Line>(raw.Length);
        foreach (var l in raw)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var c in l)
                if (c == '\t') sb.Append(' ', 8 - sb.Length % 8);
                else sb.Append(c);
            var s = sb.ToString().TrimEnd();
            list.Add(new Line(s.Length - s.TrimStart().Length, s.Trim()));
        }
        return list;
    }

    // ---------------------------------------------------------------- title and program

    private static readonly Regex TitleDescriptor = new(
        @"^(?:pc|windows|win\d*|standalone|stand-alone|desktop|setup|readme|read me|globalvr|static|portable|\S*\s*(?:version|edition|build|port|patch|layer|recompilation|release|fix)\b).*$",
        RegexOptions.IgnoreCase);

    private static string TitleFromText(List<Line> lines, bool ini)
    {
        foreach (var l in lines)
        {
            var t = l.Text;
            if (ini) { if (!t.StartsWith(';') && !t.StartsWith('#')) break; t = t.TrimStart(';', '#').Trim(); }
            t = t.TrimStart('#').Trim().Trim('=', '-', '*').Trim();
            if (t.Length == 0 || Separator.IsMatch(t)) continue;
            // "How to run it:", "Run "JoyToKey".", "P1 C": no title in the text.
            if (t.EndsWith(':') || Regex.IsMatch(t, @"^(?:run|start|open|double-click|how to)\b", RegexOptions.IgnoreCase) || (t.Split(' ').Length <= 4 && ParseLine(t) is not null)) return "";
            return CleanTitle(t);
        }
        return "";
    }

    private static string CleanTitle(string t)
    {
        t = Regex.Split(t, @" {2,}")[0].Trim();                       // "BASEBALL HEROES 2 (…) - PC version   (C) 2026 HP"
        t = Regex.Replace(t, @"\s*\([^)]*\)", "").Trim();             // "(Konami G27 J A02)"
        while (true)                                                  // " - Windows standalone", " - PC version", " - GlobalVR"
        {
            int dash = t.LastIndexOf(" - ", StringComparison.Ordinal);
            if (dash <= 0 || !TitleDescriptor.IsMatch(t[(dash + 3)..].Trim())) break;
            t = t[..dash].Trim();
        }
        t = Regex.Replace(t, @"\s+v?\d+(\.\d+)+[a-z]?$", "", RegexOptions.IgnoreCase); // "0.5.12", "v1.41"
        if (t.Any(char.IsLetter) && !t.Any(char.IsLower)) // "JETPACK JOYRIDE ARCADE" → "Jetpack Joyride Arcade"
            t = Regex.Replace(t.ToLowerInvariant(), @"(?<![\w'])\p{L}", m => m.Value.ToUpperInvariant());
        if (t.Length > 60) t = t[..60].Trim();
        return t;
    }

    /// <summary>"Hot Wheels 2026 Read-Me-First - Copy.txt" → "Hot Wheels 2026"; "readme.txt" → "".</summary>
    public static string NameFromFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return "";
        var n = Path.GetFileNameWithoutExtension(fileName.Trim());
        n = Regex.Replace(n, @"\s*-\s*copy(\s*\(\d+\))?$|\s*\(\d+\)$", "", RegexOptions.IgnoreCase).Replace('_', ' ');
        n = Regex.Replace(n, @"[\s_\-]*\b(?:read[\s_\-]*me|instructions?|keys|controls|settings|manual|notes|how[\s_\-]*to)\b.*$|[\s_\-]*\bread[\s_\-]*me.*$", "", RegexOptions.IgnoreCase);
        n = Regex.Replace(n.Replace('_', ' '), @"\s+", " ").Trim(' ', '-', '.');
        return Regex.IsMatch(n, @"\p{L}{4,}") ? n : "";
    }

    /// <summary>The readme's own title when it names the same game as the file; else the file's name (added because the readme has none).</summary>
    private static string ChooseTitle(string fromText, string fromFile)
    {
        if (fromFile.Length == 0) return fromText;
        if (fromText.Length == 0) return fromFile;
        static List<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[\p{L}\d]{4,}").Select(m => m.Value).ToList();
        var a = Words(fromText); var b = Words(fromFile);
        return a.Any(x => b.Any(y => x == y || (x.Length >= 5 && y.Length >= 5 && Distance(x, y) <= 1))) ? fromText : fromFile;
    }

    private static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }

    private static readonly Regex Exe = new(@"""(?<q>[^""\r\n\\/]+?\.exe)""|(?<p>[\w.\-\\/:]+\.exe)\b", RegexOptions.IgnoreCase);
    private static readonly Regex NotTheGame = new(@"setup|launch|config|install|keygen|cpl|joytokey|uninst|patch|crack|\bcenter\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// The game's program: one listed as "the game" ("bin\yaq.exe   game"), else the one a fix is "loaded by",
    /// else the first that isn't a setup or launcher, else the first.
    /// </summary>
    private static string? FindProgram(string text)
    {
        var all = Exe.Matches(text).Select(m =>
        {
            var v = m.Groups["q"].Success ? m.Groups["q"].Value : m.Groups["p"].Value;
            var name = v[(Math.Max(v.LastIndexOf('\\'), v.LastIndexOf('/')) + 1)..];
            var after = text[(m.Index + m.Length)..Math.Min(text.Length, m.Index + m.Length + 40)];
            var before = text[Math.Max(0, m.Index - 12)..m.Index];
            return (Name: name, After: after, Before: before);
        }).Where(x => x.Name.Length > 4).ToList();
        if (all.Count == 0) return null;
        return all.FirstOrDefault(x => Regex.IsMatch(x.After, @"^""?\s{2,}(?:the\s+)?game\b", RegexOptions.IgnoreCase)).Name
            ?? all.FirstOrDefault(x => Regex.IsMatch(x.Before, @"loaded by\s*$", RegexOptions.IgnoreCase)).Name
            ?? all.FirstOrDefault(x => !NotTheGame.IsMatch(x.Name) && !Regex.IsMatch(x.After, @"^\s*\(?(?:setup|launcher|settings)", RegexOptions.IgnoreCase)).Name
            ?? all[0].Name;
    }

    // ---------------------------------------------------------------- text readmes

    private sealed record PadNote(int Player, string Name, XboxButton Button);

    private sealed class Table
    {
        public required List<(int Start, string Header, int Player, bool Pad)> Columns;
        public readonly Dictionary<int, GameControlGroup> Groups = new();
        public readonly List<(GameAction? Action, int Count, string Name, XboxButton[] Pads)> Rows = new();
        public int ActionEnd => Columns[0].Start - 2;
    }

    private static readonly Regex TableHeaderCell = new(@"^(?:keyboard|keys|player\s*\d|p\d|pad|gamepad|xbox|dual\s*shock|ds4|dualsense|controller|joystick)\b", RegexOptions.IgnoreCase);

    private static void ParseText(List<Line> lines, GameReadme r, List<PadNote> padNotes)
    {
        int n = lines.Count;
        var clean = lines.Select(l => CleanLine(l.Text)).ToArray();

        // Headings: major (underlined, # markdown, ALL CAPS) and minor ("Controls:", a short line over indented ones).
        var level = new int[n];
        for (int i = 0; i < n; i++)
        {
            var t = clean[i];
            if (t.Length == 0 || Separator.IsMatch(lines[i].Text)) continue;
            bool underlined = i + 1 < n && Regex.IsMatch(lines[i + 1].Text, @"^[=\-]{3,}$");
            if (lines[i].Text.StartsWith('#') || underlined) { level[i] = 2; continue; }
            if (lines[i].Indent > 0 || t.Contains('=')) continue;
            var outside = Regex.Replace(t, @"\([^)]*\)", "");
            int words = outside.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            if (words > 6) continue;
            int letters = outside.Count(char.IsLetter);
            var firstWord = outside.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            bool caps = letters >= 3 && !outside.Any(char.IsLower) && Regex.IsMatch(outside, @"\p{Lu}{4,}") && !IsPadName(firstWord);
            bool nextIndented = i + 1 < n && lines[i + 1].Text.Length > 0 && lines[i + 1].Indent > 0;
            if (!caps && !t.EndsWith(':') && !(nextIndented && !t.EndsWith('.'))) continue;
            if (!PadHead.IsMatch(t) && ParseLine(t) is not null) continue;
            level[i] = caps ? 2 : 1;
        }

        // The controls section(s); the whole text when there is none.
        var inside = new bool[n];
        bool any = Enumerable.Range(0, n).Any(i => level[i] > 0 && ControlsHeading.IsMatch(HeadingText(clean[i])));
        if (Enumerable.Range(0, n).Any(i => level[i] == 2 && ControlsHeading.IsMatch(HeadingText(clean[i]))))
            for (int i = 0; i < n; i++) if (level[i] == 1 && ControlsHeading.IsMatch(HeadingText(clean[i]))) level[i] = 0;
        bool on = !any; int onLevel = 0;
        for (int i = 0; i < n; i++)
        {
            if (level[i] > 0 && any)
            {
                if (ControlsHeading.IsMatch(HeadingText(clean[i]))) { on = true; onLevel = level[i]; }
                else if (on && (level[i] == 2 || (onLevel == 1 && !ControlsSubheading.IsMatch(HeadingText(clean[i]))))) on = false;
            }
            inside[i] = on;
        }

        string? ctxLabel = null; int ctxPlayer = 0; bool ctxPad = false, ctxSystem = false;
        GameControlGroup? ctxGroup = null;
        Line? padLine = null; int padPlayer = 0;
        Table? table = null;
        GameAction? lastAction = null; int lastActionCount = 0;
        var stack = new List<(int Indent, bool System)>();
        int first = -1, last = -1;
        var unread = new List<(int Line, string Text)>();

        for (int i = 0; i < n; i++)
        {
            var L = lines[i];
            if (!inside[i]) { table = null; padLine = null; continue; }
            if (L.Text.Length == 0 || Separator.IsMatch(L.Text)) { table = null; padLine = null; continue; }
            var t = clean[i];

            if (level[i] > 0)
            {
                var h = HeadingText(t);
                bool controls = ControlsHeading.IsMatch(h) && !PadHead.IsMatch(h);
                ctxLabel = !controls && ControlsSubheading.IsMatch(h) ? h : null;
                ctxPlayer = PlayerOf(h);
                ctxPad = !controls && PadHead.IsMatch(h);
                ctxSystem = !controls && Regex.IsMatch(h, @"\b(operator|test|service|debug)\b", RegexOptions.IgnoreCase);
                ctxGroup = null; table = null; padLine = null; stack.Clear();
                continue;
            }
            if (ctxPad) { ReadPadLine(t, ctxPlayer, padNotes, null); continue; }
            if (padLine is not null)
            {
                if (L.Indent > padLine.Indent || t.StartsWith('(')) { ReadPadLine(t, padPlayer, padNotes, null); continue; }
                padLine = null;
            }

            if (table is not null)
            {
                if (ReadTableRow(table, L, padNotes)) { if (first < 0) first = i; last = i; continue; }
                table = null;
            }
            if (TableHeader(L) is { } header)
            {
                table = header;
                foreach (var c in header.Columns.Where(c => !c.Pad))
                {
                    var g = new GameControlGroup { Label = c.Header, Player = c.Player > 0 ? c.Player : ctxPlayer, SourceLine = L.Text };
                    header.Groups[c.Start] = g;
                    r.Groups.Add(g);
                }
                continue;
            }
            if (PadHead.IsMatch(t))
            {
                padLine = L; padPlayer = ctxPad ? ctxPlayer : 0;
                var body = Regex.Replace(t, @"^\(?[^:(]*?(?:\([^)]*\))?\s*(?::| {2,})", "");
                ReadPadLine(body, padPlayer, padNotes, lastActionCount == 1 ? lastAction : null);
                continue;
            }

            // A line that ends with a comma goes on in the more indented lines below it.
            var text = t;
            while (i + 1 < n && inside[i + 1] && level[i + 1] == 0 && lines[i + 1].Text.Length > 0
                   && ((text.EndsWith(',') && lines[i + 1].Indent > L.Indent) || (clean[i + 1].StartsWith('(') && lines[i + 1].Indent >= L.Indent && !text.EndsWith('.'))))
                text += " " + clean[++i];

            while (stack.Count > 0 && stack[^1].Indent >= L.Indent) stack.RemoveAt(stack.Count - 1);
            bool inherited = stack.Any(s => s.System);

            var g2 = ParseLine(text);
            if (g2 is null)
            {
                bool menuLabel = text.Split(' ').Length <= 4 && Regex.IsMatch(text, @"\b(menu|operator|test|service)\b", RegexOptions.IgnoreCase);
                stack.Add((L.Indent, inherited || menuLabel));
                unread.Add((i, text));
                continue;
            }
            if (inherited || ctxSystem)
            {
                foreach (var a in g2.Actions) a.Kind = GameActionKind.System;
                g2.IsSystem = true;
            }
            stack.Add((L.Indent, g2.IsSystem));
            if (g2.Player == 0) g2.Player = ctxPlayer;
            lastAction = g2.Actions.Count > 0 ? g2.Actions[^1] : null; lastActionCount = g2.Actions.Count;
            if (first < 0) first = i;
            last = i;

            if (ctxLabel is not null && !g2.HasOwnLabel)
            {
                if (ctxGroup is null)
                {
                    ctxGroup = new GameControlGroup { Label = ctxLabel, Player = ctxPlayer, SourceLine = text };
                    r.Groups.Add(ctxGroup);
                }
                else ctxGroup.SourceLine += "\n" + text;
                ctxGroup.Actions.AddRange(g2.Actions);
                ctxGroup.IsSystem = ctxGroup.Actions.All(a => a.Kind == GameActionKind.System);
            }
            else r.Groups.Add(g2);
        }

        r.Groups.RemoveAll(g => g.Actions.Count == 0);
        foreach (var g in r.Groups) g.Actions = MergeDirections(g.Actions);
        // Unreadable lines among the controls (not the prose before or after them).
        r.NotUnderstood = unread.Where(u => u.Line > first && u.Line < last).Select(u => u.Text)
            .Where(t => !t.EndsWith(':') && t.Split(' ').Length > 1).ToList();
    }

    private static string HeadingText(string t) => t.TrimStart('#').Trim().TrimEnd(':', '.').Trim();

    private static int PlayerOf(string text)
    {
        var pm = PlayerNumber.Match(text);
        if (!pm.Success) return 0;
        return pm.Groups["n"].Success ? int.Parse(pm.Groups["n"].Value)
            : Array.IndexOf(new[] { "one", "two", "three", "four" }, pm.Groups["w"].Value.ToLowerInvariant()) + 1;
    }

    /// <summary>Markdown and list marks off: "- `A` / `D`: move" → "A / D: move".</summary>
    private static string CleanLine(string t)
    {
        t = Regex.Replace(t, @"^(?:[-*•+]|\d{1,2}[.)])\s+(?=\S)", "");
        t = t.Replace("`", "").Replace("**", "");
        return t.Trim();
    }

    /// <summary>"   Player 1        Player 2" or "   Keyboard P1  Keyboard P2  Xbox pad  DualShock 4": the columns of a key table.</summary>
    private static Table? TableHeader(Line l)
    {
        if (l.Indent < 6) return null;
        var cells = Chunks(l.Text, l.Indent);
        if (cells.Count < 2 || !cells.All(c => TableHeaderCell.IsMatch(c.Text))) return null;
        var cols = cells.Select(c => (c.Start, c.Text, PlayerOf(c.Text),
            Regex.IsMatch(c.Text, @"\b(pad|gamepad|xbox|dual\s*shock|ds4|dualsense|controller|joystick)\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(c.Text, @"^keyboard", RegexOptions.IgnoreCase))).ToList();
        if (cols.All(c => c.Item4)) return null;
        return new Table { Columns = cols };
    }

    /// <summary>One row of a key table: "  Shoot (A)      Z               J", or a row going on below ("                Q E      LB RB").</summary>
    private static bool ReadTableRow(Table table, Line l, List<PadNote> padNotes)
    {
        var chunks = Chunks(l.Text, l.Indent);
        string? name = null;
        if (chunks[0].Start < table.ActionEnd) { name = chunks[0].Text; chunks.RemoveAt(0); }
        if (chunks.Count == 0) return false; // prose under the table
        var cells = new Dictionary<int, string>();
        foreach (var c in chunks)
        {
            var col = table.Columns.LastOrDefault(x => x.Start <= c.Start + 2);
            if (col.Header is null) col = table.Columns[0];
            cells[col.Start] = cells.TryGetValue(col.Start, out var prev) ? prev + " " + c.Text : c.Text;
        }
        var padCol = table.Columns.FirstOrDefault(c => c.Pad);
        var padCell = padCol.Header is not null && cells.TryGetValue(padCol.Start, out var pc) ? pc : null;
        // "A B X Y / Cross Circle Square Triangle": one pad button per key of a list.
        var padList = padCell is null ? Array.Empty<XboxButton>()
            : Regex.Split(padCell, @"\s*/\s*")[0].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(PadButton).OfType<XboxButton>().ToArray();

        bool continued = name is null;
        if (continued && table.Rows.Count == 0) return true;
        var rowName = name ?? table.Rows[^1].Name;
        foreach (var col in table.Columns.Where(c => !c.Pad))
        {
            if (!cells.TryGetValue(col.Start, out var cell) || cell.Trim() == "-") continue;
            var group = table.Groups[col.Start];
            var keys = ParseKeys(cell, lenient: true);
            List<GameKeys>? separate = null;
            if (keys is null)
            {
                // "Enter Backspace C F": several buttons in one cell.
                var tokens = cell.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length > 1 && tokens.All(x => KeyCode(x) != 0)) separate = tokens.Select(x => new GameKeys(new[] { KeyCode(x) }, x)).ToList();
                else continue;
            }
            else if (keys.Count > 1 && keys.All(k => k.Vks.Length == 1) && padList.Length == keys.Count && !cell.Contains('/') && !Regex.IsMatch(cell, @"\bor\b"))
                separate = keys;

            if (separate is not null)
            {
                // Each key its own action: "button A", "button B"… (named after the pad buttons when they match up), numbered on.
                var baseName = Regex.Replace(rowName.Trim(), @"s$", "");
                int start = group.Actions.Count(a => a.Name.StartsWith(baseName + " ", StringComparison.OrdinalIgnoreCase));
                for (int k = 0; k < separate.Count; k++)
                {
                    var pad = padList.Length == separate.Count ? padList[k] : (XboxButton?)null;
                    var a = new GameAction { Name = pad is { } p ? $"{baseName} {PadLabel(p)}" : $"{baseName} {start + k + 1}", Keys = { separate[k] }, Pad = pad };
                    a.Kind = Classify(a.Name, a.Keys, group.Label);
                    group.Actions.Add(a);
                }
                continue;
            }
            if (continued)
            {
                var prev = group.Actions.LastOrDefault(a => a.Name.Equals(rowName, StringComparison.OrdinalIgnoreCase));
                if (prev is not null) prev.Keys.AddRange(keys!.Where(k => !prev.Keys.Any(p => p.Vks.SequenceEqual(k.Vks))));
                continue;
            }
            var action = new GameAction { Name = rowName, Keys = AsStick(rowName, keys!), Pad = padCell is null || padCell.Contains('+') ? null : padList.Length > 0 ? padList[0] : FirstPadButton(padCell) };
            action.Kind = Classify(rowName, action.Keys, group.Label);
            group.Actions.Add(action);
        }
        if (name is not null) table.Rows.Add((null, 0, name, padList));
        return true;
    }

    private static string PadLabel(XboxButton b) => b switch
    {
        XboxButton.LeftShoulder => "LB", XboxButton.RightShoulder => "RB", XboxButton.LeftThumb => "L3", XboxButton.RightThumb => "R3",
        _ => b.ToString(),
    };

    /// <summary>A pad list ("A / RT = touch, Back = coin", "Shoot  A", "A DECIDE, Back coin"): the pad button of each named action.</summary>
    private static void ReadPadLine(string text, int player, List<PadNote> notes, GameAction? lineAction)
    {
        var t = Regex.Replace(text, @"\([^)]*\)", " ").Trim();
        if (t.Length == 0) return;
        foreach (var seg0 in Regex.Split(t, @"\s*[,;]\s*"))
        {
            var seg = seg0.Trim().TrimEnd('.');
            if (seg.Length == 0) continue;
            string left, right;
            int eq = seg.IndexOf('=');
            if (eq > 0) { left = seg[..eq].Trim(); right = seg[(eq + 1)..].Trim(); }
            else if (Regex.Match(seg, @"^(?<a>\S.*?) {2,}(?<b>\S.*)$") is { Success: true } two) { left = two.Groups["a"].Value; right = two.Groups["b"].Value; }
            else if (Regex.Match(seg, @"^(?<a>\S+(?:\s*(?:/|\bor\b)\s*\S+)*)\s+(?<b>.+)$", RegexOptions.IgnoreCase) is { Success: true } sp && FirstPadButton(sp.Groups["a"].Value) is not null) { left = sp.Groups["a"].Value; right = sp.Groups["b"].Value; }
            else if (Regex.Match(seg, @"^(?<a>.+?)\s+(?<b>\S+)$") is { Success: true } sp2 && PadButton(sp2.Groups["b"].Value) is not null) { left = sp2.Groups["b"].Value; right = sp2.Groups["a"].Value; }
            else { if (lineAction is not null && FirstPadButton(seg) is { } only) { lineAction.Pad ??= only; lineAction = null; } continue; }
            var pad = FirstPadButton(left);
            var name = right;
            if (pad is null && FirstPadButton(right) is { } rb && !IsPadName(left)) { pad = rb; name = left; }
            if (pad is null || name.Length == 0 || IsPadName(name)) continue;
            notes.Add(new PadNote(player, Norm(name), pad.Value));
        }
    }

    private static string Norm(string name) =>
        Regex.Replace(Regex.Replace(name.ToLowerInvariant(), @"\([^)]*\)|:.*$", " "), @"[^\p{L}\d]+", " ").Trim();

    /// <summary>The pad buttons a pad list gives go to the actions of the same name ("Shoot  A" → "Shoot (A)  Z").</summary>
    private static void AttachPads(GameReadme r, List<PadNote> notes)
    {
        foreach (var note in notes)
            foreach (var g in r.Groups.Where(g => note.Player == 0 || g.Player == 0 || g.Player == note.Player))
                foreach (var a in g.Actions.Where(a => a.Pad is null))
                {
                    var n = Norm(a.Name);
                    if (n == note.Name || n.EndsWith(" " + note.Name) || note.Name.EndsWith(" " + n)) a.Pad = note.Button;
                }
    }

    /// <summary>Text pieces of a line split by two or more spaces, with where each starts.</summary>
    private static List<(int Start, string Text)> Chunks(string text, int indent = 0)
    {
        var list = new List<(int, string)>();
        foreach (Match m in Regex.Matches(text, @"\S+(?: \S+)*"))
            list.Add((indent + m.Index, m.Value));
        return list;
    }

    // ---------------------------------------------------------------- settings .ini

    private static readonly Regex IniControls = new(@"controller|frontend|keys|keyboard|input|controls?|pad|gamepad|buttons|joystick|mapping", RegexOptions.IgnoreCase);
    private static readonly Regex IniPadSection = new(@"controller|frontend|pad|gamepad|joystick|buttons", RegexOptions.IgnoreCase);

    private static bool IsIni(string? fileName, List<Line> lines)
    {
        if (fileName is not null && Regex.IsMatch(fileName, @"\.(ini|cfg)$", RegexOptions.IgnoreCase)) return true;
        var real = lines.Where(l => l.Text.Length > 0 && !l.Text.StartsWith(';') && !l.Text.StartsWith('#')).ToList();
        return real.Count > 0 && real[0].Text.StartsWith('[') && real[0].Text.EndsWith(']')
            && real.Count(l => l.Text.StartsWith('[') && l.Text.EndsWith(']') || Regex.IsMatch(l.Text, @"^[\w .]+=")) >= real.Count * 0.8;
    }

    /// <summary>
    /// The controls sections of a settings .ini: "[Controller] Cross = ebrake, confirm", "[Frontend] 1 = select",
    /// "[Keys] Quit=27" (virtual-key codes), and commented keys ("; select - 'S'  confirm").
    /// </summary>
    private static void ParseIni(List<Line> lines, GameReadme r)
    {
        GameControlGroup? g = null; string section = ""; bool controls = false;
        void Add(string action, GameKeys? key, XboxButton? pad)
        {
            action = action.Trim();
            if (action.Length == 0 || action.Equals("none", StringComparison.OrdinalIgnoreCase)) return;
            if (g is null) { g = new GameControlGroup { Label = section, SourceLine = "[" + section + "]" }; r.Groups.Add(g); }
            var a = g.Actions.FirstOrDefault(x => x.Name.Equals(action, StringComparison.OrdinalIgnoreCase));
            if (a is null) g.Actions.Add(a = new GameAction { Name = action });
            if (key is not null && !a.Keys.Any(k => k.Vks.SequenceEqual(key.Vks))) a.Keys.Add(key);
            a.Pad ??= pad;
        }
        foreach (var l in lines)
        {
            var t = l.Text;
            if (t.StartsWith('[') && t.EndsWith(']')) { section = t[1..^1].Trim(); controls = IniControls.IsMatch(section); g = null; continue; }
            if (!controls || t.Length == 0) continue;
            if (t.StartsWith(';') || t.StartsWith('#'))
            {
                if (Regex.Match(t.TrimStart(';', '#').Trim(), @"^(?<act>[a-z][\w]*)\s+-\s+'(?<key>[^']+)'", RegexOptions.IgnoreCase) is { Success: true } cm && ParseOne(cm.Groups["key"].Value) is { } ck)
                    Add(cm.Groups["act"].Value, ck, null);
                continue;
            }
            int eq = t.IndexOf('=');
            if (eq <= 0) continue;
            var left = t[..eq].Trim();
            var right = Regex.Replace(t[(eq + 1)..], @"\s;.*$", "").Trim();
            bool padSection = IniPadSection.IsMatch(section);
            if (int.TryParse(right, out var vk) && !padSection)
            {
                if (vk is > 0 and < 256) Add(left, new GameKeys(new[] { vk }, VirtualKeys.Name(vk)), null);
                continue;
            }
            if (IsPadName(left) && (padSection || KeyCode(left) == 0))
            {
                if (PadButton(left) is { } pb) foreach (var act in right.Split(',')) Add(act, null, pb);
                continue;
            }
            if (ParseOne(left) is { } key)
                foreach (var act in right.Split(',')) Add(act, key, null);
        }
        foreach (var grp in r.Groups)
        {
            foreach (var a in grp.Actions) a.Kind = Classify(a.Name, a.Keys, null);
            grp.Actions = MergeDirections(grp.Actions);
            grp.IsSystem = grp.Actions.All(a => a.Kind == GameActionKind.System);
        }
        r.Groups.RemoveAll(x => x.Actions.Count == 0);
    }

    // ---------------------------------------------------------------- one line

    /// <summary>One line of controls, or null if it has none.</summary>
    public static GameControlGroup? ParseLine(string line)
    {
        var t = CleanLine(line);
        if (t.Length == 0) return null;
        string? label = null;
        string body = t;
        List<Pair>? pairs = null;
        bool keysLabel = false;

        if (LabelColon.Match(t) is { Success: true } lc && lc.Groups["rest"].Value.Contains('='))
        {
            label = lc.Groups["label"].Value; body = lc.Groups["rest"].Value;
        }
        else if (HeadRest.Match(t) is { Success: true } hr && LabelWords.IsMatch(hr.Groups["head"].Value.TrimEnd(':').Trim())
                 && (DepthIndex(hr.Groups["rest"].Value, '=') >= 0 || LabelOnly.IsMatch(hr.Groups["head"].Value.TrimEnd(':').Trim())))
        {
            label = hr.Groups["head"].Value.TrimEnd(':').Trim(); body = hr.Groups["rest"].Value;
            if (Regex.Matches(body, "=").Count > 1 && !body.Contains(',')) body = Regex.Replace(body, @" {2,}", ", "); // "Test = F2    Service = F1"
        }
        else if (Regex.Match(t, @"^(?<l>(?:player|p)\s*[1-4])\s+(?<rest>\S.*)$", RegexOptions.IgnoreCase) is { Success: true } pl)
        {
            label = pl.Groups["l"].Value; body = pl.Groups["rest"].Value; // "P1 JUMP UP KEY", "P2 V"
        }
        else
        {
            var chunks = Chunks(t);
            if (chunks.Count >= 2)
            {
                (pairs, var chunkLabel) = ChunkPairs(chunks);
                if (chunkLabel is not null) { label = chunkLabel; body = string.Join(", ", chunks.Skip(1).Select(c => c.Text)); pairs = null; }
                else if (pairs is { Count: 1 } && pairs[0].KeysFirst && !t.Contains('=')) keysLabel = true;
            }
        }

        pairs ??= SplitPairs(body);
        if (pairs.Count == 0 && label is not null && ParseKeys(body, lenient: true) is { } onlyKeys)
            pairs.Add(new Pair(body, "button", true)); // "P1 C"
        var actions = new List<GameAction>();
        foreach (var p in pairs)
        {
            // "key = action" is the usual way round; "action: key" for colons. Try the usual side first.
            var a = p.Action; var k = p.Keys;
            var keys = ParseKeys(k, lenient: true);
            if (keys is null)
            {
                var swapped = ParseKeys(a, lenient: true);
                if (swapped is not null) { keys = swapped; (k, a) = (a, k); }
            }
            var name = Regex.Replace(Regex.Replace(a.Trim().TrimEnd('.', ',', ':'), @"\s+", " "), @"^(?:except|and|or|then|but)\s+", "", RegexOptions.IgnoreCase).Trim('"');
            if (keys is null)
            {
                // "Menu = Start": a pad button, no key.
                XboxButton? pb = null; string padName = "";
                if (PadButton(a) is { } pa && !IsPadName(k)) (pb, padName) = (pa, k);
                else if (PadButton(k) is { } pk && !IsPadName(a)) (pb, padName) = (pk, a);
                else if (PadButton(a) is { } pa2 && PadButton(k) is not null) (pb, padName) = (pa2, k); // "Menu = Start"
                padName = Regex.Replace(padName.Trim().TrimEnd('.', ',', ':'), @"\s+", " ");
                if (p.Pad is null && pb is not null && padName.Length > 0)
                    actions.Add(new GameAction { Name = padName, Pad = pb, Kind = Classify(padName, new(), label) });
                continue;
            }
            if (name.Length == 0) continue;
            foreach (var (n2, k2) in SplitByName(name, keys))
                actions.Add(new GameAction { Name = n2, Keys = AsStick(n2, k2), Pad = p.Pad, Kind = Classify(n2, AsStick(n2, k2), label) });
        }
        if (actions.Count == 0) return null;

        var g = new GameControlGroup
        {
            Label = label ?? (keysLabel ? pairs[0].Keys : "Controls"),
            HasOwnLabel = label is not null,
            SourceLine = line.Trim(),
            Actions = MergeDirections(actions),
        };
        g.Player = PlayerOf(label ?? "");
        g.IsSystem = (label is not null && SystemLabel.IsMatch(label)) || g.Actions.All(a => a.Kind == GameActionKind.System);
        return g;
    }

    private sealed record Pair(string Keys, string Action, bool KeysFirst, XboxButton? Pad = null);

    /// <summary>"Gas / Brake" with "Up / Down", "move the selection left / right" with "A / D": one action per key.</summary>
    private static IEnumerable<(string Name, List<GameKeys> Keys)> SplitByName(string name, List<GameKeys> keys)
    {
        if (keys.Count >= 2 && keys.All(k => k.Vks.Length == 1) && !Regex.IsMatch(name, @"\bsteer", RegexOptions.IgnoreCase))
        {
            var parts = Regex.Split(name, @"\s*/\s*").Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == keys.Count && !(keys.Count == 4 && Directional.IsMatch(name)))
            {
                // "move the selection left / right" → "move the selection left", "move the selection right".
                var head = parts[0].Contains(' ') && parts.Skip(1).All(p => !p.Contains(' ')) ? parts[0][..parts[0].LastIndexOf(' ')] + " " : "";
                return parts.Select((p, i) => (i == 0 ? p : head + p, new List<GameKeys> { keys[i] }));
            }
        }
        return new[] { (name, keys) };
    }

    /// <summary>
    /// A line in columns: "5   coin", "Steer   Left / Right arrows   Gas / Brake   Up / Down arrows",
    /// "X  S   controller buttons 1 and 2", "Coin   5   Xbox: Back". Returns a label instead when the rest is "key = action" pairs
    /// ("Operator menu   Test = F2   Service = F1").
    /// </summary>
    private static (List<Pair>? Pairs, string? Label) ChunkPairs(List<(int Start, string Text)> chunks)
    {
        XboxButton? pad = null;
        var list = new List<string>();
        foreach (var c in chunks)
        {
            if (PadChunk.IsMatch(c.Text)) { pad ??= FirstPadButton(c.Text[(c.Text.IndexOf(':') + 1)..]); continue; }
            list.Add(c.Text);
        }
        if (list.Count == 0) return (null, null);
        if (list.Any(c => DepthIndex(c, '=') > 0))
            return list.Count >= 2 && DepthIndex(list[0], '=') < 0 && ParseKeys(list[0], lenient: true) is null ? (null, list[0]) : (null, null);
        if (list.Count < 2) return (null, null);
        static string Bare(string c) => c.Length > 1 ? c.TrimEnd(',').Trim() : c; // "gesture A," but "," the key
        var keys = list.Select(c => ParseKeys(Bare(c), lenient: true)).ToList();
        if (keys.All(k => k is null)) return (null, null);

        var pairs = new List<Pair>();
        int i = 0;
        bool keysFirst = keys[0] is not null;
        while (i < list.Count)
        {
            var keyRun = new List<string>(); var textRun = new List<string>();
            if (keysFirst)
            {
                while (i < list.Count && keys[i] is not null) keyRun.Add(Bare(list[i++]));
                while (i < list.Count && keys[i] is null) textRun.Add(list[i++]);
            }
            else
            {
                while (i < list.Count && keys[i] is null) textRun.Add(list[i++]);
                while (i < list.Count && keys[i] is not null) keyRun.Add(Bare(list[i++]));
            }
            if (keyRun.Count == 0 || textRun.Count == 0) break;
            var desc = string.Join(" ", textRun).TrimEnd(',').Trim();
            if (keyRun.Count > 1 && SplitList(desc, keyRun.Count) is { } names)
                for (int k = 0; k < keyRun.Count; k++) pairs.Add(new Pair(keyRun[k], names[k], keysFirst));
            else pairs.Add(new Pair(string.Join(" / ", keyRun), desc, keysFirst));
        }
        if (pairs.Count > 0 && pad is not null) pairs[^1] = pairs[^1] with { Pad = pad };
        return (pairs.Count > 0 ? pairs : null, null);
    }

    /// <summary>"controller buttons 1 and 2" for 2 keys → "controller button 1", "controller button 2"; "gestures B, C, D" for 3.</summary>
    private static List<string>? SplitList(string desc, int count)
    {
        var m = Regex.Match(desc, @"^(?<pre>.*?)(?<items>\b\w{1,3}(?:\s*(?:,|and|&)\s*\w{1,3})+)\s*$", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var items = Regex.Split(m.Groups["items"].Value, @"\s*(?:,|\band\b|&)\s*", RegexOptions.IgnoreCase).Where(x => x.Length > 0).ToList();
        if (items.Count != count) return null;
        var pre = m.Groups["pre"].Value.Trim();
        pre = Regex.Replace(pre, @"(\w{3,})s$", "$1");
        return items.Select(x => (pre.Length > 0 ? pre + " " : "") + x).ToList();
    }

    /// <summary>Position of <paramref name="c"/> outside brackets, or -1.</summary>
    private static int DepthIndex(string s, char c)
    {
        int depth = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '(' || s[i] == '[') depth++;
            else if (s[i] == ')' || s[i] == ']') depth = Math.Max(0, depth - 1);
            else if (s[i] == c && depth == 0) return i;
        }
        return -1;
    }

    /// <summary>
    /// "Arrow keys = stick, Space or Z = push" → pairs; commas inside a key list ("F11, Alt+Enter = …") stay with it.
    /// Also "1 for coins", "Fire: Left Ctrl, Z" and free "Throttle W Brake Z" / "Enter DECIDE".
    /// </summary>
    private static List<Pair> SplitPairs(string body)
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

        var pairs = new List<Pair>();
        string pending = "";
        bool lastWasColon = false;
        foreach (var raw in segments)
        {
            var s = pending.Length > 0 ? pending + ", " + raw.Trim() : raw.Trim();
            // "coin (6 = coin 2)": a pair inside brackets.
            foreach (Match pm in Regex.Matches(s, @"\((?<k>[^()=]+)=(?<n>[^()]+)\)"))
                if (ParseKeys(pm.Groups["k"].Value, lenient: false) is not null)
                {
                    pairs.Add(new Pair(pm.Groups["k"].Value.Trim(), pm.Groups["n"].Value.Trim(), true));
                    s = s.Replace(pm.Value, "").Trim();
                }
            int eq = DepthIndex(s, '=');
            if (eq > 0 && eq < s.Length - 1)
            {
                var left = s[..eq].Trim();
                if (DepthIndex(left, ':') is var lc && lc > 0 && lc < left.Length - 1) left = left[(lc + 1)..].Trim(); // "while editing: Up or Right = higher"
                pairs.Add(new Pair(left, s[(eq + 1)..].Trim(), true)); pending = ""; lastWasColon = false; continue;
            }
            var forM = Regex.Match(s, @"^(?<k>.+?)\s+for\s+(?<a>.+)$", RegexOptions.IgnoreCase);
            if (forM.Success && ParseKeys(forM.Groups["k"].Value, lenient: false) is not null)
            { pairs.Add(new Pair(forM.Groups["k"].Value, forM.Groups["a"].Value, true)); pending = ""; lastWasColon = false; continue; }
            var dashM = Regex.Match(s, @"^(?<a>.+?)\s+[-–—]\s+(?<b>.+)$");
            if (dashM.Success) { pairs.Add(new Pair(dashM.Groups["a"].Value, dashM.Groups["b"].Value, true)); pending = ""; lastWasColon = false; continue; }
            int colon = DepthIndex(s, ':');
            if (colon > 0 && colon < s.Length - 1) { pairs.Add(new Pair(s[(colon + 1)..].Trim(), s[..colon].Trim(), false)); pending = ""; lastWasColon = true; continue; }
            if (lastWasColon && pairs.Count > 0 && ParseKeys(s, lenient: true) is not null)
            { pairs[^1] = pairs[^1] with { Keys = pairs[^1].Keys + ", " + s }; continue; } // "Fire: Left Ctrl, Z"
            if (FreePairs(s) is { Count: > 0 } free) { pairs.AddRange(free); pending = ""; lastWasColon = false; continue; }
            pending = ParseKeys(s, lenient: true) is not null ? s : ""; // a key list continuing after a comma ("F11, Alt+Enter = …")
        }
        return pairs;
    }

    /// <summary>
    /// Keys and names with single spaces: "Throttle W Brake Z", "Enter DECIDE", "Q E R T Y U extra", "JUMP UP KEY".
    /// Only for short lines, and only keys written as keys (capital letters, "Enter", "F2").
    /// </summary>
    private static List<Pair>? FreePairs(string s)
    {
        var text = Regex.Replace(s.Trim().TrimEnd('.'), @"\s+(?:key|keys|button)$", "", RegexOptions.IgnoreCase);
        // Tokens, with "(…)" kept whole.
        var tokens = Regex.Matches(text, @"\([^)]*\)|[^\s(]+").Select(m => m.Value).ToList();
        for (int i = 0; i + 1 < tokens.Count; i++) // "Left Ctrl", "Space bar": one key
            if (char.IsUpper(tokens[i][0]) && !tokens[i + 1].StartsWith('(') && tokens[i].Length > 1 && KeyCode(tokens[i] + " " + tokens[i + 1]) != 0)
            { tokens[i] += " " + tokens[i + 1]; tokens.RemoveAt(i + 1); }
        int words = tokens.Count(x => !x.StartsWith('('));
        if (tokens.Count < 2 || words > 8) return null;
        var isKey = new bool[tokens.Count];
        for (int i = 0; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.StartsWith('(') || tok.Length == 0) continue;
            if (i < tokens.Count - 1 && Regex.IsMatch(tok, @"[.:;!?]$")) return null; // a sentence, not a key list
            isKey[i] = tok.Split('/').All(StrongKey) && !(tok.Split('/').Length == 1 && WordKeys.Contains(tok) && words > 4);
        }
        if (!isKey.Any(x => x) || isKey.All(x => x)) return null;

        var runs = new List<(bool Keys, List<string> Tokens)>();
        for (int i = 0; i < tokens.Count; i++)
        {
            // "/" and "or" between keys join them.
            if ((tokens[i] == "/" || tokens[i].Equals("or", StringComparison.OrdinalIgnoreCase)) && i > 0 && i + 1 < tokens.Count && isKey[i - 1] && isKey[i + 1]) { runs[^1].Tokens.Add("/"); continue; }
            if (runs.Count == 0 || runs[^1].Keys != isKey[i]) runs.Add((isKey[i], new List<string>()));
            runs[^1].Tokens.Add(tokens[i]);
        }
        var pairs = new List<Pair>();
        bool keysFirst = runs[0].Keys;
        for (int i = 0; i + 1 < runs.Count; i += 2)
        {
            var (k, a) = keysFirst ? (runs[i], runs[i + 1]) : (runs[i + 1], runs[i]);
            int nameWords = a.Tokens.Count(x => !x.StartsWith('('));
            if (nameWords == 0 || nameWords > (keysFirst ? 6 : 3)) return null;
            if (a.Tokens.Any(x => Regex.IsMatch(x, @"^(?:is|are|was|were|be|will|can|must|should|has|have|it)$", RegexOptions.IgnoreCase))) return null; // a sentence
            // "Q E R" → "Q / E / R": every key of the run is another way to do it.
            var keyText = string.Join(" / ", k.Tokens.Where(x => x != "/"));
            pairs.Add(new Pair(keyText, string.Join(" ", a.Tokens), keysFirst));
        }
        return pairs;
    }

    /// <summary>A token written as a key: "W", "5", "F2", "Enter", "UP", "Left" (not "left" or "a").</summary>
    private static bool StrongKey(string tok)
    {
        if (tok.Length == 0 || KeyCode(tok) == 0) return false;
        if (tok.Length == 1) return char.IsUpper(tok[0]) || char.IsDigit(tok[0]);
        return char.IsUpper(tok[0]);
    }

    private static GameActionKind Classify(string action, List<GameKeys> keys, string? label)
    {
        action = new GameAction { Name = action }.ShortName; // "coin (coin settings: TEST > …)" is a coin
        if (keys.Any(k => k.IsCombination)) return GameActionKind.System;
        if (OperatorAction.IsMatch(action)) return GameActionKind.System;
        if (keys.Any(k => k.IsStick) && !SystemAction.IsMatch(action)) return GameActionKind.Stick;
        if (CoinAction.IsMatch(action)) return GameActionKind.Coin;
        if (StartAction.IsMatch(action) && !Regex.IsMatch(action, @"restart", RegexOptions.IgnoreCase)) return GameActionKind.Start;
        if (SystemAction.IsMatch(action)) return GameActionKind.System;
        if (label is not null && SystemLabel.IsMatch(label)) return GameActionKind.System;
        if (keys.Count == 1 && keys[0].IsStick) return GameActionKind.Stick;
        if (StickAction.IsMatch(action) && keys.Count > 0 && keys.All(k => k.IsStick)) return GameActionKind.Stick;
        return GameActionKind.Button;
    }

    /// <summary>"W = up, S = down, A = left, D = right" in one group → one stick action (also pad-only "navup … navright").</summary>
    private static List<GameAction> MergeDirections(List<GameAction> actions)
    {
        var dirs = new Dictionary<string, GameAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in actions)
            if (a.Kind == GameActionKind.Button && (a.Keys.Count == 0 ? a.Pad is not null : a.Keys[0].Vks.Length == 1) && DirectionAction.Match(a.Name) is { Success: true } m)
                dirs.TryAdd(m.Groups["d"].Value, a);
        if (dirs.Count != 4) return actions;
        var order = new[] { "up", "down", "left", "right" };
        int Vk(GameAction a) => a.Keys.Count > 0 ? a.Keys[0].Vks[0] : 0;
        var stick = new GameAction
        {
            Name = "stick", Kind = GameActionKind.Stick,
            Keys = { new GameKeys(order.Select(d => Vk(dirs[d])).ToArray(), string.Join(" ", order.Select(d => dirs[d].Keys.Count > 0 ? dirs[d].Keys[0].Text : "pad " + d))) },
        };
        var result = actions.Where(a => !dirs.Values.Contains(a)).ToList();
        result.Insert(actions.IndexOf(dirs["up"]) is var i && i >= 0 ? Math.Min(i, result.Count) : 0, stick);
        return result;
    }
}
