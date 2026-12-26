# Wire protocol v1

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
| 02 | Accept | PC → phone | empty = H.264; one byte `01` = HEVC |
| 03 | Reject | PC → phone | empty |
| 04 | Video | phone → PC | `ptsUs i64 BE` + one access unit |
| 05 | RequestKeyframe | PC → phone | empty |
| 06 | Bye | either | empty |
| 07 | Pointer | PC → phone | `action u8` + `x u16 BE` + `y u16 BE` |
| 08 | Scroll | PC → phone | `x u16 BE` + `y u16 BE` + `dy i16 BE` |
| 09 | Nav | PC → phone | `action u8` |
| 10 | Audio | phone → PC | `ptsUs i64 BE` + one AAC frame with ADTS header, or one Opus packet |
| 0A-0F, 11-1F | reserved | - | - |

## Hello JSON

- Shape - `{"proto":1,"name":"Pixel 9","width":1920,"height":1080,"fps":30,"input":false,"nonce":"<32 hex chars>"}`
- name - phone display name shown in the consent dialog
- width, height, fps - fixed for the whole session
- Limits - proto must be 1; name 1 to 64 chars, not blank, no control characters; width and height 1 to 8192; fps 1 to 120; nonce exactly 32 hex chars; unknown fields ignored; any violation = protocol error
- input - optional, absent = false; true only when the phone's input (accessibility) service is running and the link is TLS
- hevc - optional boolean, absent = false; true = the phone wants HEVC and can encode it at this size and fps; the phone leaves it out when false
- audio - optional, absent = no audio; `{"sampleRate":48000,"channels":2,"bitrate":128000}`; sampleRate 44100 or 48000, channels 1 or 2, bitrate 64000 to 320000 bit/s; fixed for the session; the phone sends 48000 and 2; codec `"aac"` or `"opus"`, absent = `"aac"`, opus only at 48000; anything else = protocol error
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

1. Phone finds PC, connects (TLS, or plaintext after the phone user confirms), sends Hello
2. Both screens show the pairing code, or an unencrypted warning in plaintext; PC user taps Allow or Deny
3. PC sends Accept or Reject; Reject is followed by socket close; Accept names the codec: empty = H.264, `01` = HEVC, allowed only if Hello had `hevc` true; any other payload = protocol error
4. Phone starts capture, sends Video frames, and Audio frames if Hello had `audio` (Audio without it = protocol error)
5. Either side sends Bye or closes the socket to end
6. PC sends RequestKeyframe after dropped frames or decode errors

## Video format

- Codec - H.264, or HEVC when Accept said so; Annex B byte stream, one access unit per Video frame
- Payload - 8-byte ptsUs, then at least 1 byte of access unit; shorter = protocol error
- Parameter sets - prepended to every keyframe: H.264 SPS and PPS; HEVC VPS, SPS and PPS, behind the access unit delimiter if there is one
- Keyframes - H.264 IDR; HEVC IDR, CRA or BLA (NAL types 16 to 21); HEVC is 8-bit Main profile
- Encoder - no B-frames, keyframe every 1 s, CBR, size and fps from Hello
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
