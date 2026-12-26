namespace ScreenShare.Core.Protocol;

// The video codec of a session. H.264 is what every phone sends; HEVC is used when the phone offers it
// (Hello `hevc`) and this PC says so in Accept.
public enum VideoCodec
{
    H264,
    Hevc,
}
