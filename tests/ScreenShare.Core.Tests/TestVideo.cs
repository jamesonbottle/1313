using ScreenShare.Core.Video;

namespace ScreenShare.Core.Tests;

// Annex B access units of both codecs, and the decoder sets a PC can have.
internal static class TestVideo
{
    // SPS, PPS and an IDR slice.
    public static readonly byte[] H264Key = [0, 0, 0, 1, 0x67, 1, 0, 0, 0, 1, 0x68, 2, 0, 0, 0, 1, 0x65, 3];

    // A non-IDR slice.
    public static readonly byte[] H264Delta = [0, 0, 1, 0x41, 9];

    // VPS (32), SPS (33), PPS (34) and an IDR_W_RADL slice (19).
    public static readonly byte[] H265Key =
        [0, 0, 0, 1, 0x40, 1, 1, 0, 0, 0, 1, 0x42, 1, 2, 0, 0, 0, 1, 0x44, 1, 3, 0, 0, 0, 1, 0x26, 1, 4];

    // A TRAIL_R slice (1).
    public static readonly byte[] H265Delta = [0, 0, 1, 0x02, 1, 9];

    public static readonly IReadOnlySet<VideoCodec> BothDecoders =
        new HashSet<VideoCodec> { VideoCodec.H264, VideoCodec.H265 };

    public static readonly IReadOnlySet<VideoCodec> H264DecoderOnly = new HashSet<VideoCodec> { VideoCodec.H264 };

    public static VideoCodec Codec(string wireName) =>
        VideoCodec.FromWireName(wireName) ?? throw new ArgumentException(wireName);

    public static byte[] Key(VideoCodec codec) => codec == VideoCodec.H265 ? H265Key : H264Key;
}
