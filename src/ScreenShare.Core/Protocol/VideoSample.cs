using System.Buffers.Binary;

namespace ScreenShare.Core.Protocol;

public readonly record struct VideoSample(long PtsUs, ReadOnlyMemory<byte> AccessUnit, VideoCodec Codec = VideoCodec.H264)
{
    // A decoder can start here.
    public bool Keyframe => Codec.IsKeyframe(AccessUnit.Span);

    public const int PtsSize = 8;

    // Video frame payload: ptsUs i64 big-endian, then one access unit (Annex B).
    public static VideoSample Parse(byte[] payload, VideoCodec codec = VideoCodec.H264)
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

        return new VideoSample(ptsUs, payload.AsMemory(PtsSize), codec);
    }
}
