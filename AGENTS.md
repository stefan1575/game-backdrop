# Game backdrop

A Windows tray app: when a game on the user's list runs **windowed**, it strips the game's title
bar and border, centres it at its own size, and blacks out the rest of that monitor, taskbar
included, for full immersion. A game that fills its screen (fullscreen or borderless) is left to
its own native mode. The spec is the GitHub issue labelled `spec`; its tickets are sub-issues.

Windows only (2026-11-15): Linux was considered and dropped, because Wayland doesn't let
an outside app move another app's window, so a shared backend wouldn't come for free.

Commit after every completed step, with a message that says what changed and why.

## Build and test

C# on .NET 10 (WinForms). `global.json` pins the SDK (11.0.100, Scoop's `dotnet-sdk`); the
check finds it even when the `dotnet` first on PATH has no SDKs. For a bare `dotnet` in this shell:
`$env:PATH = "$env:USERPROFILE\scoop\apps\dotnet-sdk\current;$env:PATH"`.

```
node check.mjs                               # the one check: must pass before handing over
dotnet build
dotnet test
dotnet publish src/GameBackdrop -c Release   # single-file exe
pwsh -NoProfile -File strict/check.ps1       # strict rules alone
```

`node check.mjs` restores in locked mode (each project's `packages.lock.json` is committed), then
runs the strict rules, build and publish, unit tests and desktop tests (the Windows tests), stopping
at the first failure with its cause in the last lines. A part whose inputs haven't changed since
it passed is skipped; passes are kept in `~/.cache/game-backdrop/passes/` only when
`ORCHESTRATOR_TRUSTED=1`, and `CHECK_FULL=1` reuses none. A new file outside every part's paths
reruns everything until `check.mjs` names it (a part's paths, or the "affects no check" list).
Two checkouts can run it at once; their desktop tests take turns, since they share one desktop.

Every analyzer and style rule is on. Compiler warnings fail the build; analyzer, style and
suppression findings are counted against `strict/baseline.json`, which must equal them and may
only shrink: new code adds none, and no suppression (`#pragma`, `[SuppressMessage]`, `NoWarn`, a
lowered severity, a null-forgiving `!`) gets through. A count below the baseline fails too, so
after fixing old findings run `strict/check.ps1 -Prune` in the same change to lower the counts. Core may not use P/Invoke, `Microsoft.Win32` or WinForms. See `strict/README.md`.

Checking the real Win32 path by hand: `tools/TestWindow` is a stand-in game (keys W windowed,
F borderless fullscreen, R next size; or `--mode fullscreen`, `--size 1280x720`). List its exe
in a settings file and start the app with `--settings <path>` to leave the real
`%APPDATA%\GameBackdrop\settings.json` alone; such a run also keeps its Start at logon shortcut in
a `Startup` folder beside that settings file, never in the real Startup folder, and its Always
run as administrator task under its own name (`ScheduledTask.NameFor`), never the real one. It
acts on and shows only programs inside that settings file's folder (`ProgramScope`), so copy
TestWindow into that folder before listing it. Such a test copy runs beside Stefan's real copy
(a GitHub release exe in `%LOCALAPPDATA%\Programs\GameBackdrop`; leave it running) and is told
apart by its tray icon's orange corner, its tooltip and menu starting "TEST COPY". Use only that
icon, never the plain one.

**Screen rule.** Tests that open TestWindow windows run anytime, from any thread. Anything that
takes over the screen (running the app, the safe run, screenshots, an admin game) is the lead
thread's alone, on virtual desktop 2 (Stefan has 3 desktops on one 2560x1440 monitor): start from
desktop 1, Ctrl+Win+Right there and Ctrl+Win+Left when done (`keybd_event`), confirming each switch
lands on the expected ID in `HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops`
(`VirtualDesktopIDs`, `CurrentVirtualDesktop`). The safe run does this itself. A worker thread runs
the tests and the one check, and says in its PR what it couldn't run. A game running as
administrator needs a UAC prompt only Stefan can answer: ask him.

The safe run and the screenshot command (`Get-Help tools/safe-run.ps1` for the details):

```
pwsh -NoProfile -File tools/safe-run.ps1 start [-TestWindowArgs '--size 1280x720']
pwsh -NoProfile -File tools/safe-run.ps1 capture -Out <png> -Of game|app|monitor [-Title <text>]
pwsh -NoProfile -File tools/safe-run.ps1 stop      # always, also after a failure; rerun if it says so
pwsh -NoProfile -File tools/proof.ps1 -Pr <n> <files...>
```

`start`, from desktop 1, builds, makes a fresh randomly named scratch folder in `%TEMP%` holding
only its copies of the app and two TestWindows and a settings file listing one of them, switches
to desktop 2 and starts that test copy and both TestWindows (the second, not on the list, is for
"Add from open windows"). The folder rule keeps the test copy to those copies, so every screen can
be used in the ordinary way. `capture` never copies the screen: it prints our own windows from
their own pixels (`monitor` draws the game on black, as the backdrop shows it). `stop` quits the
test copy through its own quit signal (never killing it), closes only the processes it started,
switches back to desktop 1 and deletes the scratch folder; what it couldn't finish it keeps for
the next `stop`. After **Always run as administrator** hands over to an elevated test copy,
`stop` and `capture` follow that copy, but only an administrator PowerShell can make it quit, so
run that `stop` from one. `proof.ps1` commits the pictures to `pr-<n>/` on the orphan branch `evidence`
without touching your checkout, pushes, and prints the PR's Markdown
(`https://github.com/stefan1575/game-backdrop/blob/<commit>/pr-<n>/<file>?raw=true`).

A game running as administrator can be stood in for without a UAC prompt: run a copy of the
app at Low integrity (`icacls <copy>\GameBackdrop.exe /setintegritylevel low`, then start it)
beside a normal TestWindow. Windows refuses its restyle with the same access denied an elevated
game gives a normal app, though a Low app's tray notice may not show. Start it detached
(`cmd /c start`): a shell call that starts it directly can hang.

Layout: `src/GameBackdrop.Core` (no Win32: settings, game list, classifier, placement, and the
`BackdropController` over the `IWindowSystem` port, and `StartAtLogon` over the
`IStartupShortcut` port), `src/GameBackdrop.Windows` (the Win32
side of both ports), `src/GameBackdrop` (tray app), `tests/GameBackdrop.Core.Tests` (a `FakeWindowSystem`
drives the controller), `tests/GameBackdrop.Windows.Tests` (the Win32 port against real
`TestWindow` windows; `dotnet test` briefly opens a few of them, and they need the solution
built first in the same configuration).

## Ground rules

- **Never inject into a game.** The app only moves, restyles and orders a game's window from the
  outside (Win32 calls on its handle), the same as Borderless Gaming does. Anti-cheat (Dota 2's
  VAC) must have nothing to object to: no DLL injection, no hooks inside the game's process, no
  memory reads.
- **Always put a game back.** Whatever the app changed on a game window (style, position) is
  restored when the game, the app, or the backdrop for that game stops.
- The decisions (fullscreen or windowed, where to centre, which monitor) live in a core with no
  Win32 calls, so they're unit-tested; the Win32 layer stays thin.

## Agent docs

### Issue tracker

Issues and the spec live in this repo's GitHub Issues (`gh`). See `docs/agents/issue-tracker.md`.

### Triage labels

The five default labels: `needs-triage`, `needs-info`, `ready-for-agent`, `ready-for-human`,
`wontfix`. See `docs/agents/triage-labels.md`.

### Domain docs

Before exploring code, read `docs/agents/domain.md` for the repo's optional glossary and ADRs.
