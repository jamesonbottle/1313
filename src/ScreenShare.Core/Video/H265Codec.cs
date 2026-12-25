namespace ScreenShare.Core.Video;

internal sealed class H265Codec : VideoCodec
{
    // IRAP pictures: BLA_W_LP (16) to CRA_NUT (21).
    private const int FirstIrap = 16;
    private const int LastIrap = 21;

    public override string WireName => "h265";

    public override string Label => "H.265";

    // The limits of the Media Foundation H.265 decoder.
    public override int MinSide => 48;

    public override int MaxWidth => 4096;

    public override int MaxHeight => 2304;

    protected override int NalType(byte header) => (header >> 1) & 0x3F;

    protected override bool IsRandomAccessType(int nalType) => nalType is >= FirstIrap and <= LastIrap;
}
