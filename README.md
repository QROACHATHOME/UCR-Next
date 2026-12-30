# UCR-Next

A maintained, from-scratch spirtual successor to evilC's **Universal Control Remapper (UCR)**. Great thanks to evilC and the work he put into making the original UCR, without it the emulation scene wouldn't be the same!
It remaps any input (gamepad, joystick, wheel, keyboard, mouse) to any output (keyboard, mouse,
a **virtual Xbox 360 controller** or **vJoy** joysticks), organised in profiles that are saved as JSON.
It can run silently in the background, start with Windows, and be controlled from the command line.

Windows 10/11 only.

> **Still in development** (version 0.13). UCR-Next runs in place of UCR on a 4-player arcade
> cabinet (installed as `UCR.exe`). It is not finished, though: expect rough edges and changes
> between versions, and keep your original UCR folder until you're happy.

📖 **New to UCR-Next? Read the [wiki](https://github.com/QROACHATHOME/UCR-Next/wiki)**: a guide to every
feature, with screenshots: getting started, profiles, response curves, the live view, the control layout,
the controller health check and troubleshooting.

## Screenshots
**Profiles and bindings:** every profile with its bindings, outputs and options, plus the detected devices.
![UCR-Next main window: profiles, bindings and detected devices](docs/screenshots/main.png)

**Arcade panel:** your control panel as it really looks (imported from LED-Next), with every control linked
to the input it sends.
![UCR-Next arcade panel view: a 4-player panel, 41 controls linked](docs/screenshots/arcade-panel.png)

## What UCR-Next improves on UCR
- **Simple or Advanced.** It starts in *Simple* mode with only the everyday options. The **Advanced**
  switch in the top bar (or *View → Advanced options*) shows everything else: binding groups, the clipboard,
  binding modes, anti-deadzone, UCR's curve, device slots and the Interception driver.
- **Actively maintained**, on .NET 8 and with automated tests. It has a Setup installer that bundles the .NET
  runtime, and a portable zip.
- **A drop-in replacement.** It ships a `UCR.exe` that understands `UCR.exe --profile "Parent,Child"`, so
  frontends and launch scripts keep working unchanged. It imports UCR's `context.xml` with all the standard
  and HidWizards plugins. Re-importing keeps what you've added since, and an import report lists anything
  that was approximated.
- **Several profiles at once.** UCR ran one profile at a time. Profiles can also switch on by themselves:
  - only while a given program is in front;
  - never while a given device is plugged in (e.g. your real wheel);
  - not until all of their controllers are connected.
- **Identical devices keep their identity.** Two identical spinners or sticks are told apart by USB serial
  number or USB port, not by the order Windows lists them in, so they no longer swap after a reboot.
- **Device slots and extra players.** Bindings read a named slot ("P1 stick") instead of one exact controller.
  Replace a stick and you change one setting, not every binding. Extra players replace UCR's shadow devices.
- **Per-device keyboards and mice without a driver** through Raw Input, including mouse, trackball and spinner
  movement. Interception is still supported when you need to block one device.
- **Safer states (shift layers).** A binding switched off by a state releases its output instead of freezing it.
  **Ctrl+Alt+Pause** always stops mapping, and keys are never left stuck.
- **No ghost controllers.** Virtual Xbox 360 and DualShock 4 pads are plugged in only while a profile uses them,
  in player order, and are unplugged when they're no longer needed, even if UCR-Next crashes.
- **Edit with confidence.** Changes apply at once so you can try them, but are saved only when you press
  **Save**. You get **Revert** and **Undo/Redo**. Profiles can be copied and pasted as text, duplicated and
  exported, and bindings can be sorted into named, coloured groups.
- **Know your devices.** Each device shows the product name it reports. A device lights up when you press
  something on it, and you can give it your own name, notes and picture.
- **Live view.** See what a profile is doing while you use your controls: the virtual Xbox / DualShock 4
  pads with moving sticks and filling triggers, vJoy axis bars, and every active binding as an input bar →
  output bar. An analog control whose output only jumps between two values is flagged *on/off only*.
- **Response curves you can see and drag.** Click a binding to open its details beside the list: a graph
  of how the output follows the input (exactly what the engine does), with handles for the deadzone and
  sensitivity, your own curve points, presets (*Precise*, *Quick*, *S-curve*) and a dot that follows your
  control live. Each row shows a small picture of its curve.
- **Control layout view.** Start from a ready-made controller, arcade, racing or flight layout, or import
  your panel from LED-Next. Add joysticks (4/8-way), analog sticks, pedals, wheels, trackballs, spinners and
  buttons, drag and resize them, link each one by pressing it (sticks, pedals and wheels are calibrated),
  watch them move live, and see or edit what each control does in any profile.
- **Built for cabinets and launchers:**
  - a `ucrnext.exe` command line (`status`, `solo`, `game "<name>"`, `start`, `stop`…) and a games list per profile;
  - background mode with a tray icon;
  - start with Windows, optionally as administrator.
- **Light and dark themes** that follow Windows.

**Download** from the [Releases](https://github.com/QROACHATHOME/UCR-Next/releases) page, then install
the drivers you need (see Requirements):

- **`UCR-Next-<version>-setup.exe`** (recommended): installs into `C:\Program Files\UCR-Next` with a
  Start-menu shortcut and an uninstaller. The program folder holds only about 25 files; if the
  Microsoft .NET 8 Desktop Runtime isn't installed yet, Setup installs it (it's bundled, no internet
  needed). Optional: desktop shortcut, start with Windows (as `UCR-Next.exe` or as `UCR.exe`, see
  [below](#running-in-the-background--with-windows)). Running Setup again upgrades in place and
  closes a running UCR-Next first. Uninstalling also removes the start-with-Windows entry; your
  profiles and settings in `%APPDATA%\UCR-Next` are kept.
- **`UCR-Next-<version>-win-x64.zip`** (portable): unzip anywhere and run `UCR-Next.exe` — no .NET
  install needed, because the runtime is in the folder (a few hundred files). Use this to
  [install in place of UCR](#replacing-ucrexe-frontends-keep-working) or on a PC where you can't run installers.

## Features

- **Inputs**
  - Xbox-compatible controllers through **XInput** (14 buttons, 4 stick axes, 2 triggers)
  - Other sticks, wheels, HOTAS, generic pads through **DirectInput**: up to 8 axes, 128 buttons,
    4 POV hats each (falls back to the WinMM joystick API if DirectInput is unavailable)
  - Keyboard and mouse buttons through low-level hooks ("any keyboard / any mouse")
  - **Mouse / trackball / spinner movement and the mouse wheel** through Raw Input — no driver
    needed, any mouse or one specific mouse (`rawmouse:VID:PID@…`)
  - **Per-keyboard keys** through Raw Input (`rawkbd:VID:PID@…`) — no driver needed, but read-only:
    the original key still reaches other programs. To block keys on one keyboard only, use Interception.
  - **Per-device** keyboards and mice through the optional **Interception** driver
- **Outputs**: keyboard, mouse buttons, mouse movement and **mouse wheel** (one notch per button press,
  or continuous scrolling from an axis; SendInput, scan codes), up to **four virtual Xbox 360** pads
  (P1–P4, ViGEmBus; plugged in in order so games number them correctly), up to **four virtual
  DualShock 4** pads (for games that want a PlayStation controller; numbered separately, they don't
  take an Xbox slot), **vJoy** devices 1–16 with axes, buttons and **POV hats** (pressing two
  directions gives the diagonal)
- **Bindings**: any input → any output, with deadzone, anti-deadzone, sensitivity (linear or UCR's
  curve) or a **custom response curve**, invert; analog → button past a threshold; button → axis with pressed/released values;
  **Toggle** (press for on, again for off) and **Pulse** (a fixed-length press on each press or release) for buttons
- **Binding modes** (*Mode* in the binding details, *More settings…* for all options):

  | Mode | What it does | UCR plugin |
  |---|---|---|
  | Direct | one input → one output (optionally only the high/low half of an axis) | Button/Axis to Button/Axis, Axis Splitter |
  | ButtonsToAxis | two buttons → one axis (+1 / -1 / centre) | Buttons to Axis |
  | StickPair | two axes as one stick: circular deadzone, rotation | Axes to Axes, Axes to Axes (Rotation) |
  | StickTrim | stick pair + trim button / reset trim | Axes to Axes (Trim) |
  | AxesRange | button while both axes are inside a box | Axes Range to Button |
  | DeltaToAxis | mouse/trackball movement → axis, absolute (returns to centre) or relative | Delta to Axis |
  | DeltaToButtons | movement → button per direction, with centre timeout and debounce | Delta to Buttons |
  | LongPress | short press and long press of one button → two outputs | Button to Buttons (Long Press) |
  | Increment | axis moves the output gradually | Axis to Axis Increment |
  | AxisMerger | two axes → one: average, greatest or sum (e.g. two pedals on one axis) | Axis Merger |
  | AxisToDelta | stick → mouse movement, Min–Max pixels per 10 ms | Axis to Delta |
  | DefaultValue | no input: an output axis starts at this value until something moves it | Axis Initializer |
  | FpvMix | roll and yaw mixed by a camera angle | FPV Angle Mix |
  | ReversibleThrottle | throttle drives half an axis; a button flips forward / reverse | Reversible Throttle |
  | SetState | a button (or an axis entering a range) switches a named state on, off or toggles it | Button / Axis to Filter |
- **States (shift layers)**: a *SetState* binding switches a named state such as `shift`; any binding can be
  limited to *Only while states* `shift` (or `!shift` = while off) in its *Settings*. One button can then do
  different things with and without a shift button held, or with a "menu" state toggled on. Each profile
  has its own states; a binding that is switched off by a state releases its output.
- **Blocking**: tick *Block* on a keyboard/mouse binding and the original key/button no longer
  reaches other programs while mapping is on (any device via hooks, one device via Interception)
- **Block and swap keys on a keyboard** (*View → Keyboard: block and swap keys…*, F5): click keys on a
  picture of a keyboard to block them, or swap them for other keys, per profile — see below
- **New profile from a game's readme** (*File → New profile from a game's readme…*): paste the controls a
  game's readme lists and UCR-Next maps them onto your arcade panel, swapping and blocking keys — see below
- **Per-application profiles**: list programs (e.g. `game.exe`) on a profile and it is only active
  while one of them is in the foreground; profiles without programs are always active
- **Skip while a device is connected**: e.g. a "pad as steering wheel" profile stays off — and creates
  no virtual controller — while your real wheel is plugged in
- **Device slots** (*Settings → Device slots and extra players…*, Advanced): bindings read a named slot such as
  "P1 stick" instead of one exact controller, and the slot says which controller fills it. Replace a
  stick or let Windows renumber it and you change one setting instead of every binding (a slot also
  finds its controller by name if its id changed). Binding a control of a slot's controller uses the
  slot automatically; the dialog can switch existing bindings over.
- **Extra players** (UCR's shadow devices): give a slot extra controllers for players 2–4 and every
  binding that reads it also runs for each of them, driving the next virtual pad / vJoy device
  (player 2 → Xbox 360 #2) with its own states. A player's copy only runs while that controller is
  connected, so no virtual pad is plugged in for a missing controller.
- **Wait until its controllers are connected** (per profile): the profile stays off until every
  controller its bindings read is plugged in, so a virtual pad never takes an Xbox slot ahead of a
  real pad that's still missing.
- **Swap triggers** (per profile, *Profile settings → Swap triggers*): while the profile is active, every
  virtual pad sends LT as RT and RT as LT (DualShock 4: L2 ↔ R2), including what other active profiles send to
  it. For racing
  games with fixed Xbox controls (RT = gas, LT = brake) on a cabinet whose pedals are the other way round.
  The bindings don't change, so unticking it puts things back.
  - **A game that reads a real Xbox controller itself**: *Pass a real Xbox controller through* adds 20
    bindings copying that controller onto a virtual pad, so the swap applies to it. Hide the real controller
    from the game with [HidHide](https://github.com/nefarius/HidHide) (add `UCR-Next.exe` under
    *Applications*, tick the controller under *Devices*, turn on *Enable device hiding*), or the game reads
    both. A hidden controller keeps its XInput number, so the virtual pad becomes player 2 if the real one
    was connected first: games that only read player 1 need the virtual pad plugged in first.
- **Hide from games** (per profile, needs [HidHide](https://github.com/nefarius/HidHide)): while the profile is
  switched on and mapping is on, the joysticks, wheels or pedals in its list are hidden from games, so a game that
  would read your pedals directly sees only the virtual pad (with *Swap triggers*, the pedals the other way round).
  UCR-Next registers itself with HidHide so it still reads them, unhides them when the profile or mapping is
  switched off or UCR-Next exits, and after a crash at its next start. It never touches devices it didn't hide.
  Hiding only works for a game started after the device was hidden, and can't be changed while HidHide's own
  configuration program is open.
- **Profile wizard** (*File → New profile with the wizard*, or the wand above the profile list): name and
  game type, then what your controls should act as — an **Xbox 360 controller** or **keyboard keys**
  (MAME's default keys for player 1 or 2, each one changeable) — then press each control when asked.
  An arcade stick's direction buttons become a proper stick axis. Skip the controls you don't have.
- **Game types**: tag a profile *Racing*, *Light gun*, *Fighting*… (or your own), and tick
  *Group by game type* to list the profiles under a heading per type
- **Sound when a profile becomes active** (per profile, wav/mp3/…), e.g. when its game comes to the front
- **Filter and sort the profile list** (the boxes above it): show all profiles, only those **switched on**, or
  only those **active right now** (mapping is on, and their program and controllers are there); sort by name
  (A to Z, Z to A) or by the **date and time they were created** (newest or oldest first), which each profile
  shows; or find one by part of its name. Profiles made before version 0.26 show the date of their file.
- **Hooks for scripts**: read and change every profile setting, use profiles and see their live state without
  the window: `ucrnext api …`, see [Automation](#automation-ucrnext-api)
- **Games list per profile**, plus `ucrnext game "<name>"` to switch to the right profile from a launcher
- **UCR import**: *File → Import → UCR profiles* reads UCR's `context.xml` (see below)
- **Background mode**: tray icon (optional), start hidden at Windows logon (optionally as administrator)
  or with `--silent`, minimize to the tray instead of the taskbar
- **Command line**: `ucrnext.exe status | start | stop | enable <profile> | solo <profile> | …`
- **Save, Revert, Undo**: edits take effect at once so you can try them, but are only written to disk
  when you **Save** (Ctrl+S). **Revert** goes back to the saved profiles; **Undo / Redo** (Ctrl+Z / Ctrl+Y)
  step through your edits (a Revert or a deleted profile can be undone too). Closing with unsaved edits asks
  first. Switching a profile on or off is not an edit: it applies and is saved at once.
- **Copy, paste, duplicate, delete profiles**: the buttons above the profile list, its right-click menu,
  or Ctrl+C / Ctrl+V / Ctrl+D / Del. Profiles and bindings are copied as text, so you can also paste them
  into a message to share them, or use *File → Export selected profile* and *File → Import → Profile from a file*. Copies start switched off.
  Deleted profiles are moved to the profiles folder's `deleted` subfolder when you save.
- **Groups**: sort a profile's bindings into named, coloured groups (e.g. *Player 1 pad*, *Keyboard*).
  *+ Group* makes one, each binding's *Group* box moves it, *Group by controller* sorts every ungrouped
  binding by its input device. Groups fold away, can be reordered, and copied into other profiles.
- **Recognise your devices**: keyboards and mice show the product name they report (e.g. *I-PAC 2*)
  instead of only VID:PID. A device lights up in *Detected devices* when you press something on it.
  Double-click a device to give it your own name, notes and a picture (choose a file or paste one);
  the name and picture also appear on bindings and in *Group by controller*. Devices you never use
  can be hidden. Stored in `settings.json`; pictures are copied to `%APPDATA%\UCR-Next\device-images`.
- **Light and dark themes**: *View* menu — follow Windows (default), light or dark; uses the Windows accent colour
- **Safety**: **Ctrl+Alt+Pause** always stops mapping and blocking; keys are never left stuck
  when bindings change, profiles switch, or mapping stops

## Requirements

| What | Needed for | Where |
|---|---|---|
| **.NET 8 SDK** (build) / .NET 8 Desktop Runtime (run) | everything | `winget install Microsoft.DotNet.SDK.8` |
| **ViGEmBus** | virtual Xbox 360 output | https://github.com/nefarius/ViGEmBus/releases |
| **vJoy** | vJoy output | https://github.com/jshafer817/vJoy/releases (configure devices with *Configure vJoy*) |
| **Interception** | per-device keyboard/mouse, blocking one device only | https://github.com/oblitum/Interception/releases |

None of the drivers are bundled; every one is optional. Missing drivers are reported in
*Help → Driver and device status* and in `ucrnext status`, and the rest of the app keeps working.

### Installing Interception (optional)

1. Download `Interception.zip` from the releases page and unzip it.
2. In an **administrator** command prompt: `"command line installer\install-interception.exe" /install`, then **reboot**.
3. Copy `library\x64\interception.dll` next to `UCR-Next.exe`
   (or set `InterceptionDllFolder` in `%APPDATA%\UCR-Next\settings.json`).
4. In UCR-Next: turn on **Advanced**, then *Settings → Use Interception driver*, and restart UCR-Next.

Interception is a kernel filter driver; while UCR-Next runs with it, every key press passes through
UCR-Next. It is built to always pass input on if anything goes wrong, and if UCR-Next exits or
crashes the driver lets input through again. Known driver limitation: after many hundreds of
device re-plugs without a reboot it can stop seeing new devices — reboot to fix.

## Build and run

```powershell
cd UCR-Next        # wherever you cloned the repository
dotnet build
dotnet test
dotnet run --project src\UcrNext.App
```

Release build into one folder (contains `UCR-Next.exe` and `ucrnext.exe`):

```powershell
dotnet publish src\UcrNext.App -c Release -o publish
```

### Making a release

Bump `<Version>` in `Directory.Build.props`, commit, then tag and push the tag:

```powershell
git tag v0.5.0
git push origin v0.5.0
```

GitHub Actions (`.github/workflows/release.yml`) runs the tests, then `build\Build-Release.ps1`, and
publishes `UCR-Next-0.5.0-setup.exe` and `UCR-Next-0.5.0-win-x64.zip` on a new release with notes
generated from the commits.

The same script builds both downloads locally into `dist\`:

```powershell
winget install JRSoftware.InnoSetup      # once; the installer is an Inno Setup script (build\UCR-Next.iss)
.\build\Build-Release.ps1                # version from Directory.Build.props
.\build\Build-Release.ps1 -SkipInstaller # zip only
```

It downloads Microsoft's .NET 8 Desktop Runtime installer once (cached for 30 days in
`%LOCALAPPDATA%\UCR-Next-build`, signature-checked) and bundles it into Setup.

### Startup options (`UCR-Next.exe`)

| Option | Effect |
|---|---|
| `--silent` | start straight in the tray, never showing the window (same as `--background`; `/silent`, `--tray`, `--hidden` work too) |
| `--start` | turn mapping on immediately |
| `--no-tray` | no tray icon (control it with `ucrnext.exe`) |
| `--profiles DIR` | use another profile folder |
| `--settings FILE` | use another settings file (e.g. for a test copy) |

Only one instance runs per user. Launching it again shows the existing window (or, with `--start`,
turns mapping on) and exits.

## Command line: `ucrnext.exe`

`ucrnext.exe` sits next to `UCR-Next.exe` and talks to the running instance over a per-user named pipe.

```
ucrnext status                 mapping state, active profiles, foreground app, drivers, devices
ucrnext start | stop | toggle  turn mapping on / off
ucrnext profiles               list profiles ([x] = enabled, apps they are limited to)
ucrnext enable <profile>       enable a profile   (case-insensitive, unique prefix is enough,
ucrnext disable <profile>      disable a profile   quote names with spaces)
ucrnext solo <profile>         enable only this profile
ucrnext disable-all            switch every profile off (also: none, disable --all); mapping stays as it is
ucrnext ucr "Parent,Child"     like UCR.exe --profile: only that profile, mapping on
ucrnext games                  list games and the profiles they use
ucrnext game <game> [--start]  enable only the profile(s) listing this game (exact, or unique partial name)
ucrnext import <context.xml> [--per-device]   import UCR profiles (works even when UCR-Next is closed)
ucrnext save                   save edits made in the window
ucrnext reload                 reload profiles from disk (after editing the JSON by hand; drops unsaved edits)
ucrnext show | hide            show or hide the window
ucrnext api <method> [...]     read and change everything as JSON, for scripts (see Automation below)
ucrnext quit [--save|--discard]  exit UCR-Next (with unsaved edits it refuses unless told what to do with them)

ucrnext launch [--silent] [--start]               start UCR-Next if it is not running (--silent: tray only)
ucrnext autostart [status|off|logon|elevated] [--program ucr|ucr-next]   start with Windows
```

Exit code 0 = OK, 1 = error or UCR-Next not running, 2 = usage error. Handy for scripts,
launchers (e.g. HyperSpin/RocketLauncher pre-launch commands) and Stream Deck buttons:
`ucrnext solo "Racing Wheel" && ucrnext start`.

## Automation: `ucrnext api`

For scripts and AI assistants: everything about profiles as JSON, from the running app, with no need to look at
or click in the window (which follows along).

```
ucrnext api help                                       every method with its arguments
ucrnext api schema                                     every setting: type, default, meaning, allowed values
ucrnext api schema Type=AxisSettings                   just one part of it
ucrnext api profile.list Show=On Sort=NewestFirst      the profiles, filtered and sorted as in the window
ucrnext api profile.get Profile="Racing Wheel"         every setting of a profile, and what's wrong with it
ucrnext api profile.create Settings=@new.json Save=true
ucrnext api profile.update Profile="Racing Wheel" Changes=@changes.json
ucrnext api binding.update Profile="Racing Wheel" Binding=Gas Changes=@changes.json
ucrnext api profile.use Profile="Racing Wheel"         only this profile on, and start mapping
ucrnext api profile.enable Profile="Racing Wheel" On=false
ucrnext api mapping.set On=false                       stop mapping
ucrnext api state                                      mapping, active profiles, unsaved changes, drivers, devices
ucrnext api live                                       input and output of every active binding, virtual pads, held keys
ucrnext api input.wait                                 waits for a press and tells which control it was
ucrnext api input.simulate Input=@input.json Value=0.5 tries the active profiles as if that control was used
ucrnext api devices.list / outputs.list Find="Xbox 360 #1"
ucrnext api save / undo / redo / revert
```

Arguments are `Name=value`; `Name=@file` takes the value from a file, `@file` or `-` (standard input) takes all of
them as one JSON object. Files avoid the quoting trouble JSON has on a command line. The answer is
`{"ok": true, "result": …}` or `{"ok": false, "error": "…"}`, and the exit code is 0 or 1.

A new profile only needs the settings that differ from the defaults, and an output can be given by its name:

```json
{
  "Name": "Daytona", "GameType": "Racing", "Applications": ["daytona.exe"],
  "Bindings": [
    { "Name": "Gas", "Group": "Pedals", "Output": "Xbox 360 #1: RightTrigger",
      "Input": { "DeviceId": "xinput:0", "Kind": "Trigger", "Index": 1 },
      "Settings": { "Deadzone": 0.05 } }
  ]
}
```

- Changes are partial: only what is listed changes, and `null` puts a setting back to its default. A list
  (`Games`, `Bindings`…) is replaced as a whole; use `binding.add`, `binding.update` and `binding.delete` for single
  bindings. A misspelt setting is an error and changes nothing.
- As in the window, a change works at once, is one undo step, and is kept only after `save` (or `Save=true`, which
  saves every unsaved change). Switching a profile on or off is saved at once. New profiles start switched off.
- While a dialog is open in UCR-Next, changes are refused, so nothing is pulled out from under it.
- `input.simulate` really sends the outputs (keys, mouse, virtual pads) to Windows.
- Only programs of the same Windows user can use it (it goes through the same named pipe as the other commands).

## Live view (View → Live view…, F3)

The **Live view** button next to the mapping switch shows what the active profiles are doing right now —
no need for Windows' game controller panel to check a binding:

- **Virtual controllers (what games see):** each Xbox 360 pad and DualShock 4 that UCR-Next has plugged
  in is drawn with its sticks (a dot moves inside the ring), triggers (bars fill from 0 to 100 %) and
  buttons (light up). Each vJoy device shows its eight axes as bars plus the buttons and POV hats held.
  Keys and mouse buttons held by bindings are listed at the top.
- **Active bindings:** every binding of the active profiles as *input bar → output bar*: centred bars for
  sticks and axes, filling bars for triggers and pedals, lamps for buttons. Bindings switched off by their
  *only while states* are dimmed, and a missing device shows *input not available*.
- **On/off check:** while you move an analog control, the row says **✓ analog** when the output follows
  smoothly, or **⚠ on/off only** when the input goes through many positions but the output only jumps
  between two values — a pedal or stick that has become digital (e.g. a button mode, the Increment mode,
  or a very high linear sensitivity). *Reset the on/off checks* starts over after you change a setting.
- **When a profile turns on** while the UCR-Next window is in front, the live view opens by itself
  (*Settings → When a profile turns on → Open the live view*); with that setting off, a banner says which
  profile became active, with a *Show live view* button. Neither ever appears over a game.

The engine only records these values while the live view is open.

## Binding details and response curves

Click a binding in the list to see everything about it in the **Binding** tab on the right (the
**Devices** tab has the detected devices). The list itself stays short: name, input, output and a small
picture of the response. **Esc** or the **×** closes the details.

- **Input, output and mode** with *Bind…* for the input and any extra inputs the mode needs.
- **Response graph** (analog inputs): the input runs along the bottom (-100 % … +100 %), the output up the
  side, and the blue line is exactly what the engine sends. The dashed line is "unchanged".
  - Drag the **square handle** to set the deadzone (the shaded band).
  - Drag the **round handle** to change the sensitivity.
  - **Click the line** to switch to your own curve and add a point there. Drag points to shape it,
    right-click a point to remove it (up to 12). The curve is smooth and never overshoots your points, and
    the negative half mirrors the positive one.
  - **Presets**: *Straight* (back to plain sensitivity 1), *Precise* (slow near the centre, for aiming and
    steering), *Quick* (strong reaction to small movements), *S-curve*.
  - A **dot** shows where your control is right now, with the input and output in %. While the profile is
    active it uses the engine's real output; otherwise it shows the control's position on the curve.
- **Pedals** (an axis on a trigger with *Full range*): with a custom curve, the curve runs over the whole
  travel — left = released, right = fully pressed — and the deadzone is the start of the press. Without
  one, UCR's maths applies (deadzone and sensitivity around the middle of the axis), as in imported profiles.
- Deadzone, anti-deadzone and sensitivity also have sliders under the graph. Everything else (toggle,
  pulse, axis splitter, states…) is under **More settings…**.

Custom curves are stored in the profile as `"Curve": [{"X":0,"Y":0}, …]` in the binding's settings; a
profile without one is unchanged.

### Mouse movement and Windows' pointer settings

Bindings that move the mouse pointer send relative moves, like a real mouse, so Windows scales them with
its own pointer settings (*Mouse Properties → Pointer Options*). For such a binding the details show:

- **Mouse speed**: roughly how fast the pointer moves on screen, e.g. "Full stick ≈ 1,500 pixels per second
  · half ≈ 750". It includes the binding's response and Windows' pointer speed, so you can compare setups.
- **Windows pointer speed**: the slider position (1–20) and what it does to the moves. The middle (10)
  leaves them as they are; lower slows them down (to 1/32), higher speeds them up (to 3.5×).
- **Enhance pointer precision**: Windows' mouse acceleration. When it's on, fast movements go further than
  slow ones, so the speed shown is only a guide.
- **Ignore Windows pointer speed** (also under *Settings*): cancels out the slider for every binding that
  moves the mouse, so a profile feels the same on any PC. Acceleration can't be cancelled out; turn off
  *Enhance pointer precision* in Windows for exactly the same speed everywhere.
- **Open Windows mouse settings** goes straight to the Pointer Options tab.

## Control layout: arcade panel or controller (View → Control layout…, F2)

Your controls as they really look — an arcade panel, a racing or flight cabinet, or a game controller —
for linking and checking them at the cabinet:

- **Start from…** gives you a ready-made layout to adjust: *Xbox controller*, *2-player arcade panel*
  (with or without trackball and spinner), *4-player arcade panel*, *Racing cabinet* (wheel, gas and brake,
  gear up/down) or *Flight stick and throttle*. Links you already made stay with controls of the same id;
  Ctrl+Z undoes it.
- **Kinds of control** (*Add ▾* or *Kind*): button, start, coin, **joystick** (digital; *Gate* 8-way or
  4-way — a 4-way stick is drawn without diagonals), **analog stick** (X and Y, with an optional button
  in it), trackball, spinner, **pedal or lever** (gas, brake, clutch, throttle) and **wheel** (or rudder).
- **Resize** a selected control by dragging the small square at its corner (or the *Size* slider).
- **Calibration**: after linking a stick, pedal or wheel you move it through its whole range and let it
  go, so the drawing follows it exactly — a pedal that only reaches 60 % still fills up completely, and
  the panel tells you it doesn't reach the end (a binding's sensitivity or curve can stretch it).
  *Calibrate…* repeats it. Calibration is only used for the drawing; bindings are not changed.
- **Live**: sticks show where they are pushed, pedals fill as you press them, wheels turn, and buttons
  light up white.

- **Import from LED-Next…** reads LED-Next's `cabinet.json` (in LED-Next's `config` folder): every
  control with its id (`P1_B1`, `P2_START`…), label, player, kind, position and the panel photo, so you
  don't draw the panel twice. Importing again after moving buttons in LED-Next keeps the links you made here.
- Or build it here: **Add**, drag, arrow keys to nudge (Shift = 10×), Tab to step through the
  controls, Ctrl+D / Ctrl+C / Ctrl+V, Ctrl+Z / Ctrl+Y, Esc to deselect, **Set photo…** and the photo opacity.
- **Link** each control to the input it produces: select it and press *Link…*, then press it on the
  real panel. **Link all…** goes through every control that isn't linked yet, player by player. A
  joystick asks for up, down, left and right; an analog stick for right, down and its button; a pedal to
  be pressed all the way; a wheel to be turned right; a spinner for one turn (per device, so two identical
  spinners are told apart); a trackball for left/right and up/down. Controls that aren't linked yet
  have a dashed orange ring.
- **Live view**: controls light up white while you press them, so a miswired or wrongly linked
  control shows at once.
- **Profile view**: pick a profile at the top and every linked control is labelled with what it does
  in that profile (`A`, `Z`, `LeftX`, `Wheel Down`…; hover for the full list). Select a control to
  change its output or open its settings, or press **Add binding** if it does nothing yet: the new
  binding reads that control and its output list opens (a pedal's binding uses its whole travel on a trigger). Double-click a control does the same.
  Ctrl+S (or **Save profiles**) saves, like Save in the main window.

The panel is saved as `panel.json` (photo in `panel-images`) in `%APPDATA%\UCR-Next`, at once after
each change. Moving or linking controls never changes bindings; only the profile view's output and
Add binding do.

## Controller health check (View → Controller health check…, F4)

Finds problems with your controls and their USB connections, in plain language with what to do.

**Right now** (no input needed):
- **How often UCR-Next reads your controls**: every 4 ms (250 times a second) is normal.
- **USB devices Windows reports problems for** (Device Manager's yellow mark), e.g. "Unknown USB Device
  (Device Descriptor Request Failed)" (code 43), a device that can't start (code 10) or has no driver (code 28).
- **Disconnects since UCR-Next started**, per controller. Dropouts usually mean a loose cable, an unpowered
  hub or Windows switching off USB power to save energy; the advice says how to turn that off.

**Test your controls** (about 30 seconds): leave everything alone for 4 seconds, then move every stick, pedal,
wheel, spinner and trackball all the way and press every button a few times.
- **USB report rate** per device, e.g. "125 Hz — USB adds up to 8 ms" (normal for most arcade encoders) or
  "1000 Hz — up to 1 ms". Mice, spinners and trackballs only report while moving, so move them quickly.
- **Jitter** while untouched (a worn or dirty potentiometer), with the deadzone that hides it.
- **Drift**: a stick that rests off centre, with how to recalibrate it.
- **Range**: an axis that doesn't reach its ends.
- **Double presses**: a button released and pressed again within 25 ms — a worn microswitch.
- **Stuck buttons**: pressed the whole time nothing was touched.

**Copy report** puts everything on the clipboard as text, for a support request. The check can't measure
the total delay from a button to the game reacting (that needs a camera or special hardware); the USB report
rate and UCR-Next's read rate are the parts that can be measured.

## Keyboard: block and swap keys (View → Keyboard: block and swap keys…, F5)

For games and emulators whose keys can't be changed, when your arcade panel sends other keys. The window
shows a full keyboard for the profile picked at the top. Click a key — or press it, on the keyboard or on the
panel, to find which key a panel button sends — and choose what games get:

- **Let it through** — the game gets the key (the default).
- **Block it** — the game never gets the key, e.g. a panel button that sends Tab, which would open MAME's menu.
- **Block it and send another key instead** — then click (or press) the key the game should get, or pick it
  from the list. This adds a normal binding *key → key* with *Block* on, so it also shows in the bindings list.

Blocked keys are red, swapped keys blue with the key they send; keys this profile sends have a green outline,
and keys other bindings read (e.g. a key → Xbox button) an amber one. Hover a key for details.

- It only applies while the profile is active and mapping is on, and to keys from any keyboard (the hook).
  To block keys of one keyboard only, use a binding with an Interception input.
- Keys UCR-Next sends itself always get through, so a key can be blocked and still be sent by a binding.
- Pause can't be blocked, and Ctrl+Alt+Pause keeps working even when Ctrl or Alt is blocked.
- Keys are not blocked while a UCR-Next window is in front: try it in the game, or in Notepad.
- Stored in the profile as `"BlockedKeys": [9, 53]` (Windows virtual-key codes); changes are saved with **Save**,
  and **Undo** works as for any edit.

## New profile from a game's readme (File → New profile from a game's readme…)

Many PC ports, recompilations and emulators have fixed keys, listed in their readme. Paste that text (or open the
file) and UCR-Next builds the profile that makes your arcade panel send those keys. It is read on this PC — no
internet service — and needs your panel in the **Control layout** (F2) with its controls linked (*Link all…*),
so it knows which key each panel control sends.

1. **Paste the controls, or open the readme.** Lines such as `Player 1   Arrow keys = stick, Space or Z = push, 5 = coin`,
   `Fire: Left Ctrl`, `P2: IJKL = move, U - punch`, `Up: W, Down: S, Left: A, Right: D`, `F2   TEST switch`,
   `Throttle W Brake Z`, `1 for coins` or `Steer   Left / Right arrows   Gas / Brake   Up / Down arrows`.
   "Arrow keys", "W A S D" / "WASD" and "IJKL" are read as a stick ("A and D for steering" as a stick with only left
   and right); `Alt+Enter`-style combinations are noted but can't go on one button. Also read:
   - **The controls section only**, when the readme has one (`CONTROLS`, `Keys`, `Controls:`, a Markdown `#` heading…),
     with its sub-headings: `Player 2 keyboard` gives the player, `Cabinet` the shared keys, and lines under an
     operator menu are operator keys.
   - **Key tables** with a column per player or device (`Player 1   Player 2`, `Keyboard P1   Keyboard P2   Xbox pad`).
   - **Gamepad lists** (`Xbox pad   A = touch, Back = coin`, `Xbox: X`, a `DualShock 4` section) never give keys:
     they give each action its pad button, which *Xbox controller per player* then uses.
   - **Settings .ini files** whose `[Controller]` / `[Frontend]` / `[Keys]` sections map pad buttons or keys to actions.
   - **The game's name**: from the readme's title, or from the file's name (`Hot Wheels 2026 Read-Me-First.txt`)
     when the readme doesn't name the game. Rename a readme file to the game's name to help it.
2. **Choose the controls to use.** One tick box per line (or per sub-heading or table column); operator menus, test switches, fullscreen and
   screenshot keys start unticked. The profile is named after the game and, if the readme names the program
   (`chomp.exe`), only active while it is in front. **Game name** is the name your front end (LaunchBox, BigBox…)
   uses — it goes in the profile's Games list and is how LED-Next finds the game; **platform** is optional, for a
   name that is on more than one platform.
3. **Check what each panel control does.** Sticks go to the player's joystick, buttons in readme order to the
   player's buttons 1, 2, 3…, coin and start to that player's coin and start. Each row says whether the
   control already sends the right key, is **swapped** for the game's key, is **blocked** (the panel sends a
   key the game uses for something else — e.g. your P1 start sends 1, which opens the operator menu), or is
   left alone. Change any row with its list. Options:
   - *Give each alternative key its own button*: "Space or Z = push" uses two buttons.
   - *Xbox controller per player*: for games that also take a controller; the panel then drives virtual pads.

**Also light these buttons in LED-Next** (ticked when [LED-Next](https://github.com/QROACHATHOME/LED-Next) is running)
sends the controls the game uses, with what each does, to LED-Next. LED-Next keeps them as the template
"UCR-Next: *game name*" and, when the name matches one game that has no lights of your own, lights them for that
game. When LED-Next isn't running they wait in `%LOCALAPPDATA%\LED-Next\inbox` until it starts. Needs a LED-Next
with this feature (after 0.2.3).

**Create profile** adds it (unsaved, like any new profile) and opens the keyboard view on it to check or
fine-tune; **Save** keeps it. Swaps are ordinary *key → key* bindings with *Block* on, so they show in the
bindings list. A panel stick wired as a joystick (axes) gets half-axis bindings instead.

## Identical devices (two spinners, two sticks)

Each joystick, mouse and keyboard gets an id made of its vendor and product number plus a key
for that one physical device, e.g. `rawmouse:1241:1111@P3A1B2C4D`:

- `@` followed by the device's **USB serial number**, if it reports one. The id is then the same in
  every USB port.
- `@P…`: no serial number (common for spinners and encoders), so the key comes from the **USB port**
  the device is plugged into. The id is the same as long as the device stays in that port.

So two identical spinners keep their identity however Windows happens to list them, after reboots
and after unplugging. (UCR, and UCR-Next before 0.10, numbered them `#1`, `#2` in the order Windows
listed them, so they could swap.) Moving a device without a serial number to another port makes it
show up as a new device instead of taking the other one's place. A device slot (*Settings → Device
slots*) is the quickest way to point your bindings at it again.

Older ids such as `dinput:VID:PID#2` (from earlier versions and from UCR imports) still work: they
mean the n-th of the identical devices in key order. Bind again, or use a device slot, to get the
stable id. After updating, check once that identical devices are the right way round.

## Profile settings: game type, sound, programs, games, devices

Expand **Profile settings** above the bindings list:

- **Game type** — pick *Racing*, *Light gun*, *Fighting*, *Flight*… or type your own. It shows as a tag
  in the profile list, and *Group by game type* (above the list, or the *View* menu) lists the profiles
  under a heading per type, sorted inside each as chosen above the list.
- **Sound when active** — a sound file played each time the profile becomes active while mapping is on:
  when mapping starts, when it is switched on, or when its program comes to the front. ▶ plays it now.
  *Settings → When a profile turns on → Play its activation sound* turns all of them off.
- **Only active while these programs are in front** — `game.exe, emulator.exe`; empty = everywhere.
- **Games that use this profile** — one per line, free text. Shown in the profile list and used by
  `ucrnext game "Daytona USA" --start`, which enables exactly the profile(s) listing that game.
  Handy as a launcher pre-launch command (HyperSpin/RocketLauncher, LaunchBox, Playnite…).
- **Skip this profile while connected** — *Add connected device* picks a plugged-in controller.
  While any listed device is connected the profile is inactive and no virtual controller is created for
  it. Devices are matched by id (see *Identical devices* below) or by name. `ucrnext status` shows "Skipped (device connected)".
- **Wait until its controllers are connected** — see above; `ucrnext status` shows "Waiting for their controllers".
- **Blocked keys** — the keys games never get (or get as another key) while this profile is active; *Block or swap keys on a keyboard…*
  opens the keyboard view (below).

### Virtual pads and leftover ("ghost") controllers

UCR-Next plugs virtual pads in only while an active profile uses them and unplugs them when it no
longer needs them, when mapping is switched off and when it closes. If UCR-Next crashes or is killed,
the ViGEmBus driver unplugs its pads by itself, because they belong to UCR-Next's connection to the
driver. Nothing is left behind, and a missing controller never creates anything.

## Importing UCR profiles

UCR keeps everything in `context.xml` in the folder where `UCR.exe` is. Copy that file to this PC and
use *File → Import → UCR profiles…*, or `ucrnext import path\to\context.xml`.

- Every UCR profile becomes a UCR-Next profile; child profiles are flattened into
  "Parent › Child" with the parent's mappings (child mappings with the same name override them).
- Imported profiles start **disabled** (UCR ran one profile at a time) — tick the ones you want,
  or use `ucrnext solo <profile>` / `ucrnext game <game>`.
- Re-importing the same file updates the bindings and keeps the games, programs, device rules and
  enabled state you added in UCR-Next.
- An import report lists everything that was approximated or skipped.

| UCR | UCR-Next |
|---|---|
| Inputs: XInput, DirectInput (VID/PID + instance), Interception keyboard keys, mouse buttons, mouse movement and wheel | same devices; keyboard/mouse become "any keyboard/mouse" unless you choose per-device — then Interception ids if Interception is running (can block), otherwise Raw Input ids (no driver, can't block; the report lists bindings that blocked in UCR) |
| Inputs with shadow devices | a device slot named after the device, with the shadow devices as extra players (the report notes output shadow devices that aren't simply the next pad / vJoy device) |
| Outputs: ViGEm Xbox 360 and DualShock 4 pads 1–4, vJoy axes/buttons/POV hats, Interception keyboard keys / mouse buttons / mouse movement | virtual Xbox 360 pads P1–P4, DualShock 4 #1–#4, vJoy, SendInput |
| Plugins: Button to Button, Axis to Axis, Axes to Axes, Axis to Button, Button to Axis, Buttons to Axis, Axis Splitter, Axis Merger, Axis Initializer, Button to Event, Button to Filter, Axis to Filter, and HidWizards/UCR-Plugins: Axes to Axes (Rotation), Axes to Axes (Trim), Axes Range to Button, Axis to Axis Increment, Button to Buttons (Long Press), Delta to Axis, Delta to Buttons, Axis to Delta, Event to Button, FPV Angle Mix, Reversible Throttle | converted to the binding modes above with the same maths as UCR (deadzones incl. circular, anti-deadzone, UCR's sensitivity curve, full-range triggers, timers) |
| Block flag on inputs | *Block* on keyboard/mouse bindings |
| Plugin filters | *Only while states* on the bindings; Button/Axis to Filter become *SetState* bindings. Unlike UCR, a binding switched off by a state releases its output instead of freezing it |
| Events | mouse wheel up/down/left/right: Button to Event → wheel output (one notch per press/release), Event to Button → a pulse of the hold time |
| Axis to Axis Increment, *Continue Mode* on / off | *Increment* mode: on = the output keeps moving while the axis is held; off = it moves one step each time the axis changes (the binding's *Keep moving while held* setting). The import report points these bindings out, because a pedal or stick in this mode never returns by itself — use *Direct* for a normal analog pedal |
| Not converted (reported) | unknown third-party plugins |

## Replacing UCR.exe (frontends keep working)

Frontends and launch scripts that start the original UCR with a profile keep working unchanged:

```
UCR.exe --profile "Parent,Child"      (also -p, /p, --profile=…, -p:…)
```

UCR-Next ships a copy of itself named `UCR.exe` that understands this. As UCR does, the name is
matched without regard to case, a comma separates a child profile from its parent, and if the
child isn't found the deepest profile that matched is used. UCR-Next then enables only that
profile, turns mapping on and stays in the background (tray), so no window pops up over the game.
If UCR-Next is already running, the new `UCR.exe` passes the request to it and exits, as UCR does.
Closing or killing `UCR.exe` stops mapping, and its virtual pads are unplugged.

**Install in place of UCR**

1. Close UCR.
2. Rename UCR's folder, e.g. `C:\UCR` → `C:\UCR-original`. Nothing in it is changed or deleted.
3. Unzip UCR-Next (the portable zip) into a new folder with the old name (`C:\UCR`). It contains `UCR.exe`.
   (Setup also works: choose `C:\UCR` as the install folder. An installed UCR-Next has `UCR.exe` too.)
4. Copy `context.xml` from `C:\UCR-original` into `C:\UCR`. The first time a profile is asked for
   that UCR-Next doesn't have, it imports this file once and tries again. You can also import it
   yourself (*File → Import → UCR profiles…*), for example to choose per-device keyboards.
5. Test it with `C:\UCR\UCR.exe -p "Your profile"`, then `ucrnext status`.

**Roll back:** exit UCR-Next (tray icon → Exit, or `ucrnext quit`), rename `C:\UCR` to `C:\UCR-Next`
(or delete it), and rename `C:\UCR-original` back to `C:\UCR`. UCR-Next's own profiles and settings
live in `%APPDATA%\UCR-Next`, not in the program folder, so both stay as they were.

## Running in the background / with Windows

*Settings → Start with Windows (hidden)*, or `ucrnext autostart …`:

- **At logon**: adds `UCR-Next.exe --background --start` (or `UCR.exe`, see below) to your user's Run key. No admin needed.
- **At logon, as administrator**: creates a Task Scheduler task (logon trigger, highest privileges,
  no time limit, runs on battery). One UAC prompt. Choose this if your games run as administrator —
  Windows does not let a normal program send input to an elevated one. When it runs elevated,
  run `ucrnext` from an elevated prompt as well.

**`UCR-Next.exe` or `UCR.exe`?** They are the same app; only the name of the running program differs.
Choose `UCR.exe` if a script or frontend checks whether `UCR.exe` is running and would otherwise start it
again. Closing or killing `UCR.exe` then closes UCR-Next too. You choose in Setup when you tick *Start
UCR-Next in the background when I log on*, in the same Settings menu, or with
`ucrnext autostart logon --program ucr`. It applies from the next logon. Setup shows what is set now, and
running it again keeps *as administrator*.

**Why not a Windows service?** Services run in an isolated session (session 0) that has no access to
your keyboard, mouse, or desktop, so a service can neither read your physical input nor send
key presses to your games. The logon task gives the same "always on, no window" behaviour while
running on your desktop where remapping works.

To start it hidden yourself (a launcher, a shortcut): `UCR-Next.exe --silent`, or `ucrnext launch --silent`.
It goes straight to the tray; the window is never shown.

Related settings: *Start mapping when UCR-Next starts*, and under *Settings → Tray icon*: *Show tray icon*,
*Keep running in the tray when the window is closed*, *Minimize to the tray (not the taskbar)* — the minimize button then hides
the window, and double-clicking the tray icon brings it back as it was. Settings are stored in
`%APPDATA%\UCR-Next\settings.json`.

## Quick start

The easiest way: **File → New profile with the wizard**, then press each control when it asks.
By hand:

1. Plug in your controller; it appears under **Detected devices**.
2. **+ Binding**, press **A** on the pad, choose **Key: Space** as output.
3. **+ Binding**, push the left stick fully right, choose **Xbox 360: LeftX** (or a vJoy axis).
   Click the binding and drag the deadzone handle (or slider) to about 15 % if the stick drifts.
4. Optional: type `game.exe` under *Only active while these programs are in front*, or use
   *Add running program*.
5. **Start mapping** and try it. Check the virtual pad in `joy.cpl`.
6. **Save** (Ctrl+S) when you're happy, or **Revert** to go back to what was saved.

## Project layout

```
src/UcrNext.Core      engine (net8.0, no Windows deps): model, axis shaping, MappingEngine
                      (per-app filter, blocking, Xbox/vJoy aggregation), EngineRunner (250 Hz),
                      ProfileStore, AppSettings, CommandProcessor + named-pipe transport
src/UcrNext.Devices   Windows: XInput, DirectInput (Vortice), WinMM fallback, keyboard/mouse hooks,
                      Interception, SendInput, ViGEm, vJoy, foreground watcher, autostart
src/UcrNext.App       WPF UI (Fluent look via WPF-UI), tray icon, background mode, single instance, pipe server
src/UcrNext.Cli       ucrnext.exe
tests/UcrNext.Core.Tests  xUnit tests (engine, per-app, blocking, vJoy, commands, storage)
```

## Known limitations

- Blocking applies to keyboard keys and mouse buttons, not to gamepads (that would need HidHide).
- "Any keyboard" key mappings don't fire while UCR-Next's own window has focus (Windows stops
  feeding the keyboard hook to a program that registered Raw Input keyboards while it is in front).
  Press-to-bind is not affected, and games/other programs in front work normally.
- Press-to-bind writes what it saw to `%LOCALAPPDATA%\UCR-Next\bind-debug.log` — attach it when
  reporting a binding problem.
- Third-party XInput pads may appear twice (XInput and DirectInput); bind the XInput one.
- DirectInput reports only the axes a device exposes to DirectInput, which can be fewer than vJoy's
  own configuration shows.
- No plugin system yet.

## License

MIT — see [LICENSE](LICENSE). UCR-Next contains no code from UCR; UCR's open-source code was only read to understand its `context.xml` format and plugin behaviour so profiles import faithfully. Third-party drivers (ViGEmBus, vJoy, Interception) are not included and keep their own licenses.
