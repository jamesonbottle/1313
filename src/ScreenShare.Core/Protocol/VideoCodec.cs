namespace ScreenShare.Core.Protocol;

// The codecs of Hello `videoCodec`.
public enum VideoCodec
{
    H264,
    H265,
}

public static class VideoCodecs
{
    private static ReadOnlySpan<byte> StartCode => [0, 0, 1];

    public static string WireName(this VideoCodec codec) => codec == VideoCodec.H265 ? "h265" : "h264";

    // As shown to the user.
    public static string Label(this VideoCodec codec) => codec == VideoCodec.H265 ? "H.265" : "H.264";

    // Whether a decoder can start at this access unit. Annex B: a NAL unit follows each 00 00 01.
    // H.264: IDR, type 5 in the low 5 bits. H.265: IRAP, types 16 to 21 in bits 1 to 6.
    public static bool IsKeyframe(this VideoCodec codec, ReadOnlySpan<byte> accessUnit)
    {
        while (true)
        {
            var at = accessUnit.IndexOf(StartCode);
            if (at < 0 || at + 3 >= accessUnit.Length)
            {
                return false;
            }

            var header = accessUnit[at + 3];
            if (codec == VideoCodec.H265 ? ((header >> 1) & 0x3F) is >= 16 and <= 21 : (header & 0x1F) == 5)
            {
                return true;
            }

            accessUnit = accessUnit[(at + 3)..];
        }
    }
}
