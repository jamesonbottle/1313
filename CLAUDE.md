# ScreenShare Receiver (Windows) - CLAUDE.md

Receiver half of a local screen share: Android phone → Windows PC over the regular LAN (TCP + TLS). Not Miracast.
Sender repo: github.com/jamesonbottle/1414. Wire spec: `docs/PROTOCOL.md` (identical in both repos; edit both together).

## Status (update every session)

- State - scaffold only; every .cs, .xaml and app.manifest is an empty placeholder; CI is red until code lands (expected)
- Untested - config files were written without a .NET SDK; first CI run may need fixes
- Next - M1
- [ ] M1 Protocol - FrameType, FrameCodec, HelloMessage, PairingCode, FrameQueue + tests green
- [ ] M2 Session - TlsCertificate, ReceiverServer, ReceiverSession, loopback test with fake phone
- [ ] M3 Discovery - DnsSdAdvertiser; phone finds the PC
- [ ] M4 Playback - App boots, ConsentDialog, StreamPlayer shows phone video
- [ ] M5 Polish - RequestKeyframe, Bye, fullscreen, error states
- [ ] M6 Input - InputMessage, PointerMapper, ReceiverSession.SendInput, PointerCapture, Control toggle; tests green (needs M2 and M4 first)
- [ ] M7 Encryption toggle - plaintext mode in ReceiverServer and ReceiverSession, TXT `tls`, switch in UI; PlainTransportTests green (needs M2 and M3 first)

## Rules

- Platform first - before writing any file, check whether Windows or .NET already ships the thing; log the choice under Decisions
- One file = one thing; small files; no DI container; no logging framework
- Docs style - "thing - what does"; no prose
- Any file added, moved, removed or redefined → update Files below in the same commit
- Core has no WinUI or WinRT references; WinRT and Win32 live only in App
- Packages - add with `dotnet add package` so versions come from NuGet, never from memory

## Stack

- Language - C# latest, .NET 11 (Core `net11.0`; App `net11.0-windows10.0.26100.0`)
- OS - Windows 11 24H2+ only
- UI - WinUI 3 via Windows App SDK 2.7.0; unpackaged, self-contained; x64 + ARM64
- MVVM - CommunityToolkit.Mvvm
- Win32 - CsWin32 source generator (`NativeMethods.txt`)
- Tests - xunit.v3 on Microsoft.Testing.Platform (selected in `global.json`)

## Pipeline

phone MediaProjection → MediaCodec H.264 → TLS TCP → ReceiverSession → FrameQueue → MediaStreamSource (Media Foundation decode) → MediaPlayerElement

Control (PC → phone): mouse over MediaPlayerElement → PointerCapture → PointerMapper → InputMessage → ReceiverSession → SslStream → phone

## Commands

- Test - `dotnet test --project tests/ScreenShare.Core.Tests/ScreenShare.Core.Tests.csproj -c Release`
- Build - `dotnet build src/ScreenShare.App/ScreenShare.App.csproj -c Release -p:Platform=x64`
- Publish - `dotnet publish src/ScreenShare.App/ScreenShare.App.csproj -c Release -r win-x64 -p:Platform=x64 --self-contained -o artifacts/app`

## Decisions (need - used - rejected)

- Connection - TcpListener + SslStream, TLS 1.3 - Miracast (user requires regular connection); WinRT StreamSocketListener (client-side TLS only)
- Discovery - Win32 DnsServiceRegister via CsWin32 - DnssdServiceInstance (needs a WinRT StreamSocketListener)
- Decode and render - MediaStreamSource + MediaPlayer with RealTimePlayback + MediaPlayerElement (Media Foundation inside) - hand-rolled IMFTransform, only if latency is unacceptable
- Frame buffering - System.Threading.Channels - custom queue
- JSON - System.Text.Json - none
- TLS cert - CertificateRequest self-signed per run - none
- Consent UI - ContentDialog - custom window
- Fullscreen - AppWindow presenter FullScreen - custom
- Pairing - 6-digit code shown on both screens, nothing persisted - saved pairing (later)
- Mouse capture - WinUI pointer events on the player (PointerPressed, Moved, Released, WheelChanged; CapturePointer while a button is down) - Raw Input or low-level mouse hook (global, not needed)
- Input transport - Pointer, Scroll, Nav frames on the existing TLS socket - second connection, Wi-Fi ADB (phone side uses an AccessibilityService, see 1414)
- Letterbox mapping - PointerMapper maps against the video rectangle inside the element (Uniform stretch); clicks on the bars are ignored - map against the whole element
- Control consent - Control toggle on the PC, default off, usable only when Hello `input` is true - control always on when the phone allows it
- Move rate - one Move per 16 ms at most - every mouse sample
- Encryption toggle - PC-owned switch, on at every start and never persisted, advertised as DNS-SD TXT `tls` via the same DnsServiceRegister call - phone-side switch (listener must know the mode before the first byte); sniffing the first byte (custom stream wrapper)
- Plaintext link - same frames on a plain NetworkStream, no SslStream - a separate plaintext protocol
- Plaintext limits - no pairing code, consent dialog shows an unencrypted warning, input control refused - a code from the nonce alone (binds nothing, false assurance)

## Files (thing - what does)

### Root

- CLAUDE.md - this file; resume point for any session
- README.md - one-screen intro
- .gitignore - ignores bin, obj, .vs, artifacts, user files
- .editorconfig - LF, 4-space C#, 2-space XML and JSON
- global.json - pins .NET 11 SDK; selects Microsoft.Testing.Platform for `dotnet test`
- Directory.Build.props - shared Nullable, ImplicitUsings; warnings-as-errors on CI
- Directory.Packages.props - central NuGet versions
- ScreenShare.slnx - solution for IDEs; CI builds projects directly
- docs/PROTOCOL.md - wire spec shared with 1414
- .github/workflows/ci.yml - windows-latest: test Core, publish x64 self-contained, upload artifact

### src/ScreenShare.Core (platform-neutral, testable anywhere)

- ScreenShare.Core.csproj - class library, no UI references
- Protocol/FrameType.cs - enum of frame types from PROTOCOL.md
- Protocol/FrameCodec.cs - reads and writes frames on a Stream (BinaryPrimitives, ReadExactlyAsync); enforces 8 MiB cap
- Protocol/HelloMessage.cs - Hello record with System.Text.Json (de)serialize; validates proto, size, fps, nonce; optional `input` flag, default false
- Protocol/InputMessage.cs - Pointer, Scroll, Nav records; encode to frame payload (u16 and i16 big-endian)
- Input/PointerMapper.cs - view point + view size + video size → normalized u16 inside the letterboxed video rectangle; null outside it; wheel notch → Scroll dy
- Protocol/PairingCode.cs - 6-digit code from certSha256 + nonce; must match the PROTOCOL.md test vector
- Net/TlsCertificate.cs - per-run self-signed cert (CertificateRequest); re-imported from PFX so Schannel can use the key; exposes SHA-256 of DER
- Net/ReceiverServer.cs - TcpListener accept loop; `Encrypted` option: SslStream (TLS 1.3) when on, plain NetworkStream when off; exposes Port and Encrypted; one session at a time, extra clients get Reject
- Net/ReceiverSession.cs - one connection: read Hello, raise ConsentRequested(name, code; null code = plaintext) and await Allow or Deny, send Accept or Reject, push Video frames to FrameQueue, send RequestKeyframe, handle Bye; SendInput(InputMessage) works only after Accept, over TLS, and when Hello `input` is true; raises Ended
- Playback/FrameQueue.cs - bounded Channel of Video frames; when full, drops until next IDR and signals a keyframe request

### src/ScreenShare.App (WinUI 3)

- ScreenShare.App.csproj - WinExe, WinUI, unpackaged, self-contained, references Core
- app.manifest - PerMonitorV2 DPI, Windows 11 supportedOS
- NativeMethods.txt - CsWin32 API list for DNS-SD
- App.xaml, App.xaml.cs - entry; builds Core objects by hand (TlsCertificate, ReceiverServer, DnsSdAdvertiser); creates MainWindow; rebuilds ReceiverServer and re-registers DNS-SD when encryption toggles; disposes on exit
- MainWindow.xaml, MainWindow.xaml.cs - hosts MediaPlayerElement without transport controls plus status text, Encryption toggle (enabled only while Waiting) and Control toggle; F11 toggles fullscreen, double-click too while control is off; Unencrypted badge while streaming plaintext
- ViewModels/MainViewModel.cs - UI state (Waiting, Consent, Streaming, Error), PC name, Stop and ToggleFullscreen commands; ControlAvailable (from Hello and TLS) and ControlEnabled; EncryptionEnabled, default true
- Input/PointerCapture.cs - attaches to the player; left button → Pointer, wheel → Scroll, right → Back, middle → Home, X1 → Recents; sends Up on release, capture loss and session end; idle when Control is off
- Views/ConsentDialog.xaml, Views/ConsentDialog.xaml.cs - ContentDialog showing phone name, pairing code (unencrypted warning instead when plaintext), Allow and Deny
- Discovery/DnsSdAdvertiser.cs - registers `_screenshare._tcp` with DnsServiceRegister (async callback) and TXT `tls=1` or `tls=0`; re-registers on toggle; deregisters on exit
- Playback/StreamPlayer.cs - MediaPlayer (RealTimePlayback) fed by a MediaStreamSource (H.264, IsLive, BufferTime 0) pulling from FrameQueue; resets on new session

### tests/ScreenShare.Core.Tests

- ScreenShare.Core.Tests.csproj - xunit.v3 test exe, references Core
- FrameCodecTests.cs - round trip, oversize, truncated
- PairingCodeTests.cs - PROTOCOL.md test vector
- FrameQueueTests.cs - drop-until-IDR behavior
- ReceiverServerTests.cs - loopback TLS with a fake phone: Hello → consent → Accept → Video; SendInput reaches the phone only when Hello `input` is true
- InputMessageTests.cs - payload bytes for each type, extreme coordinates, negative dy
- PointerMapperTests.cs - letterbox and pillarbox mapping, corners, point on the bars returns null, wheel notch sign
- PlainTransportTests.cs - loopback without TLS: Hello → consent (null code) → Accept → Video; SendInput refused; TLS client against a plaintext listener fails cleanly

## Gotchas

- SslStream server - ephemeral self-signed keys fail on Schannel; export PFX and re-import
- Firewall - first listen prompts Windows Firewall; allow Private networks
- DnsServiceRegister - async; registration ends with the process
- H.264 - SPS and PPS arrive in-band before each IDR; no separate config frame
- Publish - WinUI 3 gives folder output only; single-file EXE unsupported
- Platform - always pass `-p:Platform=x64` for App
- Pointer capture - call CapturePointer on press so Up still arrives outside the player; send Up on PointerCaptureLost
- Wheel - MouseWheelDelta is 120 per notch; positive = wheel up = finger moves down on the phone (dy > 0)
- Double-click - fullscreen gesture would also tap the phone; off while control is on
- Rotation - phone letterboxes after rotation; mapping assumes the frame is the whole screen, so taps land wrong (v1)
- Encryption toggle - changes the listener port; only switch while Waiting; never touch it mid-session
- Plaintext - anyone on the LAN can watch the stream or answer as the PC; keep the badge visible; Allow stays manual
