namespace UcrNext.Core.Tests;

/// <summary>
/// Reading real game readmes (excerpts of the ones collected for 0.24.0): controls sections, key tables,
/// pad lists, free-form lines, settings .ini files and the game's name from the file name.
/// </summary>
public class ReadmeExamplesTests
{
    private const int Up = 0x26, Down = 0x28, Left = 0x25, Right = 0x27, Space = 0x20, Enter = 0x0D, Esc = 0x1B, F1 = 0x70, F2 = 0x71,
        LCtrl = 0xA2, LShift = 0xA0, Backspace = 0x08, Insert = 0x2D, Comma = 0xBC, Period = 0xBE, Slash = 0xBF;

    private static GameAction Action(GameReadme r, string name, int player = -1) =>
        r.Groups.Where(g => player < 0 || g.Player == player).SelectMany(g => g.Actions).First(a => a.Name == name);

    private static int[] Vks(GameAction a) => a.Keys.SelectMany(k => k.Vks).ToArray();

    private const string BaseballHeroes = """
        BASEBALL HEROES 2 (Konami G27 J A02) - PC version   (C) 2026 HP
        =====================================================================

        STARTING THE GAME
          Double-click  bin\bh2_setup.exe  (setup launcher), then "Save and play".
          Or start the game directly with  bin\Start_BH2.bat

        EVERYTHING STAYS IN THE bin FOLDER
          bin\yaq.exe             game
          bin\dsound.dll          compatibility module (remove it = original game)
          bin\bh2_setup.exe       setup launcher

        FIRST BOOT
          "Backup file error 5-2502" appears: this is normal (new nvram).
          Press F1 (TEST) -> TEST menu -> select GAME MODE with F1, confirm with F2.

        CONTROLS
          There is no START button: the game is played with the touch screen.
          Insert the coins asked for on screen (key 5), then touch the screen.
          Mouse        touch screen (left button = touch), automatic calibration
          5            coin
          F1           TEST     (select item in the menu)
          F2           SERVICE  (execute)
          Esc          quit at once (a single press)
          Xbox pad     sticks = pointer, A / RT = touch, Back = coin,
                       L3 = TEST, R3 = SERVICE
          DualShock 4  sticks = pointer, Cross / R2 = touch, Share = coin,
          (native)     L3 = TEST, R3 = SERVICE

        VIDEO
          Borderless full screen by default (Window can be chosen in the launcher).
          The picture is scaled 4:3 inside bezel.png ([Video] Scale=1).
        """;

    [Fact]
    public void Only_the_controls_section_is_read_and_pad_lists_give_no_keys()
    {
        var r = GameReadmeParser.Parse(BaseballHeroes, "BASEBALL HEROES 2 ReadMe - Copy.txt");
        Assert.Equal("Baseball Heroes 2", r.Title);
        Assert.Equal("yaq.exe", r.Program); // listed as the game, not the setup launcher
        Assert.Equal(new[] { "5", "F1", "F2", "Esc" }, r.Groups.Select(g => g.Label));
        Assert.DoesNotContain(r.AllKeys(), k => k is 'A' or 'L' or 'R'); // "A / RT = touch", "L3 = TEST" are pad buttons
        var coin = Action(r, "coin");
        Assert.Equal(GameActionKind.Coin, coin.Kind);
        Assert.Equal(XboxButton.Back, coin.Pad);
        Assert.All(r.Groups.Skip(1), g => Assert.True(g.IsSystem));
        Assert.DoesNotContain(r.NotUnderstood, u => u.Contains("Scale"));
    }

    private const string BurningStriker = """
        90 MINUTES - BURNING STRIKER  (Eolith / Twimnet, 2003)
        =====================================================

        HOW TO PLAY
        -----------
        Double-click ewcs.exe. Nothing else is needed.
        To quit: press Esc (striker_io.ini, [Keys] Quit).

        CONTROLS
        --------
        The cabinet has, per player, a joystick and three buttons (Shoot, Pass, Third) plus
        Start, and on the operator side Coin 1/2, Service and Test.

        Keyboard
                         Player 1        Player 2
          Up/Down/L/R    Arrow keys      W / S / A / D
          Shoot (A)      Z               J
          Pass (B)       X               K
          Third (C)      C               L
          Start          1               2
          Coin           5               6
          Service        9
          Test (menu)    F2
          Quit           Esc

        Xbox pads (XInput; also a DualShock 4 through DS4Windows or Steam Input)
          Move           left stick or D-pad
          Shoot          A
          Pass           X
          Third          B or Y
          Start          Start
          Coin           Back

        The first pad found is player 1, the second is player 2. Keyboard and pads work at the
        same time. Pads plugged in while the game runs are found within 3 seconds.

        Changing the pad buttons (striker_io.ini, section [Pad])
          The numbers are the button numbers shown by Windows in "joy.cpl", 1..32:
              Shoot=2
              Pass=1

        SETTINGS
        --------
          FREEPLAY    1 = no coins needed, just press Start
        """;

    [Fact]
    public void A_table_with_a_column_per_player()
    {
        var r = GameReadmeParser.Parse(BurningStriker, "Buning Striker ReadMe - Copy.txt");
        Assert.Equal("90 Minutes - Burning Striker", r.Title); // the readme's own name: it shares "striker" with the file's
        Assert.Equal("ewcs.exe", r.Program);
        Assert.Equal(new[] { ("Player 1", 1), ("Player 2", 2) }, r.Groups.Select(g => (g.Label, g.Player)));

        var p2 = r.Groups[1];
        Assert.Equal(new int[] { 'W', 'S', 'A', 'D' }, p2.Actions[0].Keys[0].Vks); // up, down, left, right
        Assert.Equal(GameActionKind.Stick, p2.Actions[0].Kind);
        Assert.Equal(new[] { 'J', 'K', 'L' }.Select(c => (int)c), p2.Actions.Where(a => a.Kind == GameActionKind.Button).Select(a => a.Keys[0].Vks[0]));
        Assert.Equal('6', Action(r, "Coin", 2).Keys[0].Vks[0]);

        // The Xbox list gives each action its pad button; "Shoot=2" (pad button numbers) gives no key.
        Assert.Equal(XboxButton.A, Action(r, "Shoot (A)", 1).Pad);
        Assert.Equal(XboxButton.X, Action(r, "Pass (B)", 2).Pad);
        Assert.Equal(XboxButton.B, Action(r, "Third (C)", 1).Pad);
        Assert.Equal(GameActionKind.System, Action(r, "Service").Kind);
        Assert.DoesNotContain(r.Groups, g => g.Actions.Any(a => a.Name.Contains("coins needed")));
    }

    private const string WrestleArena = """
        CONTROLS
        --------
                           Keyboard P1  Keyboard P2  Xbox pad     DualShock 4
          Directions       Arrow keys   W A S D      D-pad/stick  D-pad/stick
          BOOST            Z            J            A            Cross
          FINISH           X            K            B            Circle
          CENTER           C or Enter   L            X            Square/Triangle
          SELECT / Start   1            2            Start        Options
          Coin             5            6            Back         Share
          TEST (operator)  F2           -            L3           L3
          SERVICE          F1           -            R3           R3
          Quit the game    ESC          -            -            -

        Xbox pad = any XInput pad. DualShock 4 works natively, DS4Windows is not
        needed. The first pad is player 1, the second is player 2.
        """;

    [Fact]
    public void A_table_with_keyboard_and_pad_columns()
    {
        var r = GameReadmeParser.Parse(WrestleArena);
        Assert.Equal(new[] { "Keyboard P1", "Keyboard P2" }, r.Groups.Select(g => g.Label));
        var boost = Action(r, "BOOST", 2);
        Assert.Equal(new int[] { 'J' }, Vks(boost));
        Assert.Equal(XboxButton.A, boost.Pad);
        Assert.Equal(new[] { (int)'C', Enter }, Vks(Action(r, "CENTER", 1)));
        Assert.Equal(GameActionKind.Start, Action(r, "SELECT / Start", 1).Kind);
        Assert.Equal(XboxButton.LeftThumb, Action(r, "TEST (operator)").Pad);
        Assert.Equal(GameActionKind.System, Action(r, "Quit the game").Kind);
        Assert.Equal(new int[] { 'W', 'S', 'A', 'D' }, Vks(Action(r, "Directions", 2)));
        Assert.Empty(r.NotUnderstood);
    }

    private const string DroneRacing = """
        DRONE RACING GENESIS (SEGA Amusements 2022, game 220726, Shell 221004) - PC
        =========================================================================

        Start: drone_launcher.exe -> "Save and play".

        Controls
                        Keyboard                  Pad (Xbox / DS4 / DualSense)
          stick         arrows                    left stick or d-pad
          throttle      Left Ctrl                 R2 / RT
          brake         Left Shift                L2 / LT
          buttons       Enter Backspace C F       A B X Y / Cross Circle Square Triangle
                        Q E                       LB RB / L1 R1
          start         1                         Start / Options
          coin          5 or Insert               Back / Share (pressed alone) or touchpad
          test          F2                        Back + Start
          service       F1 or 9                   Back + Y / Triangle (a service credit)
          view          R or V                    R3 (right stick click) or Y / Triangle
                        (during a race: behind the drone <-> first person)
          The game's own keys also work: Z X V B S Space Tab.

        Camera
          Launcher "Start races in first-person view" (drone.ini [Game] FirstPerson);
        """;

    [Fact]
    public void A_table_cell_with_several_buttons_and_rows_that_go_on()
    {
        var r = GameReadmeParser.Parse(DroneRacing, "Done Racing ReadMe - Copy.txt");
        Assert.Equal("Drone Racing Genesis", r.Title); // the file name has a typo; the readme's name wins
        var g = Assert.Single(r.Groups);
        Assert.Equal("Keyboard", g.Label);
        Assert.Equal(new[] { Up, Down, Left, Right }, Vks(Action(r, "stick")));
        Assert.Equal(new[] { LCtrl }, Vks(Action(r, "throttle")));
        Assert.Equal(new[] { LShift }, Vks(Action(r, "brake")));
        // "Enter Backspace C F" with "A B X Y", then "Q E" with "LB RB": six buttons, each with its pad button.
        var buttons = g.Actions.Where(a => a.Name.StartsWith("button ")).ToList();
        Assert.Equal(new[] { "button A", "button B", "button X", "button Y", "button LB", "button RB" }, buttons.Select(a => a.Name));
        Assert.Equal(new[] { Enter, Backspace, 'C', 'F', 'Q', 'E' }, buttons.Select(a => a.Keys[0].Vks[0]));
        Assert.Equal(XboxButton.RightShoulder, buttons[^1].Pad);
        Assert.Equal(new[] { (int)'5', Insert }, Vks(Action(r, "coin")));
        Assert.Null(Action(r, "test").Pad); // "Back + Start" is a combination
        Assert.Equal(new int[] { 'R', 'V' }, Vks(Action(r, "view")));
        Assert.Equal("drone_launcher.exe", r.Program);
    }

    private const string MocapSports = """
        MOCAP SPORTS (Konami IMS, 2009-11-05) - PC version
        ====================================================

        Start
        -----
          ms_setup.exe      settings and launcher (Save and play)
          ims.exe           the game (can also be started directly)

        Controls
        --------
        Player 1 keyboard
          Arrows        stick
          Space / Z     gesture A: horizontal swing (bat swing, forehand)
          C             gesture B: horizontal swing the other way (backhand)
          V             gesture C: overhand throw (pitch, serve)
          B             gesture D: upward swing
          X  S          controller buttons 1 and 2
          Enter / 1     START
        Player 2 keyboard
          I J K L       stick
          M             gesture A,   ,  .  /   gestures B, C, D
          N  H          controller buttons 1 and 2
          2             START
        Pads (Xbox / XInput, DS4 through DS4Windows): pad 1 = player 1, pad 2 = player 2
          stick / D-pad stick,  A or RT gesture A,  Y gesture B,  LT gesture C,  RB gesture D,
          B button 1,  X button 2,  START,  Back coin
        Cabinet
          5             coin
          F2            TEST (operator menu)
          F1 / 9        SERVICE
          Esc           quit at once

        What the fix does
        -----------------
        - card readers (e-AMUSEMENT PASS): present, no card (profile question: START = skip)
        """;

    [Fact]
    public void Sub_headings_give_the_player_and_lists_split_into_buttons()
    {
        var r = GameReadmeParser.Parse(MocapSports, "Mocap Sports ReadMe - Copy.txt");
        Assert.Equal("Mocap Sports", r.Title);
        Assert.Equal("ims.exe", r.Program);
        Assert.Equal(new[] { ("Player 1 keyboard", 1), ("Player 2 keyboard", 2), ("Cabinet", 0) }, r.Groups.Select(g => (g.Label, g.Player)));

        var p1 = r.Groups[0];
        Assert.Equal(new[] { "stick", "gesture A", "gesture B", "gesture C", "gesture D", "controller button 1", "controller button 2", "START" },
            p1.Actions.Select(a => a.ShortName));
        Assert.Equal(new[] { Space, 'Z' }, Vks(p1.Actions[1]));
        Assert.Equal(new int[] { 'S' }, Vks(p1.Actions[6]));
        Assert.Equal(GameActionKind.Start, p1.Actions[^1].Kind);

        var p2 = r.Groups[1];
        Assert.Equal(new int[] { 'I', 'K', 'J', 'L' }, Vks(p2.Actions[0]));
        Assert.Equal(new[] { (int)'M', Comma, Period, Slash }, p2.Actions.Skip(1).Take(4).Select(a => a.Keys[0].Vks[0]));
        Assert.Equal(new[] { "gesture A", "gesture B", "gesture C", "gesture D" }, p2.Actions.Skip(1).Take(4).Select(a => a.Name));

        // The pad list: same buttons for both players' gestures; LT is a trigger, not a button.
        Assert.Equal(XboxButton.A, Action(r, "gesture A", 2).Pad);
        Assert.Equal(XboxButton.Y, p1.Actions[2].Pad);
        Assert.Null(p1.Actions[3].Pad);
        Assert.Equal(XboxButton.B, Action(r, "controller button 1", 1).Pad);

        var cabinet = r.Groups[2];
        Assert.False(cabinet.IsSystem); // it has the coin
        Assert.Equal(new[] { GameActionKind.Coin, GameActionKind.System, GameActionKind.System, GameActionKind.System }, cabinet.Actions.Select(a => a.Kind));
        Assert.DoesNotContain(r.Groups.SelectMany(g => g.Actions), a => a.Name.Contains("skip"));
    }

    [Fact]
    public void Free_form_lines()
    {
        const string hotWheels = """
            How to run it:
            Double-click HotWheels Controls lords.ahk script. Do not separate it from its accompanying folders.

            1 for Coins.

            Keyboard:
            Throttle W Brake Z
            A and D for Steering.
            Space bar for Turbo


            XBOX CONTROLER.
            Credits RB
            RT GAS
            LT Brake
            Turbo A
            Start Button Quits-Fast
            """;
        var r = GameReadmeParser.Parse(hotWheels, "Hot Wheels 2026 Read-Me-First - Copy.txt");
        Assert.Equal("Hot Wheels 2026", r.Title);
        Assert.Equal(GameActionKind.Coin, Action(r, "Coins").Kind);
        Assert.Equal(new int[] { '1' }, Vks(Action(r, "Coins")));
        var keyboard = r.Groups.Single(g => g.Label == "Keyboard");
        Assert.Equal(new[] { "Throttle", "Brake", "Steering", "Turbo" }, keyboard.Actions.Select(a => a.Name));
        Assert.Equal(new int[] { 0, 0, 'A', 'D' }, Vks(keyboard.Actions[2])); // steering: a stick with only left and right
        Assert.Equal(GameActionKind.Stick, keyboard.Actions[2].Kind);
        Assert.Equal(XboxButton.A, keyboard.Actions[3].Pad);           // "Turbo A" in the Xbox list
        Assert.DoesNotContain(r.AllKeys(), k => k is 'R' or 'L');      // "RB", "RT", "LT" aren't keys
        Assert.Empty(r.NotUnderstood);

        const string crossyRoad = "P1 C \nP2 V \nTEST O \nP1 JUMP UP KEY \nP2 JUMP R";
        var c = GameReadmeParser.Parse(crossyRoad, "Crossy Road - KEYS - Copy.txt");
        Assert.Equal("Crossy Road", c.Title);
        Assert.Equal(new[] { (1, (int)'C'), (2, 'V'), (0, 'O'), (1, Up), (2, 'R') }, c.Groups.Select(g => (g.Player, g.Actions[0].Keys[0].Vks[0])));
        Assert.Equal("JUMP", c.Groups[3].Actions[0].Name);
        Assert.True(c.Groups[2].IsSystem);
    }

    private const string TwistedNitro = """
        TWISTED: NITRO STUNT RACING - Windows standalone
        ================================================

        HOW TO START
        - Run "Twisted Nitro.exe", pick the display and resolution.

        CONTROLS (keyboard)
          Steer                  Left / Right arrows        Gas / Brake   Up / Down arrows
          Start                  Enter / S                  Boost (NOS)   B
          View  V        Music  M        Look back  N
          Coin                   1
          Operator menu          F2         Service    F3
          Quit the game          Esc
        - A wheel or pad: XInput controllers and DualShock 4 / DualSense are supported; the left stick
          steers, triggers are gas/brake.

        COINS AND FREE PLAY (Arcade mode)
        - Coin: 1 / 2 / 5, pad Back (Xbox) or Share (DualShock/DualSense).
        """;

    [Fact]
    public void Columns_of_name_and_keys()
    {
        var r = GameReadmeParser.Parse(TwistedNitro, "Twisted Nitro ReadMe.txt");
        Assert.Equal("Twisted: Nitro Stunt Racing", r.Title);
        Assert.Equal("Twisted Nitro.exe", r.Program);
        var steer = Action(r, "Steer");
        Assert.Equal(GameActionKind.Stick, steer.Kind);
        Assert.Equal(new[] { 0, 0, Left, Right }, Vks(steer));
        Assert.Equal(new[] { Up }, Vks(Action(r, "Gas")));
        Assert.Equal(new[] { Down }, Vks(Action(r, "Brake")));
        Assert.Equal(new[] { Enter, 'S' }, Vks(Action(r, "Start")));
        Assert.Equal(new int[] { 'N' }, Vks(Action(r, "Look back")));
        Assert.Equal(GameActionKind.System, Action(r, "Operator menu").Kind);
        Assert.Equal(new int[] { 0x72 }, Vks(Action(r, "Service")));
        Assert.Single(r.Groups.SelectMany(g => g.Actions), a => a.Kind == GameActionKind.Coin); // the coin section isn't read
    }

    [Fact]
    public void Lines_under_an_operator_menu_row_are_operator_keys()
    {
        const string jetpack = """
            CONTROLS
              Jetpack (hold to fly)  Left Ctrl / Space / Left mouse button
                                     Xbox: X, A or Right Trigger   DS4/DualSense: Square, Cross or R2
              Operator menu          Test = F2        Service = F1
                                     Xbox: Right-stick click / Left-stick click
                in the menu          Up / Down (arrows, d-pad, left stick): choose the item
                                     while editing: Up or Right = higher, Down or Left = lower
              Coin                   5                Xbox: Back    DS4: Share   DualSense: Create
              Start                  1                pad: Start/Options

            FREE PLAY
            - Turn Free Play on in the launcher to play without inserting coins.
            """;
        var r = GameReadmeParser.Parse(jetpack);
        var jet = Action(r, "Jetpack (hold to fly)");
        Assert.Equal(new[] { LCtrl, Space }, Vks(jet)); // the mouse button isn't a key
        Assert.Equal(XboxButton.X, jet.Pad);
        Assert.Equal(new[] { F2 }, Vks(Action(r, "Test")));
        Assert.Equal(GameActionKind.System, Action(r, "higher").Kind);
        Assert.Equal(GameActionKind.System, Action(r, "lower").Kind);
        Assert.Equal(XboxButton.Back, Action(r, "Coin").Pad);
        Assert.Equal(XboxButton.Start, Action(r, "Start").Pad);
        Assert.Equal(new[] { GameActionKind.Button, GameActionKind.Coin, GameActionKind.Start },
            r.Groups.SelectMany(g => g.Actions).Where(a => a.Kind != GameActionKind.System).Select(a => a.Kind));
    }

    [Fact]
    public void Markdown_lists_and_the_name_from_the_file()
    {
        const string bullseye = """
            # WW2021 desktop build

            Open `SpiderZSoft.exe` in this folder. The game is configured for a normal Windows PC:

            - English language
            - free play

            Controls:

            - Left mouse button: start player 1 and shoot
            - `1`: insert a coin (kept for the original coin mode)
            - `A` / `D`: move the selection left / right
            - `S`: confirm
            - `C`: show or hide the cursor
            - `U` or `9`: open settings

            The supplied launcher and Unity runtime are included in this folder.
            """;
        var r = GameReadmeParser.Parse(bullseye, "Bullseye CrackShot README - Copy.md");
        Assert.Equal("Bullseye CrackShot", r.Title); // the readme names only its build
        Assert.Equal("SpiderZSoft.exe", r.Program);
        Assert.Equal(new[] { "insert a coin (kept for the original coin mode)", "move the selection left", "move the selection right", "confirm", "show or hide the cursor", "open settings" },
            r.Groups.SelectMany(g => g.Actions).Select(a => a.Name));
        Assert.Equal(new int[] { 'D' }, Vks(Action(r, "move the selection right")));
        Assert.Equal(GameActionKind.System, Action(r, "show or hide the cursor").Kind);
        Assert.Equal(GameActionKind.Coin, Action(r, "insert a coin (kept for the original coin mode)").Kind);
    }

    [Fact]
    public void Plain_key_lists()
    {
        const string priceIsRight = """
            SHELL GAME v1.41 - PC PATCH v2

            INSTALL
            1. Close the game.
            3. Run START_PATCH_V2.bat.

            CONTROLS
            C = insert coin / credit
            Left arrow = left cabinet button
            Right arrow = right cabinet button
            Down arrow = center cabinet button / select
            S = service credit
            T = test mode

            Tap and release each key. Credit amounts follow the game's coin settings.

            FILES AND SETTINGS
            The supplied game.ini uses the same screen, region, and save-file paths.
            """;
        var r = GameReadmeParser.Parse(priceIsRight, "The Price is Right  READ_ME_PATCH_V2 - Copy.txt");
        Assert.Equal("The Price is Right", r.Title); // "Shell Game" shares no word with the name the file was given
        var all = r.Groups.SelectMany(g => g.Actions).ToList();
        Assert.Equal(new[] { GameActionKind.Coin, GameActionKind.Button, GameActionKind.Button, GameActionKind.Button, GameActionKind.System, GameActionKind.System },
            all.Select(a => a.Kind));
        Assert.Equal(Down, all[3].Keys[0].Vks[0]);

        const string flappy = """
            Run "JoyToKey".
            Run "FlappyTickets_Arcade.exe"
            ===============================================
            Controls:
            Flap = A
            Menu = Start
            Up and down on left stick cycles through menus.
            Select Option = B
            """;
        var f = GameReadmeParser.Parse(flappy, "Flappy Tickets Instruction - Copy.txt");
        Assert.Equal("Flappy Tickets", f.Title);
        Assert.Equal("FlappyTickets_Arcade.exe", f.Program);
        Assert.Equal(XboxButton.A, Action(f, "Flap").Pad); // JoyToKey: the letters are pad buttons too
        var menu = Action(f, "Menu");
        Assert.Empty(menu.Keys);
        Assert.Equal(XboxButton.Start, menu.Pad);
    }

    private const string NfsIni = """
        ; ==========================================================================
        ;  NFS Underground - GlobalVR                        gvr_settings.ini
        ; --------------------------------------------------------------------------
        ;  EDIT THIS FILE, THEN JUST START THE GAME - nothing else to run.
        ; ==========================================================================

        [Display]
        ; 16:9 (1920x1080) fills the screen
        Width=1920
        Height=1080
        Fullscreen=true

        [Controller]
        ; ---- in a race (UndergroundGVR.exe) -----------------------------------
        ;   actions: ebrake nitrous lookback start music camera shiftup shiftdown
        ;            quit       - opens the game's own QUIT GAME? prompt
        Cross    = ebrake, confirm, skipintro
        Circle   = nitrous
        L1       = lookback
        Options  = none
        Square   = shiftup
        Triangle = shiftdown
        R1       = camera
        DRight   = music
        Share    = quit
        ;DDown    = quit

        [Frontend]
        ;   select    - 'S'   confirm / start / swipe the card
        ;   exit      - 'E'   back / exit to the main screen
        ;   operator  - 'O'   opens the operator menu
        Cross    = select
        1    = select
        Share    = exit
        Options  = operator
        DUp      = navup
        DDown    = navdown
        DLeft    = navleft
        DRight   = navright
        R2       = select
        L2       = backspace
        R3       = card

        [Launcher]
        Backdrop=true
        """;

    [Fact]
    public void A_settings_ini_with_pad_maps()
    {
        var r = GameReadmeParser.Parse(NfsIni, "gvr_settings.ini");
        Assert.Equal("NFS Underground", r.Title); // "gvr" isn't a name
        Assert.Equal(new[] { "Controller", "Frontend" }, r.Groups.Select(g => g.Label));
        var race = r.Groups[0];
        Assert.Equal(new[] { "ebrake", "confirm", "skipintro", "nitrous", "lookback", "shiftup", "shiftdown", "camera", "music", "quit" }, race.Actions.Select(a => a.Name));
        Assert.All(race.Actions, a => Assert.Empty(a.Keys));
        Assert.Equal(XboxButton.A, race.Actions[0].Pad);              // Cross
        Assert.Equal(XboxButton.LeftShoulder, Action(r, "lookback").Pad);
        Assert.Equal(GameActionKind.System, Action(r, "quit").Kind);

        var menus = r.Groups[1];
        var select = menus.Actions.First(a => a.Name == "select");
        Assert.Equal(new int[] { 'S', '1' }, Vks(select)); // the commented cabinet key, then "1 = select"
        Assert.Equal(XboxButton.A, select.Pad);
        Assert.Equal(new int[] { 'O' }, Vks(Action(r, "operator")));
        var nav = menus.Actions.Single(a => a.Kind == GameActionKind.Stick); // navup … navright
        Assert.Equal(new[] { 0, 0, 0, 0 }, Vks(nav));
        Assert.DoesNotContain(menus.Actions, a => a.Name == "backspace"); // L2 is a trigger

        Assert.Equal("NASCAR Team Racing", GameReadmeParser.Parse("; NASCAR Team Racing - GlobalVR  -  nascar_settings.ini\n[Controller]\nL1 = lookback\n", "nascar_settings.ini").Title);
    }

    [Fact]
    public void Xbox_layout_uses_the_pad_buttons_the_readme_gives()
    {
        var r = GameReadmeParser.Parse(NfsIni, "gvr_settings.ini");
        var race = r.Groups.Where(g => g.Label == "Controller");
        var (rows, _) = ReadmeMapper.Map(r, race, GameReadmeTests.IpacPanel(), ReadmeLayout.Xbox);
        Assert.Equal(OutputRef.Xbox(XboxButton.A, 0), rows.Single(x => x.Control.Id == "P1_B1").Output); // ebrake (confirm, skipintro: the same button)
        Assert.Equal(OutputRef.Xbox(XboxButton.B, 0), rows.Single(x => x.Control.Id == "P1_B2").Output); // nitrous
        Assert.Equal(OutputRef.Xbox(XboxButton.LeftShoulder, 0), rows.Single(x => x.Control.Id == "P1_B3").Output);
        Assert.Equal("P1 lookback", rows.Single(x => x.Control.Id == "P1_B3").What);

        var (keyRows, _) = ReadmeMapper.Map(r, race, GameReadmeTests.IpacPanel());
        Assert.All(keyRows, x => Assert.Null(x.Output)); // a pad map has no keys to send
    }

    [Fact]
    public void A_steering_stick_has_only_left_and_right()
    {
        var r = GameReadmeParser.Parse(TwistedNitro);
        var (rows, _) = ReadmeMapper.Map(r, r.Groups.Where(g => !g.IsSystem), GameReadmeTests.IpacPanel());
        Assert.Equal(ReadmeMapOutcome.Same, rows.Single(x => x.Control.Id == "P1_JOY" && x.Part == "Left").Outcome);
        var up = rows.Single(x => x.Control.Id == "P1_JOY" && x.Part == "Up");
        Assert.Null(up.Output);
        Assert.Equal(ReadmeMapOutcome.Block, up.Outcome); // the panel's up arrow is the game's gas
        Assert.Equal(OutputRef.Key(Up), rows.Single(x => x.Control.Id == "P1_B1").Output);
    }

    [Theory]
    [InlineData("Hot Wheels 2026 Read-Me-First - Copy.txt", "Hot Wheels 2026")]
    [InlineData("Crossy Road - KEYS - Copy.txt", "Crossy Road")]
    [InlineData("The Price is Right  READ_ME_PATCH_V2 - Copy.txt", "The Price is Right")]
    [InlineData("Flappy Tickets Instruction - Copy.txt", "Flappy Tickets")]
    [InlineData("WRESTLE ARENA - BATTLE CLIMAXX ReadMe.txt", "WRESTLE ARENA - BATTLE CLIMAXX")]
    [InlineData("nascar_settings.ini", "nascar")]
    [InlineData("gvr_settings.ini", "")]
    [InlineData("README.md", "")]
    public void Game_name_from_the_file_name(string file, string name) => Assert.Equal(name, GameReadmeParser.NameFromFile(file));

    [Fact]
    public void Prose_and_words_are_not_keys()
    {
        Assert.Null(GameReadmeParser.ParseLine("Insert the coins asked for on screen (key 5), then touch the screen."));
        Assert.Null(GameReadmeParser.ParseLine("The first pad found is player 1, the second is player 2. Keyboard and pads work at the"));
        Assert.Null(GameReadmeParser.ParseKeys("TEST"));   // four capitals, but not an inverted T like WASD
        Assert.NotNull(GameReadmeParser.ParseKeys("ESDF"));
        Assert.Equal(0, GameReadmeParser.KeyCode("Menu")); // "Menu = Start" names a pad button
        Assert.Equal(0, GameReadmeParser.KeyCode("1)"));
        Assert.Equal('A', GameReadmeParser.KeyCode("(A)"));
    }
}
