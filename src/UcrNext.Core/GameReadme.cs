using System.Text.RegularExpressions;

namespace UcrNext.Core;

/// <summary>What a game action is, which decides where it goes on the panel.</summary>
public enum GameActionKind { Stick, Button, Coin, Start, System }

/// <summary>
/// One way to press an action: a single key, or four keys for a stick (up, down, left, right).
/// A key combination such as Alt+Enter has no keys (it can't be one panel button).
/// A stick may lack directions (0): "A and D for steering" is a stick with only left and right.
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
    /// <summary>The Xbox pad button the readme gives for it ("Shoot  A" in a pad list), if any. An action from a pad map may have no keys.</summary>
    public XboxButton? Pad { get; set; }
    /// <summary>The name without notes in brackets or after a colon: "select (opens the operator menu)" → "select", "gesture A: swing" → "gesture A".</summary>
    public string ShortName
    {
        get
        {
            var n = System.Text.RegularExpressions.Regex.Replace(Name, @"\s*\([^)]*\)", "").Trim();
            int colon = n.IndexOf(": ", StringComparison.Ordinal);
            if (colon > 0) n = n[..colon].Trim();
            return n.Length > 0 ? n : Name;
        }
    }
    public override string ToString() =>
        (Keys.Count > 0 ? string.Join(" or ", Keys.Select(k => k.Text)) : "pad " + Pad) + " = " + Name + (Keys.Count > 0 && Pad is { } p ? $" (pad {p})" : "");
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
    /// <summary>The line names its group ("Player 1", "Operator"), so it isn't merged into the sub-heading above it.</summary>
    public bool HasOwnLabel { get; set; }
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
                    bool padOnly = keys.All(v => v == 0); // a pad map's "navup … navright"
                    for (int d = 0; d < 4; d++)
                        if ((keys[d] != 0 || (padOnly && layout == ReadmeLayout.Xbox)) && Row(joy, dirs[d]) is { } r) // "steer" has only left and right
                        {
                            r.Output = layout == ReadmeLayout.Xbox ? OutputRef.Xbox(pads[d], pad) : OutputRef.Key(keys[d]);
                            r.What = $"{P(p)}{stick.ShortName} {dirs[d].ToLowerInvariant()}";
                        }
                }
            }

            // Buttons in order → the player's buttons.
            var buttons = panel.Controls.Where(c => c.Kind == PanelControlKind.Button && c.Player == p)
                .OrderBy(ButtonNumber).ThenBy(c => c.Y > 0 ? Math.Round(c.Y / 40) : 0).ThenBy(c => c.X).ToList();
            var wanted = new List<(string What, int Vk, XboxButton? Pad)>();
            foreach (var a in mine.Where(a => a.Kind == GameActionKind.Button))
            {
                var singles = a.Keys.Where(k => k.Vks.Length == 1).ToList();
                if (singles.Count == 0)
                {
                    // A pad map's action ("Cross = ebrake") only goes on the panel as a pad button.
                    if (layout == ReadmeLayout.Xbox && a.Pad is { } only && !wanted.Any(w => w.Pad == only)) wanted.Add(($"{P(p)}{a.ShortName}", 0, only));
                    continue;
                }
                foreach (var k in spreadAlternatives ? singles : singles.Take(1))
                {
                    // The same key (or, for pads, the same pad button) twice needs only one panel button.
                    if (layout == ReadmeLayout.Keyboard ? wanted.Any(w => w.Vk == k.Vks[0]) : a.Pad is { } dup && wanted.Any(w => w.Pad == dup)) continue;
                    wanted.Add((singles.Count > 1 && spreadAlternatives ? $"{P(p)}{a.ShortName} ({k.Text})" : $"{P(p)}{a.ShortName}", k.Vks[0], a.Pad));
                }
            }
            // Pad buttons: the readme's, else the next free one of A, B, X, Y, LB, RB, L3, R3.
            var freePads = new Queue<XboxButton>(XboxOrder.Where(b => !wanted.Any(w => w.Pad == b)));
            for (int i = 0; i < wanted.Count; i++)
            {
                if (i >= buttons.Count)
                {
                    warnings.Add($"{wanted[i].What}: player {p} has only {buttons.Count} button(s) on your panel.");
                    continue;
                }
                if (Row(buttons[i], "Press") is { } r)
                {
                    r.Output = layout == ReadmeLayout.Xbox
                        ? (wanted[i].Pad is { } wp ? OutputRef.Xbox(wp, pad) : freePads.Count > 0 ? OutputRef.Xbox(freePads.Dequeue(), pad) : null)
                        : OutputRef.Key(wanted[i].Vk);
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
