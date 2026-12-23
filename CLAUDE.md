# ScreenShare Receiver (Windows) - CLAUDE.md

Receiver half of a local screen share: Android phone → Windows PC over the regular LAN (TCP + TLS). Not Miracast.
Sender repo: github.com/jamesonbottle/1414. Wire spec: `docs/PROTOCOL.md` (identical in both repos; edit both together).

## Status (update every session)

- State - M1 to M8 done and checked on devices (user check 2026-12-22); M9, M10, M11, M12, M15 done; M13 (keyboard) and M16 (HEVC) planned only
- Untested - M9 (60 fps and custom sizes), M10, M11 and M15 (Opus) on devices; no .NET SDK in the authoring sandbox, CI is the only runner
- Next - check M9 to M11 and M15 on devices
- [x] M1 Protocol - FrameType, Frame, FrameCodec, HelloMessage, VideoSample, PairingCode, FrameQueue + tests green (CI; pairing vectors also match the Android repo's Kotlin tests)
- [x] M2 Session - TlsCertificate, ConsentRequest, ReceiverServer, ReceiverSession, loopback test with fake phone (CI: Test Core 100 passed, 0 failed, run 50692837133)
- [x] M3 Discovery - DnsSdAdvertiser; phone finds the PC (checked on devices)
- [x] M4 Playback - rewritten 2026-12-22 (VideoPlayback, DecoderRun, DecoderGate, RestartBudget); CI smoke test green (run 50915694121); checked on devices
- [x] M5 Polish - rewritten 2026-12-22 (Outbox: keyframe requests, control frames, Bye; Fullscreen); Stop button wiring kept; checked on devices
- [x] M6 Input - PointerCapture rewritten 2026-12-22 (TouchTracker, WheelAccumulator); InputMessage, PointerMapper, ReceiverSession.SendInput, Control toggle kept; checked on devices (phone side: 1414 M6)
- [x] M7 Encryption toggle - listener restart rewritten 2026-12-22 (ReceiverHost, ReceiverServer); plaintext mode, TXT `tls`, switch in UI kept; checked on devices; superseded by M10
- [x] M8 Video stats - written 2026-12-22 (StatsSample, StatsReport, StatsPanel replace the one-line stats; phone side: 1414 M8); checked on devices
- [x] M9 Custom bitrate and resolution, 30 or 60 fps - phone only (1414 M9), fixed for a session; no PC code change (Hello carries size and fps, stats panel shows them); not checked on devices
- [x] M10 Phone owns encryption - PC switch removed, one listener takes TLS or plaintext by the first byte (replaces the M7 toggle); not checked on devices; phone side is 1414 M10
- [x] M11 Window takes the video's shape - no bars while restored, side edges only narrow, never smaller than the video's resolution unless the screen is, maximize off while playing, rotation not accommodated; all window sizing and video geometry rewritten from scratch (VideoWindow, WindowSizing, VideoShape, PointerMapper); not checked on devices; PC only
- [x] M12 Audio - AAC-LC ADTS in Audio frames (0x10), Hello `audio`, second stream on the MediaStreamSource, DecoderGate with a shared PlaybackTimeline when there is audio (video alone keeps PC-clock stamps); CI green with a tone sent beside the video (run 51052968475); video waits for audio; checked on devices (user check 2026-12-22); phone side is 1414 M12
- [ ] M13 Keyboard input from the PC (plan only) - text and editing keys typed on the PC reach the focused field on the phone
  - PC - KeyDown and CharacterReceived on the player while Control is on; new frame types in PROTOCOL.md; F11 and Esc stay local; TLS only, as other input; phone side is 1414 M13
- [x] M15 Opus audio - Hello `audio.codec`, Opus packets to the system decoder (MFAudioFormat_Opus); CI smoke with an Opus tone on a runner with no sound device, so decoding is not proven; not checked on devices; phone side is 1414 M15
- [ ] M16 HEVC video (plan only) - H.265 Main as a second video codec, chosen on the phone; HEVC chosen = HEVC plays or an error says why; never H.264 instead; phone side is 1414 M16
  - Rewrite - start from current main, do not restore the reverted M16 code; rewrite each touched part whole around one codec type; no default codec arguments, no old-peer paths; update both apps together
  - Step 0, tiling (before any other M16 code)
    - Seen in reverted builds - 540x1200 clean; 864x1920 showed only the left part (to about x=480)
    - Recording (2026-12-23, Xiaomi M2102J20SG, SM8150, `debug-59`, 864x1920 60 fps 12 Mbit/s) - ffmpeg decodes 587 whole pictures, no errors: phone picture is good
    - Stream - Main, 2 tile columns (480 + 384 px), one slice per tile, both in one encoder buffer; VPS + SPS + PPS in every IDR; no B-frames, no reordering
    - Cut edge = first tile width: the PC showed the first tile or slice only
    - MP4 test (user, 2026-12-23) - Windows Media Player shows the recording whole, both as recorded (level 1) and as level 4.1: this PC decodes the tiles; the level label is not the cause on that path
    - Left - how the app feeds the decoder: MediaStreamSource with Annex B, RealTimePlayback (set in every reverted build; low-latency mode is the main suspect, not proven)
    - Tiles stay - no documented Android switch turns them off; the PC plays them
    - Latency rule - the fix adds no delay: no frames held by the decoder, glass-to-glass delay (camera on both screens showing a running timer) no higher than H.264 at the same size and fps
    - Probe (on `debug`) - play the recording without a phone through DecoderRun's setup, one change at a time: RealTimePlayback on and off; subtype HEVC and HEVC_ES; level 1 and 4.1
    - Fix, cause in the input format - change DecoderRun to the format that plays whole
    - Fix, cause is RealTimePlayback - turning it off adds delay, so not accepted as the fix; rewrite playback as an own decode path (Media Foundation HEVC decoder or D3D11 video decoding, pick after probing each with the recording); H.264 moves to the same path, the MediaStreamSource path is deleted
    - Exit - whole picture, no seam or block artifacts, at 540x1200, 864x1920 and 1920x864 on the user's PC, latency rule met; not met = M16 does not ship; no size cap or codec switch as a workaround
  - PC review against the recording (2026-12-23, current main)
    - Encryption, pairing, plaintext, input - work on frames, not on codec; largest frame 105 KB of 8 MiB; no change
    - A/V sync - PlaybackTimeline and AudioQueue use ptsUs only; no change
    - FrameQueue and DecoderGate - look for H.264 type 5 only: HEVC is never queued, one keyframe request, black screen, and audio stays refused; take the codec
    - Window and input mapping - use Hello size, equal to the SPS size here; no change beyond the 2304 height check; a picture taller than the screen still cannot resize (existing gotcha)
    - Recovery - every IDR carries parameter sets, so a new decoder can start at any; a cut picture raises no MediaFailed, so only the step 0 test catches it
    - Latency - subtype HEVC matches one picture per buffer; HEVC_ES may hold a picture until the next one starts (not verified)
  - PROTOCOL.md v2 (edit in both repos with the code)
    - Hello - `proto` 2; `videoCodec` required, `h264` or `h265`; `input` and `audio.codec` (when `audio` is present) required; another proto = Reject
    - Accept - empty, unchanged
    - Reject - payload u8 reason: 1 denied, 2 busy, 3 protocol version, 4 no HEVC decoder, 5 size not decodable
    - Bye - payload u8 reason: 0 normal, 1 decoder failed
    - HEVC video - Annex B, one whole picture per Video frame, VPS + SPS + PPS before every IRAP, no B-frames, Main profile
  - Decoder check - CodecQuery.FindAllAsync (Video, Decoder, CodecSubtypes.VideoFormatHevc) in App, at start; Core gets the answer injected (no WinRT in Core); absent = Reject 4 before consent, window says HEVC Video Extensions are missing
  - Size check - `h265` needs width 48 to 4096 and height 48 to 2304 (system decoder limits); else Reject 5 before consent, window shows the size and the limit
  - Level and tier - the system decoder documents profiles (Main, Main Still, Main10), no level or tier; no level check on the PC; verify High tier and level 5+ on devices
  - Keyframes - HEVC NAL type = (first byte >> 1) & 0x3F; IRAP = 16 to 21; codec decides in FrameQueue and DecoderGate
  - Playback - DecoderRun: CreateHevc(), ProfileId Main, subtype and decode path from step 0
  - Failure - restarts within RestartBudget as now; GaveUp = Bye 1, window says HEVC decoding failed
  - Stats panel - codec name instead of the fixed "H.264"
  - Tests - Core: NAL types for both codecs, Hello v2 and every invalid form, each Reject and Bye reason, queue drop and IRAP recovery
  - Smoke - H.264 clip plays with Hello v2; windows-latest is Server with no system HEVC decoder, so `h265` must get Reject 4; CI does not test HEVC decoding or tiling
  - Device check - step 0 sizes from the phone; with and without audio; 30 and 60 fps; PC without the extension rejects with a message on both sides

## Rules

- Git - commit and push straight to `main`; do not create branches or pull requests; existing branches are `main`, `m1-protocol`, `m2-session` and `debug`
- Rewrite - add code only to things clearly unfinished; a part with a defect is rewritten from scratch (new design, delete the old), not patched; no chains of small bugfixes
- Debug branch - every debug or diagnostic feature (recorders, dumps, extra logging, test-only buttons or overlays) goes on a separate `debug` branch, never on `main`; push it there even though other work goes straight to `main`; the stats panel stays on `main`; CI publishes `debug` as pre-release `debug-N`
- Debug merge - `main` holds the revert of the clip recorder (2aacd1c), so merging `main` into `debug` deletes it; revert that revert on `debug` after the first merge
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

phone MediaProjection → MediaCodec H.264 → TLS TCP → ReceiverSession → FrameQueue → MediaStreamSource (Media Foundation decode) → MediaPlayerElement; audio: AudioRecord → AAC → the same socket → AudioQueue → the same MediaStreamSource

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
- One instance - named mutex, a second copy brings the first forward and exits - AppInstance redirect (unpackaged copies in different folders may count as different apps)
- Window shape - WM_SIZING through SetWindowSubclass, AppWindow resize for other size changes, IsMaximizable off - bars inside a free-size window; WinUI has no aspect ratio setting
- Fullscreen - AppWindow presenter FullScreen - custom
- Pairing - 6-digit code shown on both screens, nothing persisted - saved pairing (later)
- Mouse capture - WinUI pointer events on the player (PointerPressed, Moved, Released, WheelChanged; CapturePointer while a button is down) - Raw Input or low-level mouse hook (global, not needed)
- Input transport - Pointer, Scroll, Nav frames on the existing TLS socket - second connection, Wi-Fi ADB (phone side uses an AccessibilityService, see 1414)
- Letterbox mapping - PointerMapper maps against the video rectangle inside the element (Uniform stretch); clicks on the bars are ignored, a drag is clamped to the video edge - map against the whole element
- Control consent - Control toggle on the PC, default off, usable only when Hello `input` is true - control always on when the phone allows it
- Move rate - one Move per 16 ms at most - every mouse sample
- Encryption mode - chosen on the phone; PC peeks the first byte with Socket.ReceiveAsync(SocketFlags.Peek): TLS record or Hello frame - second listener and port, custom stream wrapper, TXT flag
- Plaintext link - same frames on a plain NetworkStream, no SslStream - a separate plaintext protocol
- Plaintext limits - no pairing code, consent dialog shows an unencrypted warning, input control refused - a code from the nonce alone (binds nothing, false assurance)
- Video stats - own counters plus MediaStreamSource.SampleRendered (rendered frames, SampleLag) and PlaybackSession natural size; bottom-right panel on `main` - active decoder name or hardware flag (MediaPlayer does not expose it; CodecQuery and MFTEnumEx list installed codecs, not the one in use)
- Latency - only render lag is shown - end-to-end figure (phone and PC clocks are not synced; needs a protocol change)
- Opus - system Media Foundation decoder (Windows 11 24H2), AudioEncodingProperties with the MFAudioFormat_Opus subtype - a bundled libopus
- AAC framing - ADTS with AudioEncodingProperties.CreateAacAdts (header carries the config) - raw AAC with a separate codec config frame
- A/V sync - one PlaybackTimeline maps both ptsUs to the PC clock, follows the least delayed sample, 80 ms margin - arrival-time stamps per stream (drift apart); phone ptsUs as is (drifts from the PC clock)
- Video waits for audio - DecoderRun holds a frame until audio of its ptsUs has arrived (gives up after 500 ms of silence); FrameQueue 64 with audio - timestamps alone (audio arrives later than video and played behind it)
- Audio backlog - AudioQueue drops the oldest - waiting like video (adds delay; AAC frames stand alone)
- Unknown frame type - protocol error, close socket (v1 has no optional frames) - skip and continue
- Keyframe detection - FrameQueue scans Annex B for NAL type 5 - extra keyframe flag on the wire (spec has none)
- Hello limits - fixed in PROTOCOL.md (name 1-64, size 1-8192, fps 1-120, nonce 32 hex) - unchecked values from the phone
- Certificate key - ECDSA P-256, CN fixed, valid 1 year, new per run - RSA (slower, bigger handshake)
- Publish with XAML - EnableMsixTooling (puts ScreenShare.App.pri in the output) - copying the .pri by hand in CI
- Interop - CsWin32 with allowMarshaling false (function pointers) - marshaled delegates
- Consent API - ReceiverSession raises ConsentRequested(ConsentRequest); UI calls Allow or Deny; Decision cancels if the phone leaves - a Func returning Task<bool> (cannot notice a phone that left)
- Session end - Ended(Exception?) event plus RunAsync Task; Stop() sends Bye when accepted - Stop returning a Task
- Busy server - second phone gets TLS, then Reject, then a bounded wait for the phone to close - Reject before TLS (impossible, Reject is a TLS frame)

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
- .github/workflows/ci.yml - windows-latest: test Core, publish x64 self-contained, smoke test, upload artifact; on push to main also a GitHub release `build-N` with screenshare-receiver-win-x64.zip (public, no account needed); on `debug` a pre-release `debug-N`
- .gitattributes - .h264, .aac and .opuspackets as binary
- tests/smoke/smoke.ps1 - boots the published app, acts as a phone over TLS, clicks Allow, expects video to play, prints the stats panel, expects the app to return to waiting
- tests/smoke/tone.aac - 2 s of 48 kHz stereo AAC-LC ADTS (ffmpeg sine); `smoke.ps1 -Audio` sends it with the video
- tests/smoke/tone.opuspackets - 2 s of 48 kHz stereo Opus, 20 ms packets, each behind a u16 length; `smoke.ps1 -Audio -Opus`
- tests/smoke/clip.h264 - 3 s of 288x640 H.264 Annex B with access unit delimiters (ffmpeg testsrc)

### src/ScreenShare.Core (platform-neutral, testable anywhere)

- ScreenShare.Core.csproj - class library, no UI references
- Protocol/FrameType.cs - enum of frame types from PROTOCOL.md
- Protocol/Frame.cs - one decoded frame: type and payload
- Protocol/FrameCodec.cs - reads and writes frames on a Stream (BinaryPrimitives, ReadExactlyAsync); enforces 8 MiB cap; read returns null on a clean close, EndOfStreamException inside a frame, InvalidDataException on unknown type or oversize
- Protocol/HelloMessage.cs - Hello record with System.Text.Json (de)serialize; Parse validates every PROTOCOL.md limit (proto, name, size, fps, nonce) and throws InvalidDataException; optional `input` flag, default false
- Protocol/AudioFormat.cs - the Hello `audio` object: sample rate, channels, bitrate, codec and their limits
- Protocol/AudioSample.cs - Audio frame payload split into ptsUs and ADTS frame or Opus packet; rejects short, unframed AAC and negative pts
- Protocol/VideoSample.cs - Video frame payload split into ptsUs and access unit; rejects short payloads and negative pts
- Protocol/InputMessage.cs - Pointer, Scroll, Nav records; encode to frame payload (u16 and i16 big-endian)
- Input/PointerMapper.cs - view point + view size + video size → normalized u16 inside the letterboxed video rectangle; outside it null, or the edge with clamp; wheel notch → Scroll dy
- Input/TouchTracker.cs - left button state → Down, Move (one per 16 ms, last one kept), Up
- Input/WheelAccumulator.cs - wheel deltas → whole notches
- Protocol/PairingCode.cs - 6-digit code from certSha256 + nonce; must match the PROTOCOL.md test vector
- Net/TlsCertificate.cs - per-run self-signed ECDSA cert (CertificateRequest); re-imported from PFX so Schannel can use the key; exposes SHA-256 of DER
- Net/ConsentRequest.cs - phone name, pairing code (null = plaintext), Allow, Deny; Decision task cancels if the phone leaves
- Net/ReceiverServer.cs - TcpListener accept loop; peeks the first byte: SslStream (TLS 1.3) handshake or plain NetworkStream, with timeout; exposes Port; raises SessionStarted before each session runs; one session at a time, extra clients get Reject
- Net/Outbox.cs - the only writer of a session stream: non-blocking Post in order, CloseAsync appends Bye and drains within a timeout, a failed write ends the session
- Net/IServiceAdvertiser.cs - register and unregister the listener; implemented by DnsSdAdvertiser
- Net/ReceiverHost.cs - listener and advertisement: Listen, AdvertiseAsync, withdraw on dispose; raises SessionStarted
- Net/ReceiverSession.cs - one connection: read Hello (10 s timeout), raise ConsentRequested and await Allow or Deny while watching the socket, send Accept or Reject, push Video frames to FrameQueue, send RequestKeyframe, handle Bye, Stop() drains queued control frames, then sends Bye; RequestKeyframe() for decode errors; all writes go through Outbox; raises Ended. null certSha256 = plaintext (no code); SendInput(InputMessage) only after Accept, over TLS, and when Hello `input` is true
- Playback/DecoderGate.cs - per decoder run: refuses video and audio before the first IDR; strictly increasing timestamps per stream; keyframe flag; uses PlaybackTimeline when given one
- Playback/PlaybackTimeline.cs - ptsUs → local time, shared by audio and video
- Playback/AudioQueue.cs - bounded Channel of AudioSample, drops the oldest; counter Received; WaitForAsync tells video when audio of a moment has arrived
- Playback/RestartBudget.cs - at most 3 decoder restarts in any 10 s
- Playback/FrameQueue.cs - bounded Channel of VideoSample; starts waiting for an IDR; when full, drops until next IDR and raises KeyframeRequested once per drop episode; IDR found by Annex B scan; counters Received, Bytes, Discarded, KeyframeRequests; Depth and Capacity
- Stats/StatsSample.cs - cumulative counters of a session at one moment
- Stats/StatsReport.cs - two samples → stats panel text
- Display/VideoShape.cs - video size → matching width or height, rectangle of the video in a view
- Display/WindowSizing.cs - allowed window sizes for a video and where a border drag lands

### src/ScreenShare.App (WinUI 3)

- ScreenShare.App.csproj - WinExe, WinUI, unpackaged, self-contained, references Core
- SingleInstance.cs - one receiver per Windows session
- app.manifest - PerMonitorV2 DPI, Windows 11 supportedOS
- NativeMethods.txt - CsWin32 API list (DNS-SD, window)
- NativeMethods.json - CsWin32 options
- App.xaml, App.xaml.cs - entry; builds TlsCertificate, DnsSdAdvertiser and ReceiverHost by hand; creates MainWindow; listens, then advertises; disposes on exit
- MainWindow.xaml, MainWindow.xaml.cs - PC name, status, port; shows ConsentDialog per session; MediaPlayerElement without transport controls while playing, with a small status badge. F11, Esc and double-click fullscreen, Stop button (detaches pointer capture first so the final Up goes out before Bye); VideoPlayback handles decode errors; GaveUp ends the session; Control toggle (shown only when Hello `input` is true, off at every session start); Unencrypted badge during a plaintext session
- ViewModels/MainViewModel.cs - PC name, status text, port, Unencrypted
- Input/PointerCapture.cs - attaches to the player (handlers added with handledEventsToo); left button → TouchTracker, wheel → WheelAccumulator → Scroll, right → Back, middle → Home, X1 → Recents; timer sends a held-back Move; idle when Control is off
- Views/StatsPanel.cs - once a second while playing: reads the counters and shows StatsReport in the bottom-right text
- Views/VideoWindow.cs - window size: full screen, and while playing only the sizes WindowSizing allows; restores the old size afterwards
- Views/ConsentDialog.xaml, Views/ConsentDialog.xaml.cs - ContentDialog showing phone name, pairing code, Allow and Deny. unencrypted warning instead of the code when Code is null
- Discovery/DnsSdAdvertiser.cs - registers `_screenshare._tcp` with DnsServiceRegister (async callback), no TXT; deregisters on exit
- Playback/VideoPlayback.cs - one per accepted session: binds a DecoderRun to the player element; after a decode error disposes it, requests a keyframe and starts a new one; raises Playing, Recovering, GaveUp; counts fed, rendered, decode errors, restarts
- Playback/DecoderRun.cs - one decoder: MediaPlayer (RealTimePlayback) fed by a MediaStreamSource (H.264 plus AAC or Opus when announced, IsLive, BufferTime 0) pulling from FrameQueue and AudioQueue through DecoderGate; raises Playing and Failed; reports each fed and rendered sample and the decoded size

### tests/ScreenShare.Core.Tests

- ScreenShare.Core.Tests.csproj - xunit.v3 test exe, references Core
- FrameCodecTests.cs - round trip, oversize, truncated
- PairingCodeTests.cs - PROTOCOL.md test vector, other cert, leading zeros, wrong lengths
- HelloMessageTests.cs - spec shape, round trip, limits, every invalid field, broken JSON
- FrameQueueTests.cs - drop-until-IDR behavior, depth
- StatsReportTests.cs - rates, totals, unreported values
- DecoderGateTests.cs - IDR gate, timestamps
- PlaybackTimelineTests.cs - jitter, early arrival, stall, equal stamps for audio and video
- AudioTests.cs - Hello `audio`, payload split, queue drop, video waiting for audio
- RestartBudgetTests.cs - limit and window expiry
- TouchTrackerTests.cs - Down and Up, press off the video, held Move, Release
- WheelAccumulatorTests.cs - fractions, direction change
- ReceiverHostTests.cs - advertised port, failed unregister, dispose right after start
- OutboxTests.cs - order, Bye last, refused after close, write failure
- FakePhone.cs - test double for the sender: loopback TLS 1.3 client, no cert validation, keeps the cert hash
- ReceiverServerTests.cs - loopback TLS with a fake phone: Hello → consent → Accept → Video → Bye; Deny, busy server, new phone after end, phone leaves during consent, Video before Hello, invalid Hello, slow consumer → RequestKeyframe, Stop → Bye. M6 adds: SendInput reaches the phone only when Hello `input` is true; Stop sends queued input before Bye; RequestKeyframe reaches the phone
- InputMessageTests.cs - payload bytes for each type, extreme coordinates, negative dy
- VideoShapeTests.cs - matching sides, centring
- WindowSizingTests.cs - drags of edges and corners, range from video to screen
- PointerMapperTests.cs - letterbox and pillarbox mapping, corners, point on the bars returns null, wheel notch sign
- PlainTransportTests.cs - plaintext loopback: Hello → consent (null code) → Accept → Video; SendInput refused; TLS on the same listener; unknown first byte closed

## Gotchas

- Audio - a session that announces audio and then sends none may stall video (the player waits for both streams); not checked
- Old PC build - closes the session on the first Audio frame; update both apps together
- Sample timestamps - a live MediaStreamSource drops samples behind its clock; the phone's ptsUs drifts from the PC clock, so DecoderGate stamps with the PC clock; symptom of the old way: 30 fps in and played, but the picture refreshed only at each IDR and was blocky between

- Choppy video - read the stats panel: `in` far above the phone's fps = encoder not capped; `in` fine but `to decoder` or `shown` low = decoder side; `dropped` and `key requests` climbing = queue overflow, each drop forces a big IDR and blocky video

- SslStream server - ephemeral self-signed keys fail on Schannel; export PFX and re-import
- Firewall - first listen prompts Windows Firewall; allow Private networks
- DnsServiceRegister - async; registration ends with the process
- H.264 - SPS and PPS arrive in-band before each IDR; no separate config frame
- Publish - WinUI 3 gives folder output only; single-file EXE unsupported; without EnableMsixTooling the app.pri is missing and the app dies with 0xC000027B
- Platform - always pass `-p:Platform=x64` for App
- Pointer capture - call CapturePointer on press so Up still arrives outside the player; send Up on PointerCaptureLost
- Chorded buttons - with one button held, another press or release arrives as PointerMoved; read button state, not event names
- Wheel - MouseWheelDelta is 120 per notch; positive = wheel up = finger moves down on the phone (dy > 0)
- Video larger than the screen - the minimum is then the largest size that fits, so the window cannot shrink at all; a lower resolution on the phone (M9) leaves room
- Full screen - the screen's shape differs from the video's, so bars stay there
- "name (1)" in the phone's list - the PC is advertised twice, usually by two running copies; the phone saves no PC, the list comes from the network
- Overlays - text drawn over the video (stats, badge, Unencrypted) needs IsHitTestVisible False, or it swallows mouse input meant for the phone
- Double-click - fullscreen gesture would also tap the phone; off while control is on
- Rotation - phone letterboxes after rotation or a custom size; the phone removes the bars from control coordinates (1414 FrameMapping), PC maps over the whole frame
- Plaintext - anyone on the LAN can watch the stream or answer as the PC; keep the badge visible; Allow stays manual
- FrameQueue - SingleWriter (readers may overlap while a player is replaced): call Offer from the session read loop only; KeyframeRequested fires on that thread, so the handler must not block (Outbox.Post does not)
- Frame writes - FrameCodec.WriteAsync is one write per frame but not thread-safe (SslStream rejects concurrent writes); send every frame type through Outbox.Post
- Close after Reject - closing with unread data from the phone can reset the connection and lose the Reject; ReceiverServer waits (2 s) for the phone to close
- SessionStarted - attach ConsentRequested and Ended inside the handler; the session starts right after it returns
