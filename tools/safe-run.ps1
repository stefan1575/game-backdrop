<#
.SYNOPSIS
The safe run: a test copy of the app and a stand-in game on virtual desktop 2, leaving the real
copy, the real settings, the real Startup folder and the real scheduled task alone.

.DESCRIPTION
  safe-run.ps1 start [-TestWindowArgs '--size 1280x720']   build, switch to desktop 2, start both
  safe-run.ps1 capture -Out <png> -Of game|app|monitor      a picture of only our own pixels
  safe-run.ps1 stop                                          quit, close, clean up, back to desktop 1

`start` runs only from virtual desktop 1. It builds the app (publish) and TestWindow, then makes
a fresh, randomly named scratch folder under %TEMP% (game-backdrop-safe-run-<random>) holding only
its own copy of the app, two copies of TestWindow and a settings file listing one of them (with a
hotkey of its own). It switches to desktop 2 (Ctrl+Win+Right, confirmed against the registry's
desktop list), starts the app with `--settings <scratch>\settings.json` detached, then TestWindow,
then the second TestWindow (`fixture`, not on the list) for "Add from open windows".

A copy with its own settings file is a test copy: it has its own single-instance mutex and
signals, Startup folder and scheduled task, so it runs beside the real copy, and it acts on and
shows only programs inside its settings file's folder, which here holds nothing but the scratch
copies. It is the tray icon with the orange corner, whose tooltip and menu start with "TEST
COPY": use only that one, never the plain icon (the real copy). Drive it from there; run `stop`
when done. A `start` that fails part way stops what it started; a `start` while a run is going is
refused and leaves that run alone. The run's state lives in %TEMP%\game-backdrop-safe-run.json,
outside the scratch folder.

`stop` asks that copy to quit through its own quit signal (it puts its game back first) and
waits; it never kills it, since a copy that can't put its game back stays up on purpose. It
closes both TestWindows, switches back to the desktop it started from (each switch confirmed) and
deletes the scratch folder. Whatever it couldn't finish stays in the state file, so running
`stop` again picks up there. It warns if the run left its own scheduled task behind (turning on
"Always run as administrator" needs a UAC prompt only Stefan can answer). That handover replaces
the test copy with an elevated one from the same scratch exe; `stop` and `capture` follow it. A
normal shell can't signal an elevated copy, so `stop` then keeps the run (scratch folder
included) and asks for a rerun from an administrator PowerShell.

A saved process is used (signalled, closed or captured) only while its path and start time still
match the one this run started, so a reused process id never reaches another program.

`capture` never shows another program, because it never copies the screen: `game` and `app`
print one of our windows from its own pixels (PrintWindow); `monitor` is the game's monitor as
the backdrop shows it, a black canvas with the game's own pixels at its place on that monitor.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)][ValidateSet('start', 'stop', 'capture', 'status')][string]$Command,
    [string]$TestWindowArgs = '',
    [string]$Out,
    [ValidateSet('game', 'app', 'monitor')][string]$Of = 'game',
    # For `capture -Of app`: the window whose title contains this (default: the frontmost one that isn't the backdrop).
    [string]$Title
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$temp = [IO.Path]::GetTempPath()
# Outside the scratch folder, so the folder holds only the app's copies and its settings.
$stateFile = Join-Path $temp 'game-backdrop-safe-run.json'
# Each run's scratch folder: game-backdrop-safe-run-<random>, directly in %TEMP%.
$scratchPattern = '^game-backdrop-safe-run-[a-z0-9]{12}$'
# Not the real copy's Ctrl+Alt+B, so both can hold a hotkey.
$hotkey = 'Ctrl+Alt+Shift+F11'

if (-not ('SafeRun.Native' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SafeRun
{
    public static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        private delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, IntPtr lParam);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, System.Text.StringBuilder text, int max);
        [DllImport("user32.dll")] private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern uint GetLongPathName(string shortPath, System.Text.StringBuilder longPath, uint size);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, System.Text.StringBuilder name, ref uint size);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr process, out long created, out long exited, out long kernel, out long user);

        /// <summary>
        /// A process's exe path and start time (UTC ticks), or null if it's gone. Limited query
        /// access only, which a normal shell has even on a copy running as administrator.
        /// </summary>
        public static object[] Identity(int pid)
        {
            var h = OpenProcess(0x1000, false, (uint)pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            try
            {
                var name = new System.Text.StringBuilder(32768);
                var size = (uint)name.Capacity;
                long created, exited, kernel, user;
                if (!QueryFullProcessImageName(h, 0, name, ref size) || !GetProcessTimes(h, out created, out exited, out kernel, out user)) return null;
                return new object[] { name.ToString(), DateTime.FromFileTimeUtc(created).Ticks };
            }
            finally { CloseHandle(h); }
        }

        /// <summary>The path with any 8.3 short names spelled out, as a process's exe path is.</summary>
        public static string LongPath(string path)
        {
            var text = new System.Text.StringBuilder(32768);
            var length = GetLongPathName(path, text, (uint)text.Capacity);
            if (length == 0 || length >= text.Capacity) throw new System.ComponentModel.Win32Exception();
            return text.ToString();
        }

        public static void Keys(byte[] down)
        {
            foreach (var k in down) keybd_event(k, 0, 0, UIntPtr.Zero);
            for (var i = down.Length - 1; i >= 0; i--) keybd_event(down[i], 0, 2, UIntPtr.Zero);
        }

        /// <summary>The visible, not minimised top-level windows of these processes, front first.</summary>
        public static List<IntPtr> WindowsOf(uint[] pids)
        {
            var found = new List<IntPtr>();
            EnumWindows((h, _) =>
            {
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                if (Array.IndexOf(pids, pid) >= 0 && IsWindowVisible(h) && !IsIconic(h)) found.Add(h);
                return true;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>Left, top, width, height.</summary>
        public static int[] RectOf(IntPtr h)
        {
            RECT r;
            GetWindowRect(h, out r);
            return new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
        }

        public static string TitleOf(IntPtr h)
        {
            var text = new System.Text.StringBuilder(512);
            GetWindowText(h, text, text.Capacity);
            return text.ToString();
        }

        /// <summary>The monitor's left, top, width, height.</summary>
        public static int[] MonitorOf(IntPtr h)
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            GetMonitorInfo(MonitorFromWindow(h, 2), ref info);
            var r = info.rcMonitor;
            return new[] { r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top };
        }

        /// <summary>Paint the window from its own pixels (PW_RENDERFULLCONTENT) into hdc, whatever is over it.</summary>
        public static bool Print(IntPtr h, IntPtr hdc) { return PrintWindow(h, hdc, 2); }
    }
}
'@
}
# Rects and pictures in physical pixels (per-monitor aware v2).
$null = [SafeRun.Native]::SetProcessDpiAwarenessContext([IntPtr]::new(-4))

Add-Type -AssemblyName System.Drawing

function Save-Window([IntPtr]$window, [string]$path) {
    $r = [SafeRun.Native]::RectOf($window)
    $bitmap = [Drawing.Bitmap]::new($r[2], $r[3])
    try {
        $g = [Drawing.Graphics]::FromImage($bitmap)
        $hdc = $g.GetHdc()
        try { $printed = [SafeRun.Native]::Print($window, $hdc) } finally { $g.ReleaseHdc($hdc); $g.Dispose() }
        if (-not $printed) { throw 'PrintWindow failed.' }
        $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bitmap.Dispose() }
}

# The monitor as the backdrop shows it: black, with the window's own pixels at its place. No screen copy.
function Save-OnBlack([IntPtr]$window, [int[]]$monitor, [string]$path) {
    $r = [SafeRun.Native]::RectOf($window)
    $canvas = [Drawing.Bitmap]::new($monitor[2], $monitor[3])
    $own = [Drawing.Bitmap]::new($r[2], $r[3])
    try {
        $g = [Drawing.Graphics]::FromImage($own)
        $hdc = $g.GetHdc()
        try { $printed = [SafeRun.Native]::Print($window, $hdc) } finally { $g.ReleaseHdc($hdc); $g.Dispose() }
        if (-not $printed) { throw 'PrintWindow failed.' }
        $g = [Drawing.Graphics]::FromImage($canvas)
        try {
            $g.Clear([Drawing.Color]::Black)
            $g.DrawImageUnscaled($own, $r[0] - $monitor[0], $r[1] - $monitor[1])
        }
        finally { $g.Dispose() }
        $canvas.Save($path, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $own.Dispose(); $canvas.Dispose() }
}

function Get-CurrentDesktop {
    $bytes = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops').CurrentVirtualDesktop
    if (-not $bytes) { throw 'No CurrentVirtualDesktop in the registry: is there more than one virtual desktop?' }
    ([guid]::new([byte[]]$bytes)).ToString()
}

# The virtual desktops in order, desktop 1 first.
function Get-DesktopIds {
    $bytes = [byte[]](Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops').VirtualDesktopIDs
    if (-not $bytes -or $bytes.Length % 16) { throw 'No VirtualDesktopIDs in the registry: is there more than one virtual desktop?' }
    @(for ($i = 0; $i -lt $bytes.Length; $i += 16) { ([guid]::new([byte[]]$bytes[$i..($i + 15)])).ToString() })
}

# Ctrl+Win+Right / Left, then wait for the registry to name the desktop next to this one that way.
function Switch-Desktop([ValidateSet('Right', 'Left')][string]$Direction) {
    $ids = Get-DesktopIds
    $before = Get-CurrentDesktop
    $at = [array]::IndexOf($ids, $before)
    $target = if ($Direction -eq 'Right') { $at + 1 } else { $at - 1 }
    if ($at -lt 0 -or $target -lt 0 -or $target -ge $ids.Count) { throw "No desktop to the $Direction of $before." }
    $arrow = if ($Direction -eq 'Right') { 0x27 } else { 0x25 }
    [SafeRun.Native]::Keys([byte[]](0xA2, 0x5B, $arrow))
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 50
        $now = Get-CurrentDesktop
        if ($now -eq $ids[$target]) { return $now }
        if ($now -ne $before) { throw "Ctrl+Win+$Direction went to $now, not desktop $($target + 1) ($($ids[$target]))." }
    }
    throw "Ctrl+Win+$Direction didn't change the virtual desktop (still $before)."
}

# One confirmed switch at a time until the registry names this desktop.
function Restore-Desktop([string]$id) {
    for ($i = 0; $i -lt 5; $i++) {
        $ids = Get-DesktopIds
        $want = [array]::IndexOf($ids, $id)
        if ($want -lt 0) { throw "Desktop $id is gone." }
        $at = [array]::IndexOf($ids, (Get-CurrentDesktop))
        if ($at -eq $want) { return }
        $null = Switch-Desktop $(if ($at -gt $want) { 'Left' } else { 'Right' })
    }
    throw "Couldn't get back to desktop $id."
}

# The process this run started, only while its path and start time still match: a reused id is someone else's.
function Get-OwnProcess($saved) {
    if (-not $saved) { return $null }
    $id = [SafeRun.Native]::Identity([int]$saved.pid)
    if (-not $id -or $id[0] -ne $saved.path -or [long]$id[1] -ne [long]$saved.started) { return $null }
    Get-Process -Id $saved.pid -ErrorAction SilentlyContinue
}

function Get-StartedProcess([Diagnostics.Process]$p) {
    $id = [SafeRun.Native]::Identity($p.Id)
    $p.Refresh()
    if (-not $id -or $p.HasExited) { throw "$($p.StartInfo.FileName) exited at once." }
    [ordered]@{ pid = $p.Id; path = $id[0]; started = [long]$id[1] }
}

# The test copy that runs now. "Always run as administrator" hands over to an elevated copy of the
# same scratch exe with the same settings, and the one this run started exits. A copy started no
# earlier from the very exe this run made (no other program has it) is that one: the saved entry
# moves to it, path and start time and all, so stop and capture follow the handover.
function Resolve-App($state) {
    if (-not $state.app) { return $null }
    if ($p = Get-OwnProcess $state.app) { return $p }
    $name = [IO.Path]::GetFileNameWithoutExtension($state.app.path)
    $next = Get-Process -Name $name -ErrorAction SilentlyContinue | ForEach-Object {
        $id = [SafeRun.Native]::Identity($_.Id)
        if ($id -and $id[0] -eq $state.app.path -and [long]$id[1] -ge [long]$state.app.started) {
            [pscustomobject]@{ process = $_; saved = [ordered]@{ pid = $_.Id; path = $id[0]; started = [long]$id[1] } }
        }
    } | Sort-Object { $_.saved.started } | Select-Object -First 1
    if (-not $next) { return $null }
    Write-Host "safe-run: the test copy is now pid $($next.saved.pid) (it handed over, as Always run as administrator does)."
    $state.app = $next.saved
    Write-State $state
    $next.process
}

# Whether a copy with this run's quit signal is still up, seen or not: the signal lasts as long as it does.
function Test-QuitEvent([string]$settings) {
    $quit = $null
    try {
        if (-not [Threading.EventWaitHandle]::TryOpenExisting((Get-QuitEventName $settings), [ref]$quit)) { return $false }
        $quit.Dispose()
        $true
    }
    catch [UnauthorizedAccessException] { $true }
}

# The app's names for a settings scope: SingleInstance.QuitEventNameFor and ScheduledTask.NameFor.
function Get-ScopeHash([string]$settings) {
    $hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($settings.ToUpperInvariant()))
    [Convert]::ToHexString($hash, 0, 4)
}
function Get-QuitEventName([string]$settings) { "Local\GameBackdrop.Quit.test-$(Get-ScopeHash $settings)" }
function Get-TaskName([string]$settings) { "Always as administrator ($env:USERDOMAIN $env:USERNAME) test $(Get-ScopeHash $settings)" }

function Read-State {
    if (-not (Test-Path $stateFile)) { return $null }
    Get-Content $stateFile -Raw | ConvertFrom-Json
}

function Write-State($state) {
    $state | ConvertTo-Json | Set-Content $stateFile -Encoding utf8
}

function Invoke-Checked([string]$what, [scriptblock]$run) {
    $output = & $run 2>&1
    if ($LASTEXITCODE -ne 0) {
        $output | Select-Object -Last 30 | ForEach-Object { Write-Host $_ }
        throw "$what failed (exit $LASTEXITCODE)."
    }
}

function Find-Dotnet {
    $scoop = Join-Path $env:USERPROFILE 'scoop\apps\dotnet-sdk\current\dotnet.exe'
    if (Test-Path $scoop) { return $scoop }
    (Get-Command dotnet).Source
}

function Start-SafeRun {
    $ids = Get-DesktopIds
    $here = Get-CurrentDesktop
    if ($ids.Count -lt 2) { throw 'The safe run needs a virtual desktop 2.' }
    if ($here -ne $ids[0]) { throw "Run start from virtual desktop 1 ($($ids[0])); this is desktop $([array]::IndexOf($ids, $here) + 1) ($here)." }
    $dotnet = Find-Dotnet
    Write-Host 'safe-run: building the app and TestWindow'
    Invoke-Checked 'dotnet publish' { & $dotnet publish (Join-Path $repo 'src/GameBackdrop') -c Release -nologo -v q }
    Invoke-Checked 'dotnet build TestWindow' { & $dotnet build (Join-Path $repo 'tools/TestWindow') -c Release -nologo -v q }

    # A new folder every run (New-Item fails on one that exists), with a long path: the test copy's
    # folder rule compares it with its programs' exe paths, which never use 8.3 short names.
    $name = 'game-backdrop-safe-run-' + [IO.Path]::GetFileNameWithoutExtension([IO.Path]::GetRandomFileName()) +
        [IO.Path]::GetFileNameWithoutExtension([IO.Path]::GetRandomFileName()).Substring(0, 4)
    $scratch = [SafeRun.Native]::LongPath((New-Item -ItemType Directory (Join-Path $temp $name)).FullName)
    $settingsFile = Join-Path $scratch 'settings.json'
    $state = [ordered]@{ scratch = $scratch; settings = $settingsFile; startDesktop = $null; desktop = $null; app = $null; game = $null; fixture = $null }
    Write-State $state

    # Copies, so a build during the run can't hit a locked exe, and only this TestWindow is on the list.
    $appExe = Join-Path $scratch 'app\GameBackdrop.exe'
    $null = New-Item -ItemType Directory (Join-Path $scratch 'app')
    Copy-Item (Join-Path $repo 'src/GameBackdrop/bin/Release/net10.0-windows/win-x64/publish/GameBackdrop.exe') $appExe
    Copy-Item (Join-Path $repo 'tools/TestWindow/bin/Release/net10.0-windows/win-x64') (Join-Path $scratch 'game') -Recurse
    $gameExe = Join-Path $scratch 'game\TestWindow.exe'
    # Not on the list: a window "Add from open windows" can offer (it offers only the scratch folder's).
    Copy-Item (Join-Path $repo 'tools/TestWindow/bin/Release/net10.0-windows/win-x64') (Join-Path $scratch 'fixture') -Recurse
    $fixtureExe = Join-Path $scratch 'fixture\TestWindow.exe'

    @{ hotkey = $hotkey; games = @(@{ exePath = $gameExe; displayName = 'TestWindow'; enabled = $true; keepMouseInside = $true }) } |
        ConvertTo-Json -Depth 4 | Set-Content $settingsFile -Encoding utf8

    # Kept until stop confirms the return, so a failed switch back can be retried.
    $state.startDesktop = Get-CurrentDesktop
    Write-State $state
    if ($state.startDesktop -ne $ids[0]) { throw "Left desktop 1 during the build (now $($state.startDesktop)); not starting." }
    $state.desktop = Switch-Desktop Right
    Write-State $state
    if ($state.desktop -ne $ids[1]) { throw "On $($state.desktop), not desktop 2 ($($ids[1])); not starting." }
    Write-Host "safe-run: on desktop 2 ($($state.desktop)), from desktop 1 ($($state.startDesktop))"

    # Detached (ShellExecute, no inherited handles), so this shell doesn't wait on it.
    $app = Start-Process $appExe -ArgumentList '--settings', "`"$settingsFile`"" -PassThru
    if (-not $app) { throw 'The test copy of the app did not start.' }
    $state.app = Get-StartedProcess $app
    Write-State $state

    $gameArgs = @($TestWindowArgs -split ' ' | Where-Object { $_ })
    $game = if ($gameArgs) { Start-Process $gameExe -ArgumentList $gameArgs -PassThru } else { Start-Process $gameExe -PassThru }
    $state.game = Get-StartedProcess $game
    Write-State $state
    $fixture = Start-Process $fixtureExe -ArgumentList '--size', '640x480' -PassThru
    $state.fixture = Get-StartedProcess $fixture
    Write-State $state

    Write-Host "safe-run: app (pid $($state.app.pid)) runs with --settings $settingsFile; TestWindow (pid $($state.game.pid)) is its only game; fixture TestWindow (pid $($state.fixture.pid)) is for Add from open windows."
    Write-Host 'safe-run: the test copy is the tray icon with the orange corner (tooltip and menu start TEST COPY); never use the plain one.'
    Write-Host 'safe-run: TestWindow keys: W windowed, F borderless fullscreen, R next size. Stop with: safe-run.ps1 stop'
}

function Stop-SafeRun {
    $state = Read-State
    if (-not $state) {
        Write-Host 'safe-run: no safe run is going.'
        return
    }
    # What's left goes back into the state file, so running stop again picks up there.
    $unfinished = @()

    # The entry is cleared only once no copy for this run is up, so the scratch folder (its exe) and
    # the entry outlive it, and a retry can still find it.
    $elevate = 'It runs as administrator (after Always run as administrator): run stop again from an administrator PowerShell, which can signal it.'
    # A few rounds: a copy can hand over to an elevated one while it's being asked to quit.
    for ($round = 0; $state.app -and -not $unfinished -and $round -lt 3; $round++) {
        $app = Resolve-App $state
        if (-not $app) {
            # Gone, unless its quit signal is still up: then a copy this shell can't see runs on.
            if (Test-QuitEvent $state.settings) { $unfinished += "The test copy is still running, but this shell can't see it. $elevate" }
            else { $state.app = $null; Write-State $state }
            break
        }
        # Its own quit signal: it puts its game back, then exits. Never the real copy's.
        $quit = $null
        try {
            if ([Threading.EventWaitHandle]::TryOpenExisting((Get-QuitEventName $state.settings), [ref]$quit)) {
                $null = $quit.Set()
                $quit.Dispose()
            }
        }
        catch [UnauthorizedAccessException] {
            $unfinished += "The test copy (pid $($app.Id)) can't be asked to quit from this shell. $elevate"
            break
        }
        # Never killed: a copy that can't put its game back stays up on purpose.
        try { $gone = $app.WaitForExit(30000) }
        catch { $unfinished += "Can't wait for the test copy (pid $($app.Id)): $($_.Exception.Message) $elevate"; break }
        if (-not $gone) {
            $unfinished += "The test copy (pid $($app.Id)) hasn't quit after 30 s; it stays up when it can't put its game back. See its tray notice, then run stop again."
        }
        # Gone: the next round looks for a copy it handed over to, and clears the entry if there's none.
    }
    if ($state.app -and -not $unfinished) { $unfinished += 'The test copy kept handing over; run stop again.' }

    foreach ($name in 'game', 'fixture') {
        if (-not $state.$name) { continue }
        $window = Get-OwnProcess $state.$name
        if ($window) {
            $null = $window.CloseMainWindow()
            if (-not $window.WaitForExit(5000)) { $window.Kill(); $null = $window.WaitForExit(5000) }
        }
        $state.$name = $null
        Write-State $state
    }

    if (Get-ScheduledTask -TaskPath '\Game Backdrop\' -TaskName (Get-TaskName $state.settings) -ErrorAction SilentlyContinue) {
        Write-Warning "safe-run: the run left its own task '\Game Backdrop\$(Get-TaskName $state.settings)' (not the real one); removing it needs administrator."
    }

    if ($state.startDesktop) {
        try {
            Restore-Desktop $state.startDesktop
            Write-Host "safe-run: back on desktop $($state.startDesktop)"
            $state.startDesktop = $null
            $state.desktop = $null
            Write-State $state
        }
        catch { $unfinished += "Not back on desktop $($state.startDesktop): $($_.Exception.Message) Run stop again." }
    }

    if ($unfinished) {
        $unfinished | ForEach-Object { Write-Warning "safe-run: $_" }
        throw "safe-run: not stopped yet; what's left is in $stateFile."
    }
    # Only a folder this script names that way, directly in %TEMP%: never anything a state file could point elsewhere.
    $scratch = $state.scratch
    if ($scratch -and (Test-Path -LiteralPath $scratch)) {
        $inTemp = [IO.Path]::GetFullPath((Split-Path -Parent $scratch)).TrimEnd('\') -eq [SafeRun.Native]::LongPath($temp).TrimEnd('\')
        if (-not $inTemp -or (Split-Path -Leaf $scratch) -notmatch $scratchPattern) {
            throw "safe-run: $scratch isn't a safe-run scratch folder in %TEMP%; not deleting it. Check $stateFile."
        }
        try { Remove-Item -LiteralPath $scratch -Recurse -Force }
        catch { throw "safe-run: stopped, but couldn't delete ${scratch}: $($_.Exception.Message) Run stop again." }
    }
    Remove-Item -LiteralPath $stateFile -Force
    Write-Host 'safe-run: stopped; the scratch folder is gone.'
}

function Save-Capture {
    $state = Read-State
    if (-not $state) { throw 'No safe run is going. Run: safe-run.ps1 start' }
    if (-not $Out) { throw 'capture needs -Out <file.png>.' }
    $out = [IO.Path]::GetFullPath($Out)
    $gameProcess = Get-OwnProcess $state.game
    $appProcess = Resolve-App $state
    $game = if ($gameProcess) { @([SafeRun.Native]::WindowsOf([uint32[]]@($gameProcess.Id)) | Sort-Object { $r = [SafeRun.Native]::RectOf($_); -($r[2] * $r[3]) }) } else { @() }
    switch ($Of) {
        'game' {
            if (-not $game) { throw 'TestWindow has no visible window.' }
            Save-Window $game[0] $out
        }
        'app' {
            if (-not $appProcess) { throw 'The test copy of the app is not running.' }
            $windows = [SafeRun.Native]::WindowsOf([uint32[]]@($appProcess.Id))
            $pick = if ($Title) { $windows | Where-Object { [SafeRun.Native]::TitleOf($_) -like "*$Title*" } }
                else { $windows | Where-Object { ([SafeRun.Native]::RectOf($_) -join ',') -ne ([SafeRun.Native]::MonitorOf($_) -join ',') } }
            $pick = @($pick)
            if (-not $pick) { throw 'The app has no such visible window (the tray menu is not one).' }
            Save-Window $pick[0] $out
        }
        'monitor' {
            if (-not $game) { throw 'TestWindow has no visible window.' }
            Save-OnBlack $game[0] ([SafeRun.Native]::MonitorOf($game[0])) $out
        }
    }
    Write-Host "safe-run: saved $out"
}

switch ($Command) {
    'start' {
        # Refused before the cleanup below, which only ever stops what this start began.
        if (Read-State) { throw "A safe run is already going (state in $stateFile). Run: safe-run.ps1 stop" }
        try { Start-SafeRun }
        catch {
            $failure = $_
            Write-Warning "safe-run: start failed: $($failure.Exception.Message) Stopping what it started."
            try { Stop-SafeRun } catch { Write-Warning $_.Exception.Message }
            throw $failure
        }
    }
    'stop' { Stop-SafeRun }
    'capture' { Save-Capture }
    'status' { if ($s = Read-State) { $s | Format-List } else { Write-Host 'safe-run: no safe run is going.' } }
}
