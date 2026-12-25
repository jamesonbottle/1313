# Wire protocol v2

Identical copy in 1313 (Windows) and 1414 (Android). Change both in the same session.

- Roles - PC listens and advertises; phone connects and sends video and audio
- Discovery - DNS-SD service `_screenshare._tcp`; instance name = PC name; port = listener port; no TXT keys
- Reachability - the phone lists a PC only while its port accepts TCP; the PC ignores a connection closed without data
- Transport - TCP + TLS 1.3 by default; PC presents a self-signed cert generated per app run; phone skips chain validation, trust comes from the pairing code; plaintext only when the phone user turns encryption off
- Frame - `type u8 | length u32 big-endian | payload`; payload over 8 MiB, unknown or reserved type = protocol error, close socket

## Frame types

| Hex | Name | Direction | Payload |
|-----|------|-----------|---------|
| 01 | Hello | phone → PC | UTF-8 JSON |
| 02 | Accept | PC → phone | empty |
| 03 | Reject | PC → phone | `reason u8` |
| 04 | Video | phone → PC | `ptsUs i64 BE` + one access unit of the session's video codec |
| 05 | RequestKeyframe | PC → phone | empty |
| 06 | Bye | either | `reason u8` |
| 07 | Pointer | PC → phone | `action u8` + `x u16 BE` + `y u16 BE` |
| 08 | Scroll | PC → phone | `x u16 BE` + `y u16 BE` + `dy i16 BE` |
| 09 | Nav | PC → phone | `action u8` |
| 10 | Audio | phone → PC | `ptsUs i64 BE` + one AAC frame with ADTS header, or one Opus packet |
| 0A-0F, 11-1F | reserved | - | - |

## Reasons

| Frame | Value | Meaning |
|-------|-------|---------|
| Reject | 1 | the PC user denied |
| Reject | 2 | busy with another phone |
| Reject | 3 | other protocol version |
| Reject | 4 | the PC has no H.265 decoder |
| Reject | 5 | the PC cannot decode the size |
| Bye | 0 | normal end |
| Bye | 1 | PC → phone only: the video decoder failed |
| Bye | 2 | phone → PC only: screen or audio capture failed |

- Any other value, a wrong direction or another length = protocol error
- Accept has no payload

## Hello JSON

- Shape - `{"proto":2,"name":"Pixel 9","videoCodec":"h265","width":1920,"height":1080,"fps":30,"input":false,"nonce":"<32 hex chars>"}`
- proto - 2; a Hello with another integer is answered with Reject 3
- name - phone display name shown in the consent dialog
- videoCodec - required, `"h264"` or `"h265"`
- width, height, fps - fixed for the whole session
- Limits - name 1 to 64 chars, not blank, no control characters; width and height 1 to 8192; fps 1 to 120; nonce exactly 32 hex chars; unknown fields ignored; any violation = protocol error
- input - required boolean; true only when the phone's input (accessibility) service is running and the link is TLS
- audio - optional, absent = no audio; `{"sampleRate":48000,"channels":2,"bitrate":128000,"codec":"aac"}`; sampleRate 44100 or 48000, channels 1 or 2, bitrate 64000 to 320000 bit/s; codec required, `"aac"` or `"opus"`, opus only at 48000; fixed for the session; the phone sends 48000 and 2; anything else = protocol error
- nonce - 16 random bytes from the phone, hex encoded

## Encryption

- Owner - phone; its Encryption switch, on at every app start, never persisted
- Detection - one listener; PC peeks the first byte: `0x16` (TLS handshake) = TLS, `0x01` (Hello frame) = plaintext, anything else = close
- Plaintext - same frames directly on TCP, no TLS; phone connects this way only after its user confirmed
- No pairing code - there is no cert to bind to; PC consent shows an unencrypted warning instead
- Input control - off in plaintext; phone sends `input` false, PC never sends 07-09
- Risk - anyone on the LAN can watch the stream or pose as the PC

## Pairing code

- TLS only
- certSha256 - SHA-256 of the DER bytes of the PC's TLS leaf cert
- nonce - the 16 raw bytes from Hello
- Code - first 4 bytes of SHA-256(certSha256 ‖ nonce) as u32 big-endian, mod 1,000,000, zero-padded to 6 digits
- Why - a man-in-the-middle presents another cert, so the two screens show different codes
- Test vector - certSha256 = bytes 00..1f, nonce = bytes a0..af → hash `8c38eba5f798f9c94910d96a045f1abddd58dff24f48e6b0c607f6babb55481d` → code `540581`

## Session flow

1. Phone checks that it has an encoder for what was chosen; if not, it says why and does not connect
2. Phone finds PC, connects (TLS, or plaintext after the phone user confirms), sends Hello
3. PC refuses, without asking its user, another protocol version (3), H.265 without a decoder (4) or a size the decoder cannot take (5)
4. Both screens show the pairing code, or an unencrypted warning in plaintext; PC user taps Allow or Deny
5. PC sends Accept or Reject; Reject is followed by socket close
6. Phone starts capture, sends Video frames, and Audio frames if Hello had `audio` (Audio without it = protocol error)
7. Either side sends Bye or closes the socket to end
8. PC sends RequestKeyframe after dropped frames or decode errors

## Video format

- Codecs - H.264, or H.265 Main profile; chosen on the phone, named in Hello, fixed for the session; no fallback from one to the other
- Stream - Annex B byte stream; one whole picture (access unit) per Video frame, never a part of one; tiles and slices of a picture stay in its frame
- Payload - 8-byte ptsUs, then at least 1 byte of access unit; shorter = protocol error
- Random access - H.264 IDR (NAL type 5); H.265 IRAP (NAL types 16 to 21)
- Parameter sets - in the stream, before every random access picture: H.264 SPS and PPS; H.265 VPS, SPS and PPS
- Encoder - no B-frames, random access picture every 1 s, CBR, size and fps from Hello
- H.265 size - width 48 to 4096, height 48 to 2304 (limits of the Windows decoder)
- Timestamps - ptsUs = microseconds since capture start, monotonic; same clock and zero as audio

## Audio format

- AAC - AAC-LC, one ADTS frame (1024 samples) per Audio frame; the ADTS header is the codec config, no separate config frame
- Opus - one bare packet of 20 ms (960 samples) per Audio frame; no container, no OpusHead
- Payload - 8-byte ptsUs, then the ADTS frame (more than 7 bytes) or the Opus packet (at least 1 byte); shorter, or AAC without the ADTS syncword = protocol error
- Timestamps - ptsUs = capture time, on the same clock and zero as video; monotonic
- Order - the phone writes waiting audio before waiting video; under load it drops the oldest audio

## Input control

- When - only after Accept, over TLS, and only if Hello `input` was true; otherwise the phone ignores 07-09
- Coordinates - u16 normalized over the video frame, 0 = left or top, 65535 = right or bottom; phone removes the black bars its picture has inside the frame (screen centred, shape kept), then scales to display pixels; a press on a bar is ignored
- Pointer actions - 0 Down, 1 Move, 2 Up; one touch point; PC sends Up when the session or the pointer is lost
- Scroll - swipe from (x, y) by dy; dy is a signed fraction of height on the same 65535 scale; dy > 0 = finger moves down; PC chooses the distance
- Nav actions - 0 Back, 1 Home, 2 Recents
- Mouse mapping - left button = Pointer, wheel = Scroll, right button = Back, middle button = Home, X1 button = Recents
- Consent - PC user's Control toggle, off at every session start
- Stop - turning the phone's accessibility service off ends control; the session goes on

## Not in v1

- Microphone audio, recording, internet relay
- Keyboard input, multi-touch, hover
- Saved pairing, trusted devices
- Resize or rotation renegotiation
