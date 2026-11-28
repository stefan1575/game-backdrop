<#
.SYNOPSIS
The safe run: a test copy of the app and a stand-in game on virtual desktop 2, leaving the real
copy, the real settings, the real Startup folder and the real scheduled task alone.

.DESCRIPTION
  safe-run.ps1 start [-TestWindowArgs '--size 1280x720']   build, switch to desktop 2, start both
  safe-run.ps1 capture -Out <png> -Of game|app|monitor      a picture of only our own pixels
  safe-run.ps1 stop                                          quit, close, clean up, back to desktop 1

`start` builds the app (publish) and TestWindow, copies both into a scratch folder, writes a
settings file there listing only that TestWindow copy (with a hotkey of its own), switches to the
next virtual desktop (Ctrl+Win+Right, confirmed in the registry), starts the app with
`--settings <scratch>\settings.json` detached and then TestWindow. A copy with its own settings
file has its own single-instance mutex and signals, so it runs beside the real copy. Drive it
from there; run `stop` when done. A `start` that fails part way stops what it started.

`stop` asks that copy to quit through its own quit signal (it puts its game back first), closes
TestWindow, deletes the scratch folder and switches back to the desktop it started from
(Ctrl+Win+Left, confirmed). It warns if the run left its own scheduled task behind (turning on
"Always run as administrator" needs a UAC prompt only Stefan can answer).

`capture` never shows another program: `game` and `app` print one of our windows from its own
pixels (PrintWindow); `monitor` copies the game's monitor from the screen only when every sampled
point on it is the app's backdrop or the game.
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
$scratch = Join-Path ([IO.Path]::GetTempPath()) 'game-backdrop-safe-run'
$stateFile = Join-Path $scratch 'state.json'
$settingsFile = Join-Path $scratch 'settings.json'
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
        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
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
        [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT point);
        [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr value);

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

        /// <summary>The process owning the top-level window under this screen point.</summary>
        public static uint OwnerAt(int x, int y)
        {
            var root = GetAncestor(WindowFromPoint(new POINT { X = x, Y = y }), 2);
            uint pid;
            GetWindowThreadProcessId(root, out pid);
            return pid;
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

function Save-Screen([int[]]$r, [string]$path) {
    $bitmap = [Drawing.Bitmap]::new($r[2], $r[3])
    try {
        $g = [Drawing.Graphics]::FromImage($bitmap)
        try { $g.CopyFromScreen($r[0], $r[1], 0, 0, $bitmap.Size) } finally { $g.Dispose() }
        $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bitmap.Dispose() }
}

function Get-CurrentDesktop {
    $bytes = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops').CurrentVirtualDesktop
    if (-not $bytes) { throw 'No CurrentVirtualDesktop in the registry: is there more than one virtual desktop?' }
    ([guid]::new([byte[]]$bytes)).ToString()
}

# Ctrl+Win+Right / Left, then wait for the registry to name another desktop.
function Switch-Desktop([ValidateSet('Right', 'Left')][string]$Direction) {
    $before = Get-CurrentDesktop
    $arrow = if ($Direction -eq 'Right') { 0x27 } else { 0x25 }
    [SafeRun.Native]::Keys([byte[]](0xA2, 0x5B, $arrow))
    for ($i = 0; $i -lt 40; $i++) {
        Start-Sleep -Milliseconds 50
        $now = Get-CurrentDesktop
        if ($now -ne $before) { return $now }
    }
    throw "Ctrl+Win+$Direction didn't change the virtual desktop (still $before)."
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
    if (Read-State) { throw "A safe run is already going (state in $stateFile). Run: safe-run.ps1 stop" }
    if (Test-Path $scratch) { Remove-Item $scratch -Recurse -Force }
    $null = New-Item -ItemType Directory $scratch
    $state = [ordered]@{ settings = $settingsFile; startDesktop = $null; desktop = $null; appPid = $null; gamePid = $null }
    Write-State $state

    $dotnet = Find-Dotnet
    Write-Host 'safe-run: building the app and TestWindow'
    Invoke-Checked 'dotnet publish' { & $dotnet publish (Join-Path $repo 'src/GameBackdrop') -c Release -nologo -v q }
    Invoke-Checked 'dotnet build TestWindow' { & $dotnet build (Join-Path $repo 'tools/TestWindow') -c Release -nologo -v q }

    # Copies, so a build during the run can't hit a locked exe, and only this TestWindow is on the list.
    $appExe = Join-Path $scratch 'app\GameBackdrop.exe'
    $null = New-Item -ItemType Directory (Join-Path $scratch 'app')
    Copy-Item (Join-Path $repo 'src/GameBackdrop/bin/Release/net10.0-windows/win-x64/publish/GameBackdrop.exe') $appExe
    Copy-Item (Join-Path $repo 'tools/TestWindow/bin/Release/net10.0-windows/win-x64') (Join-Path $scratch 'game') -Recurse
    $gameExe = Join-Path $scratch 'game\TestWindow.exe'

    @{ hotkey = $hotkey; games = @(@{ exePath = $gameExe; displayName = 'TestWindow'; enabled = $true; keepMouseInside = $true }) } |
        ConvertTo-Json -Depth 4 | Set-Content $settingsFile -Encoding utf8

    $state.startDesktop = Get-CurrentDesktop
    Write-State $state
    $state.desktop = Switch-Desktop Right
    Write-State $state
    Write-Host "safe-run: on desktop $($state.desktop) (from $($state.startDesktop))"

    # Detached (ShellExecute, no inherited handles), so this shell doesn't wait on it.
    $state.appPid = (Start-Process $appExe -ArgumentList '--settings', "`"$settingsFile`"" -PassThru).Id
    if (-not $state.appPid) { throw 'The test copy of the app did not start.' }
    Write-State $state

    $gameArgs = @($TestWindowArgs -split ' ' | Where-Object { $_ })
    $game = if ($gameArgs) { Start-Process $gameExe -ArgumentList $gameArgs -PassThru } else { Start-Process $gameExe -PassThru }
    $state.gamePid = $game.Id
    Write-State $state

    Write-Host "safe-run: app (pid $($state.appPid)) runs with --settings $settingsFile; TestWindow (pid $($state.gamePid)) is its only game."
    Write-Host 'safe-run: TestWindow keys: W windowed, F borderless fullscreen, R next size. Stop with: safe-run.ps1 stop'
}

function Stop-SafeRun {
    $state = Read-State
    if (-not $state) {
        Write-Host 'safe-run: no safe run is going.'
        return
    }
    $problems = @()

    if ($state.appPid -and (Get-Process -Id $state.appPid -ErrorAction SilentlyContinue)) {
        # Its own quit signal: it puts its game back, then exits. Never the real copy's.
        $quit = $null
        if ([Threading.EventWaitHandle]::TryOpenExisting((Get-QuitEventName $state.settings), [ref]$quit)) {
            $null = $quit.Set()
            $quit.Dispose()
        }
        $app = Get-Process -Id $state.appPid -ErrorAction SilentlyContinue
        if ($app -and -not $app.WaitForExit(30000)) {
            $problems += 'The test copy did not quit within 30 s; it was killed, so it may not have put TestWindow back.'
            $app.Kill()
            $null = $app.WaitForExit(5000)
        }
    }
    if ($state.gamePid -and ($game = Get-Process -Id $state.gamePid -ErrorAction SilentlyContinue)) {
        $null = $game.CloseMainWindow()
        if (-not $game.WaitForExit(5000)) { $game.Kill(); $null = $game.WaitForExit(5000) }
    }

    if (Get-ScheduledTask -TaskPath '\Game Backdrop\' -TaskName (Get-TaskName $state.settings) -ErrorAction SilentlyContinue) {
        $problems += "The run left its own task '\Game Backdrop\$(Get-TaskName $state.settings)' (not the real one); removing it needs administrator."
    }

    if ($state.desktop) {
        try {
            for ($i = 0; $i -lt 3 -and (Get-CurrentDesktop) -ne $state.startDesktop; $i++) { $null = Switch-Desktop Left }
            if ((Get-CurrentDesktop) -ne $state.startDesktop) { $problems += "Couldn't get back to desktop $($state.startDesktop)." }
            else { Write-Host "safe-run: back on desktop $($state.startDesktop)" }
        }
        catch { $problems += $_.Exception.Message }
    }

    try { Remove-Item $scratch -Recurse -Force } catch { $problems += "Couldn't delete ${scratch}: $($_.Exception.Message)" }
    if ($problems) {
        $problems | ForEach-Object { Write-Warning "safe-run: $_" }
        throw 'safe-run: stopped, with the problems above.'
    }
    Write-Host 'safe-run: stopped; the scratch folder is gone.'
}

function Save-Capture {
    $state = Read-State
    if (-not $state) { throw 'No safe run is going. Run: safe-run.ps1 start' }
    if (-not $Out) { throw 'capture needs -Out <file.png>.' }
    $out = [IO.Path]::GetFullPath($Out)
    $game = @([SafeRun.Native]::WindowsOf([uint32[]]@($state.gamePid)) | Sort-Object { $r = [SafeRun.Native]::RectOf($_); -($r[2] * $r[3]) })
    switch ($Of) {
        'game' {
            if (-not $game) { throw 'TestWindow has no visible window.' }
            Save-Window $game[0] $out
        }
        'app' {
            $windows = [SafeRun.Native]::WindowsOf([uint32[]]@($state.appPid))
            $pick = if ($Title) { $windows | Where-Object { [SafeRun.Native]::TitleOf($_) -like "*$Title*" } }
                else { $windows | Where-Object { ([SafeRun.Native]::RectOf($_) -join ',') -ne ([SafeRun.Native]::MonitorOf($_) -join ',') } }
            $pick = @($pick)
            if (-not $pick) { throw 'The app has no such visible window (the tray menu is not one: capture it with -Of monitor only while the backdrop covers that monitor).' }
            Save-Window $pick[0] $out
        }
        'monitor' {
            if (-not $game) { throw 'TestWindow has no visible window.' }
            $monitor = [SafeRun.Native]::MonitorOf($game[0])
            $ours = @([uint32]$state.appPid, [uint32]$state.gamePid)
            foreach ($fx in 0.01, 0.25, 0.5, 0.75, 0.99) {
                foreach ($fy in 0.01, 0.25, 0.5, 0.75, 0.99) {
                    $x = $monitor[0] + [int]($monitor[2] * $fx)
                    $y = $monitor[1] + [int]($monitor[3] * $fy)
                    $owner = [SafeRun.Native]::OwnerAt($x, $y)
                    if ($ours -notcontains $owner) { throw "Not capturing the monitor: ($x, $y) shows process $owner, not the app or TestWindow. Is the backdrop up?" }
                }
            }
            Save-Screen $monitor $out
        }
    }
    Write-Host "safe-run: saved $out"
}

switch ($Command) {
    'start' {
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
