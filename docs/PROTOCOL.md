# Wire protocol v1

Identical copy in 1313 (Windows) and 1414 (Android). Change both in the same session.

- Roles - PC listens and advertises; phone connects and sends video
- Discovery - DNS-SD service `_screenshare._tcp`; instance name = PC name; port = listener port
- Transport - TCP + TLS 1.3 only; PC presents a self-signed cert generated per app run; phone skips chain validation, trust comes from the pairing code
- Frame - `type u8 | length u32 big-endian | payload`; payload over 8 MiB = protocol error, close socket

## Frame types

| Hex | Name | Direction | Payload |
|-----|------|-----------|---------|
| 01 | Hello | phone → PC | UTF-8 JSON |
| 02 | Accept | PC → phone | empty |
| 03 | Reject | PC → phone | empty |
| 04 | Video | phone → PC | `ptsUs i64 BE` + one H.264 access unit |
| 05 | RequestKeyframe | PC → phone | empty |
| 06 | Bye | either | empty |
| 10-1F | reserved | - | audio, later |

## Hello JSON

- Shape - `{"proto":1,"name":"Pixel 9","width":1920,"height":1080,"fps":30,"nonce":"<32 hex chars>"}`
- name - phone display name shown in the consent dialog
- width, height, fps - fixed for the whole session
- nonce - 16 random bytes from the phone, hex encoded

## Pairing code

- certSha256 - SHA-256 of the DER bytes of the PC's TLS leaf cert
- nonce - the 16 raw bytes from Hello
- Code - first 4 bytes of SHA-256(certSha256 ‖ nonce) as u32 big-endian, mod 1,000,000, zero-padded to 6 digits
- Why - a man-in-the-middle presents another cert, so the two screens show different codes
- Test vector - certSha256 = bytes 00..1f, nonce = bytes a0..af → hash `8c38eba5f798f9c94910d96a045f1abddd58dff24f48e6b0c607f6babb55481d` → code `540581`

## Session flow

1. Phone finds PC, connects over TLS, sends Hello
2. Both screens show the pairing code; PC user taps Allow or Deny
3. PC sends Accept or Reject; Reject is followed by socket close
4. Phone starts capture, sends Video frames
5. Either side sends Bye or closes the socket to end
6. PC sends RequestKeyframe after dropped frames or decode errors

## Video format

- Codec - H.264, Annex B byte stream, one access unit per Video frame
- Parameter sets - SPS and PPS prepended to every IDR frame
- Encoder - no B-frames, IDR every 1 s, CBR, size and fps from Hello
- Timestamps - ptsUs = microseconds since the first frame, monotonic

## Not in v1

- Audio, input control, recording, internet relay
- Saved pairing, trusted devices
- Resize or rotation renegotiation
