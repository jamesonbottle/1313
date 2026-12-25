using ScreenShare.Core.Protocol;

namespace ScreenShare.Core.Video;

internal sealed class H264Codec : VideoCodec
{
    private const int Idr = 5;

    public override string WireName => "h264";

    public override string Label => "H.264";

    // No limit beside the protocol's own.
    public override int MinSide => 1;

    public override int MaxWidth => HelloMessage.MaxDimension;

    public override int MaxHeight => HelloMessage.MaxDimension;

    protected override int NalType(byte header) => header & 0x1F;

    protected override bool IsRandomAccessType(int nalType) => nalType == Idr;
}
