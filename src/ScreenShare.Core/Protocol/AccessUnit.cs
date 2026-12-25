using System.Buffers.Binary;
using ScreenShare.Core.Video;

namespace ScreenShare.Core.Protocol;

// One Video frame, parsed once on arrival. RandomAccess: a decoder can start here.
public readonly record struct AccessUnit(long PtsUs, ReadOnlyMemory<byte> Data, bool RandomAccess)
{
    public const int PtsSize = 8;

    // Video frame payload: ptsUs i64 big-endian, then one access unit of the session's codec.
    public static AccessUnit Parse(byte[] payload, VideoCodec codec)
    {
        if (payload.Length <= PtsSize)
        {
            throw new InvalidDataException("Video frame has no access unit.");
        }

        var ptsUs = BinaryPrimitives.ReadInt64BigEndian(payload);
        if (ptsUs < 0)
        {
            throw new InvalidDataException("Video timestamp is negative.");
        }

        var data = payload.AsMemory(PtsSize);
        return new AccessUnit(ptsUs, data, codec.IsRandomAccess(data.Span));
    }
}
