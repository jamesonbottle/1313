using System.Buffers.Binary;

namespace ScreenShare.Core.Protocol;

// Keyframe: a decoder can start here. Found once, on arrival, so nothing downstream depends on the codec.
public readonly record struct VideoSample(long PtsUs, ReadOnlyMemory<byte> AccessUnit, bool Keyframe)
{
    public const int PtsSize = 8;

    // Video frame payload: ptsUs i64 big-endian, then one access unit (Annex B).
    public static VideoSample Parse(byte[] payload, VideoCodec codec)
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

        var accessUnit = payload.AsMemory(PtsSize);
        return new VideoSample(ptsUs, accessUnit, codec.IsKeyframe(accessUnit.Span));
    }
}
