namespace ScreenShare.Core.Video;

// A video codec of docs/PROTOCOL.md; everything that differs between the codecs is in its subclass.
// Access units are Annex B: every NAL unit follows a 00 00 01 start code.
public abstract class VideoCodec
{
    public static VideoCodec H264 { get; } = new H264Codec();

    public static VideoCodec H265 { get; } = new H265Codec();

    private protected VideoCodec()
    {
    }

    // The Hello `videoCodec` value.
    public abstract string WireName { get; }

    public abstract string Label { get; }

    // The picture sizes the Windows decoder for this codec takes.
    public abstract int MinSide { get; }

    public abstract int MaxWidth { get; }

    public abstract int MaxHeight { get; }

    // null = not a codec of this protocol.
    public static VideoCodec? FromWireName(string wireName) =>
        wireName == H264.WireName ? H264 : wireName == H265.WireName ? H265 : null;

    public bool CanDecode(int width, int height) =>
        width >= MinSide && width <= MaxWidth && height >= MinSide && height <= MaxHeight;

    // Whether a decoder can start at this access unit.
    public bool IsRandomAccess(ReadOnlySpan<byte> accessUnit)
    {
        while (true)
        {
            var at = accessUnit.IndexOf(StartCode);
            if (at < 0 || at + StartCode.Length >= accessUnit.Length)
            {
                return false;
            }

            accessUnit = accessUnit[(at + StartCode.Length)..];
            if (IsRandomAccessType(NalType(accessUnit[0])))
            {
                return true;
            }
        }
    }

    // The NAL unit type in the first byte of a NAL header.
    protected abstract int NalType(byte header);

    protected abstract bool IsRandomAccessType(int nalType);

    private static ReadOnlySpan<byte> StartCode => [0, 0, 1];
}
