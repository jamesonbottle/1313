# Boots the published app, plays the part of a phone, and checks that video starts to play.
param([string]$AppPath = 'artifacts/app/ScreenShare.App.exe')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$app = Start-Process $AppPath -PassThru

function Get-Elements {
    if ($app.HasExited) {
        Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = (Get-Date).AddMinutes(-2) } |
            Where-Object ProviderName -in '.NET Runtime', 'Application Error' | ForEach-Object { Write-Host $_.Message }
        throw "App exited with code $($app.ExitCode)"
    }
    $byProcess = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $app.Id)
    $window = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $byProcess)
    if ($window) { $window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) }
}

function Wait-Element([string]$Pattern, [int]$Seconds = 30, [scriptblock]$While = {}) {
    $end = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $end) {
        $found = Get-Elements | Where-Object { $_.Current.Name -match $Pattern } | Select-Object -First 1
        if ($found) { return $found }
        & $While
        Start-Sleep -Milliseconds 500
    }
    Write-Host 'Window texts:'
    Get-Elements | ForEach-Object { Write-Host "  $($_.Current.Name)" }
    throw "Timed out waiting for '$Pattern'"
}

function Send-Frame([byte]$Type, [byte[]]$Payload) {
    $n = $Payload.Length
    [byte[]]$frame = @($Type, (($n -shr 24) -band 255), (($n -shr 16) -band 255), (($n -shr 8) -band 255), ($n -band 255)) + $Payload
    $tls.Write($frame, 0, $frame.Length)
    $tls.Flush()
}

# Splits the Annex B clip at access unit delimiters (NAL type 9).
function Get-AccessUnits {
    $bytes = [IO.File]::ReadAllBytes("$PSScriptRoot/clip.h264")
    $starts = for ($i = 0; $i -lt $bytes.Length - 4; $i++) {
        if ($bytes[$i] -eq 0 -and $bytes[$i + 1] -eq 0 -and $bytes[$i + 2] -eq 0 -and $bytes[$i + 3] -eq 1 -and
            ($bytes[$i + 4] -band 31) -eq 9) { $i }
    }
    for ($k = 0; $k -lt $starts.Count; $k++) {
        $end = if ($k + 1 -lt $starts.Count) { $starts[$k + 1] } else { $bytes.Length }
        , [byte[]]$bytes[$starts[$k]..($end - 1)]
    }
}

try {
    Wait-Element '^Waiting for a phone$' | Out-Null
    $port = [int]((Wait-Element '^Port \d+$').Current.Name -replace 'Port ', '')
    $units = @(Get-AccessUnits)

    $tcp = [Net.Sockets.TcpClient]::new('127.0.0.1', $port)
    $tls = [Net.Security.SslStream]::new($tcp.GetStream(), $false, { $true })
    $tls.AuthenticateAsClient('screenshare')
    $hello = '{"proto":1,"name":"CI phone","width":288,"height":640,"fps":30,"input":false,"nonce":"a0a1a2a3a4a5a6a7a8a9aaabacadaeaf"}'
    Send-Frame 1 ([Text.Encoding]::UTF8.GetBytes($hello))

    $allow = Wait-Element '^Allow$'
    $allow.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    if ($tls.ReadByte() -ne 2) { throw 'PC did not send Accept' }

    $script:sent = 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $feed = {
        # Everything that is due by now, looping the clip.
        while ($script:sent -lt $clock.Elapsed.TotalSeconds * 30) {
            $pts = [BitConverter]::GetBytes([long]($script:sent * 1000000 / 30))
            [Array]::Reverse($pts)
            Send-Frame 4 ($pts + $units[$script:sent % $units.Count])
            $script:sent++
        }
    }
    Wait-Element '^Playing$|^Playback failed' 40 -While $feed |
        ForEach-Object { if ($_.Current.Name -ne 'Playing') { throw $_.Current.Name } }
    Write-Host "Video playing after $($script:sent) frames"

    # The stats panel fills once a second; the log shows what this machine's player reports.
    $stats = Wait-Element '(?s)^H\.264 .* to decoder [1-9]' 15 -While $feed
    Write-Host "Stats panel:`n$($stats.Current.Name)"

    # A window made far too tall for the 288x640 video must shrink back to its shape.
    Add-Type -Namespace Smoke -Name User32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr w, out RECT r);
[DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr w, out RECT r);
[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr w);
[DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[DllImport("user32.dll")] public static extern void mouse_event(uint flags, int x, int y, uint data, UIntPtr extra);
[DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
[DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr w, uint flags);
[DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr w, System.Text.StringBuilder name, int max);
[DllImport("user32.dll")] public static extern IntPtr SendMessage(IntPtr w, uint message, IntPtr wParam, IntPtr lParam);
public struct POINT { public int X, Y; }
public struct RECT { public int Left, Top, Right, Bottom; }
'@
    $app.Refresh()
    $window = $app.MainWindowHandle
    if (-not [Smoke.User32]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, 250, 700, 0x0004)) { throw 'Resize failed' }
    Start-Sleep -Seconds 2
    $rect = [Smoke.User32+RECT]::new()
    [Smoke.User32]::GetClientRect($window, [ref]$rect) | Out-Null
    Write-Host "Client after resize: $($rect.Right)x$($rect.Bottom)"
    if ($rect.Bottom -gt [Math]::Floor($rect.Right * 640 / 288) + 1) { throw 'Window is too tall for the video' }

    # Real mouse drags of the border: they must stop at the limit and leave the other dimension alone.
    # The window is kept on top and away from the screen's corner, and the press is made only once Windows
    # confirms that the point is that border of this window.
    function Get-Rect {
        $r = [Smoke.User32+RECT]::new()
        [Smoke.User32]::GetWindowRect($window, [ref]$r) | Out-Null
        $r
    }

    function Assert-Border([string]$Name, [int]$X, [int]$Y, [int]$HitCode) {
        $point = [Smoke.User32+POINT]::new()
        $point.X = $X
        $point.Y = $Y
        $under = [Smoke.User32]::GetAncestor([Smoke.User32]::WindowFromPoint($point), 2)
        if ($under -ne $window) {
            $class = [Text.StringBuilder]::new(256)
            [Smoke.User32]::GetClassName($under, $class, 256) | Out-Null
            throw "$Name drag: ($X, $Y) is covered by a '$class' window"
        }
        $hit = [Smoke.User32]::SendMessage($window, 0x0084, [IntPtr]::Zero, [IntPtr](($Y -shl 16) -bor $X))
        if ([int]$hit -ne $HitCode) { throw "$Name drag: ($X, $Y) hit-tests as $hit, not $HitCode" }
    }

    # Grip = which border is pressed; MoveX and MoveY = how far the mouse travels with the button down.
    function Invoke-Drag([string]$Name, [int]$Width, [int]$Height, [string]$Grip, [int]$MoveX, [int]$MoveY) {
        $topmost = [IntPtr](-1)
        if (-not [Smoke.User32]::SetWindowPos($window, $topmost, 200, 20, $Width, $Height, 0)) { throw 'Resize failed' }
        [Smoke.User32]::SetForegroundWindow($window) | Out-Null
        Start-Sleep -Seconds 1
        $before = Get-Rect
        $midX = [int](($before.Left + $before.Right) / 2)
        $midY = [int](($before.Top + $before.Bottom) / 2)
        # Hit codes: HTRIGHT, HTBOTTOM, HTBOTTOMRIGHT.
        $x, $y, $code = switch ($Grip) {
            'Right' { ($before.Right - 4), $midY, 11 }
            'Bottom' { $midX, ($before.Bottom - 4), 15 }
            'BottomRight' { ($before.Right - 4), ($before.Bottom - 4), 17 }
        }
        [Smoke.User32]::SetCursorPos($x, $y) | Out-Null
        Start-Sleep -Milliseconds 300
        Assert-Border $Name $x $y $code
        [Smoke.User32]::mouse_event(2, 0, 0, 0, [UIntPtr]::Zero)
        foreach ($step in 1..20) {
            Start-Sleep -Milliseconds 30
            [Smoke.User32]::SetCursorPos($x + $MoveX * $step / 20, $y + $MoveY * $step / 20) | Out-Null
        }
        Start-Sleep -Milliseconds 300
        [Smoke.User32]::mouse_event(4, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Seconds 1
        $after = Get-Rect
        $client = [Smoke.User32+RECT]::new()
        [Smoke.User32]::GetClientRect($window, [ref]$client) | Out-Null
        $result = [pscustomobject]@{
            Width = $after.Right - $after.Left; Height = $after.Bottom - $after.Top
            WasWidth = $before.Right - $before.Left; WasHeight = $before.Bottom - $before.Top
        }
        Write-Host "$Name drag: $($result.WasWidth)x$($result.WasHeight) -> $($result.Width)x$($result.Height), client $($client.Right)x$($client.Bottom)"
        if ($client.Bottom -gt [Math]::Floor($client.Right * 640 / 288) + 1) { throw "$Name drag made the window too tall" }
        $result
    }

    $r = Invoke-Drag 'Right edge' 600 500 'Right' -560 0
    if ($r.Width -ge $r.WasWidth -or $r.Height -ne $r.WasHeight) { throw 'Right edge drag must only narrow, and stop' }
    $r = Invoke-Drag 'Corner' 600 500 'BottomRight' -560 0
    if ($r.Width -ge $r.WasWidth -or $r.Height -ne $r.WasHeight) { throw 'Sideways corner drag must only narrow, and stop' }
    $r = Invoke-Drag 'Bottom edge' 250 400 'Bottom' 0 300
    if ($r.Height -le $r.WasHeight -or $r.Width -ne $r.WasWidth) { throw 'Bottom edge drag must only grow taller, and stop' }

    Send-Frame 6 ([byte[]]@())
    $tcp.Close()
    Wait-Element '^Waiting for a phone$' | Out-Null
    Write-Host 'Back to waiting'
}
finally {
    if (-not $app.HasExited) { Stop-Process $app }
}
