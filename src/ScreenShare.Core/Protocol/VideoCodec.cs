namespace ScreenShare.Core.Protocol;

// A video codec the phone can announce in Hello (`videoCodec`): all the protocol side needs to know about it.
// Access units are Annex B, so a NAL unit follows each 00 00 01.
public sealed class VideoCodec
{
    // IDR, type 5 in the low 5 bits of the NAL header.
    public static readonly VideoCodec H264 = new("h264", "H.264", header => (header & 0x1F) == 5, null);

    // Any IRAP picture, types 16 (BLA) to 21 (CRA), in bits 1 to 6 of the first NAL header byte.
    // Its decoder is also given the parameter sets up front: VPS 32, SPS 33, PPS 34.
    public static readonly VideoCodec H265 = new(
        "h265", "H.265",
        header => ((header >> 1) & 0x3F) is >= 16 and <= 21,
        header => ((header >> 1) & 0x3F) is >= 32 and <= 34);

    private readonly Func<byte, bool> _startsDecoding;

    private readonly Func<byte, bool>? _describesStream;

    private VideoCodec(
        string wireName, string label, Func<byte, bool> startsDecoding, Func<byte, bool>? describesStream)
    {
        _describesStream = describesStream;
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

    // true = the player is built only once the first keyframe is here, around its SequenceHeader.
    public bool NeedsSequenceHeader => _describesStream is not null;

    // Whether a decoder can start at this access unit.
    public bool IsKeyframe(ReadOnlySpan<byte> accessUnit)
    {
        while (TryNextNalUnit(ref accessUnit, out var unit))
        {
            if (_startsDecoding(unit[0]))
            {
                return true;
            }
        }

        return false;
    }

    // The parameter sets of a keyframe as Annex B, the layout of MF_MT_MPEG_SEQUENCE_HEADER.
    // Empty when the codec needs none or the access unit has none.
    public byte[] SequenceHeader(ReadOnlySpan<byte> accessUnit)
    {
        var header = new List<byte>();
        while (_describesStream is not null && TryNextNalUnit(ref accessUnit, out var unit))
        {
            if (_describesStream(unit[0]))
            {
                header.AddRange([0, 0, 0, 1]);
                header.AddRange(unit);
            }
        }

        return [.. header];
    }

    public override string ToString() => Label;

    // Takes the next NAL unit, without its start code, off the front of an Annex B stream.
    private static bool TryNextNalUnit(ref ReadOnlySpan<byte> stream, out ReadOnlySpan<byte> unit)
    {
        ReadOnlySpan<byte> startCode = [0, 0, 1];
        var at = stream.IndexOf(startCode);
        if (at < 0 || at + startCode.Length >= stream.Length)
        {
            unit = default;
            return false;
        }

        stream = stream[(at + startCode.Length)..];
        var end = stream.IndexOf(startCode);

        // A NAL unit never ends in zero: zeros before the next start code belong to that code.
        unit = end < 0 ? stream : stream[..end].TrimEnd((byte)0);
        stream = end < 0 ? default : stream[end..];
        return !unit.IsEmpty;
    }
}
