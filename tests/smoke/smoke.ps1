# Boots the published app, plays the part of a phone, and checks that video starts to play.
# -H265: the runner has no H.265 decoder, so the phone must be refused and the window must say why.
param([string]$AppPath = 'artifacts/app/ScreenShare.App.exe', [switch]$Audio, [switch]$Opus, [switch]$H265)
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

# Closing the window must end the process, or the PC stays advertised.
function Close-App {
    if (-not $app.CloseMainWindow()) { throw 'The window did not take the close request' }
    if (-not $app.WaitForExit(15000)) { throw 'The process stayed alive after its window closed' }
    Write-Host 'Closed: process ended'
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

# Splits the ADTS tone by the frame length in each header.
function Get-AudioFrames {
    $bytes = [IO.File]::ReadAllBytes("$PSScriptRoot/tone.aac")
    for ($i = 0; $i + 7 -le $bytes.Length; $i += $length) {
        # [int] first: PowerShell shifts a [byte] within 8 bits.
        $length = (([int]$bytes[$i + 3] -band 3) -shl 11) -bor ([int]$bytes[$i + 4] -shl 3) -bor ([int]$bytes[$i + 5] -shr 5)
        , [byte[]]$bytes[$i..($i + $length - 1)]
    }
}

# Packets of the Opus tone, each behind its length (u16 big-endian).
function Get-OpusPackets {
    $bytes = [IO.File]::ReadAllBytes("$PSScriptRoot/tone.opuspackets")
    for ($i = 0; $i + 2 -le $bytes.Length; $i += 2 + $length) {
        $length = ([int]$bytes[$i] -shl 8) -bor $bytes[$i + 1]
        , [byte[]]$bytes[($i + 2)..($i + 1 + $length)]
    }
}

function Get-Pts([double]$Microseconds) {
    $pts = [BitConverter]::GetBytes([long]$Microseconds)
    [Array]::Reverse($pts)
    , [byte[]]$pts
}

try {
    Wait-Element '^Waiting for a phone$' | Out-Null
    $port = [int]((Wait-Element '^Port \d+$').Current.Name -replace 'Port ', '')
    $units = @(Get-AccessUnits)

    # A second copy must leave at once, or the PC is advertised twice.
    $second = Start-Process $AppPath -PassThru
    if (-not $second.WaitForExit(20000)) {
        Stop-Process $second
        throw 'A second receiver stayed open'
    }
    Write-Host 'Second copy exited'

    # The phone's reachability check: connect and close without a byte.
    [Net.Sockets.TcpClient]::new('127.0.0.1', $port).Close()

    $tcp = [Net.Sockets.TcpClient]::new('127.0.0.1', $port)
    $tls = [Net.Security.SslStream]::new($tcp.GetStream(), $false, { $true })
    $tls.AuthenticateAsClient('screenshare')
    $hello = '{"proto":2,"name":"CI phone","videoCodec":"h264","width":288,"height":640,"fps":30,"input":false,"nonce":"a0a1a2a3a4a5a6a7a8a9aaabacadaeaf"}'
    if ($H265) {
        Send-Frame 1 ([Text.Encoding]::UTF8.GetBytes($hello.Replace('"h264"', '"h265"')))
        $reject = [byte[]]::new(6)
        $tls.ReadExactly($reject, 0, 6)
        # Reject, length 1, reason 4: no H.265 decoder.
        if (($reject -join ',') -ne '3,0,0,0,1,4') { throw "Expected Reject for a missing decoder, got $($reject -join ',')" }
        $tcp.Close()
        Wait-Element 'this PC has no H\.265 decoder' | Out-Null
        Wait-Element '^Waiting for a phone$' | Out-Null
        Write-Host 'H.265 refused, and the window says why'
        Close-App
        return
    }

    if ($Audio) {
        $hello = $hello.TrimEnd('}') + ',"audio":{"sampleRate":48000,"channels":2,"bitrate":128000,"codec":"aac"}}'
        $tones = @(Get-AudioFrames)
        $samples = 1024
        $codecName = 'AAC'
        if ($Opus) {
            $hello = $hello.Replace('"codec":"aac"', '"codec":"opus"')
            $tones = @(Get-OpusPackets)
            $samples = 960
            $codecName = 'Opus'
        }
    }
    Send-Frame 1 ([Text.Encoding]::UTF8.GetBytes($hello))

    Add-Type -Namespace Smoke -Name User32 -MemberDefinition @'
[DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr w, IntPtr after, int x, int y, int cx, int cy, uint flags);
[DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr w, out RECT r);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
    $app.Refresh()
    $window = $app.MainWindowHandle
    $before = [Smoke.User32+RECT]::new()
    [Smoke.User32]::GetClientRect($window, [ref]$before) | Out-Null

    $allow = Wait-Element '^Allow$'
    $allow.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $accept = [byte[]]::new(5)
    $tls.ReadExactly($accept, 0, 5)
    if (($accept -join ',') -ne '2,0,0,0,0') { throw "PC did not send Accept, got $($accept -join ',')" }

    $script:sent = 0
    $script:heard = 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $feed = {
        while ($Audio -and $script:heard -lt $clock.Elapsed.TotalSeconds * 48000 / $samples) {
            Send-Frame 16 ((Get-Pts ($script:heard * $samples * 1000000 / 48000)) + $tones[$script:heard % $tones.Count])
            $script:heard++
        }
        while ($script:sent -lt $clock.Elapsed.TotalSeconds * 30) {
            $pts = Get-Pts ($script:sent * 1000000 / 30)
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

    # Video must keep flowing next to audio, not only start: watch it for a few more seconds.
    if ($Audio) {
        $later = (Get-Date).AddSeconds(5)
        while ((Get-Date) -lt $later) { & $feed; Start-Sleep -Milliseconds 100 }
        $stats = Wait-Element "(?s)to decoder [1-9].*$codecName 128 kbit/s" 15 -While $feed
        Write-Host "Stats panel with audio:`n$($stats.Current.Name)"
    }

    # While the video shows, the window keeps its shape and is never smaller than it.
    foreach ($size in @(900, 700), @(200, 300)) {
        if (-not [Smoke.User32]::SetWindowPos($window, [IntPtr]::Zero, 0, 0, $size[0], $size[1], 0x0004)) { throw 'Resize failed' }
        Start-Sleep -Seconds 2
        $rect = [Smoke.User32+RECT]::new()
        [Smoke.User32]::GetClientRect($window, [ref]$rect) | Out-Null
        Write-Host "Asked for $($size -join 'x'), client is $($rect.Right)x$($rect.Bottom)"
        if ([Math]::Abs($rect.Right - $rect.Bottom * 288 / 640) -gt 1) { throw 'Window does not have the shape of the video' }
        if ($rect.Bottom -lt 640) { throw 'Window is smaller than the video' }
    }

    Send-Frame 6 ([byte[]]@(0))
    $tcp.Close()
    Wait-Element '^Waiting for a phone$' | Out-Null
    Write-Host 'Back to waiting'
    $rect = [Smoke.User32+RECT]::new()
    [Smoke.User32]::GetClientRect($window, [ref]$rect) | Out-Null
    if ($rect.Right -ne $before.Right -or $rect.Bottom -ne $before.Bottom) { throw 'Window did not get its old size back' }

    Close-App
}
finally {
    if (-not $app.HasExited) { Stop-Process $app }
}
