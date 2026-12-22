namespace ScreenShare.Core.Protocol;

// A video codec the phone can announce in Hello (`videoCodec`): all the protocol side needs to know about it.
// Access units are Annex B, so a NAL unit follows each 00 00 01.
public sealed class VideoCodec
{
    // IDR, type 5 in the low 5 bits of the NAL header.
    public static readonly VideoCodec H264 = new("h264", "H.264", header => (header & 0x1F) == 5);

    // Any IRAP picture, types 16 (BLA) to 21 (CRA), in bits 1 to 6 of the first NAL header byte.
    public static readonly VideoCodec H265 = new("h265", "H.265", header => ((header >> 1) & 0x3F) is >= 16 and <= 21);

    private readonly Func<byte, bool> _startsDecoding;

    private VideoCodec(string wireName, string label, Func<byte, bool> startsDecoding)
    {
        WireName = wireName;
        Label = label;
        _startsDecoding = startsDecoding;
    }

    public string WireName { get; }

    // As shown to the user.
    public string Label { get; }

    // null = not a codec this receiver knows.
    public static VideoCodec? FromWireName(string name) =>
        name == H264.WireName ? H264 : name == H265.WireName ? H265 : null;

    // Whether a decoder can start at this access unit.
    public bool IsKeyframe(ReadOnlySpan<byte> accessUnit)
    {
        ReadOnlySpan<byte> startCode = [0, 0, 1];
        while (true)
        {
            var at = accessUnit.IndexOf(startCode);
            if (at < 0 || at + startCode.Length >= accessUnit.Length)
            {
                return false;
            }

            accessUnit = accessUnit[(at + startCode.Length)..];
            if (_startsDecoding(accessUnit[0]))
            {
                return true;
            }
        }
    }

    public override string ToString() => Label;
}
