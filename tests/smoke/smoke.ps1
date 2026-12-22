# Boots the published app, plays the part of a phone, and checks that video starts to play.
param([string]$AppPath = 'artifacts/app/ScreenShare.App.exe', [switch]$Audio)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

# With audio, record the app's .NET exceptions, to say why it dropped the phone if it does.
$trace = Join-Path ([IO.Path]::GetTempPath()) 'screenshare-exceptions.nettrace'
if ($Audio) {
    $env:DOTNET_EnableEventPipe = '1'
    $env:DOTNET_EventPipeConfig = 'Microsoft-Windows-DotNETRuntime:0x8000:4'
    $env:DOTNET_EventPipeOutputPath = $trace
}
$app = Start-Process $AppPath -PassThru
# The second copy must not write over the trace.
$env:DOTNET_EnableEventPipe = $null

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

# Splits the ADTS tone by the frame length in each header.
function Get-AudioFrames {
    $bytes = [IO.File]::ReadAllBytes("$PSScriptRoot/tone.aac")
    for ($i = 0; $i + 7 -le $bytes.Length; $i += $length) {
        $length = (($bytes[$i + 3] -band 3) -shl 11) -bor ($bytes[$i + 4] -shl 3) -bor ($bytes[$i + 5] -shr 5)
        , [byte[]]$bytes[$i..($i + $length - 1)]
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
    $hello = '{"proto":1,"name":"CI phone","width":288,"height":640,"fps":30,"input":false,"nonce":"a0a1a2a3a4a5a6a7a8a9aaabacadaeaf"}'
    if ($Audio) {
        $hello = $hello.TrimEnd('}') + ',"audio":{"sampleRate":48000,"channels":2,"bitrate":128000}}'
        $tones = @(Get-AudioFrames)
        # What the machine can play: without an output device the app shows the video alone.
        Write-Host "Audio service: $((Get-Service Audiosrv -ErrorAction SilentlyContinue).Status)"
        Write-Host "Sound devices: $(@(Get-CimInstance Win32_SoundDevice).Count)"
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
    if ($tls.ReadByte() -ne 2) { throw 'PC did not send Accept' }
    $tls.ReadExactly([byte[]]::new(4), 0, 4) # its empty length

    $script:sent = 0
    $script:heard = 0
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $feed = {
        # What the PC says: 5 = keyframe request (a decoder restart or a drop), 6 = Bye (it gave up or was stopped).
        while ($tcp.Available -gt 0) {
            $header = [byte[]]::new(5)
            $tls.ReadExactly($header, 0, 5)
            Write-Host "PC sent frame $($header[0]) at video frame $($script:sent)"
        }
        # Everything that is due by now, looping the clip.
        while ($Audio -and $script:heard -lt $clock.Elapsed.TotalSeconds * 48000 / 1024) {
            Send-Frame 16 ((Get-Pts ($script:heard * 1024 * 1000000 / 48000)) + $tones[$script:heard % $tones.Count])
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
        $stats = Wait-Element '(?s)to decoder [1-9].*AAC 128 kbit/s' 15 -While $feed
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

    Send-Frame 6 ([byte[]]@())
    $tcp.Close()
    Wait-Element '^Waiting for a phone$' | Out-Null
    Write-Host 'Back to waiting'
    $rect = [Smoke.User32+RECT]::new()
    [Smoke.User32]::GetClientRect($window, [ref]$rect) | Out-Null
    if ($rect.Right -ne $before.Right -or $rect.Bottom -ne $before.Bottom) { throw 'Window did not get its old size back' }

    # Closing the window must end the process, or the PC stays advertised.
    if (-not $app.CloseMainWindow()) { throw 'The window did not take the close request' }
    if (-not $app.WaitForExit(15000)) { throw 'The process stayed alive after its window closed' }
    Write-Host 'Closed: process ended'
}
catch {
    Write-Host "Failed after $($script:sent) video frames. App exited: $($app.HasExited)"
    if (-not $app.HasExited) { Get-Elements | ForEach-Object { Write-Host "  $($_.Current.Name)" } }
    try {
        while (($type = $tls.ReadByte()) -ge 0) {
            Write-Host "PC sent frame $type"
            $tls.ReadExactly([byte[]]::new(4), 0, 4)
        }
        Write-Host 'PC closed the connection'
    }
    catch { Write-Host "Reading from the PC: $($_.Exception.Message)" }
    if ($Audio) {
        # The trace is complete once the process has ended; its strings are UTF-16.
        if (-not $app.HasExited) { $app.CloseMainWindow() | Out-Null; $app.WaitForExit(15000) | Out-Null }
        if (Test-Path $trace) {
            $text = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($trace))
            $odd = [Text.Encoding]::Unicode.GetString([IO.File]::ReadAllBytes($trace), 1, (Get-Item $trace).Length - 1)
            [regex]::Matches("$text`n$odd", '[\x20-\x7E]{6,}').Value |
                Where-Object { $_ -match 'Exception|HRESULT|0x8|Audio|Media|Playback|fail|denied|invalid|Phone|frame' -and $_ -notmatch '\.pdb|b__|g__' } |
                Group-Object | ForEach-Object { Write-Host "  trace ($($_.Count)x): $($_.Name)" }
        }
        else { Write-Host 'No exception trace was written' }
    }
    throw
}
finally {
    if (-not $app.HasExited) { Stop-Process $app }
}
