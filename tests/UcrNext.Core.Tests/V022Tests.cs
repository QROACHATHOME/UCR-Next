namespace UcrNext.Core.Tests;

/// <summary>New profile from a game's readme: reading the controls and mapping them onto the panel.</summary>
public class GameReadmeTests
{
    internal const string Chomp = """
        Pac-Man Battle Royale Chompionship 0.5.12 - Windows (static recompilation)
        ==========================================================================

        Run chomp.exe. It starts fullscreen. Keep it in this folder, next to the game's art\ and sounds\
        folders; the folder itself can be moved or renamed.

        Requires 64-bit Windows 10 or 11 and an OpenGL-capable graphics driver.

        Keys
        ----
          Player 1     Arrow keys = stick, Space or Z = push, 5 = coin
          Player 2     W A S D = stick, Q = push, 6 = coin
          Operator     1 = select (opens the operator menu), 2 = up, 3 = down, 4 = back / exit
          F2           TEST switch (cabinet self-test / info screen)
          F11, Alt+Enter   toggle fullscreen
          F12          screenshot (shot_NNN.bmp in this folder)

          Close the window or press Alt+F4 to quit.
        """;

    private const int Up = 0x26, Down = 0x28, Left = 0x25, Right = 0x27, Space = 0x20, LCtrl = 0xA2, LAlt = 0xA4, LShift = 0xA0;

    [Fact]
    public void Reads_the_title_program_and_every_control_line()
    {
        var r = GameReadmeParser.Parse(Chomp);
        Assert.Equal("Pac-Man Battle Royale Chompionship", r.Title);
        Assert.Equal("chomp.exe", r.Program);
        Assert.Equal(new[] { "Player 1", "Player 2", "Operator", "F2", "F11, Alt+Enter", "F12" }, r.Groups.Select(g => g.Label));
        Assert.Empty(r.NotUnderstood);

        var p1 = r.Groups[0];
        Assert.Equal(1, p1.Player);
        Assert.False(p1.IsSystem);
        Assert.Equal(new[] { GameActionKind.Stick, GameActionKind.Button, GameActionKind.Coin }, p1.Actions.Select(a => a.Kind));
        Assert.Equal(new[] { Up, Down, Left, Right }, p1.Actions[0].Keys[0].Vks);
        Assert.Equal(new[] { Space, 'Z' }, p1.Actions[1].Keys.Select(k => k.Vks[0]));

        var p2 = r.Groups[1];
        Assert.Equal(2, p2.Player);
        Assert.Equal(new int[] { 'W', 'S', 'A', 'D' }, p2.Actions[0].Keys[0].Vks); // up, down, left, right

        Assert.All(r.Groups.Skip(2), g => Assert.True(g.IsSystem));
        Assert.Contains(r.Groups[4].Actions[0].Keys, k => k.IsCombination); // Alt+Enter
    }

    [Theory]
    [InlineData("Left Ctrl", 0xA2)]
    [InlineData("LCTRL", 0xA2)]
    [InlineData("Spacebar", 0x20)]
    [InlineData("Numpad 4", 0x64)]
    [InlineData("Return", 0x0D)]
    [InlineData("[Z]", 'Z')]
    [InlineData("F10", 0x79)]
    [InlineData("fire", 0)]
    public void Knows_key_names(string name, int vk) => Assert.Equal(vk, GameReadmeParser.KeyCode(name));

    [Fact]
    public void Reads_other_common_styles()
    {
        var a = GameReadmeParser.ParseLine("Fire: Left Ctrl, Jump: Left Alt, Start: 1")!;
        Assert.Equal(new[] { "Fire", "Jump", "Start" }, a.Actions.Select(x => x.Name));
        Assert.Equal(GameActionKind.Start, a.Actions[2].Kind);
        Assert.Equal(LCtrl, a.Actions[0].Keys[0].Vks[0]);

        var b = GameReadmeParser.ParseLine("P2: IJKL = move, U - punch")!;
        Assert.Equal(2, b.Player);
        Assert.Equal(new int[] { 'I', 'K', 'J', 'L' }, b.Actions[0].Keys[0].Vks);
        Assert.Equal(GameActionKind.Button, b.Actions[1].Kind);

        var c = GameReadmeParser.ParseLine("Up: W, Down: S, Left: A, Right: D, Fire: Space")!;
        Assert.Equal(GameActionKind.Stick, c.Actions[0].Kind);
        Assert.Equal(new int[] { 'W', 'S', 'A', 'D' }, c.Actions[0].Keys[0].Vks);
        Assert.Equal("Fire", c.Actions[1].Name);

        Assert.Null(GameReadmeParser.ParseLine("Requires 64-bit Windows 10 or 11 and an OpenGL-capable graphics driver."));
        Assert.Null(GameReadmeParser.ParseLine("Close the window or press Alt+F4 to quit."));
    }

    /// <summary>A 2-player panel wired like a standard I-PAC (MAME's default keys).</summary>
    internal static PanelLayout IpacPanel()
    {
        var panel = PanelTemplates.All.First(t => t.Name == "2-player arcade panel").Build();
        void Link(string id, string part, int vk) =>
            panel.Controls.First(c => c.Id == id).Links.Add(new PanelLink { Part = part, Input = new InputRef("keyboard", InputKind.Button, vk) });
        foreach (var (id, keys) in new[] { ("P1_JOY", new[] { Up, Down, Left, Right }), ("P2_JOY", new int[] { 'R', 'F', 'D', 'G' }) })
            for (int i = 0; i < 4; i++) Link(id, new[] { "Up", "Down", "Left", "Right" }[i], keys[i]);
        int[] p1 = { LCtrl, LAlt, Space, LShift, 'Z', 'X' }, p2 = { 'A', 'S', 'Q', 'W', 'I', 'K' };
        for (int b = 0; b < 6; b++) { Link($"P1_B{b + 1}", "Press", p1[b]); Link($"P2_B{b + 1}", "Press", p2[b]); }
        Link("P1_START", "Press", '1'); Link("P2_START", "Press", '2');
        Link("P1_COIN", "Press", '5'); Link("P2_COIN", "Press", '6');
        return panel;
    }

    private static ReadmeMapRow RowOf(List<ReadmeMapRow> rows, string id, string part = "Press") => rows.Single(r => r.Control.Id == id && r.Part == part);

    [Fact]
    public void Maps_the_readme_onto_an_ipac_panel()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var (rows, warnings) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), IpacPanel());
        Assert.Empty(warnings);

        Assert.All(new[] { "Up", "Down", "Left", "Right" }, d => Assert.Equal(ReadmeMapOutcome.Same, RowOf(rows, "P1_JOY", d).Outcome));
        Assert.Equal(ReadmeMapOutcome.Swap, RowOf(rows, "P1_B1").Outcome);
        Assert.Equal(OutputRef.Key(Space), RowOf(rows, "P1_B1").Output);
        Assert.Equal(OutputRef.Key('Z'), RowOf(rows, "P1_B2").Output);
        Assert.Equal(ReadmeMapOutcome.Block, RowOf(rows, "P1_B3").Outcome);   // Space: P1 push
        Assert.Equal(ReadmeMapOutcome.Free, RowOf(rows, "P1_B4").Outcome);    // Left Shift: unused
        Assert.Equal(ReadmeMapOutcome.Block, RowOf(rows, "P1_B5").Outcome);   // Z

        Assert.Equal(OutputRef.Key('W'), RowOf(rows, "P2_JOY", "Up").Output);
        Assert.Equal(OutputRef.Key('A'), RowOf(rows, "P2_JOY", "Left").Output);  // the panel's D → A
        Assert.Equal(OutputRef.Key('D'), RowOf(rows, "P2_JOY", "Right").Output);
        Assert.Equal(OutputRef.Key('Q'), RowOf(rows, "P2_B1").Output);
        Assert.Equal(ReadmeMapOutcome.Block, RowOf(rows, "P2_B2").Outcome);   // S: P2 stick down
        Assert.Equal(ReadmeMapOutcome.Free, RowOf(rows, "P2_B5").Outcome);

        Assert.Equal(ReadmeMapOutcome.Same, RowOf(rows, "P1_COIN").Outcome);
        Assert.Equal(ReadmeMapOutcome.Same, RowOf(rows, "P2_COIN").Outcome);
        Assert.Equal(ReadmeMapOutcome.Block, RowOf(rows, "P1_START").Outcome); // 1 opens the operator menu
        Assert.Contains("operator", RowOf(rows, "P1_START").What, StringComparison.OrdinalIgnoreCase);

        var profile = ReadmeMapper.BuildProfile(r, r.Title, r.Program, rows);
        Assert.Equal(new[] { "chomp.exe" }, profile.Applications);
        Assert.Equal(new int[] { '1', '2', 'Q', 'S', 'W', 'Z', Space }.OrderBy(x => x), profile.BlockedKeys);
        Assert.Equal(7, profile.Bindings.Count); // 2 P1 buttons, 4 P2 directions, P2 push
        Assert.All(profile.Bindings, b => { Assert.True(b.Block); Assert.Equal("keyboard", b.Input!.DeviceId); });
        Assert.Contains(profile.Bindings, b => b.Input!.Index == 'D' && OutputRef.Key('A').Equals(b.Output));
    }

    [Fact]
    public void The_profile_does_what_the_game_wants()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var (rows, _) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), IpacPanel());
        var profile = ReadmeMapper.BuildProfile(r, r.Title, null, rows);
        var input = new KeyboardInput { Down = { LCtrl, 'D' } }; // P1 button 1 and P2 left
        var km = new FakeKm();
        var engine = new MappingEngine(input, km, null);
        engine.SetProfiles(new[] { profile });
        engine.SetActive(true);
        engine.Tick();
        Assert.Equal(new[] { "key 32 down", "key 65 down" }, km.Events.OrderBy(e => e)); // Space, A
        Assert.True(engine.IsBlocked(new InputRef("keyboard", InputKind.Button, LCtrl)));
        Assert.True(engine.IsBlocked(new InputRef("keyboard", InputKind.Button, '1')));
        Assert.False(engine.IsBlocked(new InputRef("keyboard", InputKind.Button, LShift)));
    }

    [Fact]
    public void Without_spreading_only_the_first_key_is_used()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var (rows, _) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), IpacPanel(), spreadAlternatives: false);
        Assert.Equal(OutputRef.Key(Space), RowOf(rows, "P1_B1").Output);
        Assert.Equal(ReadmeMapOutcome.Free, RowOf(rows, "P1_B2").Outcome); // Left Alt isn't a game key; Z (on B5) is
        Assert.Equal(ReadmeMapOutcome.Block, RowOf(rows, "P1_B5").Outcome);
    }

    [Fact]
    public void Xbox_layout_sends_pad_buttons_and_still_blocks_game_keys()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var (rows, _) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), IpacPanel(), ReadmeLayout.Xbox);
        Assert.Equal(OutputRef.Xbox(XboxButton.DPadUp, 0), RowOf(rows, "P1_JOY", "Up").Output);
        Assert.Equal(OutputRef.Xbox(XboxButton.A, 1), RowOf(rows, "P2_B1").Output);
        Assert.Equal(OutputRef.Xbox(XboxButton.Back, 0), RowOf(rows, "P1_COIN").Output);
        Assert.Equal(ReadmeMapOutcome.Swap, RowOf(rows, "P1_JOY", "Up").Outcome); // the arrow is blocked, the pad gets it
    }

    [Fact]
    public void Says_when_the_panel_isnt_linked()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var panel = PanelTemplates.All.First(t => t.Name == "2-player arcade panel").Build();
        var (rows, warnings) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), panel);
        Assert.Contains(warnings, w => w.Contains("Link all"));
        Assert.All(rows, row => Assert.Equal(ReadmeMapOutcome.NotLinked, row.Outcome));
        Assert.Empty(ReadmeMapper.BuildProfile(r, "x", null, rows).Bindings);
    }

    [Fact]
    public void A_joystick_wired_as_axes_gets_half_axis_bindings()
    {
        var r = GameReadmeParser.Parse(Chomp);
        var panel = IpacPanel();
        var joy = panel.Controls.First(c => c.Id == "P1_JOY");
        joy.Links.Clear();
        joy.Links.Add(new PanelLink { Part = "Up", Input = new InputRef("dinput:1:2@x", InputKind.Axis, 1), Sign = -1 });
        joy.Links.Add(new PanelLink { Part = "Right", Input = new InputRef("dinput:1:2@x", InputKind.Axis, 0), Sign = 1 });
        var (rows, _) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), panel);
        Assert.Equal(ReadmeMapOutcome.Bind, RowOf(rows, "P1_JOY", "Up").Outcome);
        var profile = ReadmeMapper.BuildProfile(r, "x", null, rows);
        var up = profile.Bindings.Single(b => OutputRef.Key(Up).Equals(b.Output));
        Assert.Equal(AxisHalf.Low, up.Settings.Half);
        Assert.False(up.Block);
        Assert.Equal(AxisHalf.High, profile.Bindings.Single(b => OutputRef.Key(Right).Equals(b.Output)).Settings.Half);
    }
}
